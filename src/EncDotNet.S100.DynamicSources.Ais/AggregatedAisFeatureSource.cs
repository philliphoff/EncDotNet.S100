using EncDotNet.S100.DataModel;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Tracking;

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
    IAreaFilteredDynamicSource,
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
    private readonly EncounterThresholds _encounterThresholds;
    private readonly TimeSpan _predictionHorizon;
    private readonly TimeSpan _predictionStep;
    private readonly IReadOnlySet<AisShipTypeClass>? _shipTypeAllowList;
    private readonly Dictionary<string, ProviderSlot> _providers = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, AisStaticVoyageData> _staticByMmsi = [];
    private readonly Dictionary<uint, EncounterAssessment> _encountersByMmsi = [];
    private readonly HashSet<uint> _alertingMmsis = [];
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
    /// <param name="encounterThresholds">Optional CPA/TCPA/BCR danger thresholds.</param>
    /// <param name="timeProvider">Clock used for dead reckoning and sweeps; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="deferSubscription">When <see langword="true"/>, waits for <see cref="Start"/> before subscribing to providers.</param>
    /// <param name="displayName">Display name for layer labelling.</param>
    /// <param name="description">Optional longer description.</param>
    public AggregatedAisFeatureSource(
        string id,
        IEnumerable<AisProviderEntry>? providers = null,
        AisSubscriptionRequest? request = null,
        TargetTrackerOptions? trackerOptions = null,
        EncounterThresholds? encounterThresholds = null,
        TimeProvider? timeProvider = null,
        bool deferSubscription = false,
        string? displayName = null,
        string? description = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);

        Id = id;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _encounterThresholds = encounterThresholds ?? EncounterThresholds.Default;
        _alertTracker = new EncounterAlertTracker(_encounterThresholds);
        _predictionHorizon = DefaultPredictionHorizon;
        _predictionStep = DefaultPredictionStep;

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

        var effectiveTrackerOptions = trackerOptions is null
            ? new TargetTrackerOptions { SourcePriorities = mergedPriorities }
            : CloneOptionsWithPriorities(trackerOptions, mergedPriorities);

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

    /// <summary>Per-provider health and message counts.</summary>
    public IReadOnlyList<AisProviderStatus> ProviderStatuses
    {
        get
        {
            lock (_gate)
            {
                var statuses = new AisProviderStatus[_providers.Count];
                var i = 0;
                foreach (var slot in _providers.Values)
                {
                    statuses[i++] = slot.ToStatus();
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
        AisSubscriptionRequest currentReq;
        lock (_gate)
        {
            ThrowIfDisposed();
            if (_providers.ContainsKey(entry.ProviderId))
            {
                throw new InvalidOperationException($"AIS provider '{entry.ProviderId}' is already registered.");
            }

            slot = new ProviderSlot(entry);
            _providers[entry.ProviderId] = slot;
            shouldSubscribe = _started;
            currentReq = _request;
        }

        if (shouldSubscribe)
        {
            SubscribeSlot(slot, currentReq);
        }
    }

    /// <summary>Removes and unsubscribes a registered provider by identifier.</summary>
    /// <param name="providerId">The provider identifier.</param>
    /// <returns><see langword="true"/> when the provider was registered and removed.</returns>
    public async ValueTask<bool> RemoveProviderAsync(string providerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ProviderSlot? slot;
        IAisSubscription? subscription;
        lock (_gate)
        {
            if (!_providers.TryGetValue(providerId, out slot))
            {
                return false;
            }

            _providers.Remove(providerId);
            subscription = slot.DetachSubscription();
        }

        if (subscription is not null)
        {
            await subscription.DisposeAsync().ConfigureAwait(false);
        }

        return true;
    }

    /// <inheritdoc />
    public void Start()
    {
        List<ProviderSlot> toSubscribe;
        AisSubscriptionRequest currentReq;
        lock (_gate)
        {
            ThrowIfDisposed();
            if (_started)
            {
                return;
            }

            _started = true;
            currentReq = _request;
            toSubscribe = [.. _providers.Values];
        }

        foreach (var slot in toSubscribe)
        {
            SubscribeSlot(slot, currentReq);
        }
    }

    /// <inheritdoc />
    public void UpdateArea(BoundingBox? area)
    {
        List<ProviderSlot> slots;
        AisSubscriptionRequest nextRequest;
        bool started;
        lock (_gate)
        {
            ThrowIfDisposed();
            _request = _request with { Area = area };
            nextRequest = _request;
            started = _started;
            slots = [.. _providers.Values];
        }

        if (!started)
        {
            return;
        }

        foreach (var slot in slots)
        {
            IAisSubscription? toDispose = null;
            var needResubscribe = false;
            lock (_gate)
            {
                if (slot.Subscription is { } sub)
                {
                    if (!sub.TryUpdateArea(area))
                    {
                        toDispose = slot.DetachSubscription();
                        needResubscribe = true;
                    }
                }
            }

            if (toDispose is not null)
            {
                _ = toDispose.DisposeAsync().AsTask();
            }

            if (needResubscribe)
            {
                SubscribeSlot(slot, nextRequest);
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
                    _staticByMmsi.Remove(mmsi);
                    _encountersByMmsi.Remove(mmsi);
                    _alertingMmsis.Remove(mmsi);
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

    /// <inheritdoc />
    public IReadOnlyList<DynamicFeature> FeaturesAt(DateTimeOffset time)
    {
        lock (_gate)
        {
            return BuildFeaturesLocked(time);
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
            }

            _providers.Clear();
        }

        foreach (var sub in subscriptions)
        {
            await sub.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void SubscribeSlot(ProviderSlot slot, AisSubscriptionRequest request)
    {
        try
        {
            var subscription = slot.Entry.MessageSource.Subscribe(request);
            lock (_gate)
            {
                if (_disposed || !_providers.ContainsKey(slot.Entry.ProviderId))
                {
                    _ = subscription.DisposeAsync().AsTask();
                    return;
                }

                slot.AttachSubscription(
                    subscription,
                    (_, report) => OnPositionReport(slot, report),
                    (_, data) => OnStaticVoyageData(slot, data),
                    (_, lost) => OnTargetLost(slot, lost));
                slot.LastError = null;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            lock (_gate)
            {
                slot.LastError = ex.Message;
                _lastError = ex;
            }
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

            slot.RecordMessage(report.Timestamp);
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

            slot.RecordMessage(data.Timestamp);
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
                _staticByMmsi.Remove(lost.Mmsi);
                _encountersByMmsi.Remove(lost.Mmsi);
                _alertingMmsis.Remove(lost.Mmsi);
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

        var snapshots = _tracker.GetSnapshot();
        var participants = new List<EncounterParticipant>(snapshots.Count);
        foreach (var snap in snapshots)
        {
            if (!TryParseMmsi(snap.Id, out var mmsi) || !IsClassAllowedLocked(mmsi))
            {
                continue;
            }

            var projected = TargetKinematics.Project(snap, now, _tracker.Options);
            DynamicVesselGeometry? geometry = null;
            if (_staticByMmsi.TryGetValue(mmsi, out var staticData)
                && staticData.Dimensions is { LengthMetres: > 0, BeamMetres: > 0 } dims)
            {
                geometry = new DynamicVesselGeometry
                {
                    LengthMetres = dims.LengthMetres,
                    BeamMetres = dims.BeamMetres,
                    BowOffsetMetres = dims.BowOffsetMetres,
                    PortOffsetMetres = dims.PortOffsetMetres,
                };
            }

            participants.Add(EncounterParticipant.FromProjected(projected, geometry));
        }

        var assessments = EncounterAnalyzer.EvaluateAgainstReference(
            _ownShip,
            participants,
            now,
            _encounterThresholds,
            _tracker.Options);

        var activeAlerts = _alertTracker.Update(now, assessments);
        var nextAlerting = new HashSet<uint>();
        foreach (var alert in activeAlerts)
        {
            if (TryParseMmsi(alert.TargetId, out var mmsi))
            {
                nextAlerting.Add(mmsi);
            }
        }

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

        return (assessments, alertsChanged || assessments.Count > 0);
    }

    private void RebuildSnapshotLocked(DateTimeOffset referenceTime)
    {
        _currentSnapshot = BuildFeaturesLocked(referenceTime, projectToTime: false);
    }

    private IReadOnlyList<DynamicFeature> BuildFeaturesLocked(DateTimeOffset time, bool projectToTime = true)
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
                ["lifecycleState"] = projected.LifecycleState,
                ["isExtrapolated"] = projected.IsExtrapolated,
                ["uncertaintyMetres"] = projected.UncertaintyRadius.TotalMetres,
                ["lastSource"] = snap.LastSourceId,
                ["sources"] = snap.SourceIds,
            };

            if (projected.RateOfTurnDegPerMin is { } rot)
            {
                attributes["rateOfTurnDegPerMin"] = rot;
            }

            if (snap.Anomalies != TargetAnomaly.None)
            {
                attributes["anomalies"] = snap.Anomalies;
            }

            // Gap-segmented past-track polylines.
            if (snap.History.Count > 0)
            {
                var trackSegments = new List<IReadOnlyList<GeoPosition>>(snap.History.Count);
                foreach (var segment in snap.History)
                {
                    if (segment.Samples.Count >= 2)
                    {
                        var coords = new GeoPosition[segment.Samples.Count];
                        for (var i = 0; i < segment.Samples.Count; i++)
                        {
                            coords[i] = segment.Samples[i].Position;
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
                    _predictionHorizon,
                    _predictionStep,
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
                if (staticData.DraughtMetres is { } draught) attributes["draughtMetres"] = draught;
                attributes["shipType"] = (int)staticData.ShipType;
                attributes["shipTypeClass"] = cls;
            }

            if (_encountersByMmsi.TryGetValue(mmsi, out var encounter))
            {
                var isAlerting = _alertingMmsis.Contains(mmsi) || encounter.IsDangerous;
                attributes["isDangerous"] = isAlerting;
                attributes["cpaMetres"] = encounter.Cpa.TotalMetres;
                attributes["tcpaSeconds"] = encounter.Tcpa.TotalSeconds;
                attributes["colregsKind"] = encounter.ColregsKind;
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

    private static TargetTrackerOptions CloneOptionsWithPriorities(
        TargetTrackerOptions source,
        Dictionary<string, int> priorities) =>
        new()
        {
            MaxPlausibleSpeed = source.MaxPlausibleSpeed,
            JumpTolerance = source.JumpTolerance,
            JumpRelockCount = source.JumpRelockCount,
            StationarySpeedThreshold = source.StationarySpeedThreshold,
            DerivedKinematicsSmoothingAlpha = source.DerivedKinematicsSmoothingAlpha,
            RejectNullIsland = source.RejectNullIsland,
            SourcePriorities = priorities,
            DeduplicationWindow = source.DeduplicationWindow,
            HistoryRetention = source.HistoryRetention,
            MaxHistorySamplesPerTarget = source.MaxHistorySamplesPerTarget,
            HistoryThinningCourseDelta = source.HistoryThinningCourseDelta,
            HistoryThinningCrossTrackError = source.HistoryThinningCrossTrackError,
            HistoryThinningMaxInterval = source.HistoryThinningMaxInterval,
            HistoryGapThreshold = source.HistoryGapThreshold,
            MaxProjectionHorizon = source.MaxProjectionHorizon,
            MinTurnRateDegPerMin = source.MinTurnRateDegPerMin,
            MaxTurnRateDegPerMin = source.MaxTurnRateDegPerMin,
            TurnRateDecayTimeConstant = source.TurnRateDecayTimeConstant,
            BasePositionUncertainty = source.BasePositionUncertainty,
            UncertaintyGrowthFactor = source.UncertaintyGrowthFactor,
            MinimumUncertaintyGrowthRate = source.MinimumUncertaintyGrowthRate,
            MovingCoastingAfter = source.MovingCoastingAfter,
            StationarySleepingAfter = source.StationarySleepingAfter,
            MovingLostAfter = source.MovingLostAfter,
            StationaryLostAfter = source.StationaryLostAfter,
            ExpireAfterLost = source.ExpireAfterLost,
        };

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private sealed class ProviderSlot(AisProviderEntry entry)
    {
        private EventHandler<AisPositionReport>? _posHandler;
        private EventHandler<AisStaticVoyageData>? _staticHandler;
        private EventHandler<AisTargetLost>? _lostHandler;

        public AisProviderEntry Entry { get; } = entry;
        public IAisSubscription? Subscription { get; private set; }
        public long MessageCount { get; private set; }
        public DateTimeOffset? LastMessageAt { get; private set; }
        public string? LastError { get; set; }

        public void AttachSubscription(
            IAisSubscription subscription,
            EventHandler<AisPositionReport> posHandler,
            EventHandler<AisStaticVoyageData> staticHandler,
            EventHandler<AisTargetLost> lostHandler)
        {
            Subscription = subscription;
            _posHandler = posHandler;
            _staticHandler = staticHandler;
            _lostHandler = lostHandler;
            subscription.PositionReportReceived += posHandler;
            subscription.StaticVoyageDataReceived += staticHandler;
            subscription.TargetLost += lostHandler;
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
            Subscription = null;
            _posHandler = null;
            _staticHandler = null;
            _lostHandler = null;
            return sub;
        }

        public void RecordMessage(DateTimeOffset timestamp)
        {
            MessageCount++;
            if (LastMessageAt is null || timestamp > LastMessageAt.Value)
            {
                LastMessageAt = timestamp;
            }
        }

        public AisProviderStatus ToStatus() =>
            new()
            {
                ProviderId = Entry.ProviderId,
                DisplayName = Entry.MessageSource.Metadata.DisplayName,
                Priority = Entry.Priority,
                IsSubscribed = Subscription is not null,
                MessageCount = MessageCount,
                LastMessageAt = LastMessageAt,
                LastError = LastError,
            };
    }
}
