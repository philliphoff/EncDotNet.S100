using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>
/// Arbitrates <c>0..N</c> prioritized <see cref="IPositionSource"/> providers into a
/// single own-ship position stream with hybrid standby
/// (<see cref="PositionStandbyMode.HotStandby"/> vs.
/// <see cref="PositionStandbyMode.WakeOnFailover"/>), automatic failover,
/// failback hysteresis, wake-release cooldown, optional heading supplementation,
/// and explicit freeze-at-last-fix staleness reporting.
/// </summary>
public sealed class AggregatedPositionProvider : IAsyncDisposable, IDisposable
{
    private readonly AggregatedPositionOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly PositionSubscriptionRequest _request;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, ProviderSlot> _slots = new(StringComparer.Ordinal);
    private ITimer? _sweepTimer;
    private bool _started;
    private bool _disposed;
    private long _registrationOrder;

    private string? _activeProviderId;
    private PositionFix? _currentFix;
    private DateTimeOffset? _currentFixReceivedAt;
    private bool _isStale;

    /// <summary>Creates an aggregated multi-source position provider.</summary>
    /// <param name="providers">Optional initial providers.</param>
    /// <param name="options">Failover, hysteresis, and heading supplementation options.</param>
    /// <param name="request">Subscription preferences sent to providers.</param>
    /// <param name="timeProvider">Clock for staleness, cooldowns, and sweeps; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="deferStart">When <see langword="true"/>, waits for <see cref="Start"/> before subscribing to providers.</param>
    public AggregatedPositionProvider(
        IEnumerable<PositionProviderEntry>? providers = null,
        AggregatedPositionOptions? options = null,
        PositionSubscriptionRequest? request = null,
        TimeProvider? timeProvider = null,
        bool deferStart = false)
    {
        _options = options ?? AggregatedPositionOptions.Default;
        if (_options.StaleAfter <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), _options.StaleAfter, "StaleAfter must be positive.");
        }

        if (_options.FailbackStabilityCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), _options.FailbackStabilityCount, "FailbackStabilityCount must be positive.");
        }

        if (_options.WakeReleaseCooldown < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), _options.WakeReleaseCooldown, "WakeReleaseCooldown cannot be negative.");
        }

        _request = request ?? PositionSubscriptionRequest.Default;
        _timeProvider = timeProvider ?? TimeProvider.System;

        if (providers is not null)
        {
            foreach (var entry in providers)
            {
                ValidateEntry(entry);
                _slots[entry.ProviderId] = new ProviderSlot(entry, ++_registrationOrder);
            }
        }

        if (!deferStart)
        {
            Start();
        }
    }

    /// <summary>Whether the aggregator is currently running and subscribing to providers.</summary>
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

    /// <summary>
    /// Most recent arbitrated fix, or <see langword="null"/> if none has been received
    /// or its provider was removed and forgotten.
    /// When all live providers lose fix or go stale, this remains frozen at the last known fix
    /// while <see cref="IsStale"/> becomes <see langword="true"/>.
    /// </summary>
    public PositionFix? CurrentFix
    {
        get
        {
            lock (_gate)
            {
                return _currentFix;
            }
        }
    }

    /// <summary>Identifier of the provider currently supplying live fixes, or <see langword="null"/> when none is healthy.</summary>
    public string? ActiveProviderId
    {
        get
        {
            lock (_gate)
            {
                return _activeProviderId;
            }
        }
    }

    /// <summary>
    /// Whether the live fix is currently stale or lost (frozen at <see cref="CurrentFix"/> or
    /// waiting for the first fix while started).
    /// </summary>
    public bool IsStale
    {
        get
        {
            lock (_gate)
            {
                return _isStale;
            }
        }
    }

    /// <summary>Host-clock UTC instant when <see cref="CurrentFix"/> was received, or <see langword="null"/>.</summary>
    public DateTimeOffset? LastFixReceivedAt
    {
        get
        {
            lock (_gate)
            {
                return _currentFixReceivedAt;
            }
        }
    }

    /// <summary>Priority-ordered snapshot of every registered provider's status.</summary>
    public IReadOnlyList<PositionProviderStatus> ProviderStatuses
    {
        get
        {
            lock (_gate)
            {
                return [.. OrderedSlotsLocked().Select(slot => new PositionProviderStatus
                {
                    ProviderId = slot.Entry.ProviderId,
                    DisplayName = slot.Entry.Source.Metadata.DisplayName,
                    Kind = (slot.Entry.Source.Metadata.Kind, slot.LastFix?.Quality) is (DynamicSourceKind.Live, PositionFixQuality.Simulated)
                        ? DynamicSourceKind.Simulated
                        : slot.Entry.Source.Metadata.Kind,
                    Priority = slot.Entry.Priority,
                    StandbyMode = slot.Entry.StandbyMode,
                    IsActive = string.Equals(_activeProviderId, slot.Entry.ProviderId, StringComparison.Ordinal),
                    IsSubscribed = slot.Subscription is not null,
                    ConnectionStatus = slot.Subscription?.ConnectionStatus ?? PositionConnectionStatus.NotStarted,
                    LastFix = slot.LastFix,
                    LastReceivedAt = slot.LastReceivedAt,
                    FixCount = slot.FixCount,
                })];
            }
        }
    }

    /// <summary>Raised whenever a new arbitrated live fix is published.</summary>
    public event EventHandler<PositionFix>? FixReceived;

    /// <summary>Raised when the active provider, staleness state, or any provider's status changes.</summary>
    public event EventHandler? StatusChanged;

    /// <summary>Starts subscribing to providers and monitoring staleness/failover.</summary>
    public void Start()
    {
        List<IPositionSubscription> toDispose;
        bool statusChanged;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started)
            {
                return;
            }

            _started = true;
            _isStale = _currentFix is null || !IsTimestampFresh(_currentFixReceivedAt, _timeProvider.GetUtcNow());
            _sweepTimer = _timeProvider.CreateTimer(_ => Evaluate(), null, _options.SweepInterval, _options.SweepInterval);
            (toDispose, statusChanged) = ReconcileLocked(_timeProvider.GetUtcNow());
        }

        DisposeSubscriptionsFireAndForget(toDispose);
        if (statusChanged)
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Stops all active provider subscriptions without removing registered providers.</summary>
    public async ValueTask StopAsync()
    {
        List<IPositionSubscription> toDispose = [];
        ITimer? timer;
        bool changed;

        lock (_gate)
        {
            if (!_started)
            {
                return;
            }

            _started = false;
            timer = _sweepTimer;
            _sweepTimer = null;
            _activeProviderId = null;
            changed = true;

            foreach (var slot in _slots.Values)
            {
                if (DetachSubscriptionLocked(slot) is { } sub)
                {
                    toDispose.Add(sub);
                }

                slot.ConsecutiveValidFixes = 0;
                slot.SubscribedAt = null;
                slot.CooldownStartedAt = null;
            }
        }

        if (timer is not null)
        {
            await timer.DisposeAsync().ConfigureAwait(false);
        }

        await DisposeSubscriptionsAsync(toDispose).ConfigureAwait(false);
        if (changed)
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Registers a new provider, subscribing immediately if started and eligible.</summary>
    /// <param name="entry">Provider entry to register.</param>
    public void AddProvider(PositionProviderEntry entry)
    {
        ValidateEntry(entry);
        List<IPositionSubscription> toDispose = [];
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_slots.ContainsKey(entry.ProviderId))
            {
                throw new InvalidOperationException($"A position provider with id '{entry.ProviderId}' is already registered.");
            }

            _slots[entry.ProviderId] = new ProviderSlot(entry, ++_registrationOrder);
            if (_started)
            {
                (toDispose, _) = ReconcileLocked(_timeProvider.GetUtcNow());
            }
        }

        DisposeSubscriptionsFireAndForget(toDispose);
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Updates a registered provider's priority and re-evaluates failover.</summary>
    /// <param name="providerId">Identifier of the registered provider.</param>
    /// <param name="priority">New arbitration priority (higher wins).</param>
    public void SetProviderPriority(string providerId, int priority)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        List<IPositionSubscription> toDispose = [];
        bool changed = false;

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_slots.TryGetValue(providerId, out var slot) || slot.Entry.Priority == priority)
            {
                return;
            }

            slot.Entry = slot.Entry with { Priority = priority };
            changed = true;
            if (_started)
            {
                (toDispose, _) = ReconcileLocked(_timeProvider.GetUtcNow());
            }
        }

        DisposeSubscriptionsFireAndForget(toDispose);
        if (changed)
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Unregisters a provider and disposes its subscription if open.</summary>
    /// <param name="providerId">Identifier of the provider to remove.</param>
    /// <param name="forget">
    /// Whether <see cref="CurrentFix"/> goes with it when it's the provider's, as
    /// it must when the provider was simulated or a recording. Otherwise it
    /// stays, stale, as the last known position.
    /// </param>
    public async ValueTask<bool> RemoveProviderAsync(string providerId, bool forget)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        List<IPositionSubscription> toDispose = [];
        bool removed;

        lock (_gate)
        {
            if (!_slots.Remove(providerId, out var slot))
            {
                return false;
            }

            removed = true;
            if (DetachSubscriptionLocked(slot) is { } sub)
            {
                toDispose.Add(sub);
            }

            if (string.Equals(_activeProviderId, providerId, StringComparison.Ordinal))
            {
                _activeProviderId = null;
            }

            if (_started)
            {
                var (extraDispose, _) = ReconcileLocked(_timeProvider.GetUtcNow());
                toDispose.AddRange(extraDispose);
            }

            // Another provider that has a fix has replaced it by now.
            if (forget && string.Equals(_currentFix?.ProviderId, providerId, StringComparison.Ordinal))
            {
                _currentFix = null;
                _currentFixReceivedAt = null;
                _isStale = _started;
            }
        }

        await DisposeSubscriptionsAsync(toDispose).ConfigureAwait(false);
        if (removed)
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    /// <summary>
    /// Performs a one-shot query against registered position-capable providers in
    /// priority order. Returns the current fresh fix immediately if already available;
    /// otherwise queries providers in descending priority order until one returns a fix.
    /// </summary>
    /// <param name="request">Optional request preferences.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    public async Task<PositionFix?> GetCurrentPositionAsync(
        PositionSubscriptionRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        PositionProviderEntry[] candidates;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var now = _timeProvider.GetUtcNow();
            if (_currentFix is { } current && !_isStale && IsTimestampFresh(_currentFixReceivedAt, now))
            {
                return current;
            }

            candidates = [.. OrderedSlotsLocked()
                .Where(s => s.Entry.Source.Metadata.ProvidesPosition)
                .Select(s => s.Entry)];
        }

        var effectiveRequest = request ?? _request;
        foreach (var entry in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var fix = await entry.Source.GetCurrentPositionAsync(effectiveRequest, cancellationToken).ConfigureAwait(false);
                if (fix is not null && fix.Quality != PositionFixQuality.NoFix)
                {
                    return fix with
                    {
                        ProviderId = entry.ProviderId,
                        ReceivedAt = fix.ReceivedAt ?? _timeProvider.GetUtcNow(),
                    };
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // Try the next lower-priority provider.
            }
        }

        return null;
    }

    /// <summary>
    /// Runs a staleness, failover, and wake-release cooldown pass on the current clock.
    /// Called automatically on <see cref="AggregatedPositionOptions.SweepInterval"/> and
    /// safe to invoke explicitly in deterministic tests.
    /// </summary>
    public void Evaluate()
    {
        List<IPositionSubscription> toDispose;
        bool statusChanged;

        lock (_gate)
        {
            if (!_started || _disposed)
            {
                return;
            }

            (toDispose, statusChanged) = ReconcileLocked(_timeProvider.GetUtcNow());
        }

        DisposeSubscriptionsFireAndForget(toDispose);
        if (statusChanged)
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnSlotFixReceived(ProviderSlot slot, PositionFix rawFix)
    {
        if (rawFix.Quality == PositionFixQuality.NoFix)
        {
            OnSlotStatusChanged(slot);
            return;
        }

        PositionFix? published = null;
        List<IPositionSubscription> toDispose;
        bool statusChanged;

        lock (_gate)
        {
            if (!_started || _disposed || !_slots.ContainsKey(slot.Entry.ProviderId))
            {
                return;
            }

            var now = _timeProvider.GetUtcNow();
            var receivedAt = rawFix.ReceivedAt ?? now;
            var stamped = rawFix with
            {
                ProviderId = slot.Entry.ProviderId,
                ReceivedAt = receivedAt,
            };

            slot.LastFix = stamped;
            slot.LastReceivedAt = receivedAt;
            slot.FixCount++;
            slot.ConsecutiveValidFixes++;

            if (stamped.Heading is not null || stamped.RateOfTurnDegPerMin is not null)
            {
                slot.LastHeading = new HeadingReading
                {
                    Timestamp = stamped.Timestamp,
                    ReceivedAt = receivedAt,
                    Heading = stamped.Heading,
                    RateOfTurnDegPerMin = stamped.RateOfTurnDegPerMin,
                    MagneticVariation = stamped.MagneticVariation,
                    ProviderId = slot.Entry.ProviderId,
                };
            }

            (toDispose, statusChanged) = ReconcileLocked(now);

            if (string.Equals(_activeProviderId, slot.Entry.ProviderId, StringComparison.Ordinal))
            {
                var enriched = ApplyHeadingSupplementLocked(stamped, now);
                _currentFix = enriched;
                _currentFixReceivedAt = receivedAt;
                if (_isStale)
                {
                    _isStale = false;
                    statusChanged = true;
                }

                published = enriched;
            }
        }

        DisposeSubscriptionsFireAndForget(toDispose);
        if (published is not null)
        {
            FixReceived?.Invoke(this, published);
        }

        if (statusChanged)
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnSlotHeadingReceived(ProviderSlot slot, HeadingReading rawHeading)
    {
        lock (_gate)
        {
            if (!_started || _disposed || !_slots.ContainsKey(slot.Entry.ProviderId))
            {
                return;
            }

            var now = _timeProvider.GetUtcNow();
            var receivedAt = rawHeading.ReceivedAt ?? now;
            slot.LastHeading = rawHeading with
            {
                ProviderId = slot.Entry.ProviderId,
                ReceivedAt = receivedAt,
            };
            slot.LastReceivedAt = receivedAt;
        }
    }

    private void OnSlotStatusChanged(ProviderSlot slot)
    {
        List<IPositionSubscription> toDispose;
        lock (_gate)
        {
            if (!_started || _disposed || !_slots.ContainsKey(slot.Entry.ProviderId))
            {
                return;
            }

            var state = slot.Subscription?.ConnectionStatus.State ?? PositionConnectionState.NotStarted;
            if (IsUnhealthyState(state))
            {
                slot.ConsecutiveValidFixes = 0;
            }

            (toDispose, _) = ReconcileLocked(_timeProvider.GetUtcNow());
        }

        DisposeSubscriptionsFireAndForget(toDispose);
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private (List<IPositionSubscription> ToDispose, bool StatusChanged) ReconcileLocked(DateTimeOffset now)
    {
        var toDispose = new List<IPositionSubscription>();
        var ordered = OrderedSlotsLocked();
        var prevActive = _activeProviderId;
        var prevStale = _isStale;

        // Reset consecutive fix counter on any slot whose last fix has gone stale.
        foreach (var slot in ordered)
        {
            if (slot.ConsecutiveValidFixes > 0 && !IsSlotHealthyFixLocked(slot, now))
            {
                slot.ConsecutiveValidFixes = 0;
            }
        }

        // 1. Choose active provider among position-providing slots.
        ProviderSlot? currentActiveSlot = _activeProviderId is not null && _slots.TryGetValue(_activeProviderId, out var existingActive)
            ? existingActive
            : null;
        bool currentActiveHealthy = currentActiveSlot is not null && IsSlotHealthyFixLocked(currentActiveSlot, now);

        ProviderSlot? nextActive = null;
        foreach (var slot in ordered)
        {
            if (!slot.Entry.Source.Metadata.ProvidesPosition || !IsSlotHealthyFixLocked(slot, now))
            {
                continue;
            }

            if (currentActiveHealthy
                && currentActiveSlot is not null
                && !ReferenceEquals(slot, currentActiveSlot)
                && CompareRank(slot, currentActiveSlot) < 0
                && slot.ConsecutiveValidFixes < _options.FailbackStabilityCount)
            {
                // Higher-priority provider is recovering, but hasn't met failback hysteresis yet.
                continue;
            }

            nextActive = slot;
            break;
        }

        _activeProviderId = nextActive?.Entry.ProviderId;
        _isStale = nextActive is null;

        // If we switched onto a different already-fresh provider during a sweep/failover,
        // update CurrentFix to its latest fix so readers see the failover immediately.
        if (nextActive is not null
            && !string.Equals(prevActive, _activeProviderId, StringComparison.Ordinal)
            && nextActive.LastFix is { } failoverFix)
        {
            _currentFix = ApplyHeadingSupplementLocked(failoverFix, now);
            _currentFixReceivedAt = failoverFix.ReceivedAt ?? now;
        }

        // 2. Reconcile HotStandby vs. WakeOnFailover subscriptions.
        bool higherPriorityHealthyOrGrace = false;
        foreach (var slot in ordered)
        {
            if (slot.Entry.StandbyMode == PositionStandbyMode.HotStandby)
            {
                if (slot.Subscription is null)
                {
                    AttachSubscriptionLocked(slot, now);
                }
            }
            else
            {
                // WakeOnFailover: wake when no higher-priority position provider is healthy or in initial grace.
                bool shouldBeAwake = !higherPriorityHealthyOrGrace;
                if (shouldBeAwake)
                {
                    slot.CooldownStartedAt = null;
                    if (slot.Subscription is null)
                    {
                        AttachSubscriptionLocked(slot, now);
                    }
                }
                else if (slot.Subscription is not null)
                {
                    slot.CooldownStartedAt ??= now;
                    if (now - slot.CooldownStartedAt.Value >= _options.WakeReleaseCooldown)
                    {
                        if (DetachSubscriptionLocked(slot) is { } released)
                        {
                            toDispose.Add(released);
                        }

                        slot.ConsecutiveValidFixes = 0;
                        slot.SubscribedAt = null;
                        slot.CooldownStartedAt = null;
                    }
                }
            }

            if (slot.Entry.Source.Metadata.ProvidesPosition && BlocksLowerWakeLocked(slot, now))
            {
                higherPriorityHealthyOrGrace = true;
            }
        }

        var changed = !string.Equals(prevActive, _activeProviderId, StringComparison.Ordinal) || prevStale != _isStale;
        return (toDispose, changed);
    }

    private PositionFix ApplyHeadingSupplementLocked(PositionFix fix, DateTimeOffset now)
    {
        if (!_options.SupplementHeading || (fix.Heading is not null && fix.RateOfTurnDegPerMin is not null))
        {
            return fix;
        }

        Angle? heading = fix.Heading;
        double? rot = fix.RateOfTurnDegPerMin;
        Angle? magVar = fix.MagneticVariation;

        foreach (var slot in OrderedSlotsLocked())
        {
            if (slot.LastHeading is not { } reading)
            {
                continue;
            }

            var receivedAt = reading.ReceivedAt ?? reading.Timestamp;
            if (now - receivedAt > _options.HeadingSupplementMaxAge)
            {
                continue;
            }

            heading ??= reading.Heading;
            rot ??= reading.RateOfTurnDegPerMin;
            magVar ??= reading.MagneticVariation;

            if (heading is not null && rot is not null)
            {
                break;
            }
        }

        return heading == fix.Heading && rot == fix.RateOfTurnDegPerMin && magVar == fix.MagneticVariation
            ? fix
            : fix with
            {
                Heading = heading,
                RateOfTurnDegPerMin = rot,
                MagneticVariation = magVar,
            };
    }

    private bool IsSlotHealthyFixLocked(ProviderSlot slot, DateTimeOffset now)
    {
        if (slot.Subscription is null || slot.LastFix is null)
        {
            return false;
        }

        if (IsUnhealthyState(slot.Subscription.ConnectionStatus.State))
        {
            return false;
        }

        return IsTimestampFresh(slot.LastFix.ReceivedAt ?? slot.LastReceivedAt, now);
    }

    private bool BlocksLowerWakeLocked(ProviderSlot slot, DateTimeOffset now)
    {
        if (IsSlotHealthyFixLocked(slot, now))
        {
            return true;
        }

        // Give a newly-subscribed higher-priority provider an initial connecting/acquiring grace window
        // before waking lower-priority battery/process-heavy providers.
        if (slot.Subscription is not null
            && slot.SubscribedAt is { } subscribedAt
            && slot.LastFix is null
            && !IsUnhealthyState(slot.Subscription.ConnectionStatus.State)
            && now - subscribedAt < _options.StaleAfter)
        {
            return true;
        }

        return false;
    }

    private bool IsTimestampFresh(DateTimeOffset? receivedAt, DateTimeOffset now) =>
        receivedAt is { } ts && now - ts < _options.StaleAfter;

    private static bool IsUnhealthyState(PositionConnectionState state) => state is
        PositionConnectionState.NoFix
        or PositionConnectionState.PermissionDenied
        or PositionConnectionState.Unavailable
        or PositionConnectionState.WaitingToRetry
        or PositionConnectionState.Restarting
        or PositionConnectionState.Stopped;

    private void AttachSubscriptionLocked(ProviderSlot slot, DateTimeOffset now)
    {
        var sub = slot.Entry.Source.Subscribe(_request);
        EventHandler<PositionFix> onFix = (_, fix) => OnSlotFixReceived(slot, fix);
        EventHandler<HeadingReading> onHeading = (_, heading) => OnSlotHeadingReceived(slot, heading);
        EventHandler onStatus = (_, _) => OnSlotStatusChanged(slot);

        slot.Subscription = sub;
        slot.FixHandler = onFix;
        slot.HeadingHandler = onHeading;
        slot.StatusHandler = onStatus;
        slot.SubscribedAt = now;
        slot.CooldownStartedAt = null;
        slot.ConsecutiveValidFixes = 0;

        sub.FixReceived += onFix;
        sub.HeadingReceived += onHeading;
        sub.ConnectionStatusChanged += onStatus;

        // Only now that the handlers are attached may the driver raise fixes.
        sub.Start();
    }

    private static IPositionSubscription? DetachSubscriptionLocked(ProviderSlot slot)
    {
        var sub = slot.Subscription;
        if (sub is null)
        {
            return null;
        }

        if (slot.FixHandler is not null)
        {
            sub.FixReceived -= slot.FixHandler;
        }

        if (slot.HeadingHandler is not null)
        {
            sub.HeadingReceived -= slot.HeadingHandler;
        }

        if (slot.StatusHandler is not null)
        {
            sub.ConnectionStatusChanged -= slot.StatusHandler;
        }

        slot.Subscription = null;
        slot.FixHandler = null;
        slot.HeadingHandler = null;
        slot.StatusHandler = null;
        return sub;
    }

    private List<ProviderSlot> OrderedSlotsLocked()
    {
        var list = new List<ProviderSlot>(_slots.Values);
        list.Sort(CompareRank);
        return list;
    }

    // Higher priority comes first; earlier registration breaks ties.
    private static int CompareRank(ProviderSlot a, ProviderSlot b)
    {
        var byPriority = b.Entry.Priority.CompareTo(a.Entry.Priority);
        return byPriority != 0 ? byPriority : a.RegistrationOrder.CompareTo(b.RegistrationOrder);
    }

    private static void ValidateEntry(PositionProviderEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.ProviderId);
        ArgumentNullException.ThrowIfNull(entry.Source);
    }

    private static void DisposeSubscriptionsFireAndForget(List<IPositionSubscription> subscriptions)
    {
        if (subscriptions.Count == 0)
        {
            return;
        }

        _ = Task.Run(() => DisposeSubscriptionsAsync(subscriptions).AsTask());
    }

    private static async ValueTask DisposeSubscriptionsAsync(List<IPositionSubscription> subscriptions)
    {
        foreach (var sub in subscriptions)
        {
            try
            {
                await sub.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Best-effort teardown.
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        await StopAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    private sealed class ProviderSlot(PositionProviderEntry entry, long registrationOrder)
    {
        public PositionProviderEntry Entry { get; set; } = entry;
        public long RegistrationOrder { get; } = registrationOrder;
        public IPositionSubscription? Subscription { get; set; }
        public EventHandler<PositionFix>? FixHandler { get; set; }
        public EventHandler<HeadingReading>? HeadingHandler { get; set; }
        public EventHandler? StatusHandler { get; set; }
        public PositionFix? LastFix { get; set; }
        public HeadingReading? LastHeading { get; set; }
        public DateTimeOffset? LastReceivedAt { get; set; }
        public DateTimeOffset? SubscribedAt { get; set; }
        public DateTimeOffset? CooldownStartedAt { get; set; }
        public long FixCount { get; set; }
        public int ConsecutiveValidFixes { get; set; }
    }
}
