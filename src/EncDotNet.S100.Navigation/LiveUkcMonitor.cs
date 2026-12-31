using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// Thread-safe, stateful multi-vessel monitor that evaluates live under-keel
/// clearance and forward look-ahead hazards with per-vessel spatial/temporal
/// caching and Schmitt-trigger dwell hysteresis.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Update"/> maintains two complementary views:
/// </para>
/// <list type="bullet">
/// <item><description>
/// <b>Live un-debounced assessments</b> (<see cref="Assessments"/> and the
/// return value of <see cref="Update"/>) for immediate UKC numeric readouts on
/// vessel cards.
/// </description></item>
/// <item><description>
/// <b>Debounced active alerts</b> (<see cref="CurrentAlerts"/>) filtered per
/// <c>(VesselId, LiveUkcFindingKind)</c> by
/// <see cref="LiveUkcOptions.DwellToRaise"/>,
/// <see cref="LiveUkcOptions.DwellToClear"/>,
/// <see cref="LiveUkcOptions.MaximumGap"/>, and
/// <see cref="LiveUkcOptions.RememberFor"/> so transient jitter never flickers
/// alarms.
/// </description></item>
/// </list>
/// <para>
/// To keep multi-vessel monitoring fast, each vessel's
/// <see cref="ChartLookAheadEvaluator"/> result is cached and reused until the
/// vessel moves beyond <see cref="LiveUkcOptions.MovementThreshold"/>, changes
/// course or speed beyond <see cref="LiveUkcOptions.CourseChangeThreshold"/> /
/// <see cref="LiveUkcOptions.SpeedChangeThreshold"/>,
/// <see cref="LiveUkcOptions.WaterLevelRefreshInterval"/> elapses, or
/// <see cref="Sources"/> / <see cref="Options"/> are replaced. Dwell timers
/// still advance on every report even when the cached assessment is reused.
/// </para>
/// <para>
/// All public members are thread-safe. <see cref="Changed"/> is always raised
/// on the calling thread outside the internal lock.
/// </para>
/// </remarks>
public sealed class LiveUkcMonitor
{
    private const double TurnRateCacheToleranceDegPerMin = 0.5;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, VesselState> _vessels = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seenVessels = new(StringComparer.Ordinal);
    private readonly Dictionary<LiveUkcFindingKind, LiveUkcFinding> _candidateScratch = [];

    private RouteCheckSources _sources;
    private LiveUkcOptions _options;
    private ChartLookAheadEvaluator _evaluator;
    private long _version;
    private IReadOnlyList<LiveUkcAssessment> _assessments = [];
    private IReadOnlyList<LiveUkcAlert> _currentAlerts = [];

    /// <summary>Creates a monitor over a <see cref="RouteCheckSources"/> bundle.</summary>
    /// <param name="sources">Chart, depth, and water-level sources; defaults to <see cref="RouteCheckSources.Empty"/>.</param>
    /// <param name="options">Evaluation, caching, and hysteresis options; defaults to <see cref="LiveUkcOptions.Default"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="options"/> contains out-of-range values.</exception>
    public LiveUkcMonitor(RouteCheckSources? sources = null, LiveUkcOptions? options = null)
    {
        _sources = sources ?? RouteCheckSources.Empty;
        _options = options ?? LiveUkcOptions.Default;
        _options.Validate(nameof(options));
        _evaluator = new ChartLookAheadEvaluator(_sources, _options);
    }

    /// <summary>Creates a monitor over individual depth, water-level, and chart sources.</summary>
    /// <param name="depth">Optional charted-depth source.</param>
    /// <param name="waterLevel">Optional water-level source.</param>
    /// <param name="charts">Optional chart feature source.</param>
    /// <param name="options">Evaluation, caching, and hysteresis options; defaults to <see cref="LiveUkcOptions.Default"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="options"/> contains out-of-range values.</exception>
    public LiveUkcMonitor(
        IChartedDepthSource? depth,
        IWaterLevelSource? waterLevel = null,
        IRouteChartSource? charts = null,
        LiveUkcOptions? options = null)
        : this(
            new RouteCheckSources { Depth = depth, WaterLevel = waterLevel, Charts = charts },
            options)
    {
    }

    /// <summary>
    /// Raised on the calling thread outside the internal lock whenever
    /// <see cref="CurrentAlerts"/> changes structurally (an alert is raised,
    /// cleared, acknowledged, or changes severity).
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Active chart, depth, and water-level sources. Replacing the bundle
    /// invalidates all cached per-vessel evaluations on the next <see cref="Update"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">Value is <see langword="null"/>.</exception>
    public RouteCheckSources Sources
    {
        get
        {
            lock (_gate)
            {
                return _sources;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            lock (_gate)
            {
                _sources = value;
                _evaluator = new ChartLookAheadEvaluator(_sources, _options);
                _version++;
            }
        }
    }

    /// <summary>
    /// Evaluation, caching, and hysteresis options. Replacing them invalidates
    /// all cached per-vessel evaluations on the next <see cref="Update"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">Value is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Value contains out-of-range option values.</exception>
    public LiveUkcOptions Options
    {
        get
        {
            lock (_gate)
            {
                return _options;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            value.Validate(nameof(value));
            lock (_gate)
            {
                _options = value;
                _evaluator = new ChartLookAheadEvaluator(_sources, _options);
                _version++;
            }
        }
    }

    /// <summary>
    /// Immutable snapshot of the latest un-debounced live assessments for all
    /// remembered vessels with a valid draught.
    /// </summary>
    public IReadOnlyList<LiveUkcAssessment> Assessments
    {
        get
        {
            lock (_gate)
            {
                return _assessments;
            }
        }
    }

    /// <summary>
    /// Immutable snapshot of currently active debounced alerts, ordered worst
    /// first (severity, unacknowledged first, raise time).
    /// </summary>
    public IReadOnlyList<LiveUkcAlert> CurrentAlerts
    {
        get
        {
            lock (_gate)
            {
                return _currentAlerts;
            }
        }
    }

    /// <summary>
    /// Returns the latest cached un-debounced assessment for
    /// <paramref name="vesselId"/>, or <see langword="null"/> if the vessel is
    /// not tracked or has no valid draught.
    /// </summary>
    /// <param name="vesselId">Vessel identifier.</param>
    /// <returns>The latest assessment, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="vesselId"/> is <see langword="null"/>.</exception>
    public LiveUkcAssessment? GetAssessment(string vesselId)
    {
        ArgumentNullException.ThrowIfNull(vesselId);
        lock (_gate)
        {
            return _vessels.TryGetValue(vesselId, out var state) ? state.CachedAssessment : null;
        }
    }

    /// <summary>
    /// Evaluates <paramref name="vessels"/> at <paramref name="now"/>, reusing
    /// per-vessel cached assessments when thresholds have not been exceeded,
    /// advancing Schmitt-trigger dwell hysteresis, and pruning silent vessels
    /// past <see cref="LiveUkcOptions.RememberFor"/>.
    /// </summary>
    /// <remarks>
    /// This method is synchronous and CPU-bound; <paramref name="cancellationToken"/>
    /// enables cooperative cancellation across vessels and corridor sampling.
    /// </remarks>
    /// <param name="now">Current evaluation timestamp.</param>
    /// <param name="vessels">Current vessel snapshots to evaluate.</param>
    /// <param name="cancellationToken">Token for cooperative cancellation.</param>
    /// <returns>
    /// The un-debounced <see cref="LiveUkcAssessment"/> for each vessel in
    /// <paramref name="vessels"/> that has a positive draught (in input order).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="vessels"/> or any element is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Any vessel has a null or whitespace <see cref="LiveUkcVessel.Id"/>.</exception>
    public IReadOnlyList<LiveUkcAssessment> Update(
        DateTimeOffset now,
        IReadOnlyList<LiveUkcVessel> vessels,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(vessels);

        var structuralChange = false;
        var batchAssessments = new List<LiveUkcAssessment>(vessels.Count);

        lock (_gate)
        {
            var evaluator = _evaluator;
            var options = _options;
            var version = _version;

            _seenVessels.Clear();

            for (var i = 0; i < vessels.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var vessel = vessels[i];
                ArgumentNullException.ThrowIfNull(vessel, nameof(vessels));
                ArgumentException.ThrowIfNullOrWhiteSpace(vessel.Id, nameof(vessels));

                if (!_seenVessels.Add(vessel.Id))
                {
                    continue;
                }

                if (!_vessels.TryGetValue(vessel.Id, out var state))
                {
                    state = new VesselState();
                    _vessels[vessel.Id] = state;
                }

                var isOutOfOrder = state.HasReport && vessel.ReportedAt < state.LastReportedAt;
                state.LastHeardAt = now;
                if (isOutOfOrder)
                {
                    if (state.CachedAssessment is { } existing)
                    {
                        batchAssessments.Add(existing);
                    }

                    continue;
                }

                var isNewReport = !state.HasReport || vessel.ReportedAt > state.LastReportedAt;
                var isGap = state.HasReport && isNewReport && (vessel.ReportedAt - state.LastReportedAt) > options.MaximumGap;
                if (isNewReport)
                {
                    state.LastReportedAt = vessel.ReportedAt;
                    state.HasReport = true;
                }

                LiveUkcAssessment? assessment;
                if (vessel.Draft is not { } draft || !double.IsFinite(draft.TotalMetres) || draft.TotalMetres <= 0)
                {
                    state.CachedAssessment = null;
                    state.CachedVessel = null;
                    assessment = null;
                }
                else if (CanReuseCache(state, vessel, now, version, options))
                {
                    assessment = state.CachedAssessment!;
                }
                else
                {
                    assessment = evaluator.Evaluate(vessel, now, cancellationToken);
                    state.CachedAssessment = assessment;
                    state.CachedVessel = vessel;
                    state.CachedAt = now;
                    state.CachedVersion = version;
                }

                if (assessment is not null)
                {
                    batchAssessments.Add(assessment);
                }

                _candidateScratch.Clear();
                if (assessment is not null)
                {
                    for (var f = 0; f < assessment.Findings.Count; f++)
                    {
                        var finding = assessment.Findings[f];
                        // Findings are already ordered worst-first, so the first per kind is the worst.
                        _candidateScratch.TryAdd(finding.Kind, finding);
                    }
                }

                ReconcileVesselLocked(
                    now,
                    vessel,
                    state,
                    options,
                    isNewReport,
                    isGap,
                    _candidateScratch,
                    ref structuralChange);
            }

            PruneForgottenVesselsLocked(now, options, ref structuralChange);

            _assessments = BuildAssessmentSnapshotLocked();
            _currentAlerts = BuildAlertSnapshotLocked();
        }

        if (structuralChange)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return batchAssessments;
    }

    /// <summary>Marks an active alert as acknowledged.</summary>
    /// <param name="key">Deterministic alert key.</param>
    /// <param name="now">Timestamp of acknowledgement.</param>
    /// <returns>
    /// <see langword="true"/> if an active, previously unacknowledged alert
    /// matching <paramref name="key"/> was acknowledged; otherwise <see langword="false"/>.
    /// </returns>
    public bool Acknowledge(LiveUkcAlertKey key, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_vessels.TryGetValue(key.VesselId, out var state)
                || !state.Alerts.TryGetValue(key.Kind, out var entry)
                || !entry.IsActive
                || entry.AcknowledgedAt.HasValue)
            {
                return false;
            }

            entry.AcknowledgedAt = now;
            entry.UpdatedAt = now;
            entry.RebuildAlert();
            _currentAlerts = BuildAlertSnapshotLocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Marks an active alert as acknowledged by vessel identifier and finding kind.</summary>
    /// <param name="vesselId">Identifier of the vessel.</param>
    /// <param name="kind">Kind of alert to acknowledge.</param>
    /// <param name="now">Timestamp of acknowledgement.</param>
    /// <returns>
    /// <see langword="true"/> if an active, previously unacknowledged alert was
    /// acknowledged; otherwise <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="vesselId"/> is <see langword="null"/>.</exception>
    public bool Acknowledge(string vesselId, LiveUkcFindingKind kind, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(vesselId);
        return Acknowledge(new LiveUkcAlertKey(vesselId, kind), now);
    }

    /// <summary>Forgets a vessel and drops its cached assessment and active or pending alerts immediately.</summary>
    /// <param name="vesselId">Identifier of the vessel to remove.</param>
    /// <exception cref="ArgumentNullException"><paramref name="vesselId"/> is <see langword="null"/>.</exception>
    public void Remove(string vesselId)
    {
        ArgumentNullException.ThrowIfNull(vesselId);
        var changed = false;

        lock (_gate)
        {
            if (_vessels.Remove(vesselId, out var state))
            {
                foreach (var entry in state.Alerts.Values)
                {
                    if (entry.IsActive)
                    {
                        changed = true;
                        break;
                    }
                }

                _assessments = BuildAssessmentSnapshotLocked();
                if (changed)
                {
                    _currentAlerts = BuildAlertSnapshotLocked();
                }
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Forgets all tracked vessels and clears all cached assessments and active or pending alerts.</summary>
    public void Clear()
    {
        var changed = false;
        lock (_gate)
        {
            changed = _currentAlerts.Count > 0;
            _vessels.Clear();
            _assessments = [];
            _currentAlerts = [];
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private static bool CanReuseCache(
        VesselState state,
        LiveUkcVessel vessel,
        DateTimeOffset now,
        long version,
        LiveUkcOptions options)
    {
        if (state.CachedAssessment is null
            || state.CachedVessel is not { } prev
            || state.CachedVersion != version)
        {
            return false;
        }

        if ((now - state.CachedAt) >= options.WaterLevelRefreshInterval)
        {
            return false;
        }

        if (prev.Draft != vessel.Draft
            || prev.Squat != vessel.Squat
            || prev.SquatEstimate != vessel.SquatEstimate
            || prev.RequiredUkc != vessel.RequiredUkc
            || prev.SafetyContour != vessel.SafetyContour
            || prev.Beam != vessel.Beam
            || prev.BowOffset != vessel.BowOffset
            || prev.Length != vessel.Length)
        {
            return false;
        }

        if (Math.Abs(prev.TurnRateDegreesPerMinute - vessel.TurnRateDegreesPerMinute) > TurnRateCacheToleranceDegPerMin)
        {
            return false;
        }

        var minSpeed = options.MinimumSpeed.TotalMetresPerSecond;
        var prevMoving = (prev.SpeedOverGround?.TotalMetresPerSecond ?? 0) >= minSpeed;
        var currMoving = (vessel.SpeedOverGround?.TotalMetresPerSecond ?? 0) >= minSpeed;
        if (prevMoving != currMoving)
        {
            return false;
        }

        if (prev.SpeedOverGround.HasValue != vessel.SpeedOverGround.HasValue)
        {
            return false;
        }

        if (prev.SpeedOverGround is { } prevSog
            && vessel.SpeedOverGround is { } currSog
            && Math.Abs(prevSog.TotalKnots - currSog.TotalKnots) > options.SpeedChangeThreshold.TotalKnots)
        {
            return false;
        }

        var prevDir = prev.CourseOverGround ?? prev.Heading;
        var currDir = vessel.CourseOverGround ?? vessel.Heading;
        if (prevDir.HasValue != currDir.HasValue)
        {
            return false;
        }

        var courseThreshold = options.CourseChangeThreshold.TotalDegrees;
        if (prevDir is { } pd && currDir is { } cd && AngularDifferenceDegrees(pd, cd) > courseThreshold)
        {
            return false;
        }

        if (vessel.BowOffset.TotalMetres > 0)
        {
            if (prev.Heading.HasValue != vessel.Heading.HasValue)
            {
                return false;
            }

            if (prev.Heading is { } ph && vessel.Heading is { } ch && AngularDifferenceDegrees(ph, ch) > courseThreshold)
            {
                return false;
            }
        }

        var movedMeters = Wgs84Geodesy.GeodesicDistanceMetres(prev.Position, vessel.Position);
        return movedMeters <= options.MovementThreshold.TotalMetres;
    }

    private static double AngularDifferenceDegrees(Angle a, Angle b)
    {
        var diff = Math.IEEERemainder(b.TotalDegrees - a.TotalDegrees, 360.0);
        return Math.Abs(diff);
    }

    private static void ReconcileVesselLocked(
        DateTimeOffset now,
        LiveUkcVessel vessel,
        VesselState state,
        LiveUkcOptions options,
        bool isNewReport,
        bool isGap,
        Dictionary<LiveUkcFindingKind, LiveUkcFinding> candidates,
        ref bool structuralChange)
    {
        foreach (var (kind, candidate) in candidates)
        {
            if (!state.Alerts.TryGetValue(kind, out var entry))
            {
                entry = new AlertEntry(new LiveUkcAlertKey(vessel.Id, kind), vessel.ReportedAt, vessel.ReportedAt);
                entry.Apply(candidate, now);
                if (options.DwellToRaise == TimeSpan.Zero)
                {
                    entry.IsActive = true;
                    entry.RaisedAt = now;
                    entry.RebuildAlert();
                    structuralChange = true;
                }

                state.Alerts[kind] = entry;
            }
            else
            {
                entry.ClearSince = null;
                if (!entry.IsActive)
                {
                    if (isGap)
                    {
                        entry.EnteredAt = vessel.ReportedAt;
                        entry.PendingSince = vessel.ReportedAt;
                    }

                    entry.Apply(candidate, now);
                    if (!isGap && isNewReport && (vessel.ReportedAt - entry.PendingSince) >= options.DwellToRaise)
                    {
                        entry.IsActive = true;
                        entry.RaisedAt = now;
                        entry.RebuildAlert();
                        structuralChange = true;
                    }
                }
                else
                {
                    var escalated = candidate.Severity > entry.Severity;
                    var severityChanged = candidate.Severity != entry.Severity;
                    if (escalated)
                    {
                        entry.AcknowledgedAt = null;
                    }

                    entry.Apply(candidate, now);
                    entry.RebuildAlert();
                    if (severityChanged)
                    {
                        structuralChange = true;
                    }
                }
            }
        }

        if (state.Alerts.Count == 0)
        {
            return;
        }

        List<LiveUkcFindingKind>? toRemove = null;
        foreach (var (kind, entry) in state.Alerts)
        {
            if (candidates.ContainsKey(kind))
            {
                continue;
            }

            if (!entry.IsActive)
            {
                (toRemove ??= []).Add(kind);
                continue;
            }

            entry.ClearSince ??= now;
            if ((now - entry.ClearSince.Value) >= options.DwellToClear)
            {
                (toRemove ??= []).Add(kind);
                structuralChange = true;
            }
        }

        if (toRemove is not null)
        {
            for (var i = 0; i < toRemove.Count; i++)
            {
                state.Alerts.Remove(toRemove[i]);
            }
        }
    }

    private void PruneForgottenVesselsLocked(
        DateTimeOffset now,
        LiveUkcOptions options,
        ref bool structuralChange)
    {
        if (_vessels.Count == _seenVessels.Count)
        {
            return;
        }

        List<string>? forgotten = null;
        foreach (var (id, state) in _vessels)
        {
            if (_seenVessels.Contains(id))
            {
                continue;
            }

            if ((now - state.LastHeardAt) > options.RememberFor)
            {
                foreach (var entry in state.Alerts.Values)
                {
                    if (entry.IsActive)
                    {
                        structuralChange = true;
                        break;
                    }
                }

                (forgotten ??= []).Add(id);
            }
        }

        if (forgotten is not null)
        {
            for (var i = 0; i < forgotten.Count; i++)
            {
                _vessels.Remove(forgotten[i]);
            }
        }
    }

    private IReadOnlyList<LiveUkcAssessment> BuildAssessmentSnapshotLocked()
    {
        List<LiveUkcAssessment>? list = null;
        foreach (var state in _vessels.Values)
        {
            if (state.CachedAssessment is { } assessment)
            {
                (list ??= []).Add(assessment);
            }
        }

        if (list is null)
        {
            return [];
        }

        list.Sort((a, b) => string.CompareOrdinal(a.VesselId, b.VesselId));
        return list;
    }

    private IReadOnlyList<LiveUkcAlert> BuildAlertSnapshotLocked()
    {
        List<LiveUkcAlert>? active = null;
        foreach (var state in _vessels.Values)
        {
            if (state.Alerts.Count == 0)
            {
                continue;
            }

            foreach (var entry in state.Alerts.Values)
            {
                if (entry.IsActive && entry.Alert is { } alert)
                {
                    (active ??= []).Add(alert);
                }
            }
        }

        if (active is null)
        {
            return [];
        }

        active.Sort(CompareAlerts);
        return active;
    }

    private static int CompareAlerts(LiveUkcAlert a, LiveUkcAlert b)
    {
        var severity = b.Severity.CompareTo(a.Severity);
        if (severity != 0)
        {
            return severity;
        }

        var ack = a.IsAcknowledged.CompareTo(b.IsAcknowledged);
        if (ack != 0)
        {
            return ack;
        }

        var raised = a.RaisedAt.CompareTo(b.RaisedAt);
        if (raised != 0)
        {
            return raised;
        }

        var vessel = string.CompareOrdinal(a.VesselId, b.VesselId);
        return vessel != 0 ? vessel : a.Kind.CompareTo(b.Kind);
    }

    private sealed class VesselState
    {
        public Dictionary<LiveUkcFindingKind, AlertEntry> Alerts { get; } = [];

        public DateTimeOffset LastHeardAt { get; set; }

        public DateTimeOffset LastReportedAt { get; set; }

        public bool HasReport { get; set; }

        public LiveUkcAssessment? CachedAssessment { get; set; }

        public LiveUkcVessel? CachedVessel { get; set; }

        public DateTimeOffset CachedAt { get; set; }

        public long CachedVersion { get; set; }
    }

    private sealed class AlertEntry(LiveUkcAlertKey key, DateTimeOffset enteredAt, DateTimeOffset pendingSince)
    {
        public LiveUkcAlertKey Key { get; } = key;

        public DateTimeOffset EnteredAt { get; set; } = enteredAt;

        public DateTimeOffset PendingSince { get; set; } = pendingSince;

        public DateTimeOffset RaisedAt { get; set; }

        public DateTimeOffset UpdatedAt { get; set; }

        public DateTimeOffset? ClearSince { get; set; }

        public DateTimeOffset? AcknowledgedAt { get; set; }

        public bool IsActive { get; set; }

        public LiveUkcSeverity Severity { get; private set; }

        public LiveUkcFinding? Finding { get; private set; }

        public LiveUkcAlert? Alert { get; private set; }

        public void Apply(LiveUkcFinding finding, DateTimeOffset now)
        {
            Finding = finding;
            Severity = finding.Severity;
            UpdatedAt = now;
        }

        public void RebuildAlert()
        {
            if (Finding is null)
            {
                return;
            }

            Alert = new LiveUkcAlert
            {
                AlertKey = Key,
                VesselId = Key.VesselId,
                Kind = Key.Kind,
                Severity = Severity,
                Finding = Finding,
                EnteredAt = EnteredAt,
                RaisedAt = RaisedAt,
                UpdatedAt = UpdatedAt,
                AcknowledgedAt = AcknowledgedAt,
            };
        }
    }
}
