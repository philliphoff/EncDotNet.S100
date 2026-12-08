using System.Globalization;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Tracking;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>
/// Reads the loaded AIS layer once a second and adds what the user did about
/// each alert. Everything but the scheduling runs on the UI thread.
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
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly ITimer _timer;
    private readonly Dictionary<uint, Record> _records = [];
    private readonly Dictionary<uint, DateTimeOffset> _mutes = [];
    private int _refreshPending;
    private volatile bool _disposed;

    /// <summary>Creates the service and starts it. Call it on the UI thread.</summary>
    /// <param name="session">The loaded AIS layer.</param>
    /// <param name="traffic">The user's vessel settings.</param>
    /// <param name="inputs">Whether the inputs receive.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="post">Runs an action on the UI thread later.</param>
    public TrafficAlertService(
        AisLayerSession session,
        VesselTrafficState traffic,
        IAisInputMonitor inputs,
        TimeProvider timeProvider,
        Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(traffic);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(post);
        _session = session;
        _traffic = traffic;
        _inputs = inputs;
        _time = timeProvider;
        _post = post;
        _session.CurrentChanged += OnInputChanged;
        _traffic.Changed += OnInputChanged;
        _inputs.Changed += OnInputChanged;
        Refresh();
        _timer = timeProvider.CreateTimer(_ => ScheduleRefresh(), null, Interval, Interval);
    }

    /// <inheritdoc />
    public IReadOnlyList<TrafficAlert> Alerts { get; private set; } = [];

    /// <inheritdoc />
    public TrafficWatchState WatchState { get; private set; }

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public void Acknowledge(uint mmsi)
    {
        if (!_records.TryGetValue(mmsi, out var record))
            return;
        record.Acknowledge();
        Refresh();
    }

    /// <inheritdoc />
    public void AcknowledgeAll()
    {
        foreach (var alert in Alerts)
        {
            if (alert.Response == TrafficAlertResponse.New && _records.TryGetValue(alert.Mmsi, out var record))
                record.Acknowledge();
        }

        Refresh();
    }

    /// <inheritdoc />
    public void Mute(uint mmsi, TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        _mutes[mmsi] = _time.GetUtcNow() + duration;
        Refresh(mutesChanged: true);
    }

    /// <inheritdoc />
    public void Unmute(uint mmsi)
    {
        if (_mutes.Remove(mmsi))
            Refresh(mutesChanged: true);
    }

    /// <inheritdoc />
    public DateTimeOffset? MutedUntil(uint mmsi) =>
        _mutes.TryGetValue(mmsi, out var until) && until > _time.GetUtcNow() ? until : null;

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
        foreach (var (mmsi, until) in _mutes)
        {
            if (until <= now)
                mutesChanged |= _mutes.Remove(mmsi);
        }

        var source = _session.Current;
        var watchState = Watch(source);
        if (source is null || watchState is TrafficWatchState.AlertsOff or TrafficWatchState.OwnShipOff)
            _records.Clear();
        else
            UpdateRecords(source, now);

        TrafficAlert[] alerts =
        [
            .. _records
                .Where(r => !r.Value.IsOver)
                .Select(r => r.Value.ToAlert(r.Key, MutedUntil(r.Key)))
                .OrderBy(a => a.Assessment.EvaluatedAt + a.Assessment.Tcpa)
                .ThenBy(a => a.Mmsi),
        ];
        // A lost vessel's prediction stays the same while the time to it runs on.
        if (!mutesChanged && watchState == WatchState && alerts.SequenceEqual(Alerts) && !alerts.Any(a => a.IsSignalLost))
            return;
        Alerts = alerts;
        WatchState = watchState;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private TrafficWatchState Watch(AggregatedAisFeatureSource? source) =>
        source is null ? TrafficWatchState.NotAvailable
        : !_traffic.Current.AlertsEnabled ? TrafficWatchState.AlertsOff
        : source.OwnShip is not { } ownShip ? TrafficWatchState.OwnShipOff
        : _inputs.ReceivingCount == 0 ? TrafficWatchState.NoInputReceiving
        : !source.Covers(ownShip.Position) ? TrafficWatchState.OwnShipOutsideArea
        : TrafficWatchState.Watching;

    private void UpdateRecords(AggregatedAisFeatureSource source, DateTimeOffset now)
    {
        var active = new Dictionary<uint, EncounterAlert>();
        foreach (var alert in source.ActiveEncounterAlerts)
        {
            if (MmsiOf(alert.TargetId) is { } mmsi)
                active[mmsi] = alert;
        }

        foreach (var (mmsi, alert) in active)
        {
            // An alert that cleared and came back between two looks is another one.
            if (!_records.TryGetValue(mmsi, out var record)
                || (!record.IsSignalLost && alert.TriggeredAt is { } triggered && triggered != record.TriggeredAt))
            {
                _records[mmsi] = new Record(alert.LatestAssessment, alert.TriggeredAt ?? now);
            }
            else if (alert.TriggeredAt is { } again)
            {
                record.TriggeredAt = again;
            }
        }

        var debounce = source.TrafficOptions.Thresholds.AlertDebounce;
        foreach (var (mmsi, record) in _records)
        {
            record.IsSignalLost = !source.Tracker.TryGetTarget(TargetId.ForMmsi(mmsi), out var target)
                || target is null or { LifecycleState: TargetLifecycleState.Lost };
            var alert = active.GetValueOrDefault(mmsi);
            if (record.IsSignalLost)
            {
                record.IsOver |= now >= record.Assessment.EvaluatedAt + record.Assessment.Tcpa + LostSignalGrace;
                // While the tracker still predicts it, the record stops it from coming back as a new one.
                if (record.IsOver && alert is null)
                    _records.Remove(mmsi);
            }
            else if (alert is null)
            {
                _records.Remove(mmsi);
            }
            else
            {
                record.Update(alert.LatestAssessment, now, debounce);
            }
        }

        if (_records.Count > 0)
            ReadNames(source);
    }

    private void ReadNames(AggregatedAisFeatureSource source)
    {
        foreach (var feature in source.CurrentFeatures)
        {
            if (MmsiOf(new TargetId(feature.Id)) is { } mmsi
                && _records.TryGetValue(mmsi, out var record)
                && feature.Attributes.GetValueOrDefault("vesselName") is string { Length: > 0 } name)
            {
                record.Name = name;
            }
        }
    }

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

        public string? Name { get; set; }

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

        public TrafficAlert ToAlert(uint mmsi, DateTimeOffset? mutedUntil) => new()
        {
            Mmsi = mmsi,
            Name = Name ?? mmsi.ToString(CultureInfo.InvariantCulture),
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
