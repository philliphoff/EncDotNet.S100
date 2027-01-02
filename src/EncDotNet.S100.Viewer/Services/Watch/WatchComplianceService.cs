using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Watch;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.ViewModels.Watch;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>
/// Evaluates live AIS traffic against chart-extracted compliance zones (S-101,
/// S-122, S-124) and multi-vessel live under-keel clearance / look-ahead grounding
/// hazards (S-101, S-102, S-104), exposing active violations, live per-vessel UKC
/// assessments, loaded zones, and options.
/// </summary>
internal interface IWatchCompliance
{
    /// <summary>Currently active compliance violations (zone rules and live UKC/grounding) from the latest evaluation. Safe to read from any thread.</summary>
    IReadOnlyList<ComplianceViolation> Current { get; }

    /// <summary>Currently extracted chart compliance zones. Safe to read from any thread.</summary>
    ComplianceZoneSet Zones { get; }

    /// <summary>Active compliance evaluation options.</summary>
    ComplianceOptions Options { get; }

    /// <summary>Whether compliance monitoring is enabled.</summary>
    bool IsEnabled { get; }

    /// <summary>Whether any compliance zones are extracted from the currently loaded charts.</summary>
    bool HasZones { get; }

    /// <summary>Whether depth or chart sources are currently available for live UKC and grounding evaluation.</summary>
    bool HasLiveUkcSources { get; }

    /// <summary>Latest un-debounced live UKC assessments across tracked vessels with explicit draught. Safe to read from any thread.</summary>
    IReadOnlyList<LiveUkcAssessment> LiveUkcAssessments { get; }

    /// <summary>Latest debounced live UKC and grounding alerts from <see cref="LiveUkcMonitor"/>. Safe to read from any thread.</summary>
    IReadOnlyList<LiveUkcAlert> LiveUkcAlerts { get; }

    /// <summary>Returns the latest live UKC assessment for <paramref name="vesselId"/>, or <see langword="null"/> if unavailable. Safe to read from any thread.</summary>
    /// <param name="vesselId">The vessel's tracking identifier.</param>
    LiveUkcAssessment? GetLiveUkc(TargetId vesselId);

    /// <summary>Raised on the UI thread after active violations, live UKC assessments, zones, or options change.</summary>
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
/// zones once a second off the UI thread using <see cref="ComplianceMonitor"/>,
/// and evaluates multi-vessel live under-keel clearance and forward look-ahead
/// grounding hazards every 2 seconds (with per-vessel caching) using
/// <see cref="LiveUkcMonitor"/> (#2220, #2318).
/// </summary>
internal sealed class WatchComplianceService : IWatchCompliance, IDisposable
{
    /// <summary>Synthetic zone id used for live under-keel clearance violations.</summary>
    internal const string LiveUkcZoneId = "ukc:live";

    /// <summary>Synthetic zone id used for look-ahead grounding hazard violations.</summary>
    internal const string GroundingAheadZoneId = "ukc:grounding";

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan UkcInterval = TimeSpan.FromSeconds(2);

    private readonly AisLayerSession _session;
    private readonly WatchAreaState _areas;
    private readonly Func<ChartComplianceZoneSource> _charts;
    private readonly Func<RouteCheckSources>? _ukcSources;
    private readonly Func<bool>? _applyUndeclaredDatum;
    private readonly TimeProvider _time;
    private readonly Action<Action> _background;
    private readonly Action<Action> _post;
    private readonly FleetState? _fleets;
    private readonly TrafficLog? _log;
    private readonly ViewerSettingsService? _settings;
    private readonly ComplianceMonitor _monitor;
    private readonly LiveUkcMonitor _ukcMonitor;
    private readonly Dictionary<ComplianceViolationKey, ComplianceViolation> _activeUkcViolations = [];
    private readonly Lock _gate = new();
    private readonly Lock _zoneGate = new();
    private readonly ITimer _timer;
    private ChartComplianceZoneSource? _requestedCharts;
    private RouteCheckSources? _lastRouteSources;
    private AggregatedAisFeatureSource? _source;
    private ComplianceSettings _complianceSettings;
    private DateTimeOffset _lastUkcEvaluatedAt = DateTimeOffset.MinValue;
    private volatile IReadOnlyList<ComplianceViolation> _current = [];
    private volatile ComplianceZoneSet _zones = ComplianceZoneSet.Empty;
    private volatile ComplianceOptions _options;
    private volatile bool _isEnabled;
    private volatile bool _hasLiveUkcSources;
    private volatile IReadOnlyList<LiveUkcAssessment> _liveUkcAssessments = [];
    private volatile IReadOnlyList<LiveUkcAlert> _liveUkcAlerts = [];
    private volatile Dictionary<TargetId, LiveUkcAssessment> _liveUkcByTarget = [];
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
    /// <param name="ukcSources">Optional factory returning the current <see cref="RouteCheckSources"/> for multi-vessel live UKC evaluation.</param>
    /// <param name="applyUndeclaredDatum">Optional callback returning whether undeclared water-level datums may be applied.</param>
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
        ComplianceOptions? options = null,
        Func<RouteCheckSources>? ukcSources = null,
        Func<bool>? applyUndeclaredDatum = null)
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
        _ukcSources = ukcSources;
        _applyUndeclaredDatum = applyUndeclaredDatum;
        _time = timeProvider;
        _background = background;
        _post = post;
        _fleets = fleets;
        _log = log;
        _settings = settings;

        _complianceSettings = settings?.WatchCompliance ?? new ComplianceSettings();
        _isEnabled = options is not null
            ? options.EnabledRules != ComplianceRuleKind.None
            : _complianceSettings.Enabled;
        _options = options ?? _complianceSettings.ToOptions();
        _monitor = new ComplianceMonitor(ComplianceZoneSet.Empty, areas.Current.Areas, _options, log);
        _ukcMonitor = new LiveUkcMonitor(
            RouteCheckSources.Empty,
            _complianceSettings.ToLiveUkcOptions(_options, EffectiveApplyUndeclaredDatum()));

        _session.CurrentChanged += OnInputChanged;
        _areas.Changed += OnInputChanged;
        if (_fleets is not null)
            _fleets.Changed += OnInputChanged;
        if (_settings is not null)
        {
            _settings.WatchComplianceChanged += OnSettingsChanged;
            _settings.WaterLevelAdjustmentChanged += OnWaterLevelAdjustmentChanged;
        }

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
    public bool HasLiveUkcSources => _hasLiveUkcSources;

    /// <inheritdoc />
    public IReadOnlyList<LiveUkcAssessment> LiveUkcAssessments => _liveUkcAssessments;

    /// <inheritdoc />
    public IReadOnlyList<LiveUkcAlert> LiveUkcAlerts => _liveUkcAlerts;

    /// <inheritdoc />
    public LiveUkcAssessment? GetLiveUkc(TargetId vesselId) => _liveUkcByTarget.GetValueOrDefault(vesselId);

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
            _ukcMonitor.Options = _complianceSettings.ToLiveUkcOptions(options, EffectiveApplyUndeclaredDatum());
        }

        Evaluate(forceNotify: true, forceUkc: true);
    }

    /// <inheritdoc />
    public void UpdateSettings(ComplianceSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var options = settings.ToOptions();
        lock (_gate)
        {
            _complianceSettings = settings;
            _options = options;
            _isEnabled = settings.Enabled;
            _monitor.Options = options;
            _ukcMonitor.Options = settings.ToLiveUkcOptions(options, EffectiveApplyUndeclaredDatum());
        }

        Evaluate(forceNotify: true, forceUkc: true);
    }

    /// <inheritdoc />
    public void EvaluateNow() => Evaluate(forceUkc: true);

    /// <inheritdoc />
    public bool RecordAcknowledged(ComplianceViolation violation)
    {
        ArgumentNullException.ThrowIfNull(violation);
        bool acknowledged;
        lock (_gate)
        {
            if (_disposed)
                return false;

            var now = _time.GetUtcNow();
            if (IsLiveUkcRule(violation.Rule))
            {
                acknowledged = AcknowledgeUkcViolationLocked(violation, now);
            }
            else
            {
                acknowledged = _monitor.Acknowledge(violation.ViolationKey, now);
            }

            if (acknowledged)
                _current = MergeViolationsLocked(_monitor.Current);
        }

        if (acknowledged)
            NotifyChanged();
        return acknowledged;
    }

    /// <summary>Formats a <see cref="LiveUkcBasis"/> into the canonical wire/contract basis token.</summary>
    /// <param name="basis">The live UKC depth basis.</param>
    internal static string FormatDepthBasis(LiveUkcBasis basis) => basis switch
    {
        LiveUkcBasis.Adjusted => "adjusted",
        LiveUkcBasis.ChartedOnly => "charted_only",
        LiveUkcBasis.DatumUnverified => "datum_unverified",
        LiveUkcBasis.NoChartData => "no_chart_data",
        _ => "charted_only",
    };

    /// <summary>Maps a <see cref="LiveUkcFindingKind"/> to a <see cref="ComplianceRuleKind"/>, or <see langword="null"/> for non-breach tight advisories.</summary>
    /// <param name="kind">The live UKC finding kind.</param>
    internal static ComplianceRuleKind? MapFindingToComplianceRule(LiveUkcFindingKind kind) => kind switch
    {
        LiveUkcFindingKind.UnderHullUkcBreach or LiveUkcFindingKind.LookAheadUkcBreach => ComplianceRuleKind.UnderKeelClearance,
        LiveUkcFindingKind.LookAheadLand or LiveUkcFindingKind.LookAheadHazard or LiveUkcFindingKind.LookAheadSafetyContour => ComplianceRuleKind.GroundingAhead,
        _ => null,
    };

    private bool EffectiveApplyUndeclaredDatum() =>
        _applyUndeclaredDatum?.Invoke() ?? _settings?.WaterLevelApplyUndeclaredDatum ?? false;

    private void OnInputChanged(object? sender, EventArgs e) => Evaluate(forceUkc: true);

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (_settings is not null)
            UpdateSettings(_settings.WatchCompliance);
    }

    private void OnWaterLevelAdjustmentChanged()
    {
        if (_disposed)
            return;

        lock (_gate)
        {
            if (_disposed)
                return;
            _ukcMonitor.Options = _complianceSettings.ToLiveUkcOptions(_options, EffectiveApplyUndeclaredDatum());
        }

        Evaluate(forceUkc: true);
    }

    private void Evaluate(bool skipIfBusy = false, bool forceNotify = false, bool forceUkc = false)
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
            var after = LookLocked(forceUkc, out var ukcChanged);
            _current = after;
            changed = forceNotify || before.Count > 0 || after.Count > 0 || ukcChanged;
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
                _current = LookLocked(forceUkc: false, out _);
        }

        if (zoneSetChanged || _current.Count > 0)
            NotifyChanged();
    }

    private IReadOnlyList<ComplianceViolation> LookLocked(bool forceUkc, out bool ukcChanged)
    {
        ukcChanged = false;
        var source = _session.Current;
        if (!ReferenceEquals(source, _source))
        {
            _source = source;
            _monitor.Clear();
            ResetUkcLocked(ref ukcChanged);
        }

        var areas = _areas.Current.Areas;
        if (!ReferenceEquals(_monitor.Areas, areas))
            _monitor.Areas = areas;

        if (!_isEnabled)
        {
            _monitor.Clear();
            ResetUkcLocked(ref ukcChanged);
            return [];
        }

        if (source is null)
        {
            ResetUkcLocked(ref ukcChanged);
            return [];
        }

        var now = _time.GetUtcNow();
        var (complianceVessels, ukcVessels, metaById) = BuildVessels(source);
        var zoneViolations = _monitor.Update(now, complianceVessels);

        if (_ukcSources is not null)
        {
            var routeSources = _ukcSources();
            var hasSources = routeSources.Depth is not null || routeSources.Charts is not null;
            if (_hasLiveUkcSources != hasSources)
            {
                _hasLiveUkcSources = hasSources;
                ukcChanged = true;
            }

            var sourcesChanged = !ReferenceEquals(routeSources, _lastRouteSources);
            if (sourcesChanged)
            {
                _lastRouteSources = routeSources;
                _ukcMonitor.Sources = routeSources;
            }

            var due = forceUkc
                || sourcesChanged
                || _lastUkcEvaluatedAt == DateTimeOffset.MinValue
                || (now - _lastUkcEvaluatedAt) >= UkcInterval;
            if (due)
            {
                _lastUkcEvaluatedAt = now;
                _ukcMonitor.Update(now, ukcVessels);
                PublishUkcLocked(now, areas, metaById, ref ukcChanged);
            }
        }

        return MergeViolationsLocked(zoneViolations);
    }

    private void ResetUkcLocked(ref bool ukcChanged)
    {
        var hadAny = _liveUkcAssessments.Count > 0 || _liveUkcAlerts.Count > 0 || _activeUkcViolations.Count > 0;
        _ukcMonitor.Clear();
        _activeUkcViolations.Clear();
        _liveUkcAssessments = [];
        _liveUkcAlerts = [];
        _liveUkcByTarget = [];
        _lastUkcEvaluatedAt = DateTimeOffset.MinValue;
        if (hadAny)
            ukcChanged = true;
    }

    private void PublishUkcLocked(
        DateTimeOffset now,
        WatchAreaSet areas,
        Dictionary<TargetId, VesselMetadata> metaById,
        ref bool ukcChanged)
    {
        var assessments = _ukcMonitor.Assessments;
        var previousAssessments = _liveUkcAssessments;
        if (assessments.Count != previousAssessments.Count
            || !assessments.SequenceEqual(previousAssessments))
        {
            var byTarget = new Dictionary<TargetId, LiveUkcAssessment>(assessments.Count);
            for (var i = 0; i < assessments.Count; i++)
            {
                var assessment = assessments[i];
                byTarget[new TargetId(assessment.VesselId)] = assessment;
            }

            _liveUkcByTarget = byTarget;
            _liveUkcAssessments = assessments;
            ukcChanged = true;
        }

        var alerts = _ukcMonitor.CurrentAlerts;
        if (alerts.Count != _liveUkcAlerts.Count || !alerts.SequenceEqual(_liveUkcAlerts))
        {
            _liveUkcAlerts = alerts;
            ukcChanged = true;
        }

        var nextViolations = BuildUkcViolationsLocked(alerts, areas, metaById);

        // Record newly cleared UKC/grounding violations in the session TrafficLog.
        List<ComplianceViolationKey>? clearedKeys = null;
        foreach (var (key, previous) in _activeUkcViolations)
        {
            if (!nextViolations.ContainsKey(key))
            {
                (clearedKeys ??= []).Add(key);
                _log?.RecordCompliance(TrafficLogEntryKind.ComplianceCleared, previous, now);
            }
        }

        if (clearedKeys is not null)
        {
            foreach (var key in clearedKeys)
                _activeUkcViolations.Remove(key);
            ukcChanged = true;
        }

        // Record newly entered UKC/grounding violations and update existing ones.
        foreach (var (key, violation) in nextViolations)
        {
            if (!_activeUkcViolations.ContainsKey(key))
            {
                _activeUkcViolations[key] = violation;
                _log?.RecordCompliance(TrafficLogEntryKind.ComplianceEntered, violation, now);
                ukcChanged = true;
            }
            else
            {
                _activeUkcViolations[key] = violation;
            }
        }
    }

    private Dictionary<ComplianceViolationKey, ComplianceViolation> BuildUkcViolationsLocked(
        IReadOnlyList<LiveUkcAlert> alerts,
        WatchAreaSet areas,
        Dictionary<TargetId, VesselMetadata> metaById)
    {
        var result = new Dictionary<ComplianceViolationKey, ComplianceViolation>();
        var enabledRules = _options.EnabledRules;
        if (alerts.Count == 0
            || (enabledRules & (ComplianceRuleKind.UnderKeelClearance | ComplianceRuleKind.GroundingAhead)) == ComplianceRuleKind.None)
        {
            return result;
        }

        for (var i = 0; i < alerts.Count; i++)
        {
            var alert = alerts[i];
            if (MapFindingToComplianceRule(alert.Kind) is not { } rule)
                continue;
            if ((enabledRules & rule) == ComplianceRuleKind.None)
                continue;

            var vesselId = new TargetId(alert.VesselId);
            var zoneId = rule == ComplianceRuleKind.UnderKeelClearance ? LiveUkcZoneId : GroundingAheadZoneId;
            var key = new ComplianceViolationKey(vesselId, zoneId, rule);

            // LiveUkcMonitor.CurrentAlerts is ordered worst-first, so the first alert per (vessel, rule) is the worst.
            if (result.ContainsKey(key))
                continue;

            metaById.TryGetValue(vesselId, out var meta);
            var assessment = _liveUkcByTarget.GetValueOrDefault(vesselId);
            var finding = alert.Finding;
            var position = meta?.Position ?? finding.Position;
            var locations = areas.Locate(position);
            WatchLocation? location = locations.Count > 0 ? locations[0] : null;

            result[key] = new ComplianceViolation
            {
                ViolationKey = key,
                VesselId = vesselId,
                VesselName = meta?.Name,
                ZoneId = zoneId,
                ZoneName = !string.IsNullOrWhiteSpace(finding.DatasetId) ? finding.DatasetId : null,
                ZoneKind = ComplianceZoneKind.RestrictedArea,
                Rule = rule,
                Severity = MapSeverity(alert.Severity),
                Position = position,
                EnteredAt = alert.EnteredAt,
                RaisedAt = alert.RaisedAt,
                UpdatedAt = alert.UpdatedAt,
                AcknowledgedAt = alert.AcknowledgedAt,
                ObservedDraught = assessment?.Draft,
                ObservedUkc = finding.Clearance ?? assessment?.UnderHull.Clearance,
                RequiredUkc = finding.RequiredUkc ?? assessment?.EffectiveRequiredUkc,
                ObservedWaterDepth = finding.WaterDepth ?? assessment?.UnderHull.WaterDepth,
                TimeToReach = finding.TimeToReach,
                DistanceAhead = finding.DistanceAlong ?? finding.Range,
                DepthBasis = FormatDepthBasis(finding.Basis),
                Summary = finding.Summary,
                LocalizableSummary = finding.LocalizableSummary,
                Location = location,
                FleetIds = meta?.FleetIds ?? [],
            };
        }

        return result;
    }

    private bool AcknowledgeUkcViolationLocked(ComplianceViolation violation, DateTimeOffset now)
    {
        var anyAcknowledged = false;
        foreach (var alert in _ukcMonitor.CurrentAlerts)
        {
            if (string.Equals(alert.VesselId, violation.VesselId.Value, StringComparison.Ordinal)
                && MapFindingToComplianceRule(alert.Kind) == violation.Rule
                && _ukcMonitor.Acknowledge(alert.AlertKey, now))
            {
                anyAcknowledged = true;
            }
        }

        if (!anyAcknowledged)
            return false;

        _liveUkcAlerts = _ukcMonitor.CurrentAlerts;

        var acked = new ComplianceViolation
        {
            ViolationKey = violation.ViolationKey,
            VesselId = violation.VesselId,
            VesselName = violation.VesselName,
            ZoneId = violation.ZoneId,
            ZoneName = violation.ZoneName,
            ZoneKind = violation.ZoneKind,
            Rule = violation.Rule,
            Severity = violation.Severity,
            Position = violation.Position,
            EnteredAt = violation.EnteredAt,
            RaisedAt = violation.RaisedAt,
            UpdatedAt = now,
            AcknowledgedAt = now,
            ObservedDraught = violation.ObservedDraught,
            ObservedUkc = violation.ObservedUkc,
            RequiredUkc = violation.RequiredUkc,
            ObservedWaterDepth = violation.ObservedWaterDepth,
            TimeToReach = violation.TimeToReach,
            DistanceAhead = violation.DistanceAhead,
            DepthBasis = violation.DepthBasis,
            Summary = violation.Summary,
            LocalizableSummary = violation.LocalizableSummary,
            Location = violation.Location,
            FleetIds = violation.FleetIds,
        };

        if (_activeUkcViolations.ContainsKey(violation.ViolationKey))
            _activeUkcViolations[violation.ViolationKey] = acked;

        _log?.RecordCompliance(TrafficLogEntryKind.ComplianceAcknowledged, acked, now);
        return true;
    }

    private IReadOnlyList<ComplianceViolation> MergeViolationsLocked(IReadOnlyList<ComplianceViolation> zoneViolations)
    {
        if (_activeUkcViolations.Count == 0)
            return zoneViolations;

        var enabledRules = _options.EnabledRules;
        var merged = new List<ComplianceViolation>(zoneViolations.Count + _activeUkcViolations.Count);
        merged.AddRange(zoneViolations);
        foreach (var ukc in _activeUkcViolations.Values)
        {
            if ((enabledRules & ukc.Rule) != ComplianceRuleKind.None)
                merged.Add(ukc);
        }

        if (merged.Count == zoneViolations.Count)
            return zoneViolations;

        merged.Sort(static (a, b) =>
        {
            var sev = b.Severity.CompareTo(a.Severity);
            if (sev != 0)
                return sev;
            var ack = a.IsAcknowledged.CompareTo(b.IsAcknowledged);
            if (ack != 0)
                return ack;
            var raised = a.RaisedAt.CompareTo(b.RaisedAt);
            if (raised != 0)
                return raised;
            var vessel = string.CompareOrdinal(a.VesselId.Value, b.VesselId.Value);
            return vessel != 0 ? vessel : a.Rule.CompareTo(b.Rule);
        });
        return merged;
    }

    private static ComplianceSeverity MapSeverity(LiveUkcSeverity severity) => severity switch
    {
        LiveUkcSeverity.Critical => ComplianceSeverity.Critical,
        LiveUkcSeverity.Warning => ComplianceSeverity.Warning,
        _ => ComplianceSeverity.Caution,
    };

    private static bool IsLiveUkcRule(ComplianceRuleKind rule) =>
        rule is ComplianceRuleKind.UnderKeelClearance or ComplianceRuleKind.GroundingAhead;

    private (List<ComplianceVessel> Compliance, List<LiveUkcVessel> Ukc, Dictionary<TargetId, VesselMetadata> Meta)
        BuildVessels(AggregatedAisFeatureSource source)
    {
        var reported = source.GetReportedVessels();
        if (reported.Count == 0)
            return ([], [], []);

        var snapshots = source.Tracker.GetSnapshot();
        var snapshotsById = new Dictionary<TargetId, TrackedTargetSnapshot>(snapshots.Count);
        foreach (var snap in snapshots)
            snapshotsById[snap.Id] = snap;

        var statics = source.GetStaticVoyageData();
        var staticByMmsi = new Dictionary<uint, AisStaticVoyageData>(statics.Count);
        foreach (var s in statics)
            staticByMmsi[s.Mmsi] = s;

        var complianceList = new List<ComplianceVessel>(reported.Count);
        var ukcList = new List<LiveUkcVessel>();
        var metaById = new Dictionary<TargetId, VesselMetadata>(reported.Count);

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
            string[] fleetIds = memberships.Count == 0 ? [] : [.. memberships.Select(f => f.Id)];

            Quantities.Depth? aisDraught = staticData?.DraughtMetres is > 0 and var d && double.IsFinite(d)
                ? Quantities.Depth.FromMetres(d)
                : null;
            Quantities.Depth? profileDraft = profile?.Draft is { TotalMetres: > 0 } pd && double.IsFinite(pd.TotalMetres)
                ? pd
                : null;

            Quantities.Depth? complianceDraught = aisDraught ?? profileDraft;
            // Live UKC prefers the operator's managed profile draft over AIS Type 5 draught;
            // vessels with neither an explicit profile draft nor an explicit AIS draught are skipped.
            Quantities.Depth? ukcDraft = profileDraft ?? aisDraught;

            Length? length = item.Vessel.Length
                ?? (staticData?.Dimensions is { LengthMetres: > 0 } lenDims ? Length.FromMetres(lenDims.LengthMetres) : (Length?)null)
                ?? profile?.Length;
            Length? beam = profile?.Beam
                ?? (staticData?.Dimensions is { BeamMetres: > 0 } beamDims ? Length.FromMetres(beamDims.BeamMetres) : (Length?)null);
            Length bowOffset = staticData?.Dimensions is { BowOffsetMetres: > 0 } bowDims
                ? Length.FromMetres(bowDims.BowOffsetMetres)
                : Length.Zero;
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

            complianceList.Add(new ComplianceVessel
            {
                Id = id,
                Name = name,
                Position = item.Position,
                ReportedAt = item.ReportedAt,
                SpeedOverGround = item.SpeedOverGround,
                CourseOverGround = item.CourseOverGround,
                Heading = snap?.Heading,
                Draught = complianceDraught,
                Beam = beam,
                Length = length,
                ShipType = item.Vessel.ShipType,
                NavigationStatus = navStatus is { } status ? (int)status : null,
                IsAnchored = isAnchored,
                IsStopped = isStopped,
                FleetIds = fleetIds,
            });

            metaById[id] = new VesselMetadata(name, item.Position, fleetIds);

            if (ukcDraft is not null)
            {
                ukcList.Add(new LiveUkcVessel
                {
                    Id = id.Value,
                    Position = item.Position,
                    ReportedAt = item.ReportedAt,
                    Draft = ukcDraft,
                    Heading = snap?.Heading,
                    CourseOverGround = item.CourseOverGround,
                    SpeedOverGround = item.SpeedOverGround,
                    TurnRateDegreesPerMinute = snap?.RateOfTurnDegPerMin ?? 0.0,
                    BowOffset = bowOffset,
                    Beam = beam ?? Length.Zero,
                    Length = length ?? Length.Zero,
                    Squat = profile?.Squat ?? Quantities.Depth.Zero,
                    RequiredUkc = profile?.RequiredUkc,
                });
            }
        }

        return (complianceList, ukcList, metaById);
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
        {
            _settings.WatchComplianceChanged -= OnSettingsChanged;
            _settings.WaterLevelAdjustmentChanged -= OnWaterLevelAdjustmentChanged;
        }
    }

    private sealed record VesselMetadata(string? Name, GeoPosition Position, string[] FleetIds);
}
