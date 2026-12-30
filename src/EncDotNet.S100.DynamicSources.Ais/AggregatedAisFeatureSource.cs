using EncDotNet.S100.DataModel;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>
/// Unified <see cref="IDynamicFeatureSource"/> and
/// <see cref="ITimeDependentDynamicSource"/> that aggregates AIS messages from
/// zero or more prioritized <see cref="IAisMessageSource"/> providers (built-in
/// drivers and out-of-proc gRPC add-ins) into a single map layer backed by
/// <see cref="TargetTracker"/>.
/// </summary>
/// <remarks>
/// <para>
/// Position reports from every provider flow into one <see cref="TargetTracker"/>,
/// which handles plausibility gating, multi-source deduplication, adaptive
/// thinned past-track history, WGS-84 dead reckoning (CV and damped CTRV), and
/// speed-aware lifecycle transitions. Static and voyage metadata are merged at
/// field granularity across providers so a feed missing dimensions or
/// destination never clobbers data supplied by another feed.
/// </para>
/// <para>
/// When an own-ship kinematic participant is supplied via
/// <see cref="UpdateOwnShip"/>, the source runs
/// <see cref="EncounterAnalyzer"/> and <see cref="EncounterAlertTracker"/> to
/// annotate targets with CPA/TCPA, BCR/TBCR, COLREGs classification, and
/// dangerous-target flags consumed by portrayal and the vessel list.
/// </para>
/// </remarks>
public sealed class AggregatedAisFeatureSource :
    ITimeDependentDynamicSource,
    IStartableDynamicSource,
    IMultiAreaDynamicSource,
    IPinnedTargetsDynamicSource,
    IDynamicSourceHealth,
    IAsyncDisposable
{
    /// <summary>Default predicted-path horizon used for projected course vectors (6 minutes).</summary>
    public static readonly TimeSpan DefaultPredictionHorizon = TimeSpan.FromMinutes(6);

    /// <summary>Default sampling step for curved CTRV predicted paths (30 seconds).</summary>
    public static readonly TimeSpan DefaultPredictionStep = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private readonly TimeProvider _timeProvider;
    private readonly TargetTracker _tracker;
    private readonly EncounterAlertTracker _alertTracker;
    private readonly IReadOnlySet<AisShipTypeClass>? _shipTypeAllowList;
    private readonly Dictionary<string, ProviderSlot> _providers = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, AisStaticVoyageData> _staticByMmsi = [];
    private readonly Dictionary<uint, EncounterAssessment> _encountersByMmsi = [];
    private readonly HashSet<uint> _alertingMmsis = [];
    private readonly Dictionary<uint, AisNavigationStatus> _navigationStatusByMmsi = [];
    private readonly Dictionary<uint, Dictionary<string, DateTimeOffset>> _receivedByMmsi = [];
    private readonly HashSet<uint> _ownVesselMmsis = [];
    private HashSet<uint> _pinnedMmsis = [];
    private HashSet<uint> _encounterExclusions = [];
    private AisTrafficOptions _trafficOptions;
    private AisSubscriptionRequest _request;
    private EncounterParticipant? _ownShip;
    private IReadOnlyList<DynamicFeature> _currentSnapshot = [];
    private bool _started;
    private bool _disposed;
    private Exception? _lastError;

    /// <summary>Creates an aggregated AIS dynamic feature source.</summary>
    /// <param name="id">Stable instance identifier (for example <c>"ais"</c>).</param>
    /// <param name="providers">Initial AIS providers to aggregate (may be empty and populated later via <see cref="AddProvider"/>).</param>
    /// <param name="request">Initial subscription filter applied to all providers.</param>
    /// <param name="trackerOptions">Optional target-tracker configuration; provider priorities are merged in automatically.</param>
    /// <param name="trafficOptions">What to alert on and draw; <see cref="AisTrafficOptions.Default"/> when <see langword="null"/>.</param>
    /// <param name="timeProvider">Clock used for dead reckoning and sweeps; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="deferSubscription">When <see langword="true"/>, waits for <see cref="Start"/> before subscribing to providers.</param>
    /// <param name="displayName">Display name for layer labelling.</param>
    /// <param name="description">Optional longer description.</param>
    public AggregatedAisFeatureSource(
        string id,
        IEnumerable<AisProviderEntry>? providers = null,
        AisSubscriptionRequest? request = null,
        TargetTrackerOptions? trackerOptions = null,
        AisTrafficOptions? trafficOptions = null,
        TimeProvider? timeProvider = null,
        bool deferSubscription = false,
        string? displayName = null,
        string? description = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);

        Id = id;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _trafficOptions = trafficOptions ?? AisTrafficOptions.Default;
        _alertTracker = new EncounterAlertTracker(_trafficOptions.Thresholds);

        var initialProviders = providers?.ToList() ?? [];
        var mergedPriorities = new Dictionary<string, int>(StringComparer.Ordinal);
        if (trackerOptions is not null)
        {
            foreach (var (k, v) in trackerOptions.SourcePriorities)
            {
                mergedPriorities[k] = v;
            }
        }

        foreach (var entry in initialProviders)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.ProviderId);
            ArgumentNullException.ThrowIfNull(entry.MessageSource);
            mergedPriorities[entry.ProviderId] = entry.Priority;
        }

        var effectiveTrackerOptions = (trackerOptions ?? TargetTrackerOptions.Default) with
        {
            SourcePriorities = mergedPriorities,
        };

        _tracker = new TargetTracker(effectiveTrackerOptions, _timeProvider);
        _request = request ?? new AisSubscriptionRequest();
        _shipTypeAllowList = _request.ShipTypes is null
            ? null
            : new HashSet<AisShipTypeClass>(_request.ShipTypes);

        Metadata = new DynamicSourceMetadata
        {
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? "AIS targets" : displayName,
            Description = description ?? "Aggregated live AIS vessel targets with track history, dead reckoning, and cross-tracking.",
            RendererKey = "vessel.ais",
            Plane = S98DisplayPlane.Vessels,
        };

        foreach (var entry in initialProviders)
        {
            _providers[entry.ProviderId] = new ProviderSlot(entry);
        }

        if (!deferSubscription)
        {
            Start();
        }
    }

    /// <inheritdoc />
    public string Id { get; }

    /// <inheritdoc />
    public DynamicSourceMetadata Metadata { get; }

    /// <inheritdoc />
    public IReadOnlyList<DynamicFeature> CurrentFeatures
    {
        get
        {
            lock (_gate)
            {
                return _currentSnapshot;
            }
        }
    }

    /// <inheritdoc />
    public Exception? LastError
    {
        get
        {
            lock (_gate)
            {
                return _lastError;
            }
        }
    }

    /// <summary>Returns a snapshot of the currently pinned vessel MMSIs.</summary>
    public IReadOnlySet<uint> PinnedMmsis
    {
        get
        {
            lock (_gate)
            {
                return new HashSet<uint>(_pinnedMmsis);
            }
        }
    }

    /// <summary>The underlying target tracker holding fused kinematics and past-track history.</summary>
    public TargetTracker Tracker => _tracker;

    /// <summary>Whether <see cref="Start"/> has subscribed to registered providers.</summary>
    public bool IsStarted
    {
        get
        {
            lock (_gate)
            {
                return _started;
            }
        }
    }

    /// <summary>Currently active debounced encounter alerts against own-ship.</summary>
    public IReadOnlyList<EncounterAlert> ActiveEncounterAlerts => _alertTracker.ActiveAlerts;

    /// <summary>
    /// What the source alerts on and draws. Setting it re-evaluates every
    /// target at once; existing alerts stay until they clear the new limits.
    /// </summary>
    public AisTrafficOptions TrafficOptions
    {
        get
        {
            lock (_gate)
            {
                return _trafficOptions;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            lock (_gate)
            {
                ThrowIfDisposed();
                if (_trafficOptions == value)
                {
                    return;
                }

                _trafficOptions = value;
                _alertTracker.Thresholds = value.Thresholds;
                var now = _timeProvider.GetUtcNow();
                RecomputeEncountersLocked(now);
                RebuildSnapshotLocked(now);
            }

            Changed?.Invoke(this, new DynamicFeaturesChanged { Kind = DynamicSourceChangeKind.Reset });
        }
    }

    /// <summary>
    /// Own ship as last given to <see cref="UpdateOwnShip"/>, or
    /// <see langword="null"/> when encounters aren't evaluated.
    /// </summary>
    public EncounterParticipant? OwnShip
    {
        get
        {
            lock (_gate)
            {
                return _ownShip;
            }
        }
    }

    /// <summary>
    /// Raised when a provider is added, removed or ranked, or its connection
    /// changes; not for each message, so poll <see cref="ProviderStatuses"/> for rates.
    /// </summary>
    public event EventHandler? ProviderStatusesChanged;

    /// <summary>Per-provider health and message counts.</summary>
    public IReadOnlyList<AisProviderStatus> ProviderStatuses
    {
        get
        {
            lock (_gate)
            {
                var statuses = new AisProviderStatus[_providers.Count];
                var i = 0;
                var now = _timeProvider.GetUtcNow();
                foreach (var slot in _providers.Values)
                {
                    statuses[i++] = slot.ToStatus(now);
                }

                return statuses;
            }
        }
    }

    /// <inheritdoc />
    public event EventHandler<DynamicFeaturesChanged>? Changed;

    /// <summary>
    /// Adds a provider at runtime. If this source is already started, the
    /// provider is subscribed immediately with the current area filter.
    /// </summary>
    /// <param name="entry">The provider entry to register.</param>
    public void AddProvider(AisProviderEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.ProviderId);
        ArgumentNullException.ThrowIfNull(entry.MessageSource);

        ProviderSlot slot;
        bool shouldSubscribe;
        lock (_gate)
        {
            ThrowIfDisposed();
            if (_providers.ContainsKey(entry.ProviderId))
            {
                throw new InvalidOperationException($"AIS provider '{entry.ProviderId}' is already registered.");
            }

            slot = new ProviderSlot(entry);
            _providers[entry.ProviderId] = slot;
            ApplyPrioritiesLocked();
            shouldSubscribe = _started;
        }

        if (shouldSubscribe)
        {
            SubscribeSlot(slot);
            SyncPinnedSubscription(slot);
        }

        ProviderStatusesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Ranks a provider while the source runs: when two report the same vessel
    /// within <see cref="TargetTrackerOptions.DeduplicationWindow"/>, the higher one is used.
    /// </summary>
    /// <param name="providerId">The provider identifier.</param>
    /// <param name="priority">The new rank.</param>
    /// <returns><see langword="true"/> when the provider is registered.</returns>
    public bool SetProviderPriority(string providerId, int priority)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        lock (_gate)
        {
            ThrowIfDisposed();
            if (!_providers.TryGetValue(providerId, out var slot))
            {
                return false;
            }

            if (slot.Priority == priority)
            {
                return true;
            }

            slot.Priority = priority;
            ApplyPrioritiesLocked();
        }

        ProviderStatusesChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Leaves targets out of encounter evaluation, such as the target own ship
    /// is following, which would otherwise be a collision with itself. The
    /// host's own transponder is always left out. This doesn't raise
    /// <see cref="Changed"/>: the caller is expected to hide or show the target itself.
    /// </summary>
    /// <param name="mmsis">The targets to leave out, replacing the previous ones.</param>
    public void SetEncounterExclusions(IEnumerable<uint> mmsis)
    {
        ArgumentNullException.ThrowIfNull(mmsis);
        var exclusions = new HashSet<uint>(mmsis);
        lock (_gate)
        {
            if (_disposed || _encounterExclusions.SetEquals(exclusions))
            {
                return;
            }

            foreach (var mmsi in exclusions)
            {
                _alertTracker.Remove(TargetId.ForMmsi(mmsi));
            }

            _encounterExclusions = exclusions;
            var now = _timeProvider.GetUtcNow();
            RecomputeEncountersLocked(now);
            RebuildSnapshotLocked(now);
        }
    }

    /// <summary>Removes and unsubscribes a registered provider by identifier.</summary>
    /// <param name="providerId">The provider identifier.</param>
    /// <param name="forget">
    /// Whether the vessels it reported go with it at once, as they must when it
    /// was simulated or a recording. A vessel that another provider also reports
    /// is removed too, since its track is a mix of both, and comes back with
    /// that provider's next report. Otherwise they go silent and are dropped as
    /// any vessel is that stops reporting.
    /// </param>
    /// <returns><see langword="true"/> when the provider was registered and removed.</returns>
    public async ValueTask<bool> RemoveProviderAsync(string providerId, bool forget)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ProviderSlot? slot;
        IAisSubscription? subscription;
        IAisSubscription? pinnedSubscription;
        lock (_gate)
        {
            if (!_providers.TryGetValue(providerId, out slot))
            {
                return false;
            }

            _providers.Remove(providerId);
            ApplyPrioritiesLocked();
            subscription = slot.DetachSubscription();
            pinnedSubscription = slot.DetachPinnedSubscription();
        }

        if (subscription is not null)
        {
            await subscription.DisposeAsync().ConfigureAwait(false);
        }

        if (pinnedSubscription is not null)
        {
            await pinnedSubscription.DisposeAsync().ConfigureAwait(false);
        }

        if (forget)
        {
            // After the subscriptions ended, so that nothing it still had to say brings one back.
            Forget(slot.Mmsis);
        }

        ProviderStatusesChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Forgets every vessel, its details, track and alerts. The providers stay,
    /// and a vessel comes back with its next report.
    /// </summary>
    public void ForgetVessels() => Forget(null);

    /// <inheritdoc />
    public void Start()
    {
        List<ProviderSlot> toSubscribe;
        lock (_gate)
        {
            ThrowIfDisposed();
            if (_started)
            {
                return;
            }

            _started = true;
            toSubscribe = [.. _providers.Values];
        }

        foreach (var slot in toSubscribe)
        {
            SubscribeSlot(slot);
            SyncPinnedSubscription(slot);
        }
    }

    /// <summary>
    /// Whether the providers are asked for targets at a position. A target
    /// outside the areas goes silent without having gone away.
    /// </summary>
    /// <param name="position">The position.</param>
    public bool Covers(GeoPosition position)
    {
        lock (_gate)
        {
            return _request.Covers(position.Latitude, position.Longitude);
        }
    }

    /// <inheritdoc />
    public void UpdateArea(BoundingBox? area) => SetAreas(area is null ? null : [area]);

    /// <inheritdoc />
    public void UpdateAreas(IReadOnlyList<BoundingBox> areas)
    {
        ArgumentNullException.ThrowIfNull(areas);
        SetAreas(areas);
    }

    /// <inheritdoc />
    public void UpdatePinnedMmsis(IReadOnlyCollection<uint> mmsis)
    {
        ArgumentNullException.ThrowIfNull(mmsis);
        var next = new HashSet<uint>(mmsis);
        List<ProviderSlot> slots;
        bool started;

        lock (_gate)
        {
            ThrowIfDisposed();
            if (_pinnedMmsis.SetEquals(next))
            {
                return;
            }

            _pinnedMmsis = next;
            _tracker.SetPinnedTargets(next.Select(TargetId.ForMmsi));
            started = _started;
            slots = [.. _providers.Values];
        }

        if (!started)
        {
            return;
        }

        foreach (var slot in slots)
        {
            SyncPinnedSubscription(slot);
        }
    }

    private void SetAreas(IReadOnlyList<BoundingBox>? areas)
    {
        List<ProviderSlot> slots;
        bool started;
        lock (_gate)
        {
            ThrowIfDisposed();
            _request = _request with { Areas = areas };
            started = _started;
            slots = [.. _providers.Values];
        }

        if (!started)
        {
            return;
        }

        foreach (var slot in slots)
        {
            if (slot.Entry.AreaUse == AisAreaUse.Ignore)
            {
                continue;
            }

            if (slot.Entry.AreaUse == AisAreaUse.Required && areas is null)
            {
                IAisSubscription? pausedPrimary;
                lock (_gate)
                {
                    pausedPrimary = slot.DetachSubscription();
                }

                if (pausedPrimary is not null)
                {
                    DisposeInBackground(pausedPrimary);
                    ProviderStatusesChanged?.Invoke(this, EventArgs.Empty);
                }

                continue;
            }

            IAisSubscription? toDispose = null;
            bool needSubscribe;
            lock (_gate)
            {
                // One that failed to subscribe isn't tried for every move of the map.
                needSubscribe = slot.Subscription is null
                    && slot.Entry.AreaUse == AisAreaUse.Required
                    && slot.SubscribeError is null;
                if (slot.Subscription is { } sub && !sub.TryUpdateAreas(_request.Areas))
                {
                    toDispose = slot.DetachSubscription();
                    needSubscribe = true;
                }
            }

            if (toDispose is not null)
            {
                DisposeInBackground(toDispose);
            }

            if (needSubscribe)
            {
                SubscribeSlot(slot);
            }
        }
    }

    /// <summary>
    /// Updates own-ship kinematics and re-evaluates live encounters (CPA/TCPA,
    /// BCR/TBCR, COLREGs, and alert hysteresis) against all tracked AIS targets.
    /// Pass <see langword="null"/> to clear own-ship encounter annotations.
    /// </summary>
    /// <param name="ownShip">Own-ship kinematic participant, or <see langword="null"/>.</param>
    /// <param name="evaluatedAt">Optional UTC evaluation time; defaults to <see cref="TimeProvider.GetUtcNow"/>.</param>
    public IReadOnlyList<EncounterAssessment> UpdateOwnShip(
        EncounterParticipant? ownShip,
        DateTimeOffset? evaluatedAt = null)
    {
        var now = evaluatedAt ?? _timeProvider.GetUtcNow();
        IReadOnlyList<EncounterAssessment> assessments;
        bool changed;

        lock (_gate)
        {
            ThrowIfDisposed();
            _ownShip = ownShip;
            (assessments, changed) = RecomputeEncountersLocked(now);
            if (changed)
            {
                RebuildSnapshotLocked(now);
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, new DynamicFeaturesChanged { Kind = DynamicSourceChangeKind.Reset });
        }

        return assessments;
    }

    /// <summary>
    /// Advances target lifecycle states (<see cref="TargetLifecycleState.Active"/> →
    /// <see cref="TargetLifecycleState.Coasting"/> /
    /// <see cref="TargetLifecycleState.Sleeping"/> →
    /// <see cref="TargetLifecycleState.Lost"/> → expired), cleans up static
    /// metadata for expired targets, and refreshes own-ship encounter alerts.
    /// </summary>
    /// <param name="now">Optional UTC reference time; defaults to <see cref="TimeProvider.GetUtcNow"/>.</param>
    public TargetSweepResult Sweep(DateTimeOffset? now = null)
    {
        var time = now ?? _timeProvider.GetUtcNow();
        var sweep = _tracker.Sweep(time);

        DynamicFeaturesChanged? change = null;
        lock (_gate)
        {
            ThrowIfDisposed();
            foreach (var expiredId in sweep.ExpiredIds)
            {
                if (TryParseMmsi(expiredId, out var mmsi))
                {
                    ForgetLocked(mmsi);
                }
            }

            var (_, encountersChanged) = _ownShip is not null
                ? RecomputeEncountersLocked(time)
                : ((IReadOnlyList<EncounterAssessment>)[], false);

            if (sweep.HasChanges || encountersChanged)
            {
                RebuildSnapshotLocked(time);
                change = sweep.ExpiredIds.Count > 0 && sweep.TransitionedIds.Count == 0 && !encountersChanged
                    ? new DynamicFeaturesChanged
                    {
                        Kind = DynamicSourceChangeKind.Removed,
                        ChangedIds = [.. sweep.ExpiredIds.Select(id => id.Value)],
                    }
                    : new DynamicFeaturesChanged { Kind = DynamicSourceChangeKind.Reset };
            }
        }

        if (change is not null)
        {
            Changed?.Invoke(this, change);
        }

        return sweep;
    }

    /// <summary>
    /// The tracked vessels at a time, for a shore watch such as
    /// <see cref="AreaEncounterMonitor"/>: each projected from its last
    /// report, with its dimensions, its ship type and whether it's stationary.
    /// </summary>
    /// <remarks>
    /// Leaves out what own-ship close approaches leave out: ship types the
    /// subscription filters, own ship's transponder and the vessels given to
    /// <see cref="SetEncounterExclusions"/>. Needs no own ship. Vessels that
    /// went silent stay until the tracker drops them.
    /// </remarks>
    /// <param name="time">The time; now when omitted.</param>
    public IReadOnlyList<WatchVessel> GetWatchVessels(DateTimeOffset? time = null)
    {
        lock (_gate)
        {
            return _disposed ? [] : WatchVesselsLocked(time ?? _timeProvider.GetUtcNow());
        }
    }

    /// <summary>
    /// The tracked vessels where they last reported, for a
    /// <see cref="ReportingMonitor"/> or an <see cref="AnchorWatch"/>: both
    /// go by reports, not by predictions.
    /// </summary>
    /// <remarks>Leaves out the vessels <see cref="GetWatchVessels"/> leaves out.</remarks>
    public IReadOnlyList<ReportedVessel> GetReportedVessels()
    {
        lock (_gate)
        {
            return _disposed ? [] : ReportedVesselsLocked();
        }
    }

    /// <summary>
    /// What each vessel last said about itself (ITU-R M.1371-5 messages 5 and
    /// 24): IMO number, name, draught and destination, by its MMSI. Vessels
    /// that sent no position yet are in it too, so a fleet can bind an IMO
    /// number to an MMSI before the vessel is on the map.
    /// </summary>
    public IReadOnlyList<AisStaticVoyageData> GetStaticVoyageData()
    {
        lock (_gate)
        {
            return _disposed ? [] : [.. _staticByMmsi.Values];
        }
    }

    /// <summary>
    /// How far from now a time still stands for now. A live map's time moves
    /// by the minute, so without this its vessels would be drawn where they
    /// were at the start of the minute and jump once a minute. A time further
    /// ahead gives predictions (<see cref="AisTargetAttributes.IsPrediction"/>).
    /// </summary>
    internal static readonly TimeSpan LiveTimeTolerance = TimeSpan.FromMinutes(1);

    /// <inheritdoc />
    /// <remarks>
    /// A time up to <see cref="LiveTimeTolerance"/> before now draws the
    /// vessels at now, as a live map means it. A time further than that after
    /// now marks them <see cref="AisTargetAttributes.IsPrediction"/>. Every map
    /// draws every vessel:
    /// <paramref name="mapId"/> isn't used.
    /// </remarks>
    public IReadOnlyList<DynamicFeature> FeaturesAt(DateTimeOffset time, string? mapId = null)
    {
        var now = _timeProvider.GetUtcNow();
        if (time < now && now - time <= LiveTimeTolerance)
        {
            time = now;
        }

        lock (_gate)
        {
            return BuildFeaturesLocked(time, isPrediction: time - now > LiveTimeTolerance);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        List<IAisSubscription> subscriptions = [];
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var slot in _providers.Values)
            {
                if (slot.DetachSubscription() is { } sub)
                {
                    subscriptions.Add(sub);
                }

                if (slot.DetachPinnedSubscription() is { } pinnedSub)
                {
                    subscriptions.Add(pinnedSub);
                }
            }

            _providers.Clear();
        }

        foreach (var sub in subscriptions)
        {
            await sub.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void SubscribeSlot(ProviderSlot slot)
    {
        AisSubscriptionRequest request;
        lock (_gate)
        {
            request = slot.Entry.AreaUse == AisAreaUse.Ignore ? _request with { Areas = null } : _request;
        }

        if (slot.Entry.AreaUse == AisAreaUse.Required && request.Areas is null)
        {
            return;
        }

        try
        {
            var subscription = slot.Entry.MessageSource.Subscribe(request);
            lock (_gate)
            {
                // Removed, replaced, paused or already subscribed meanwhile.
                if (_disposed
                    || slot.Subscription is not null
                    || (slot.Entry.AreaUse == AisAreaUse.Required && _request.Areas is null)
                    || !_providers.TryGetValue(slot.Entry.ProviderId, out var current)
                    || !ReferenceEquals(current, slot))
                {
                    DisposeInBackground(subscription);
                    return;
                }

                slot.AttachSubscription(
                    subscription,
                    (_, report) => OnPositionReport(slot, report),
                    (_, data) => OnStaticVoyageData(slot, data),
                    (_, lost) => OnTargetLost(slot, lost),
                    (_, _) => ProviderStatusesChanged?.Invoke(this, EventArgs.Empty));
                slot.SubscribeError = null;

                // The map may have moved while it subscribed.
                if (slot.Entry.AreaUse != AisAreaUse.Ignore
                    && !ReferenceEquals(_request.Areas, request.Areas)
                    && (_request.Areas is not null || slot.Entry.AreaUse == AisAreaUse.Filter))
                {
                    subscription.TryUpdateAreas(_request.Areas);
                }

                // Only now that the handlers are attached may the driver raise reports.
                subscription.Start();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            lock (_gate)
            {
                slot.SubscribeError = ex.Message;
                _lastError = ex;
            }
        }

        // The connection may have moved on before its handler was attached.
        ProviderStatusesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SyncPinnedSubscription(ProviderSlot slot)
    {
        if (slot.Entry.AreaUse == AisAreaUse.Ignore)
        {
            return;
        }

        IAisSubscription? toDispose = null;
        uint[]? toSubscribe = null;
        var statusChanged = false;

        lock (_gate)
        {
            if (_disposed
                || !_started
                || !_providers.TryGetValue(slot.Entry.ProviderId, out var current)
                || !ReferenceEquals(current, slot))
            {
                return;
            }

            if (_pinnedMmsis.Count == 0)
            {
                toDispose = slot.DetachPinnedSubscription();
                slot.PinnedSubscribeError = null;
                statusChanged = toDispose is not null;
            }
            else
            {
                uint[] snapshot = [.. _pinnedMmsis];
                if (slot.PinnedSubscription is { } existing)
                {
                    if (!existing.TryUpdateMmsis(snapshot))
                    {
                        toDispose = slot.DetachPinnedSubscription();
                        toSubscribe = snapshot;
                    }
                }
                else
                {
                    toSubscribe = snapshot;
                }
            }
        }

        if (toDispose is not null)
        {
            DisposeInBackground(toDispose);
        }

        if (toSubscribe is not null)
        {
            SubscribePinnedSlot(slot, toSubscribe);
        }
        else if (statusChanged)
        {
            ProviderStatusesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SubscribePinnedSlot(ProviderSlot slot, uint[] mmsis)
    {
        if (slot.Entry.AreaUse == AisAreaUse.Ignore || mmsis.Length == 0)
        {
            return;
        }

        AisSubscriptionRequest request;
        lock (_gate)
        {
            request = new AisSubscriptionRequest
            {
                Areas = null,
                Mmsis = mmsis,
                Include = _request.Include,
            };
        }

        IAisSubscription? toDispose = null;
        var needResync = false;
        try
        {
            var subscription = slot.Entry.MessageSource.Subscribe(request);
            lock (_gate)
            {
                // Removed, disposed, cleared, or already subscribed meanwhile.
                if (_disposed
                    || !_started
                    || _pinnedMmsis.Count == 0
                    || slot.PinnedSubscription is not null
                    || !_providers.TryGetValue(slot.Entry.ProviderId, out var current)
                    || !ReferenceEquals(current, slot))
                {
                    toDispose = subscription;
                }
                else
                {
                    slot.AttachPinnedSubscription(
                        subscription,
                        (_, report) => OnPositionReport(slot, report),
                        (_, data) => OnStaticVoyageData(slot, data),
                        (_, lost) => OnTargetLost(slot, lost),
                        (_, _) => ProviderStatusesChanged?.Invoke(this, EventArgs.Empty));
                    slot.PinnedSubscribeError = null;

                    // The pinned set may have changed while it subscribed.
                    if (!_pinnedMmsis.SetEquals(mmsis))
                    {
                        uint[] latest = [.. _pinnedMmsis];
                        if (!subscription.TryUpdateMmsis(latest))
                        {
                            toDispose = slot.DetachPinnedSubscription();
                            needResync = true;
                        }
                    }

                    if (!needResync)
                    {
                        // Only now that the handlers are attached may the driver raise reports.
                        subscription.Start();
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            lock (_gate)
            {
                slot.PinnedSubscribeError = ex.Message;
                _lastError = ex;
            }
        }

        if (toDispose is not null)
        {
            DisposeInBackground(toDispose);
        }

        if (needResync)
        {
            SyncPinnedSubscription(slot);
            return;
        }

        ProviderStatusesChanged?.Invoke(this, EventArgs.Empty);
    }

    private static void DisposeInBackground(IAisSubscription subscription)
    {
        var task = subscription.DisposeAsync();
        if (!task.IsCompletedSuccessfully)
        {
            _ = task.AsTask().ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private void OnPositionReport(ProviderSlot slot, AisPositionReport report)
    {
        if (_disposed)
        {
            return;
        }

        var targetId = TargetId.ForMmsi(report.Mmsi);
        var isStationary = report.NavigationStatus is AisNavigationStatus.AtAnchor or AisNavigationStatus.Moored;

        var ingest = _tracker.Ingest(new TargetObservation
        {
            Id = targetId,
            SourceId = slot.Entry.ProviderId,
            Timestamp = report.Timestamp,
            Position = new GeoPosition(report.Latitude, report.Longitude),
            CourseOverGround = report.CourseOverGround,
            Heading = report.Heading,
            SpeedOverGround = report.SpeedOverGround,
            RateOfTurnDegPerMin = report.RateOfTurnDegPerMin,
            IsStationaryStatus = isStationary,
        });

        DynamicFeaturesChanged? change = null;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            var receivedAt = _timeProvider.GetUtcNow();
            slot.RecordMessage(receivedAt);
            slot.Mmsis.Add(report.Mmsi);
            if (report.IsOwnVessel)
            {
                _ownVesselMmsis.Add(report.Mmsi);
            }

            if (ingest.Status != ObservationIngestStatus.Rejected)
            {
                if (!_receivedByMmsi.TryGetValue(report.Mmsi, out var received))
                {
                    _receivedByMmsi[report.Mmsi] = received = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
                }

                received[slot.Entry.ProviderId] = receivedAt;
            }

            // Reports without a status (Class B, ITU-R M.1371-5 message 18) leave the last one.
            if (ingest.Status is ObservationIngestStatus.Added or ObservationIngestStatus.Updated
                && report.NavigationStatus is { } navigationStatus)
            {
                _navigationStatusByMmsi[report.Mmsi] = navigationStatus;
            }

            if (!IsClassAllowedLocked(report.Mmsi))
            {
                return;
            }

            if (ingest.Status is ObservationIngestStatus.Added or ObservationIngestStatus.Updated or ObservationIngestStatus.BackfilledHistory)
            {
                var evalTime = report.Timestamp > _timeProvider.GetUtcNow()
                    ? report.Timestamp
                    : _timeProvider.GetUtcNow();
                if (_ownShip is not null)
                {
                    RecomputeEncountersLocked(evalTime);
                }

                RebuildSnapshotLocked(report.Timestamp);
                change = new DynamicFeaturesChanged
                {
                    Kind = ingest.Status == ObservationIngestStatus.Added
                        ? DynamicSourceChangeKind.Added
                        : DynamicSourceChangeKind.Updated,
                    ChangedIds = [targetId.Value],
                };
            }
            else if (ingest.Status == ObservationIngestStatus.Deduplicated)
            {
                RebuildSnapshotLocked(report.Timestamp);
            }
        }

        if (change is not null)
        {
            Changed?.Invoke(this, change);
        }
    }

    private void OnStaticVoyageData(ProviderSlot slot, AisStaticVoyageData data)
    {
        if (_disposed)
        {
            return;
        }

        var targetId = TargetId.ForMmsi(data.Mmsi);
        DynamicFeaturesChanged? change = null;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            slot.RecordMessage(_timeProvider.GetUtcNow());
            slot.Mmsis.Add(data.Mmsi);
            if (data.IsOwnVessel)
            {
                _ownVesselMmsis.Add(data.Mmsi);
            }

            _staticByMmsi[data.Mmsi] = _staticByMmsi.TryGetValue(data.Mmsi, out var existing)
                ? MergeStaticData(existing, data)
                : data;

            var tracked = _tracker.TryGetTarget(targetId, out var snap);
            if (!tracked || snap is null)
            {
                return;
            }

            if (!IsClassAllowedLocked(data.Mmsi))
            {
                _tracker.Remove(targetId);
                _encountersByMmsi.Remove(data.Mmsi);
                _alertingMmsis.Remove(data.Mmsi);
                RebuildSnapshotLocked(snap.LastObserved);
                change = new DynamicFeaturesChanged
                {
                    Kind = DynamicSourceChangeKind.Removed,
                    ChangedIds = [targetId.Value],
                };
            }
            else
            {
                RebuildSnapshotLocked(snap.LastObserved);
                change = new DynamicFeaturesChanged
                {
                    Kind = DynamicSourceChangeKind.Updated,
                    ChangedIds = [targetId.Value],
                };
            }
        }

        if (change is not null)
        {
            Changed?.Invoke(this, change);
        }
    }

    private void OnTargetLost(ProviderSlot slot, AisTargetLost lost)
    {
        if (_disposed)
        {
            return;
        }

        var targetId = TargetId.ForMmsi(lost.Mmsi);
        DynamicFeaturesChanged? change = null;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_tracker.Remove(targetId))
            {
                ForgetLocked(lost.Mmsi);
                RebuildSnapshotLocked(lost.Timestamp);
                change = new DynamicFeaturesChanged
                {
                    Kind = DynamicSourceChangeKind.Removed,
                    ChangedIds = [targetId.Value],
                };
            }
        }

        if (change is not null)
        {
            Changed?.Invoke(this, change);
        }
    }

    private List<ReportedVessel> ReportedVesselsLocked()
    {
        var snapshots = _tracker.GetSnapshot();
        var vessels = new List<ReportedVessel>(snapshots.Count);
        foreach (var snap in snapshots)
        {
            if (!IsWatchedLocked(snap, out var mmsi))
            {
                continue;
            }

            _staticByMmsi.TryGetValue(mmsi, out var staticData);
            vessels.Add(new ReportedVessel(
                new ReportingVessel(snap.Id)
                {
                    Name = string.IsNullOrWhiteSpace(staticData?.VesselName) ? null : staticData.VesselName.Trim(),
                    Length = staticData?.Dimensions is { LengthMetres: > 0 } dims ? Length.FromMetres(dims.LengthMetres) : null,
                    ShipType = staticData is { ShipType: not AisShipType.NotAvailable } ? (int)staticData.ShipType : null,
                },
                snap.LastPosition,
                snap.LastObserved)
            {
                SpeedOverGround = snap.SpeedOverGround,
                CourseOverGround = snap.CourseOverGround,
                NavigationStatus = _navigationStatusByMmsi.TryGetValue(mmsi, out var status) ? status : null,
            });
        }

        return vessels;
    }

    private bool IsWatchedLocked(TrackedTargetSnapshot snap, out uint mmsi) =>
        TryParseMmsi(snap.Id, out mmsi)
        && IsClassAllowedLocked(mmsi)
        && !_ownVesselMmsis.Contains(mmsi)
        && !_encounterExclusions.Contains(mmsi)
        && snap.LifecycleState != TargetLifecycleState.Silent;

    // The vessels that take part in close approaches, projected to a time.
    private List<WatchVessel> WatchVesselsLocked(DateTimeOffset now)
    {
        var snapshots = _tracker.GetSnapshot();
        var vessels = new List<WatchVessel>(snapshots.Count);
        foreach (var snap in snapshots)
        {
            if (!IsWatchedLocked(snap, out var mmsi))
            {
                continue;
            }

            _staticByMmsi.TryGetValue(mmsi, out var staticData);
            DynamicVesselGeometry? geometry = null;
            if (staticData?.Dimensions is { LengthMetres: > 0, BeamMetres: > 0 } dims)
            {
                geometry = new DynamicVesselGeometry
                {
                    LengthMetres = dims.LengthMetres,
                    BeamMetres = dims.BeamMetres,
                    BowOffsetMetres = dims.BowOffsetMetres,
                    PortOffsetMetres = dims.PortOffsetMetres,
                };
            }

            vessels.Add(new WatchVessel
            {
                Participant = EncounterParticipant.FromProjected(
                    TargetKinematics.Project(snap, now, _tracker.Options), geometry),
                IsStationary = snap.IsStationary,
                ShipType = staticData is { ShipType: not AisShipType.NotAvailable } ? (int)staticData.ShipType : null,
            });
        }

        return vessels;
    }

    private (IReadOnlyList<EncounterAssessment> Assessments, bool Changed) RecomputeEncountersLocked(DateTimeOffset now)
    {
        if (_ownShip is null)
        {
            var hadAny = _encountersByMmsi.Count > 0 || _alertingMmsis.Count > 0;
            _encountersByMmsi.Clear();
            _alertingMmsis.Clear();
            _alertTracker.Clear();
            return ([], hadAny);
        }

        var vessels = WatchVesselsLocked(now);
        var participants = new List<EncounterParticipant>(vessels.Count);
        var silent = new HashSet<TargetId>();
        foreach (var vessel in vessels)
        {
            if (!_trafficOptions.AlertsEnabled
                || (vessel.IsStationary && !_trafficOptions.IncludeStationaryTargets))
            {
                silent.Add(vessel.Id);
            }

            participants.Add(vessel.Participant);
        }

        var assessments = EncounterAnalyzer.EvaluateAgainstReference(
            _ownShip,
            participants,
            now,
            _trafficOptions.Thresholds,
            _tracker.Options);

        // A target that mustn't alert is absent from the tracker's batch, which
        // clears an alert it already has.
        if (!_trafficOptions.AlertsEnabled)
        {
            _alertTracker.Clear();
        }

        var activeAlerts = _alertTracker.Update(
            now,
            silent.Count == 0 ? assessments : [.. assessments.Where(a => !silent.Contains(a.TargetId))]);
        var nextAlerting = new HashSet<uint>();
        foreach (var alert in activeAlerts)
        {
            if (TryParseMmsi(alert.TargetId, out var mmsi))
            {
                nextAlerting.Add(mmsi);
            }
        }

        var hadEncounters = _encountersByMmsi.Count > 0;
        _encountersByMmsi.Clear();
        foreach (var assessment in assessments)
        {
            if (TryParseMmsi(assessment.TargetId, out var mmsi))
            {
                _encountersByMmsi[mmsi] = assessment;
            }
        }

        var alertsChanged = !_alertingMmsis.SetEquals(nextAlerting);
        _alertingMmsis.Clear();
        foreach (var mmsi in nextAlerting)
        {
            _alertingMmsis.Add(mmsi);
        }

        return (assessments, alertsChanged || assessments.Count > 0 || hadEncounters);
    }

    private void RebuildSnapshotLocked(DateTimeOffset referenceTime)
    {
        _currentSnapshot = BuildFeaturesLocked(referenceTime, projectToTime: false);
    }

    private IReadOnlyList<DynamicFeature> BuildFeaturesLocked(
        DateTimeOffset time, bool projectToTime = true, bool isPrediction = false)
    {
        var snapshots = _tracker.GetSnapshot();
        var features = new List<DynamicFeature>(snapshots.Count);

        foreach (var snap in snapshots)
        {
            if (!TryParseMmsi(snap.Id, out var mmsi) || !IsClassAllowedLocked(mmsi))
            {
                continue;
            }

            _staticByMmsi.TryGetValue(mmsi, out var staticData);
            var cls = staticData?.ShipTypeClass ?? AisShipTypeClass.Unknown;

            var evalTime = projectToTime ? time : snap.LastObserved;
            var projected = TargetKinematics.Project(snap, evalTime, _tracker.Options);

            var attributes = new Dictionary<string, object?>
            {
                ["mmsi"] = mmsi,
                [AisTargetAttributes.LifecycleState] = projected.LifecycleState,
                [AisTargetAttributes.IsPrediction] = isPrediction,
                ["uncertaintyMetres"] = projected.UncertaintyRadius.TotalMetres,
                ["lastSource"] = snap.LastSourceId,
                ["sources"] = snap.SourceIds,
            };

            if (projected.RateOfTurnDegPerMin is { } rot)
            {
                attributes["rateOfTurnDegPerMin"] = rot;
            }

            attributes[AisTargetAttributes.IsStationary] = snap.IsStationary;
            if (_navigationStatusByMmsi.TryGetValue(mmsi, out var navigationStatus))
            {
                attributes[AisTargetAttributes.NavigationStatus] = navigationStatus;
            }

            if (_ownVesselMmsis.Contains(mmsi))
            {
                attributes[AisTargetAttributes.IsOwnVessel] = true;
            }

            if (_receivedByMmsi.TryGetValue(mmsi, out var received))
            {
                attributes[AisTargetAttributes.SourceReports] = SourceReports(received, snap.LastSourceId);
            }

            if (snap.Anomalies != TargetAnomaly.None)
            {
                attributes["anomalies"] = snap.Anomalies;
            }

            // Gap-segmented past-track polylines.
            var pastTrackLength = _trafficOptions.PastTrackLength;
            if (snap.History.Count > 0 && pastTrackLength != TimeSpan.Zero)
            {
                var oldest = pastTrackLength is { } length ? evalTime - length : DateTimeOffset.MinValue;
                var trackSegments = new List<IReadOnlyList<GeoPosition>>(snap.History.Count);
                foreach (var segment in snap.History)
                {
                    var first = 0;
                    while (first < segment.Samples.Count && segment.Samples[first].Timestamp < oldest)
                    {
                        first++;
                    }

                    if (segment.Samples.Count - first >= 2)
                    {
                        var coords = new GeoPosition[segment.Samples.Count - first];
                        for (var i = 0; i < coords.Length; i++)
                        {
                            coords[i] = segment.Samples[first + i].Position;
                        }

                        trackSegments.Add(coords);
                    }
                }

                if (trackSegments.Count > 0)
                {
                    attributes["trackSegments"] = trackSegments;
                }
            }

            // Curved CTRV or straight predicted path from the evaluated position.
            if (!snap.IsStationary
                && projected.LifecycleState != TargetLifecycleState.Silent
                && _trafficOptions.PredictionHorizon > TimeSpan.Zero
                && projected.SpeedOverGround is { TotalKnots: > 0.0 }
                && (projected.CourseOverGround ?? projected.Heading) is not null)
            {
                var predictedSnap = projectToTime
                    ? new TrackedTargetSnapshot(
                        snap.Id,
                        snap.FirstSeen,
                        evalTime,
                        projected.Position,
                        projected.CourseOverGround,
                        projected.Heading,
                        projected.SpeedOverGround,
                        projected.RateOfTurnDegPerMin,
                        snap.PositionAccuracy,
                        snap.IsKinematicsDerived,
                        snap.IsStationary,
                        projected.LifecycleState,
                        snap.Anomalies,
                        snap.LastSourceId,
                        snap.SourceIds,
                        snap.History,
                        snap.ObservationCount)
                    : snap;

                var predictedPath = TargetKinematics.SamplePredictedPath(
                    predictedSnap,
                    _trafficOptions.PredictionHorizon,
                    DefaultPredictionStep,
                    _tracker.Options);
                if (predictedPath.Count >= 2)
                {
                    attributes["predictedPath"] = predictedPath;
                }
            }

            if (staticData is not null)
            {
                if (staticData.VesselName is { } name) attributes["vesselName"] = name;
                if (staticData.CallSign is { } callSign) attributes["callSign"] = callSign;
                if (staticData.ImoNumber is { } imo) attributes["imoNumber"] = imo;
                if (staticData.Destination is { } destination) attributes["destination"] = destination;
                if (staticData.Eta is { } eta) attributes["eta"] = eta;
                if (staticData.DraughtMetres is { } draught) attributes[AisTargetAttributes.DraughtMetres] = draught;
                attributes[AisTargetAttributes.ShipType] = (int)staticData.ShipType;
                attributes[AisTargetAttributes.ShipTypeClass] = cls;
            }

            if (_encountersByMmsi.TryGetValue(mmsi, out var encounter))
            {
                var isAlerting = _alertingMmsis.Contains(mmsi);
                attributes["isDangerous"] = isAlerting;
                attributes["cpaMetres"] = encounter.Cpa.TotalMetres;
                attributes["tcpaSeconds"] = encounter.Tcpa.TotalSeconds;
                attributes["colregsKind"] = encounter.ColregsKind;
                attributes[AisTargetAttributes.IsApproaching] = encounter.IsApproaching;
                attributes[AisTargetAttributes.RangeMetres] = encounter.CurrentRange.TotalMetres;
                attributes[AisTargetAttributes.BearingDegrees] = encounter.TrueBearing.TotalDegrees;
                if (encounter.RelativeBearing is { } relativeBearing)
                {
                    attributes[AisTargetAttributes.RelativeBearingDegrees] = relativeBearing.TotalDegrees;
                }

                if (encounter.BowCrossingRange is { } bcr)
                {
                    attributes["bcrMetres"] = bcr.TotalMetres;
                }

                if (encounter.TimeToBowCrossing is { } tbcr)
                {
                    attributes["tbcrSeconds"] = tbcr.TotalSeconds;
                }

                if (encounter.PathCrossingPoint is { } crossing)
                {
                    attributes["pathCrossingPoint"] = crossing;
                }

                if (isAlerting && encounter.IsApproaching)
                {
                    attributes["cpaReferencePosition"] = encounter.ReferencePositionAtCpa;
                    attributes["cpaTargetPosition"] = encounter.TargetPositionAtCpa;
                }
            }

            DynamicVesselGeometry? geometry = null;
            if (staticData?.Dimensions is { LengthMetres: > 0, BeamMetres: > 0 } dims)
            {
                geometry = new DynamicVesselGeometry
                {
                    LengthMetres = dims.LengthMetres,
                    BeamMetres = dims.BeamMetres,
                    BowOffsetMetres = dims.BowOffsetMetres,
                    PortOffsetMetres = dims.PortOffsetMetres,
                };
            }

            features.Add(new DynamicFeature
            {
                Id = snap.Id.Value,
                Kind = $"vessel.ais.{cls.ToKindToken()}",
                GeometryType = GeometryType.Point,
                Coordinates = [projected.Position],
                Motion = new DynamicMotion
                {
                    CourseOverGround = projected.CourseOverGround,
                    Heading = projected.Heading,
                    SpeedOverGround = projected.SpeedOverGround,
                },
                VesselGeometry = geometry,
                Attributes = attributes,
                LastUpdated = snap.LastObserved,
            });
        }

        return features;
    }

    private static AisTargetSourceReport[] SourceReports(Dictionary<string, DateTimeOffset> received, string usedId) =>
        [.. received
            .Select(r => new AisTargetSourceReport
            {
                ProviderId = r.Key,
                LastReceivedAt = r.Value,
                IsUsed = string.Equals(r.Key, usedId, StringComparison.Ordinal),
            })
            .OrderByDescending(r => r.IsUsed)
            .ThenByDescending(r => r.LastReceivedAt)];

    /// <summary>Forgets vessels, or all of them for <see langword="null"/>.</summary>
    private void Forget(HashSet<uint>? mmsis)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            foreach (var mmsi in mmsis is null ? [.. _staticByMmsi.Keys, .. TrackedMmsis()] : mmsis.ToArray())
            {
                _tracker.Remove(TargetId.ForMmsi(mmsi));
                _ownVesselMmsis.Remove(mmsi);
                ForgetLocked(mmsi);
            }

            var now = _timeProvider.GetUtcNow();
            RecomputeEncountersLocked(now);
            RebuildSnapshotLocked(now);
        }

        Changed?.Invoke(this, new DynamicFeaturesChanged { Kind = DynamicSourceChangeKind.Reset });

        IEnumerable<uint> TrackedMmsis()
        {
            foreach (var target in _tracker.GetSnapshot())
            {
                if (TryParseMmsi(target.Id, out var mmsi))
                {
                    yield return mmsi;
                }
            }
        }
    }

    private void ForgetLocked(uint mmsi)
    {
        foreach (var slot in _providers.Values)
        {
            slot.Mmsis.Remove(mmsi);
        }

        _staticByMmsi.Remove(mmsi);
        _encountersByMmsi.Remove(mmsi);
        _alertingMmsis.Remove(mmsi);
        _navigationStatusByMmsi.Remove(mmsi);
        _receivedByMmsi.Remove(mmsi);
    }

    private void ApplyPrioritiesLocked()
    {
        // Ranks given for sources that aren't providers here stay.
        var priorities = new Dictionary<string, int>(_tracker.Options.SourcePriorities, StringComparer.Ordinal);
        foreach (var slot in _providers.Values)
        {
            priorities[slot.Entry.ProviderId] = slot.Priority;
        }

        _tracker.SetSourcePriorities(priorities);
    }

    private bool IsClassAllowedLocked(uint mmsi)
    {
        if (_shipTypeAllowList is null)
        {
            return true;
        }

        return !_staticByMmsi.TryGetValue(mmsi, out var cached)
            || _shipTypeAllowList.Contains(cached.ShipTypeClass);
    }

    private static AisStaticVoyageData MergeStaticData(AisStaticVoyageData existing, AisStaticVoyageData incoming)
    {
        var shipType = incoming.ShipType != AisShipType.NotAvailable ? incoming.ShipType : existing.ShipType;
        var shipTypeClass = incoming.ShipTypeClass != AisShipTypeClass.Unknown ? incoming.ShipTypeClass : existing.ShipTypeClass;

        return new AisStaticVoyageData
        {
            Mmsi = incoming.Mmsi,
            Timestamp = incoming.Timestamp >= existing.Timestamp ? incoming.Timestamp : existing.Timestamp,
            ImoNumber = incoming.ImoNumber ?? existing.ImoNumber,
            CallSign = !string.IsNullOrWhiteSpace(incoming.CallSign) ? incoming.CallSign : existing.CallSign,
            VesselName = !string.IsNullOrWhiteSpace(incoming.VesselName) ? incoming.VesselName : existing.VesselName,
            ShipType = shipType,
            ShipTypeClass = shipTypeClass,
            Dimensions = incoming.Dimensions ?? existing.Dimensions,
            DraughtMetres = incoming.DraughtMetres ?? existing.DraughtMetres,
            Destination = !string.IsNullOrWhiteSpace(incoming.Destination) ? incoming.Destination : existing.Destination,
            Eta = incoming.Eta ?? existing.Eta,
        };
    }

    private static bool TryParseMmsi(TargetId id, out uint mmsi)
    {
        const string prefix = "ais:";
        if (!id.Value.StartsWith(prefix, StringComparison.Ordinal))
        {
            mmsi = 0;
            return false;
        }

        return uint.TryParse(id.Value.AsSpan(prefix.Length), out mmsi);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private sealed class ProviderSlot(AisProviderEntry entry)
    {
        private EventHandler<AisPositionReport>? _posHandler;
        private EventHandler<AisStaticVoyageData>? _staticHandler;
        private EventHandler<AisTargetLost>? _lostHandler;
        private EventHandler? _statusHandler;
        private EventHandler<AisPositionReport>? _pinnedPosHandler;
        private EventHandler<AisStaticVoyageData>? _pinnedStaticHandler;
        private EventHandler<AisTargetLost>? _pinnedLostHandler;
        private EventHandler? _pinnedStatusHandler;

        // Arrivals per second over the last minute: a busy feed sends hundreds a second.
        private readonly int[] _arrivals = new int[60];
        private long _arrivalSecond;

        public AisProviderEntry Entry { get; } = entry;

        /// <summary>The vessels it reported that aren't forgotten yet.</summary>
        public HashSet<uint> Mmsis { get; } = [];

        public IAisSubscription? Subscription { get; private set; }
        public IAisSubscription? PinnedSubscription { get; private set; }
        public long MessageCount { get; private set; }
        public DateTimeOffset? LastReceivedAt { get; private set; }
        public string? SubscribeError { get; set; }
        public string? PinnedSubscribeError { get; set; }
        public int Priority { get; set; } = entry.Priority;

        public void AttachSubscription(
            IAisSubscription subscription,
            EventHandler<AisPositionReport> posHandler,
            EventHandler<AisStaticVoyageData> staticHandler,
            EventHandler<AisTargetLost> lostHandler,
            EventHandler statusHandler)
        {
            Subscription = subscription;
            _posHandler = posHandler;
            _staticHandler = staticHandler;
            _lostHandler = lostHandler;
            _statusHandler = statusHandler;
            subscription.PositionReportReceived += posHandler;
            subscription.StaticVoyageDataReceived += staticHandler;
            subscription.TargetLost += lostHandler;
            subscription.ConnectionStatusChanged += statusHandler;
        }

        public IAisSubscription? DetachSubscription()
        {
            var sub = Subscription;
            if (sub is null)
            {
                return null;
            }

            if (_posHandler is not null) sub.PositionReportReceived -= _posHandler;
            if (_staticHandler is not null) sub.StaticVoyageDataReceived -= _staticHandler;
            if (_lostHandler is not null) sub.TargetLost -= _lostHandler;
            if (_statusHandler is not null) sub.ConnectionStatusChanged -= _statusHandler;
            Subscription = null;
            _posHandler = null;
            _staticHandler = null;
            _lostHandler = null;
            _statusHandler = null;
            return sub;
        }

        public void AttachPinnedSubscription(
            IAisSubscription subscription,
            EventHandler<AisPositionReport> posHandler,
            EventHandler<AisStaticVoyageData> staticHandler,
            EventHandler<AisTargetLost> lostHandler,
            EventHandler statusHandler)
        {
            PinnedSubscription = subscription;
            _pinnedPosHandler = posHandler;
            _pinnedStaticHandler = staticHandler;
            _pinnedLostHandler = lostHandler;
            _pinnedStatusHandler = statusHandler;
            subscription.PositionReportReceived += posHandler;
            subscription.StaticVoyageDataReceived += staticHandler;
            subscription.TargetLost += lostHandler;
            subscription.ConnectionStatusChanged += statusHandler;
        }

        public IAisSubscription? DetachPinnedSubscription()
        {
            var sub = PinnedSubscription;
            if (sub is null)
            {
                return null;
            }

            if (_pinnedPosHandler is not null) sub.PositionReportReceived -= _pinnedPosHandler;
            if (_pinnedStaticHandler is not null) sub.StaticVoyageDataReceived -= _pinnedStaticHandler;
            if (_pinnedLostHandler is not null) sub.TargetLost -= _pinnedLostHandler;
            if (_pinnedStatusHandler is not null) sub.ConnectionStatusChanged -= _pinnedStatusHandler;
            PinnedSubscription = null;
            _pinnedPosHandler = null;
            _pinnedStaticHandler = null;
            _pinnedLostHandler = null;
            _pinnedStatusHandler = null;
            return sub;
        }

        public void RecordMessage(DateTimeOffset receivedAt)
        {
            MessageCount++;
            LastReceivedAt = receivedAt;
            AdvanceArrivals(receivedAt);
            _arrivals[_arrivalSecond % _arrivals.Length]++;
        }

        private void AdvanceArrivals(DateTimeOffset now)
        {
            var second = now.ToUnixTimeSeconds();
            if (second < _arrivalSecond || second - _arrivalSecond >= _arrivals.Length)
            {
                // Nothing in the window is left, or the clock was set back.
                Array.Clear(_arrivals);
            }
            else
            {
                for (var s = _arrivalSecond + 1; s <= second; s++)
                {
                    _arrivals[s % _arrivals.Length] = 0;
                }
            }

            _arrivalSecond = second;
        }

        public AisProviderStatus ToStatus(DateTimeOffset now)
        {
            AdvanceArrivals(now);
            return new AisProviderStatus
            {
                ProviderId = Entry.ProviderId,
                DisplayName = Entry.MessageSource.Metadata.DisplayName,
                Kind = Entry.MessageSource.Metadata.Kind,
                Priority = Priority,
                IsSubscribed = Subscription is not null || PinnedSubscription is not null,
                MessageCount = MessageCount,
                MessagesInLastMinute = _arrivals.Sum(),
                LastReceivedAt = LastReceivedAt,
                Connection = SubscribeError is { } error
                    ? new AisConnectionStatus { State = AisConnectionState.Stopped, Error = error }
                    : Subscription?.ConnectionStatus
                        ?? PinnedSubscription?.ConnectionStatus
                        ?? (PinnedSubscribeError is { } pinnedError
                            ? new AisConnectionStatus { State = AisConnectionState.Stopped, Error = pinnedError }
                            : AisConnectionStatus.NotStarted),
            };
        }
    }
}
