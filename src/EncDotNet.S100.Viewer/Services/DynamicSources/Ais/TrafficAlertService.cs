using System.Globalization;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>
/// Reads the loaded AIS layer and the watch areas' encounters once a second and
/// adds what the user did about each alert. Everything but the scheduling runs on the UI thread.
/// </summary>
/// <remarks>
/// <para>
/// <b>Closer.</b> An acknowledged alert is new again once the predicted
/// distance has been at most half the smallest one acknowledged for as long as
/// an alert must last to start. Each time halves the distance to beat, and
/// <see cref="NegligibleNauticalMiles"/> or less can't be beaten, so one
/// vessel can only do this a few times.
/// </para>
/// <para>
/// <b>Signal lost.</b> An alert that goes while its vessel is still heard has
/// cleared. When the tracker has lost the vessel or forgotten it, the alert
/// stays with its last prediction until it's acknowledged or
/// <see cref="LostSignalGrace"/> after the predicted closest approach. One
/// that was acknowledged before stays quiet until then.
/// </para>
/// <para>
/// <b>Pairs.</b> An alert between two vessels in a watch area follows the same
/// rules, and is lost when either vessel is. It goes at once when the pair
/// becomes quiet or its area is no longer watched.
/// </para>
/// <para>
/// <b>Anchors.</b> An alert about a vessel at anchor lasts while the anchor
/// watch finds it, and one acknowledged comes back only when the vessel drags
/// again. When the vessel goes silent, a new one stays until it's acknowledged.
/// </para>
/// </remarks>
internal sealed class TrafficAlertService : ITrafficAlertService, IDisposable
{
    /// <summary>A distance at which halving says nothing: AIS positions aren't that good.</summary>
    internal const double NegligibleNauticalMiles = 0.05;

    /// <summary>How long after the predicted closest approach a vessel that went silent has clearly passed.</summary>
    internal static readonly TimeSpan LostSignalGrace = TimeSpan.FromMinutes(3);

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly AisLayerSession _session;
    private readonly VesselTrafficState _traffic;
    private readonly IAisInputMonitor _inputs;
    private readonly WatchEncounterService _watch;
    private readonly WatchAnchorService _anchors;
    private readonly IWatchCompliance? _compliance;
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly ITimer _timer;
    private readonly Dictionary<TrafficAlertSubject, Record> _records = [];
    private readonly Dictionary<TrafficAlertSubject, AnchorRecord> _anchorRecords = [];
    private readonly Dictionary<TrafficAlertSubject, ComplianceRecord> _complianceRecords = [];
    private readonly Dictionary<TrafficAlertSubject, DateTimeOffset> _mutes = [];
    private readonly Dictionary<TargetId, string> _names = [];
    private int _refreshPending;
    private volatile bool _disposed;

    /// <summary>Creates the service and starts it. Call it on the UI thread.</summary>
    /// <param name="session">The loaded AIS layer.</param>
    /// <param name="traffic">The user's vessel settings.</param>
    /// <param name="inputs">Whether the inputs receive.</param>
    /// <param name="watch">The encounters in the watch areas.</param>
    /// <param name="anchors">The vessels at anchor in them.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="post">Runs an action on the UI thread later.</param>
    /// <param name="compliance">Optional chart-driven compliance monitor.</param>
    public TrafficAlertService(
        AisLayerSession session,
        VesselTrafficState traffic,
        IAisInputMonitor inputs,
        WatchEncounterService watch,
        WatchAnchorService anchors,
        TimeProvider timeProvider,
        Action<Action> post,
        IWatchCompliance? compliance = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(traffic);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(watch);
        ArgumentNullException.ThrowIfNull(anchors);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(post);
        _session = session;
        _traffic = traffic;
        _inputs = inputs;
        _watch = watch;
        _anchors = anchors;
        _compliance = compliance;
        _time = timeProvider;
        _post = post;
        _session.CurrentChanged += OnInputChanged;
        _traffic.Changed += OnInputChanged;
        _inputs.Changed += OnInputChanged;
        _watch.Changed += OnInputChanged;
        _anchors.Changed += OnInputChanged;
        if (_compliance is not null)
            _compliance.Changed += OnInputChanged;
        Refresh();
        _timer = timeProvider.CreateTimer(_ => ScheduleRefresh(), null, Interval, Interval);
    }

    /// <inheritdoc />
    public IReadOnlyList<TrafficAlert> Alerts { get; private set; } = [];

    /// <inheritdoc />
    public IReadOnlyList<TrafficAlert> OtherSectorAlerts { get; private set; } = [];

    /// <inheritdoc />
    public IReadOnlyList<AnchorAlert> AnchorAlerts { get; private set; } = [];

    /// <inheritdoc />
    public IReadOnlyList<AnchorAlert> OtherSectorAnchorAlerts { get; private set; } = [];

    /// <inheritdoc />
    public IReadOnlyList<ComplianceAlert> ComplianceAlerts { get; private set; } = [];

    /// <inheritdoc />
    public TrafficWatchState WatchState { get; private set; }

    /// <inheritdoc />
    public AreaWatchState AreaWatch { get; private set; }

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public void Acknowledge(TrafficAlertSubject subject)
    {
        if (AcknowledgeAnchor(subject))
        {
            Refresh();
            return;
        }

        if (AcknowledgeCompliance(subject))
        {
            Refresh();
            return;
        }

        if (!_records.TryGetValue(subject, out var record))
            return;
        record.Acknowledge();
        Refresh();
    }

    private bool AcknowledgeCompliance(TrafficAlertSubject subject)
    {
        if (subject.Compliance is null || !_complianceRecords.TryGetValue(subject, out var record))
            return false;
        record.IsAcknowledged = true;
        if (record.IsSignalLost)
            record.IsOver = true;
        _compliance?.RecordAcknowledged(record.Violation);
        return true;
    }

    private bool AcknowledgeAnchor(TrafficAlertSubject subject)
    {
        if (subject.Anchor is not { } anchor || !_anchorRecords.TryGetValue(subject, out var record))
            return false;
        record.IsAcknowledged = true;
        // The dragging alert says where it is too.
        if (anchor.Kind == AnchorAlertKind.Dragging
            && _anchorRecords.TryGetValue(TrafficAlertSubject.AtAnchor(anchor.Vessel, AnchorAlertKind.InFairway), out var inFairway))
        {
            inFairway.IsAcknowledged = true;
        }

        return true;
    }

    /// <inheritdoc />
    public void AcknowledgeAll()
    {
        foreach (var alert in Alerts)
        {
            if (alert.Response == TrafficAlertResponse.New && _records.TryGetValue(alert.Subject, out var record))
                record.Acknowledge();
        }

        foreach (var alert in AnchorAlerts)
            AcknowledgeAnchor(alert.Subject);

        foreach (var alert in ComplianceAlerts)
        {
            if (alert.Response == TrafficAlertResponse.New)
                AcknowledgeCompliance(alert.Subject);
        }

        Refresh();
    }

    /// <inheritdoc />
    public void Mute(TrafficAlertSubject subject, TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        _mutes[subject] = _time.GetUtcNow() + duration;
        Refresh(mutesChanged: true);
    }

    /// <inheritdoc />
    public void Unmute(TrafficAlertSubject subject)
    {
        if (_mutes.Remove(subject))
            Refresh(mutesChanged: true);
    }

    /// <inheritdoc />
    public DateTimeOffset? MutedUntil(TrafficAlertSubject subject) =>
        _mutes.TryGetValue(subject, out var until) && until > _time.GetUtcNow() ? until : null;

    private void OnInputChanged(object? sender, EventArgs e) => ScheduleRefresh();

    private void ScheduleRefresh()
    {
        if (Interlocked.Exchange(ref _refreshPending, 1) != 0)
            return;
        _post(() =>
        {
            Volatile.Write(ref _refreshPending, 0);
            if (!_disposed)
                Refresh();
        });
    }

    private void Refresh(bool mutesChanged = false)
    {
        var now = _time.GetUtcNow();
        foreach (var (subject, until) in _mutes)
        {
            if (until <= now)
                mutesChanged |= _mutes.Remove(subject);
        }

        var source = _session.Current;
        var watchState = Watch(source);
        var traffic = _watch.Current;
        var areaWatch = source is null || !traffic.IsWatching ? AreaWatchState.None
            : _inputs.ReceivingCount == 0 ? AreaWatchState.NoInputReceiving
            : AreaWatchState.Watching;
        if (source is null)
        {
            _records.Clear();
            _anchorRecords.Clear();
            _complianceRecords.Clear();
        }
        else
        {
            UpdateAnchorRecords(source);
            UpdateComplianceRecords(source);
            UpdateRecords(source, traffic, watchState is not (TrafficWatchState.AlertsOff or TrafficWatchState.OwnShipOff), now);
        }

        var all = _records
            .Where(r => !r.Value.IsOver)
            .Select(r => ToAlert(r.Key, r.Value, traffic))
            .OrderBy(a => a.Assessment.EvaluatedAt + a.Assessment.Tcpa)
            .ThenBy(a => a.Mmsi)
            .ThenBy(a => a.Name, StringComparer.Ordinal)
            .ToLookup(a => a.Watch is not { IsMine: false });
        TrafficAlert[] alerts = [.. all[true]];
        TrafficAlert[] others = [.. all[false]];
        var anchors = _anchorRecords
            .Where(r => r.Key.Anchor is not { Kind: AnchorAlertKind.InFairway, Vessel: var id }
                || !_anchorRecords.ContainsKey(TrafficAlertSubject.AtAnchor(id, AnchorAlertKind.Dragging)))
            .Select(r => r.Value.ToAlert(r.Key))
            .OrderBy(a => a.Kind)
            .ThenBy(a => a.Since)
            .ThenBy(a => a.Name, StringComparer.Ordinal)
            .ToLookup(a => a.Anchor.IsMine);
        AnchorAlert[] anchorAlerts = [.. anchors[true]];
        AnchorAlert[] otherAnchors = [.. anchors[false]];
        ComplianceAlert[] complianceAlerts =
        [
            .. _complianceRecords
                .Where(r => !r.Value.IsOver)
                .Select(r => r.Value.ToAlert(r.Key, MutedUntil(r.Key)))
                .OrderByDescending(a => a.Violation.Severity)
                .ThenBy(a => a.Since)
                .ThenBy(a => a.Name, StringComparer.Ordinal),
        ];
        // A lost vessel's prediction stays the same while the time to it runs on.
        if (!mutesChanged
            && watchState == WatchState
            && areaWatch == AreaWatch
            && alerts.SequenceEqual(Alerts)
            && others.SequenceEqual(OtherSectorAlerts)
            && anchorAlerts.SequenceEqual(AnchorAlerts)
            && otherAnchors.SequenceEqual(OtherSectorAnchorAlerts)
            && complianceAlerts.SequenceEqual(ComplianceAlerts)
            && !alerts.Concat(others).Any(a => a.IsSignalLost)
            && !complianceAlerts.Any(a => a.IsSignalLost))
        {
            return;
        }

        Alerts = alerts;
        OtherSectorAlerts = others;
        AnchorAlerts = anchorAlerts;
        OtherSectorAnchorAlerts = otherAnchors;
        ComplianceAlerts = complianceAlerts;
        WatchState = watchState;
        AreaWatch = areaWatch;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private TrafficWatchState Watch(AggregatedAisFeatureSource? source) =>
        source is null ? TrafficWatchState.NotAvailable
        : !_traffic.Current.AlertsEnabled ? TrafficWatchState.AlertsOff
        : source.OwnShip is not { } ownShip ? TrafficWatchState.OwnShipOff
        : _inputs.ReceivingCount == 0 ? TrafficWatchState.NoInputReceiving
        : !source.Covers(ownShip.Position) ? TrafficWatchState.OwnShipOutsideArea
        : TrafficWatchState.Watching;

    private void UpdateRecords(AggregatedAisFeatureSource source, WatchTraffic traffic, bool watchesOwnShip, DateTimeOffset now)
    {
        var active = new Dictionary<TrafficAlertSubject, ActiveAlert>();
        if (watchesOwnShip)
        {
            var debounce = source.TrafficOptions.Thresholds.AlertDebounce;
            foreach (var alert in source.ActiveEncounterAlerts)
            {
                if (MmsiOf(alert.TargetId) is { } mmsi)
                    active[mmsi] = new ActiveAlert(alert.LatestAssessment, alert.TriggeredAt, debounce, null);
            }
        }

        foreach (var encounter in traffic.Encounters)
        {
            active[encounter.Pair] = new ActiveAlert(
                encounter.Assessment, encounter.TriggeredAt, encounter.Limits.Thresholds.AlertDebounce, encounter);
        }

        // These ended by the user's choice, not because the vessels are clear or silent.
        foreach (var (subject, record) in _records)
        {
            if (record.Encounter is { } last
                ? traffic.IsQuiet(last.Pair) || traffic.Areas.Find(last.Area.Id) is null
                : !watchesOwnShip)
            {
                _records.Remove(subject);
            }
        }

        foreach (var (subject, alert) in active)
        {
            // An alert that cleared and came back between two looks is another one.
            if (!_records.TryGetValue(subject, out var record)
                || (!record.IsSignalLost && alert.TriggeredAt is { } triggered && triggered != record.TriggeredAt))
            {
                _records[subject] = new Record(alert.Latest, alert.TriggeredAt ?? now) { Encounter = alert.Encounter };
            }
            else if (alert.TriggeredAt is { } again)
            {
                record.TriggeredAt = again;
            }
        }

        foreach (var (subject, record) in _records)
        {
            record.IsSignalLost = subject.Targets.Any(id => !source.Tracker.TryGetTarget(id, out var target)
                || target is null or { LifecycleState: TargetLifecycleState.Lost or TargetLifecycleState.Silent });
            var alert = active.GetValueOrDefault(subject);
            if (record.IsSignalLost)
            {
                record.IsOver |= now >= record.Assessment.EvaluatedAt + record.Assessment.Tcpa + LostSignalGrace;
                // While the tracker still predicts it, the record stops it from coming back as a new one.
                if (record.IsOver && alert is null)
                    _records.Remove(subject);
            }
            else if (alert is null)
            {
                _records.Remove(subject);
            }
            else
            {
                record.Encounter = alert.Encounter;
                record.Update(alert.Latest, now, alert.Debounce);
            }
        }

        if (_records.Count > 0)
            ReadNames(source);
    }

    private void UpdateAnchorRecords(AggregatedAisFeatureSource source)
    {
        var anchors = _anchors.Current;
        var active = new Dictionary<TrafficAlertSubject, (WatchAnchor Anchor, DateTimeOffset Since)>();
        foreach (var anchor in anchors.Vessels)
        {
            if (anchor.Vessel.DraggingSince is { } since)
                active[TrafficAlertSubject.AtAnchor(anchor.Vessel.Id, AnchorAlertKind.Dragging)] = (anchor, since);
            if (anchor.Vessel.Fairway is not null)
                active[TrafficAlertSubject.AtAnchor(anchor.Vessel.Id, AnchorAlertKind.InFairway)] = (anchor, anchor.Vessel.AnchoredAt);
        }

        foreach (var (subject, record) in _anchorRecords)
        {
            if (active.ContainsKey(subject))
                continue;
            record.IsSignalLost = !subject.Targets.Any(id => source.Tracker.TryGetTarget(id, out _));
            if (!record.IsSignalLost
                || record is { IsAcknowledged: true } or { Anchor.IsMine: false }
                || anchors.Areas.Find(record.Anchor.Location.Area.Id) is null)
            {
                _anchorRecords.Remove(subject);
            }
        }

        foreach (var (subject, (anchor, since)) in active)
        {
            // Dragging that ended and began again between two looks is another alert.
            if (!_anchorRecords.TryGetValue(subject, out var record) || record.Since != since)
                _anchorRecords[subject] = record = new AnchorRecord(anchor, since);
            record.Anchor = anchor;
            record.IsSignalLost = false;
        }
    }

    private void UpdateComplianceRecords(AggregatedAisFeatureSource source)
    {
        if (_compliance is null)
        {
            _complianceRecords.Clear();
            return;
        }

        var active = new Dictionary<TrafficAlertSubject, ComplianceViolation>();
        foreach (var violation in _compliance.Current)
            active[TrafficAlertSubject.ForCompliance(violation.ViolationKey)] = violation;

        foreach (var (subject, record) in _complianceRecords.ToArray())
        {
            if (active.ContainsKey(subject))
                continue;
            var signalLost = subject.Targets.Any(id => !source.Tracker.TryGetTarget(id, out var target)
                || target is null or { LifecycleState: TargetLifecycleState.Lost or TargetLifecycleState.Silent });
            record.IsSignalLost = signalLost;
            var isLiveUkcRule = record.Violation.Rule is ComplianceRuleKind.UnderKeelClearance or ComplianceRuleKind.GroundingAhead;
            var zoneStillLoaded = _compliance.IsEnabled && (isLiveUkcRule || _compliance.Zones.Find(record.Violation.ZoneId) is not null);
            if (!signalLost || record.IsAcknowledged || MutedUntil(subject) is not null || !zoneStillLoaded)
                _complianceRecords.Remove(subject);
        }

        foreach (var (subject, violation) in active)
        {
            if (!_complianceRecords.TryGetValue(subject, out var record)
                || record.Since != violation.RaisedAt
                || violation.Severity > record.Violation.Severity)
            {
                _complianceRecords[subject] = record = new ComplianceRecord(violation);
            }

            record.Violation = violation;
            record.IsSignalLost = subject.Targets.Any(id => !source.Tracker.TryGetTarget(id, out var target)
                || target is null or { LifecycleState: TargetLifecycleState.Lost or TargetLifecycleState.Silent });
            if (!record.IsSignalLost)
                record.IsOver = false;
            if (violation.IsAcknowledged)
                record.IsAcknowledged = true;
        }
    }

    private void ReadNames(AggregatedAisFeatureSource source)
    {
        var wanted = _records.Keys.SelectMany(s => s.Targets).ToHashSet();
        foreach (var known in _names.Keys.Where(id => !wanted.Contains(id)).ToArray())
            _names.Remove(known);
        foreach (var feature in source.CurrentFeatures)
        {
            var id = new TargetId(feature.Id);
            if (wanted.Contains(id) && feature.Attributes.GetValueOrDefault("vesselName") is string { Length: > 0 } name)
                _names[id] = name;
        }
    }

    private TrafficAlert ToAlert(TrafficAlertSubject subject, Record record, WatchTraffic traffic)
    {
        WatchAlert? watch = null;
        if (record.Encounter is { } encounter)
        {
            WatchAlertVessel[] vessels = [.. subject.Targets
                .Select(id => new WatchAlertVessel(id, NameOf(id)))
                .OrderByDescending(v => traffic.IsInMySectors(v.Id))
                .ThenBy(v => v.Name, StringComparer.CurrentCulture)
                .ThenBy(v => v.Id.Value, StringComparer.Ordinal)];
            watch = new WatchAlert(encounter, vessels[0], vessels[1], traffic.MySectors.IsOperators(encounter.Location));
        }

        return record.ToAlert(
            subject,
            watch is null
                ? NameOf(subject.Targets.First())
                : TrafficAlertText.Format(Strings.Watch_PairFormat, watch.First.Name, watch.Second.Name),
            watch,
            MutedUntil(subject));
    }

    private string NameOf(TargetId id) =>
        _names.GetValueOrDefault(id) ?? MmsiOf(id)?.ToString(CultureInfo.InvariantCulture) ?? id.Value;

    private static uint? MmsiOf(TargetId id) =>
        id.Value.StartsWith("ais:", StringComparison.Ordinal)
        && uint.TryParse(id.Value.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var mmsi)
            ? mmsi
            : null;

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        _session.CurrentChanged -= OnInputChanged;
        _traffic.Changed -= OnInputChanged;
        _inputs.Changed -= OnInputChanged;
        _watch.Changed -= OnInputChanged;
        _anchors.Changed -= OnInputChanged;
        if (_compliance is not null)
            _compliance.Changed -= OnInputChanged;
    }

    /// <summary>What the trackers say about an alert now.</summary>
    private sealed record ActiveAlert(
        EncounterAssessment Latest, DateTimeOffset? TriggeredAt, TimeSpan Debounce, AreaEncounter? Encounter);

    /// <summary>One alert about a vessel at anchor, from when it starts until it clears.</summary>
    private sealed class AnchorRecord(WatchAnchor anchor, DateTimeOffset since)
    {
        public WatchAnchor Anchor { get; set; } = anchor;

        public DateTimeOffset Since { get; } = since;

        public bool IsAcknowledged { get; set; }

        public bool IsSignalLost { get; set; }

        public AnchorAlert ToAlert(TrafficAlertSubject subject) => new()
        {
            Subject = subject,
            Kind = subject.Anchor?.Kind ?? AnchorAlertKind.Dragging,
            Anchor = Anchor,
            Name = WatchAnchorText.Name(Anchor.Vessel),
            Since = Since,
            Response = IsAcknowledged ? TrafficAlertResponse.Acknowledged : TrafficAlertResponse.New,
            IsSignalLost = IsSignalLost,
        };
    }

    /// <summary>One chart-driven compliance violation alert, from when it is raised until it clears.</summary>
    private sealed class ComplianceRecord(ComplianceViolation violation)
    {
        public ComplianceViolation Violation { get; set; } = violation;

        public DateTimeOffset Since { get; } = violation.RaisedAt;

        public bool IsAcknowledged { get; set; } = violation.IsAcknowledged;

        public bool IsSignalLost { get; set; }

        public bool IsOver { get; set; }

        public ComplianceAlert ToAlert(TrafficAlertSubject subject, DateTimeOffset? mutedUntil) => new()
        {
            Subject = subject,
            Violation = Violation,
            Name = WatchComplianceText.Name(Violation),
            Since = Since,
            Response = mutedUntil is not null ? TrafficAlertResponse.Muted
                : IsAcknowledged ? TrafficAlertResponse.Acknowledged
                : TrafficAlertResponse.New,
            MutedUntil = mutedUntil,
            IsSignalLost = IsSignalLost,
        };
    }

    /// <summary>One alert, from when it starts until it clears.</summary>
    private sealed class Record(EncounterAssessment assessment, DateTimeOffset since)
    {
        private bool _isAcknowledged;
        private bool _isCloser;
        private double? _acknowledgedNauticalMiles;
        private DateTimeOffset? _closerSince;

        public EncounterAssessment Assessment { get; private set; } = assessment;

        /// <summary>When the tracker's alert started; later than the record when the vessel was silent in between.</summary>
        public DateTimeOffset TriggeredAt { get; set; } = since;

        public DateTimeOffset Since { get; } = since;

        /// <summary>The latest encounter in a watch area, or <see langword="null"/> for an own-ship alert.</summary>
        public AreaEncounter? Encounter { get; set; }

        public bool IsSignalLost { get; set; }

        /// <summary>Whether a lost vessel's alert was acknowledged or has passed. Hearing the vessel undoes it.</summary>
        public bool IsOver { get; set; }

        public void Acknowledge()
        {
            var distance = Assessment.Cpa.TotalNauticalMiles;
            _acknowledgedNauticalMiles = Math.Min(distance, _acknowledgedNauticalMiles ?? distance);
            _isAcknowledged = true;
            _isCloser = false;
            _closerSince = null;
            IsOver = IsSignalLost;
        }

        public void Update(EncounterAssessment latest, DateTimeOffset now, TimeSpan debounce)
        {
            Assessment = latest;
            IsOver = false;
            if (!_isAcknowledged
                || _acknowledgedNauticalMiles is not { } acknowledged
                || acknowledged <= NegligibleNauticalMiles
                || latest.Cpa.TotalNauticalMiles > acknowledged / 2)
            {
                _closerSince = null;
                return;
            }

            _closerSince ??= now;
            if (now - _closerSince < debounce)
                return;
            _isAcknowledged = false;
            _isCloser = true;
            _closerSince = null;
        }

        public TrafficAlert ToAlert(
            TrafficAlertSubject subject, string name, WatchAlert? watch, DateTimeOffset? mutedUntil) => new()
            {
                Subject = subject,
                Name = name,
                Watch = watch,
                Assessment = Assessment,
                Since = Since,
                Response = mutedUntil is not null ? TrafficAlertResponse.Muted
                : _isAcknowledged ? TrafficAlertResponse.Acknowledged
                : TrafficAlertResponse.New,
                MutedUntil = mutedUntil,
                IsCloserThanAcknowledged = _isCloser,
                IsSignalLost = IsSignalLost,
            };
    }
}
