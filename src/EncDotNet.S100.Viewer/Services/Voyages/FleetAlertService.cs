using EncDotNet.S100.Navigation;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.Services.Voyages;

/// <summary>
/// Wraps <see cref="FleetAlertMonitor"/> over <see cref="FleetState"/>,
/// <see cref="VoyageBindingService"/>, <see cref="VoyageRiskService"/>, and
/// <see cref="ViewerSettingsService"/> (#2223). All public state changes and
/// <see cref="Changed"/> notifications run on the UI thread.
/// </summary>
internal sealed class FleetAlertService : IFleetAlertService, IDisposable
{
    /// <summary>How often the monitor re-evaluates on its own (for mute expiry and silence transitions).</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    private readonly FleetState _fleets;
    private readonly VoyageBindingService _voyages;
    private readonly VoyageRiskService _risks;
    private readonly ViewerSettingsService _settings;
    private readonly Func<TargetTracker?> _tracker;
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly FleetAlertMonitor _monitor;
    private readonly ITimer? _timer;
    private int _refreshPending;
    private volatile bool _disposed;

    /// <summary>Creates the fleet alert service.</summary>
    /// <param name="fleets">The managed fleets.</param>
    /// <param name="voyages">The fleet vessels' voyages.</param>
    /// <param name="risks">The fleet vessels' remaining-passage risk evaluations.</param>
    /// <param name="settings">The viewer settings service providing alert toggles.</param>
    /// <param name="tracker">Returns the live AIS target tracker, or <see langword="null"/> when unavailable.</param>
    /// <param name="time">The clock.</param>
    /// <param name="post">Marshals work onto the UI thread.</param>
    /// <param name="start">Whether to run a periodic evaluation timer; tests may pass <see langword="false"/> and call <see cref="EvaluateNow"/>.</param>
    public FleetAlertService(
        FleetState fleets,
        VoyageBindingService voyages,
        VoyageRiskService risks,
        ViewerSettingsService settings,
        Func<TargetTracker?> tracker,
        TimeProvider time,
        Action<Action> post,
        bool start = true)
    {
        ArgumentNullException.ThrowIfNull(fleets);
        ArgumentNullException.ThrowIfNull(voyages);
        ArgumentNullException.ThrowIfNull(risks);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(tracker);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(post);

        _fleets = fleets;
        _voyages = voyages;
        _risks = risks;
        _settings = settings;
        _tracker = tracker;
        _time = time;
        _post = post;
        _monitor = new FleetAlertMonitor(_settings.FleetAlerts.ToOptions());

        _fleets.Changed += OnInputChanged;
        _fleets.VesselBindingChanged += OnVesselBindingChanged;
        _voyages.Changed += OnInputChanged;
        _risks.Changed += OnInputChanged;
        _settings.FleetAlertsChanged += OnSettingsChanged;

        EvaluateCore();
        if (start)
            _timer = _time.CreateTimer(_ => ScheduleRefresh(), null, Interval, Interval);
    }

    /// <inheritdoc />
    public FleetAlertSnapshot Current => _monitor.Current;

    /// <inheritdoc />
    public event EventHandler<FleetAlertSnapshot>? Changed;

    /// <summary>Evaluates all fleet, voyage, and risk inputs synchronously on the current thread.</summary>
    public void EvaluateNow()
    {
        if (!_disposed)
            EvaluateCore();
    }

    /// <inheritdoc />
    public bool Acknowledge(string alertId)
    {
        var before = _monitor.Current;
        var acknowledged = _monitor.Acknowledge(alertId, _time.GetUtcNow());
        var after = _monitor.Current;
        if (!ReferenceEquals(before, after))
            Changed?.Invoke(this, after);
        return acknowledged;
    }

    /// <inheritdoc />
    public int AcknowledgeAll()
    {
        var before = _monitor.Current;
        var count = _monitor.AcknowledgeAll(_time.GetUtcNow());
        var after = _monitor.Current;
        if (!ReferenceEquals(before, after))
            Changed?.Invoke(this, after);
        return count;
    }

    /// <inheritdoc />
    public bool Mute(string alertId, TimeSpan? duration = null)
    {
        var before = _monitor.Current;
        var muted = _monitor.Mute(alertId, _time.GetUtcNow(), duration);
        var after = _monitor.Current;
        if (!ReferenceEquals(before, after))
            Changed?.Invoke(this, after);
        return muted;
    }

    /// <inheritdoc />
    public bool Unmute(string alertId)
    {
        var before = _monitor.Current;
        var unmuted = _monitor.Unmute(alertId);
        var after = _monitor.Current;
        if (!ReferenceEquals(before, after))
            Changed?.Invoke(this, after);
        return unmuted;
    }

    /// <inheritdoc />
    public bool Dismiss(string alertId)
    {
        var before = _monitor.Current;
        var dismissed = _monitor.Dismiss(alertId);
        var after = _monitor.Current;
        if (!ReferenceEquals(before, after))
            Changed?.Invoke(this, after);
        return dismissed;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _timer?.Dispose();
        _fleets.Changed -= OnInputChanged;
        _fleets.VesselBindingChanged -= OnVesselBindingChanged;
        _voyages.Changed -= OnInputChanged;
        _risks.Changed -= OnInputChanged;
        _settings.FleetAlertsChanged -= OnSettingsChanged;
    }

    private void OnInputChanged(object? sender, EventArgs e) => ScheduleRefresh();

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (_disposed)
            return;
        _monitor.Options = _settings.FleetAlerts.ToOptions();
        ScheduleRefresh();
    }

    private void OnVesselBindingChanged(object? sender, VesselBindingChangedEventArgs e)
    {
        if (_disposed)
            return;
        _post(() =>
        {
            if (_disposed)
                return;
            var before = _monitor.Current;
            var profile = _fleets.FindProfile(e.VesselKey);
            var fleetIds = _fleets.GetFleetMemberships(e.VesselKey).Select(f => f.Id).ToList();
            _monitor.RecordBindingChange(e, profile?.Name, fleetIds);
            EvaluateMonitorOnly();
            var after = _monitor.Current;
            if (!ReferenceEquals(before, after))
                Changed?.Invoke(this, after);
        });
    }

    private void ScheduleRefresh()
    {
        if (_disposed || Interlocked.Exchange(ref _refreshPending, 1) != 0)
            return;
        _post(() =>
        {
            Volatile.Write(ref _refreshPending, 0);
            if (!_disposed)
                EvaluateCore();
        });
    }

    private void EvaluateCore()
    {
        var before = _monitor.Current;
        EvaluateMonitorOnly();
        var after = _monitor.Current;
        if (!ReferenceEquals(before, after))
            Changed?.Invoke(this, after);
    }

    private void EvaluateMonitorOnly()
    {
        var now = _time.GetUtcNow();
        var options = _settings.FleetAlerts.ToOptions();
        _monitor.Options = options;
        var fleets = _fleets.GetSnapshots(_tracker(), now);
        var voyages = _voyages.Assessments.Values.ToArray();
        var risks = BuildRiskInputs(options.MinimumRiskSeverity);
        _monitor.Evaluate(now, fleets, voyages, risks);
    }

    private List<FleetVoyageRiskInput> BuildRiskInputs(FleetAlertSeverity minimumRiskSeverity)
    {
        var bindings = _voyages.Bindings;
        var inputs = new List<FleetVoyageRiskInput>(bindings.Count);
        foreach (var binding in bindings)
        {
            var vessel = binding.Vessel;
            if (_risks.RiskOf(vessel) is not { } risk)
                continue;

            var delta = risk.Delta;
            if (delta.PreviousReport is null)
                continue;

            var addedKeys = new List<string>();
            FleetAlertSeverity? worstAdded = null;
            foreach (var finding in delta.Added)
            {
                var severity = MapSeverity(finding.Group);
                if (severity < minimumRiskSeverity)
                    continue;
                addedKeys.Add(FindingKey(finding));
                if (worstAdded is null || severity > worstAdded.Value)
                    worstAdded = severity;
            }

            var worsenedKeys = new List<string>();
            FleetAlertSeverity? worstWorsened = null;
            foreach (var change in delta.Worsened)
            {
                var severity = MapSeverity(change.Current.Group);
                if (severity < minimumRiskSeverity)
                    continue;
                worsenedKeys.Add(FindingKey(change.Current));
                if (worstWorsened is null || severity > worstWorsened.Value)
                    worstWorsened = severity;
            }

            if (addedKeys.Count == 0 && worsenedKeys.Count == 0)
                continue;

            var worst = worstAdded is { } wa && worstWorsened is { } ww
                ? (wa > ww ? wa : ww)
                : worstAdded ?? worstWorsened ?? FleetAlertSeverity.Info;
            var route = _voyages.RouteOf(vessel);
            var summary = _risks.SummaryOf(vessel);
            inputs.Add(new FleetVoyageRiskInput
            {
                VesselKey = vessel,
                EvaluatedAt = risk.EvaluatedAt,
                RouteId = route?.Id ?? binding.RouteId,
                RouteName = route?.Name ?? binding.RouteName,
                AddedFindingKeys = addedKeys,
                WorsenedFindingKeys = worsenedKeys,
                AddedCount = addedKeys.Count,
                WorsenedCount = worsenedKeys.Count,
                WorstSeverity = worst,
                WorstAddedSeverity = worstAdded,
                WorstWorsenedSeverity = worstWorsened,
                Summary = summary is { HasRisks: true } ? summary.Text : null,
                Position = _voyages.PositionOf(vessel),
            });
        }

        return inputs;
    }

    private static FleetAlertSeverity MapSeverity(RouteFindingGroup group) => group switch
    {
        RouteFindingGroup.MustReview => FleetAlertSeverity.Critical,
        RouteFindingGroup.Check => FleetAlertSeverity.Warning,
        _ => FleetAlertSeverity.Info,
    };

    private static string FindingKey(RouteFinding finding) =>
        finding.Feature is { } feature
            ? $"{finding.Code.Value}:{feature.DatasetId}:{feature.FeatureId}"
            : !string.IsNullOrWhiteSpace(finding.Id)
                ? $"{finding.Code.Value}:{finding.Id}"
                : $"{finding.Code.Value}:{finding.Title}";
}
