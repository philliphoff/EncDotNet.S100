using EncDotNet.S100.Datasets.Pipelines.Watch;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.ViewModels.Watch;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>
/// Evaluates live AIS traffic against chart-extracted compliance zones (S-101,
/// S-122, S-124) and exposes active violations, loaded zones, and options.
/// </summary>
internal interface IWatchCompliance
{
    /// <summary>Currently active compliance violations from the latest evaluation. Safe to read from any thread.</summary>
    IReadOnlyList<ComplianceViolation> Current { get; }

    /// <summary>Currently extracted chart compliance zones. Safe to read from any thread.</summary>
    ComplianceZoneSet Zones { get; }

    /// <summary>Active compliance evaluation options.</summary>
    ComplianceOptions Options { get; }

    /// <summary>Whether compliance monitoring is enabled.</summary>
    bool IsEnabled { get; }

    /// <summary>Whether any compliance zones are extracted from the currently loaded charts.</summary>
    bool HasZones { get; }

    /// <summary>Raised on the UI thread after active violations, zones, or options change.</summary>
    event EventHandler? Changed;

    /// <summary>Updates compliance evaluation options and re-evaluates.</summary>
    /// <param name="options">The new options.</param>
    void UpdateOptions(ComplianceOptions options);

    /// <summary>Updates compliance evaluation options from persisted settings and re-evaluates.</summary>
    /// <param name="settings">The compliance settings.</param>
    void UpdateSettings(ComplianceSettings settings);

    /// <summary>Triggers an immediate synchronous evaluation (primarily for tests and settings changes).</summary>
    void EvaluateNow();

    /// <summary>Marks a violation as acknowledged in the monitor and records it in the session <see cref="TrafficLog"/>.</summary>
    /// <param name="violation">The violation to acknowledge.</param>
    /// <returns><see langword="true"/> if an active unacknowledged violation was acknowledged.</returns>
    bool RecordAcknowledged(ComplianceViolation violation);
}

/// <summary>
/// Evaluates live AIS vessels against charted S-101, S-122, and S-124 compliance
/// zones once a second off the UI thread using <see cref="ComplianceMonitor"/>.
/// Chart extraction runs asynchronously in the background and caches per
/// <see cref="ChartComplianceZoneSource"/> snapshot so the UI and 1 Hz tick
/// never block.
/// </summary>
internal sealed class WatchComplianceService : IWatchCompliance, IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly AisLayerSession _session;
    private readonly WatchAreaState _areas;
    private readonly Func<ChartComplianceZoneSource> _charts;
    private readonly TimeProvider _time;
    private readonly Action<Action> _background;
    private readonly Action<Action> _post;
    private readonly FleetState? _fleets;
    private readonly ViewerSettingsService? _settings;
    private readonly ComplianceMonitor _monitor;
    private readonly Lock _gate = new();
    private readonly Lock _zoneGate = new();
    private readonly ITimer _timer;
    private ChartComplianceZoneSource? _requestedCharts;
    private AggregatedAisFeatureSource? _source;
    private volatile IReadOnlyList<ComplianceViolation> _current = [];
    private volatile ComplianceZoneSet _zones = ComplianceZoneSet.Empty;
    private volatile ComplianceOptions _options;
    private volatile bool _isEnabled;
    private volatile bool _disposed;

    /// <summary>Creates the service and starts its 1 Hz evaluation timer.</summary>
    /// <param name="session">The loaded AIS layer.</param>
    /// <param name="areas">The watch areas (for optional <see cref="WatchLocation"/> enrichment).</param>
    /// <param name="charts">Factory returning the current <see cref="ChartComplianceZoneSource"/>.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="background">Runs background chart extraction off the UI thread.</param>
    /// <param name="post">Marshals <see cref="Changed"/> onto the UI thread.</param>
    /// <param name="fleets">Optional managed fleets for vessel profile dimensions and fleet membership.</param>
    /// <param name="log">Optional shared session <see cref="TrafficLog"/> for CSV shift-log recording.</param>
    /// <param name="settings">Optional viewer settings service for persisted compliance preferences.</param>
    /// <param name="options">Optional initial options (overrides <paramref name="settings"/> when supplied).</param>
    public WatchComplianceService(
        AisLayerSession session,
        WatchAreaState areas,
        Func<ChartComplianceZoneSource> charts,
        TimeProvider timeProvider,
        Action<Action> background,
        Action<Action> post,
        FleetState? fleets = null,
        TrafficLog? log = null,
        ViewerSettingsService? settings = null,
        ComplianceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(areas);
        ArgumentNullException.ThrowIfNull(charts);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(background);
        ArgumentNullException.ThrowIfNull(post);

        _session = session;
        _areas = areas;
        _charts = charts;
        _time = timeProvider;
        _background = background;
        _post = post;
        _fleets = fleets;
        _settings = settings;

        var initialSettings = settings?.WatchCompliance;
        _isEnabled = options is not null
            ? options.EnabledRules != ComplianceRuleKind.None
            : initialSettings?.Enabled ?? true;
        _options = options ?? initialSettings?.ToOptions() ?? ComplianceOptions.Default;
        _monitor = new ComplianceMonitor(ComplianceZoneSet.Empty, areas.Current.Areas, _options, log);

        _session.CurrentChanged += OnInputChanged;
        _areas.Changed += OnInputChanged;
        if (_fleets is not null)
            _fleets.Changed += OnInputChanged;
        if (_settings is not null)
            _settings.WatchComplianceChanged += OnSettingsChanged;

        // Defer initial chart lookup until the first tick or explicit EvaluateNow()
        // so DI resolution never re-enters ViewerDatasetCatalog while building ITrafficAlertService.
        _timer = timeProvider.CreateTimer(_ => Evaluate(skipIfBusy: true), null, Interval, Interval);
    }

    /// <inheritdoc />
    public IReadOnlyList<ComplianceViolation> Current => _current;

    /// <inheritdoc />
    public ComplianceZoneSet Zones => _zones;

    /// <inheritdoc />
    public ComplianceOptions Options => _options;

    /// <inheritdoc />
    public bool IsEnabled => _isEnabled;

    /// <inheritdoc />
    public bool HasZones => _zones.Count > 0;

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public void UpdateOptions(ComplianceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        lock (_gate)
        {
            _options = options;
            _isEnabled = options.EnabledRules != ComplianceRuleKind.None;
            _monitor.Options = options;
        }

        Evaluate(forceNotify: true);
    }

    /// <inheritdoc />
    public void UpdateSettings(ComplianceSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var options = settings.ToOptions();
        lock (_gate)
        {
            _options = options;
            _isEnabled = settings.Enabled;
            _monitor.Options = options;
        }

        Evaluate(forceNotify: true);
    }

    /// <inheritdoc />
    public void EvaluateNow() => Evaluate();

    /// <inheritdoc />
    public bool RecordAcknowledged(ComplianceViolation violation)
    {
        ArgumentNullException.ThrowIfNull(violation);
        bool acknowledged;
        lock (_gate)
        {
            if (_disposed)
                return false;
            acknowledged = _monitor.Acknowledge(violation.ViolationKey, _time.GetUtcNow());
            if (acknowledged)
                _current = _monitor.Current;
        }

        if (acknowledged)
            NotifyChanged();
        return acknowledged;
    }

    private void OnInputChanged(object? sender, EventArgs e) => Evaluate();

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (_settings is not null)
            UpdateSettings(_settings.WatchCompliance);
    }

    private void Evaluate(bool skipIfBusy = false, bool forceNotify = false)
    {
        if (_disposed)
            return;

        // Dispatch background chart extraction outside _gate so inline test runners
        // complete before evaluation and production runners never block the 1 Hz tick.
        if (TryBeginZoneExtraction() is { } pendingCharts)
            _background(() => CompleteZoneExtraction(pendingCharts));

        if (!skipIfBusy)
            _gate.Enter();
        else if (!_gate.TryEnter())
            return;

        bool changed;
        try
        {
            if (_disposed)
                return;
            var before = _current;
            var after = LookLocked();
            _current = after;
            changed = forceNotify || before.Count > 0 || after.Count > 0;
        }
        finally
        {
            _gate.Exit();
        }

        if (changed)
            NotifyChanged();
    }

    private ChartComplianceZoneSource? TryBeginZoneExtraction()
    {
        var charts = _charts();
        lock (_zoneGate)
        {
            if (ReferenceEquals(_requestedCharts, charts))
                return null;
            _requestedCharts = charts;
            return charts;
        }
    }

    private void CompleteZoneExtraction(ChartComplianceZoneSource charts)
    {
        if (_disposed)
            return;

        var extracted = charts.GetZones();
        bool accepted;
        lock (_zoneGate)
        {
            accepted = ReferenceEquals(_requestedCharts, charts);
        }

        if (!accepted || _disposed)
            return;

        bool zoneSetChanged;
        lock (_gate)
        {
            if (_disposed)
                return;
            zoneSetChanged = !ReferenceEquals(_zones, extracted) && (_zones.Count > 0 || extracted.Count > 0);
            _zones = extracted;
            _monitor.Zones = extracted;
            if (_source is not null)
                _current = LookLocked();
        }

        if (zoneSetChanged || _current.Count > 0)
            NotifyChanged();
    }

    private IReadOnlyList<ComplianceViolation> LookLocked()
    {
        var source = _session.Current;
        if (!ReferenceEquals(source, _source))
        {
            _source = source;
            _monitor.Clear();
        }

        var areas = _areas.Current.Areas;
        if (!ReferenceEquals(_monitor.Areas, areas))
            _monitor.Areas = areas;

        if (!_isEnabled)
        {
            _monitor.Clear();
            return [];
        }

        if (source is null)
            return [];

        var vessels = BuildVessels(source);
        return _monitor.Update(_time.GetUtcNow(), vessels);
    }

    private List<ComplianceVessel> BuildVessels(AggregatedAisFeatureSource source)
    {
        var reported = source.GetReportedVessels();
        if (reported.Count == 0)
            return [];

        var snapshots = source.Tracker.GetSnapshot();
        var snapshotsById = new Dictionary<TargetId, TrackedTargetSnapshot>(snapshots.Count);
        foreach (var snap in snapshots)
            snapshotsById[snap.Id] = snap;

        var statics = source.GetStaticVoyageData();
        var staticByMmsi = new Dictionary<uint, AisStaticVoyageData>(statics.Count);
        foreach (var s in statics)
            staticByMmsi[s.Mmsi] = s;

        var result = new List<ComplianceVessel>(reported.Count);
        foreach (var item in reported)
        {
            var id = item.Vessel.Id;
            var mmsi = WatchVessels.MmsiOf(id);
            snapshotsById.TryGetValue(id, out var snap);
            AisStaticVoyageData? staticData = mmsi is { } m && staticByMmsi.TryGetValue(m, out var sd) ? sd : null;

            var profile = mmsi is { } bound && _fleets is not null ? _fleets.FindProfile(bound) : null;
            var memberships = mmsi is { } memberMmsi && _fleets is not null
                ? _fleets.GetFleetMemberships(memberMmsi)
                : [];

            Quantities.Depth? draught = staticData?.DraughtMetres is > 0
                ? Quantities.Depth.FromMetres(staticData.DraughtMetres.Value)
                : profile?.Draft;
            Length? length = item.Vessel.Length
                ?? (staticData?.Dimensions is { LengthMetres: > 0 } lenDims ? Length.FromMetres(lenDims.LengthMetres) : (Length?)null)
                ?? profile?.Length;
            Length? beam = staticData?.Dimensions is { BeamMetres: > 0 } beamDims
                ? Length.FromMetres(beamDims.BeamMetres)
                : profile?.Beam;
            var name = !string.IsNullOrWhiteSpace(item.Vessel.Name)
                ? item.Vessel.Name
                : !string.IsNullOrWhiteSpace(profile?.Name)
                    ? profile.Name
                    : null;

            var navStatus = item.NavigationStatus;
            var isAnchored = navStatus == AisNavigationStatus.AtAnchor;
            var isStopped = isAnchored
                || navStatus is AisNavigationStatus.Moored or AisNavigationStatus.Aground
                || snap?.IsStationary == true
                || item.SpeedOverGround is { TotalKnots: <= 0.5 };

            result.Add(new ComplianceVessel
            {
                Id = id,
                Name = name,
                Position = item.Position,
                ReportedAt = item.ReportedAt,
                SpeedOverGround = item.SpeedOverGround,
                CourseOverGround = item.CourseOverGround,
                Heading = snap?.Heading,
                Draught = draught,
                Beam = beam,
                Length = length,
                ShipType = item.Vessel.ShipType,
                NavigationStatus = navStatus is { } status ? (int)status : null,
                IsAnchored = isAnchored,
                IsStopped = isStopped,
                FleetIds = memberships.Count == 0 ? [] : [.. memberships.Select(f => f.Id)],
            });
        }

        return result;
    }

    private void NotifyChanged() => _post(() =>
    {
        if (!_disposed)
            Changed?.Invoke(this, EventArgs.Empty);
    });

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        _session.CurrentChanged -= OnInputChanged;
        _areas.Changed -= OnInputChanged;
        if (_fleets is not null)
            _fleets.Changed -= OnInputChanged;
        if (_settings is not null)
            _settings.WatchComplianceChanged -= OnSettingsChanged;
    }
}
