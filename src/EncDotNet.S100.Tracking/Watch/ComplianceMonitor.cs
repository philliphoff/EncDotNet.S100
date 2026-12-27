using System.Globalization;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// Thread-safe, stateful monitor that evaluates vessels against a spatially
/// indexed <see cref="ComplianceZoneSet"/> with COLREGs Rule 10 awareness,
/// vessel applicability filtering, Schmitt-trigger dwell hysteresis, and
/// optional <see cref="TrafficLog"/> recording.
/// </summary>
/// <remarks>
/// <para>
/// Each <see cref="Update"/> queries <see cref="ComplianceZoneSet.At(DataModel.GeoPosition, DateTimeOffset)"/>
/// for every vessel, filters zones by <see cref="ComplianceZone.Applicability"/>,
/// and evaluates enabled rule families: TSS lanes (skipping omnidirectional parts,
/// respecting legal 90° ± tolerance crossings and service-craft / COLREGs Rule 10
/// exemptions), separation zones, charted and preset speed limits, prohibited and
/// state-gated restrictions (anchoring/stopping, fishing/trawling, opt-in
/// <c>restriction=8</c>, dimension limits), and S-124 navigational warnings.
/// </para>
/// <para>
/// Violations are raised only after persisting across position reports for
/// <see cref="ComplianceOptions.DwellToRaise"/> (silent gaps longer than
/// <see cref="ComplianceOptions.MaximumGap"/> reset pending dwell rather than
/// false-triggering) and clear after remaining non-violating for
/// <see cref="ComplianceOptions.DwellToClear"/> or after a vessel goes unheard
/// beyond <see cref="ComplianceOptions.RememberFor"/>.
/// </para>
/// <para>
/// All public members are thread-safe. <see cref="Changed"/> and
/// <see cref="TrafficLog"/> entries are emitted on the calling thread outside
/// the internal lock.
/// </para>
/// </remarks>
public sealed class ComplianceMonitor
{
    private readonly Lock _gate = new();
    private readonly Dictionary<TargetId, VesselTrack> _vessels = [];
    private readonly HashSet<TargetId> _seenVessels = [];
    private readonly Dictionary<ComplianceViolationKey, CandidateViolation> _candidateScratch = [];
    private ComplianceZoneSet _zones;
    private WatchAreaSet _areas;
    private ComplianceOptions _options;
    private TrafficLog? _log;
    private IReadOnlyList<ComplianceViolation> _current = [];

    /// <summary>Creates a compliance monitor.</summary>
    /// <param name="zones">Compliance zones to evaluate; defaults to <see cref="ComplianceZoneSet.Empty"/>.</param>
    /// <param name="areas">Optional watch areas used to attach <see cref="WatchLocation"/> context; defaults to <see cref="WatchAreaSet.Empty"/>.</param>
    /// <param name="options">Optional evaluation and hysteresis settings; defaults to <see cref="ComplianceOptions.Default"/>.</param>
    /// <param name="log">Optional traffic log for recording compliance enter, clear, and acknowledge events.</param>
    public ComplianceMonitor(
        ComplianceZoneSet? zones = null,
        WatchAreaSet? areas = null,
        ComplianceOptions? options = null,
        TrafficLog? log = null)
    {
        _zones = zones ?? ComplianceZoneSet.Empty;
        _areas = areas ?? WatchAreaSet.Empty;
        _options = options ?? ComplianceOptions.Default;
        _log = log;
    }

    /// <summary>
    /// Raised on the calling thread outside the internal lock whenever the active
    /// violation set changes (a violation is raised, cleared, acknowledged, or
    /// changes severity).
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>Active compliance zones. Replacing the set takes effect on the next <see cref="Update"/>.</summary>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public ComplianceZoneSet Zones
    {
        get
        {
            lock (_gate)
            {
                return _zones;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            lock (_gate)
            {
                _zones = value;
            }
        }
    }

    /// <summary>Optional watch areas used to enrich violations with <see cref="WatchLocation"/>.</summary>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public WatchAreaSet Areas
    {
        get
        {
            lock (_gate)
            {
                return _areas;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            lock (_gate)
            {
                _areas = value;
            }
        }
    }

    /// <summary>Compliance rule and hysteresis options. Replacing them takes effect on the next <see cref="Update"/>.</summary>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public ComplianceOptions Options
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
            lock (_gate)
            {
                _options = value;
            }
        }
    }

    /// <summary>Optional <see cref="TrafficLog"/> where compliance lifecycle events are recorded.</summary>
    public TrafficLog? Log
    {
        get
        {
            lock (_gate)
            {
                return _log;
            }
        }

        set
        {
            lock (_gate)
            {
                _log = value;
            }
        }
    }

    /// <summary>Immutable snapshot of currently active violations from the last <see cref="Update"/>.</summary>
    public IReadOnlyList<ComplianceViolation> Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <summary>
    /// Evaluates <paramref name="vessels"/> at <paramref name="now"/>, advancing
    /// dwell hysteresis, updating active violations, and clearing resolved or
    /// expired ones.
    /// </summary>
    /// <param name="now">Current evaluation timestamp.</param>
    /// <param name="vessels">Current vessel reports to evaluate.</param>
    /// <returns>The currently active <see cref="ComplianceViolation"/> snapshot, sorted by severity and raise time.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="vessels"/> or any element is <see langword="null"/>.</exception>
    public IReadOnlyList<ComplianceViolation> Update(DateTimeOffset now, IReadOnlyList<ComplianceVessel> vessels)
    {
        ArgumentNullException.ThrowIfNull(vessels);

        TrafficLog? log;
        List<LogEvent>? logEvents = null;
        var structuralChange = false;
        IReadOnlyList<ComplianceViolation> snapshot;

        lock (_gate)
        {
            var zones = _zones;
            var areas = _areas;
            var options = _options;
            log = _log;

            _seenVessels.Clear();

            for (var i = 0; i < vessels.Count; i++)
            {
                var vessel = vessels[i];
                ArgumentNullException.ThrowIfNull(vessel, nameof(vessels));

                if (!_seenVessels.Add(vessel.Id))
                {
                    continue;
                }

                if (!_vessels.TryGetValue(vessel.Id, out var track))
                {
                    track = new VesselTrack();
                    _vessels[vessel.Id] = track;
                }

                var isOutOfOrder = track.HasReport && vessel.ReportedAt < track.LastReportedAt;
                track.LastHeardAt = now;
                if (isOutOfOrder)
                {
                    continue;
                }

                var isNewReport = !track.HasReport || vessel.ReportedAt > track.LastReportedAt;
                var isGap = track.HasReport && isNewReport && (vessel.ReportedAt - track.LastReportedAt) > options.MaximumGap;
                if (isNewReport)
                {
                    track.LastReportedAt = vessel.ReportedAt;
                    track.HasReport = true;
                }

                _candidateScratch.Clear();
                if (zones.Count > 0 && options.EnabledRules != ComplianceRuleKind.None)
                {
                    var activeZones = zones.At(vessel.Position, now);
                    for (var z = 0; z < activeZones.Count; z++)
                    {
                        var zone = activeZones[z];
                        if (!MatchesApplicability(zone.Applicability, vessel))
                        {
                            continue;
                        }

                        EvaluateZone(zone, vessel, options, _candidateScratch);
                    }
                }

                WatchLocation? location = null;
                if (_candidateScratch.Count > 0 && areas.Areas.Count > 0)
                {
                    var located = areas.Locate(vessel.Position);
                    if (located.Count > 0)
                    {
                        location = located[0];
                    }
                }

                ReconcileVesselLocked(
                    now,
                    vessel,
                    track,
                    options,
                    isNewReport,
                    isGap,
                    location,
                    _candidateScratch,
                    ref logEvents,
                    ref structuralChange);
            }

            ProcessMissingVesselsLocked(now, zones, options, ref logEvents, ref structuralChange);

            snapshot = BuildCurrentSnapshotLocked();
            _current = snapshot;
        }

        if (log is not null && logEvents is not null)
        {
            foreach (var ev in logEvents)
            {
                log.RecordCompliance(ev.Kind, ev.Violation, ev.Time);
            }
        }

        if (structuralChange)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return snapshot;
    }

    /// <summary>
    /// Marks an active violation as acknowledged and records a
    /// <see cref="TrafficLogEntryKind.ComplianceAcknowledged"/> entry when
    /// <see cref="Log"/> is attached.
    /// </summary>
    /// <param name="key">The deterministic violation key.</param>
    /// <param name="now">Timestamp of acknowledgement.</param>
    /// <returns>
    /// <see langword="true"/> if an active, previously unacknowledged violation
    /// matching <paramref name="key"/> was acknowledged; otherwise <see langword="false"/>.
    /// </returns>
    public bool Acknowledge(ComplianceViolationKey key, DateTimeOffset now)
    {
        TrafficLog? log;
        ComplianceViolation? acknowledged = null;

        lock (_gate)
        {
            log = _log;
            if (!_vessels.TryGetValue(key.VesselId, out var track)
                || !track.Violations.TryGetValue(key, out var entry)
                || !entry.IsActive
                || entry.AcknowledgedAt.HasValue)
            {
                return false;
            }

            entry.AcknowledgedAt = now;
            entry.UpdatedAt = now;
            entry.RebuildViolation();
            acknowledged = entry.Violation;
            _current = BuildCurrentSnapshotLocked();
        }

        if (log is not null && acknowledged is not null)
        {
            log.RecordCompliance(TrafficLogEntryKind.ComplianceAcknowledged, acknowledged, now);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Forgets a vessel and drops its pending and active violations immediately.</summary>
    /// <param name="vesselId">The vessel to remove.</param>
    public void Remove(TargetId vesselId)
    {
        var changed = false;
        lock (_gate)
        {
            if (_vessels.Remove(vesselId, out var track))
            {
                foreach (var entry in track.Violations.Values)
                {
                    if (entry.IsActive)
                    {
                        changed = true;
                        break;
                    }
                }

                if (changed)
                {
                    _current = BuildCurrentSnapshotLocked();
                }
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Forgets all tracked vessels and clears all pending and active violations.</summary>
    public void Clear()
    {
        var changed = false;
        lock (_gate)
        {
            changed = _current.Count > 0;
            _vessels.Clear();
            _current = [];
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private static void ReconcileVesselLocked(
        DateTimeOffset now,
        ComplianceVessel vessel,
        VesselTrack track,
        ComplianceOptions options,
        bool isNewReport,
        bool isGap,
        WatchLocation? location,
        Dictionary<ComplianceViolationKey, CandidateViolation> candidates,
        ref List<LogEvent>? logEvents,
        ref bool structuralChange)
    {
        foreach (var (key, candidate) in candidates)
        {
            if (!track.Violations.TryGetValue(key, out var entry))
            {
                entry = new ViolationEntry(key, vessel.ReportedAt, vessel.ReportedAt);
                entry.Apply(vessel, candidate, location, now);
                if (options.DwellToRaise == TimeSpan.Zero)
                {
                    entry.IsActive = true;
                    entry.RaisedAt = now;
                    var raised = entry.RebuildViolation();
                    if (raised is not null)
                    {
                        (logEvents ??= []).Add(new LogEvent(TrafficLogEntryKind.ComplianceEntered, raised, now));
                    }

                    structuralChange = true;
                }

                track.Violations[key] = entry;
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

                    entry.Apply(vessel, candidate, location, now);
                    if (!isGap && isNewReport && (vessel.ReportedAt - entry.PendingSince) >= options.DwellToRaise)
                    {
                        entry.IsActive = true;
                        entry.RaisedAt = now;
                        var raised = entry.RebuildViolation();
                        if (raised is not null)
                        {
                            (logEvents ??= []).Add(new LogEvent(TrafficLogEntryKind.ComplianceEntered, raised, now));
                        }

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

                    entry.Apply(vessel, candidate, location, now);
                    entry.RebuildViolation();
                    if (severityChanged)
                    {
                        structuralChange = true;
                    }
                }
            }
        }

        if (track.Violations.Count == 0)
        {
            return;
        }

        List<ComplianceViolationKey>? toRemove = null;
        foreach (var (key, entry) in track.Violations)
        {
            if (candidates.ContainsKey(key))
            {
                continue;
            }

            if (!entry.IsActive)
            {
                (toRemove ??= []).Add(key);
                continue;
            }

            entry.ClearSince ??= now;
            if ((now - entry.ClearSince.Value) >= options.DwellToClear)
            {
                (toRemove ??= []).Add(key);
                if (entry.Violation is { } cleared)
                {
                    (logEvents ??= []).Add(new LogEvent(TrafficLogEntryKind.ComplianceCleared, cleared, now));
                }

                structuralChange = true;
            }
        }

        if (toRemove is not null)
        {
            foreach (var key in toRemove)
            {
                track.Violations.Remove(key);
            }
        }
    }

    private void ProcessMissingVesselsLocked(
        DateTimeOffset now,
        ComplianceZoneSet zones,
        ComplianceOptions options,
        ref List<LogEvent>? logEvents,
        ref bool structuralChange)
    {
        if (_vessels.Count == _seenVessels.Count)
        {
            return;
        }

        List<TargetId>? forgotten = null;
        foreach (var (id, track) in _vessels)
        {
            if (_seenVessels.Contains(id))
            {
                continue;
            }

            if ((now - track.LastHeardAt) > options.RememberFor)
            {
                foreach (var entry in track.Violations.Values)
                {
                    if (entry.IsActive && entry.Violation is { } cleared)
                    {
                        (logEvents ??= []).Add(new LogEvent(TrafficLogEntryKind.ComplianceCleared, cleared, now));
                        structuralChange = true;
                    }
                }

                (forgotten ??= []).Add(id);
                continue;
            }

            if (track.Violations.Count == 0)
            {
                continue;
            }

            // If a silent vessel's zone was removed, expired temporally, or its rule was disabled,
            // allow the active violation to clear with DwellToClear.
            List<ComplianceViolationKey>? clearedKeys = null;
            foreach (var (key, entry) in track.Violations)
            {
                var zoneStillValid = options.EnabledRules.HasFlag(key.Rule)
                    && zones.Find(key.ZoneId) is { } zone
                    && zone.IsInForceAt(now);

                if (zoneStillValid)
                {
                    continue;
                }

                if (!entry.IsActive)
                {
                    (clearedKeys ??= []).Add(key);
                    continue;
                }

                entry.ClearSince ??= now;
                if ((now - entry.ClearSince.Value) >= options.DwellToClear)
                {
                    (clearedKeys ??= []).Add(key);
                    if (entry.Violation is { } cleared)
                    {
                        (logEvents ??= []).Add(new LogEvent(TrafficLogEntryKind.ComplianceCleared, cleared, now));
                    }

                    structuralChange = true;
                }
            }

            if (clearedKeys is not null)
            {
                foreach (var key in clearedKeys)
                {
                    track.Violations.Remove(key);
                }
            }
        }

        if (forgotten is not null)
        {
            foreach (var id in forgotten)
            {
                _vessels.Remove(id);
            }
        }
    }

    private IReadOnlyList<ComplianceViolation> BuildCurrentSnapshotLocked()
    {
        List<ComplianceViolation>? active = null;
        foreach (var track in _vessels.Values)
        {
            if (track.Violations.Count == 0)
            {
                continue;
            }

            foreach (var entry in track.Violations.Values)
            {
                if (entry.IsActive && entry.Violation is { } violation)
                {
                    (active ??= []).Add(violation);
                }
            }
        }

        if (active is null)
        {
            return [];
        }

        active.Sort(CompareViolations);
        return active;
    }

    private static int CompareViolations(ComplianceViolation a, ComplianceViolation b)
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

        var vessel = a.VesselId.CompareTo(b.VesselId);
        if (vessel != 0)
        {
            return vessel;
        }

        var zone = string.CompareOrdinal(a.ZoneId, b.ZoneId);
        return zone != 0 ? zone : a.Rule.CompareTo(b.Rule);
    }

    // ── Rule evaluation ──────────────────────────────────────────────

    private static void EvaluateZone(
        ComplianceZone zone,
        ComplianceVessel vessel,
        ComplianceOptions options,
        Dictionary<ComplianceViolationKey, CandidateViolation> candidates)
    {
        var enabled = options.EnabledRules;

        switch (zone.Kind)
        {
            case ComplianceZoneKind.TssLane:
                EvaluateTssLane(zone, vessel, options, candidates);
                break;

            case ComplianceZoneKind.SeparationZone:
                EvaluateSeparationZone(zone, vessel, options, candidates);
                break;

            case ComplianceZoneKind.NavigationalWarning:
                EvaluateNavigationalWarning(zone, vessel, options, candidates);
                break;
        }

        if (enabled.HasFlag(ComplianceRuleKind.SpeedLimit))
        {
            EvaluateSpeedLimit(zone, vessel, options, candidates);
        }

        if (enabled.HasFlag(ComplianceRuleKind.DimensionLimit))
        {
            EvaluateDimensionLimits(zone, vessel, candidates);
        }

        EvaluateRestrictions(zone, vessel, options, candidates);
    }

    private static void EvaluateTssLane(
        ComplianceZone zone,
        ComplianceVessel vessel,
        ComplianceOptions options,
        Dictionary<ComplianceViolationKey, CandidateViolation> candidates)
    {
        if (zone.IsOmnidirectional || zone.Orientation is not { } expectedOrientation)
        {
            return;
        }

        var checkWrongWay = options.EnabledRules.HasFlag(ComplianceRuleKind.TssWrongWay);
        var checkOblique = options.EnabledRules.HasFlag(ComplianceRuleKind.TssObliqueCrossing);
        if (!checkWrongWay && !checkOblique)
        {
            return;
        }

        if (vessel.SpeedOverGround is not { } sog || sog < options.TssMinimumSpeed)
        {
            return;
        }

        if (options.ExemptServiceCraft && IsServiceCraft(vessel.ShipType))
        {
            return;
        }

        if (options.ExemptColregsRule10Statuses && IsTssLaneExemptStatus(vessel.NavigationStatus))
        {
            return;
        }

        var observedRaw = vessel.Heading ?? vessel.CourseOverGround;
        if (observedRaw is not { } observedCourse)
        {
            return;
        }

        var expected = expectedOrientation.Normalized();
        var actual = observedCourse.Normalized();
        var deviationDeg = Math.Abs(TargetKinematics.ShortestSignedAngleDegrees(expected.TotalDegrees, actual.TotalDegrees));

        // Legal COLREGs Rule 10(c) right-angle crossing band NEVER fires.
        if (Math.Abs(deviationDeg - 90.0) <= options.TssCrossingToleranceDegrees)
        {
            return;
        }

        var zoneLabel = ZoneLabel(zone);
        if (deviationDeg >= options.TssWrongWayMinDegrees)
        {
            if (checkWrongWay)
            {
                var key = new ComplianceViolationKey(vessel.Id, zone.Id, ComplianceRuleKind.TssWrongWay);
                candidates[key] = new CandidateViolation
                {
                    Zone = zone,
                    Rule = ComplianceRuleKind.TssWrongWay,
                    Severity = ComplianceSeverity.Critical,
                    ObservedCourse = actual,
                    ExpectedOrientation = expected,
                    CourseDeviation = Angle.FromDegrees(deviationDeg),
                    Summary = string.Format(
                        CultureInfo.InvariantCulture,
                        "Proceeding against traffic in {0} ({1:0}° vs lane {2:0}°, deviation {3:0}°)",
                        zoneLabel,
                        actual.TotalDegrees,
                        expected.TotalDegrees,
                        deviationDeg),
                };
            }

            return;
        }

        if (deviationDeg > options.TssLaneFollowToleranceDegrees && checkOblique)
        {
            var key = new ComplianceViolationKey(vessel.Id, zone.Id, ComplianceRuleKind.TssObliqueCrossing);
            candidates[key] = new CandidateViolation
            {
                Zone = zone,
                Rule = ComplianceRuleKind.TssObliqueCrossing,
                Severity = ComplianceSeverity.Caution,
                ObservedCourse = actual,
                ExpectedOrientation = expected,
                CourseDeviation = Angle.FromDegrees(deviationDeg),
                Summary = string.Format(
                    CultureInfo.InvariantCulture,
                    "Oblique crossing in {0} ({1:0}° vs lane {2:0}°, deviation {3:0}°)",
                    zoneLabel,
                    actual.TotalDegrees,
                    expected.TotalDegrees,
                    deviationDeg),
            };
        }
    }

    private static void EvaluateSeparationZone(
        ComplianceZone zone,
        ComplianceVessel vessel,
        ComplianceOptions options,
        Dictionary<ComplianceViolationKey, CandidateViolation> candidates)
    {
        if (!options.EnabledRules.HasFlag(ComplianceRuleKind.SeparationZoneIncursion))
        {
            return;
        }

        if (options.ExemptServiceCraft && IsServiceCraft(vessel.ShipType))
        {
            return;
        }

        if (options.ExemptColregsRule10Statuses && IsSeparationZoneExemptStatus(vessel.NavigationStatus))
        {
            return;
        }

        var key = new ComplianceViolationKey(vessel.Id, zone.Id, ComplianceRuleKind.SeparationZoneIncursion);
        candidates[key] = new CandidateViolation
        {
            Zone = zone,
            Rule = ComplianceRuleKind.SeparationZoneIncursion,
            Severity = ComplianceSeverity.Warning,
            Summary = $"Entered traffic separation zone {ZoneLabel(zone)}",
        };
    }

    private static void EvaluateSpeedLimit(
        ComplianceZone zone,
        ComplianceVessel vessel,
        ComplianceOptions options,
        Dictionary<ComplianceViolationKey, CandidateViolation> candidates)
    {
        if (vessel.SpeedOverGround is not { } sog)
        {
            return;
        }

        var limit = ResolveApplicableSpeedLimit(zone, vessel, options);
        if (limit is not { } maxSpeed)
        {
            return;
        }

        var allowedMps = maxSpeed.TotalMetresPerSecond + options.SpeedLimitMargin.TotalMetresPerSecond;
        if (sog.TotalMetresPerSecond <= allowedMps)
        {
            return;
        }

        var key = new ComplianceViolationKey(vessel.Id, zone.Id, ComplianceRuleKind.SpeedLimit);
        candidates[key] = new CandidateViolation
        {
            Zone = zone,
            Rule = ComplianceRuleKind.SpeedLimit,
            Severity = ComplianceSeverity.Warning,
            ObservedSpeed = sog,
            SpeedLimit = maxSpeed,
            Summary = string.Format(
                CultureInfo.InvariantCulture,
                "Speed {0:0.0} kn exceeds {1:0.0} kn limit in {2}",
                sog.TotalKnots,
                maxSpeed.TotalKnots,
                ZoneLabel(zone)),
        };
    }

    private static Speed? ResolveApplicableSpeedLimit(
        ComplianceZone zone,
        ComplianceVessel vessel,
        ComplianceOptions options)
    {
        if (zone.SpeedLimits.Count > 0)
        {
            Speed? tightest = null;
            for (var i = 0; i < zone.SpeedLimits.Count; i++)
            {
                var entry = zone.SpeedLimits[i];
                if (!MatchesSpeedLimitClass(entry.VesselClass, vessel.ShipType))
                {
                    continue;
                }

                if (tightest is null || entry.MaximumSpeed < tightest.Value)
                {
                    tightest = entry.MaximumSpeed;
                }
            }

            return tightest;
        }

        if (options.DefaultMpaSpeedLimit is { } preset && HasRestriction(zone, 27))
        {
            return preset;
        }

        return null;
    }

    private static bool MatchesSpeedLimitClass(string? vesselClass, int? shipType)
    {
        if (string.IsNullOrWhiteSpace(vesselClass)
            || vesselClass.Contains("all", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (shipType is not { } code)
        {
            return false;
        }

        if (vesselClass.Contains("tanker", StringComparison.OrdinalIgnoreCase))
        {
            return code is >= 80 and <= 89;
        }

        if (vesselClass.Contains("cargo", StringComparison.OrdinalIgnoreCase))
        {
            return code is >= 70 and <= 79;
        }

        if (vesselClass.Contains("passenger", StringComparison.OrdinalIgnoreCase))
        {
            return code is >= 60 and <= 69;
        }

        if (vesselClass.Contains("fishing", StringComparison.OrdinalIgnoreCase))
        {
            return code == 30;
        }

        if (vesselClass.Contains("pleasure", StringComparison.OrdinalIgnoreCase)
            || vesselClass.Contains("yacht", StringComparison.OrdinalIgnoreCase)
            || vesselClass.Contains("recreational", StringComparison.OrdinalIgnoreCase))
        {
            return code is 36 or 37;
        }

        if (vesselClass.Contains("high speed", StringComparison.OrdinalIgnoreCase)
            || vesselClass.Contains("hsc", StringComparison.OrdinalIgnoreCase))
        {
            return code is >= 40 and <= 49;
        }

        if (vesselClass.Contains("tug", StringComparison.OrdinalIgnoreCase)
            || vesselClass.Contains("tow", StringComparison.OrdinalIgnoreCase))
        {
            return code is 31 or 32 or 52;
        }

        // Unrecognized free-text class: apply conservatively when no specific ship-type rule excludes it.
        return true;
    }

    private static void EvaluateDimensionLimits(
        ComplianceZone zone,
        ComplianceVessel vessel,
        Dictionary<ComplianceViolationKey, CandidateViolation> candidates)
    {
        var draughtExceeded = zone.MaximumPermittedDraught is { } maxDraught
            && vessel.Draught is { } obsDraught
            && obsDraught > maxDraught;
        var lengthExceeded = zone.MaximumPermittedLength is { } maxLength
            && vessel.Length is { } obsLength
            && obsLength > maxLength;

        if (!draughtExceeded && !lengthExceeded)
        {
            return;
        }

        var zoneLabel = ZoneLabel(zone);
        string summary;
        if (draughtExceeded && lengthExceeded
            && vessel.Draught is { } dObs && zone.MaximumPermittedDraught is { } dMax
            && vessel.Length is { } lObs && zone.MaximumPermittedLength is { } lMax)
        {
            summary = string.Format(
                CultureInfo.InvariantCulture,
                "Draught {0:0.0} m (limit {1:0.0} m) and length {2:0.0} m (limit {3:0.0} m) exceeded in {4}",
                dObs.TotalMetres,
                dMax.TotalMetres,
                lObs.TotalMetres,
                lMax.TotalMetres,
                zoneLabel);
        }
        else if (draughtExceeded
            && vessel.Draught is { } dOnly && zone.MaximumPermittedDraught is { } dOnlyMax)
        {
            summary = string.Format(
                CultureInfo.InvariantCulture,
                "Draught {0:0.0} m exceeds {1:0.0} m limit in {2}",
                dOnly.TotalMetres,
                dOnlyMax.TotalMetres,
                zoneLabel);
        }
        else if (vessel.Length is { } lOnly && zone.MaximumPermittedLength is { } lOnlyMax)
        {
            summary = string.Format(
                CultureInfo.InvariantCulture,
                "Length {0:0.0} m exceeds {1:0.0} m limit in {2}",
                lOnly.TotalMetres,
                lOnlyMax.TotalMetres,
                zoneLabel);
        }
        else
        {
            summary = $"Vessel dimensions exceed limit in {zoneLabel}";
        }

        var key = new ComplianceViolationKey(vessel.Id, zone.Id, ComplianceRuleKind.DimensionLimit);
        candidates[key] = new CandidateViolation
        {
            Zone = zone,
            Rule = ComplianceRuleKind.DimensionLimit,
            Severity = ComplianceSeverity.Warning,
            ObservedDraught = draughtExceeded ? vessel.Draught : null,
            MaximumPermittedDraught = draughtExceeded ? zone.MaximumPermittedDraught : null,
            ObservedLength = lengthExceeded ? vessel.Length : null,
            MaximumPermittedLength = lengthExceeded ? zone.MaximumPermittedLength : null,
            Summary = summary,
        };
    }

    private static void EvaluateRestrictions(
        ComplianceZone zone,
        ComplianceVessel vessel,
        ComplianceOptions options,
        Dictionary<ComplianceViolationKey, CandidateViolation> candidates)
    {
        var enabled = options.EnabledRules;
        var hasEntryProhibited = false;
        var hasAtba = false;
        var hasAnchoringProhibited = false;
        var hasStoppingProhibited = false;
        var hasFishingProhibited = false;
        var hasEntryRestricted = false;

        for (var i = 0; i < zone.Restrictions.Count; i++)
        {
            switch (zone.Restrictions[i])
            {
                case 1:
                    hasAnchoringProhibited = true;
                    break;
                case 3 or 5:
                    hasFishingProhibited = true;
                    break;
                case 7:
                    hasEntryProhibited = true;
                    break;
                case 8:
                    hasEntryRestricted = true;
                    break;
                case 14:
                    hasAtba = true;
                    break;
                case 25:
                    hasStoppingProhibited = true;
                    break;
            }
        }

        var zoneLabel = ZoneLabel(zone);

        // S-124 closure/prohibition warnings are emitted under NavigationalWarning to avoid duplicate alerts.
        if (zone.Kind != ComplianceZoneKind.NavigationalWarning
            && (hasEntryProhibited || hasAtba)
            && enabled.HasFlag(ComplianceRuleKind.EntryProhibited))
        {
            var key = new ComplianceViolationKey(vessel.Id, zone.Id, ComplianceRuleKind.EntryProhibited);
            candidates[key] = new CandidateViolation
            {
                Zone = zone,
                Rule = ComplianceRuleKind.EntryProhibited,
                Severity = ComplianceSeverity.Warning,
                Summary = hasEntryProhibited
                    ? $"Entered entry-prohibited area {zoneLabel}"
                    : $"Entered area to be avoided {zoneLabel}",
            };
        }

        if ((hasAnchoringProhibited || hasStoppingProhibited)
            && enabled.HasFlag(ComplianceRuleKind.AnchoringOrStoppingProhibited))
        {
            var anchored = vessel.IsAnchored || vessel.NavigationStatus == 1;
            var stoppedOrMoored = vessel.IsStopped || vessel.NavigationStatus == 5;
            var violated = (hasAnchoringProhibited && (anchored || vessel.NavigationStatus == 5))
                || (hasStoppingProhibited && (anchored || stoppedOrMoored));

            if (violated)
            {
                var key = new ComplianceViolationKey(vessel.Id, zone.Id, ComplianceRuleKind.AnchoringOrStoppingProhibited);
                candidates[key] = new CandidateViolation
                {
                    Zone = zone,
                    Rule = ComplianceRuleKind.AnchoringOrStoppingProhibited,
                    Severity = ComplianceSeverity.Warning,
                    Summary = anchored
                        ? $"Anchored where prohibited in {zoneLabel}"
                        : $"Stopped or moored where prohibited in {zoneLabel}",
                };
            }
        }

        if (hasFishingProhibited
            && enabled.HasFlag(ComplianceRuleKind.FishingProhibited)
            && (vessel.ShipType == 30 || vessel.NavigationStatus == 7))
        {
            var key = new ComplianceViolationKey(vessel.Id, zone.Id, ComplianceRuleKind.FishingProhibited);
            candidates[key] = new CandidateViolation
            {
                Zone = zone,
                Rule = ComplianceRuleKind.FishingProhibited,
                Severity = ComplianceSeverity.Warning,
                Summary = $"Fishing where prohibited in {zoneLabel}",
            };
        }

        if (hasEntryRestricted && enabled.HasFlag(ComplianceRuleKind.EntryRestricted))
        {
            var key = new ComplianceViolationKey(vessel.Id, zone.Id, ComplianceRuleKind.EntryRestricted);
            candidates[key] = new CandidateViolation
            {
                Zone = zone,
                Rule = ComplianceRuleKind.EntryRestricted,
                Severity = ComplianceSeverity.Caution,
                Summary = string.IsNullOrWhiteSpace(zone.Summary)
                    ? $"Entered restricted area {zoneLabel}"
                    : $"{zoneLabel}: {zone.Summary}",
            };
        }

        if (enabled.HasFlag(ComplianceRuleKind.RestrictedArea)
            && zone.Kind is ComplianceZoneKind.RestrictedArea
                or ComplianceZoneKind.MarineProtectedArea
                or ComplianceZoneKind.PrecautionaryArea
                or ComplianceZoneKind.InshoreTrafficZone
                or ComplianceZoneKind.TssCrossing
                or ComplianceZoneKind.TssRoundabout)
        {
            var key = new ComplianceViolationKey(vessel.Id, zone.Id, ComplianceRuleKind.RestrictedArea);
            candidates[key] = new CandidateViolation
            {
                Zone = zone,
                Rule = ComplianceRuleKind.RestrictedArea,
                Severity = ComplianceSeverity.Caution,
                Summary = string.IsNullOrWhiteSpace(zone.Summary)
                    ? $"Operating inside {zoneLabel}"
                    : $"{zoneLabel}: {zone.Summary}",
            };
        }
    }

    private static void EvaluateNavigationalWarning(
        ComplianceZone zone,
        ComplianceVessel vessel,
        ComplianceOptions options,
        Dictionary<ComplianceViolationKey, CandidateViolation> candidates)
    {
        if (!options.EnabledRules.HasFlag(ComplianceRuleKind.NavigationalWarning))
        {
            return;
        }

        var isClosure = zone.IsClosureWarning
            || HasRestriction(zone, 7)
            || HasRestriction(zone, 14);

        if (!isClosure && !options.AlertCautionWarnings)
        {
            return;
        }

        var label = zone.WarningLabel ?? ZoneLabel(zone);
        var severity = isClosure ? ComplianceSeverity.Warning : ComplianceSeverity.Caution;
        var summary = !string.IsNullOrWhiteSpace(zone.Summary)
            ? $"{label}: {zone.Summary}"
            : isClosure
                ? $"Entered closure navigational warning {label}"
                : $"Entered navigational warning {label}";

        var key = new ComplianceViolationKey(vessel.Id, zone.Id, ComplianceRuleKind.NavigationalWarning);
        candidates[key] = new CandidateViolation
        {
            Zone = zone,
            Rule = ComplianceRuleKind.NavigationalWarning,
            Severity = severity,
            Summary = summary,
        };
    }

    // ── Applicability & exemptions ───────────────────────────────────

    private static bool MatchesApplicability(ComplianceApplicability? applicability, ComplianceVessel vessel)
    {
        if (applicability is null || applicability.IsUnconstrained)
        {
            return true;
        }

        if (applicability.MinimumLength is { } minLength
            && (vessel.Length is not { } vesselLength || vesselLength < minLength))
        {
            return false;
        }

        if (applicability.MaximumLength is { } maxLength
            && (vessel.Length is not { } vesselLengthMax || vesselLengthMax > maxLength))
        {
            return false;
        }

        if (applicability.MinimumDraught is { } minDraught
            && (vessel.Draught is not { } vesselDraught || vesselDraught < minDraught))
        {
            return false;
        }

        if (applicability.MaximumDraught is { } maxDraught
            && (vessel.Draught is not { } vesselDraughtMax || vesselDraughtMax > maxDraught))
        {
            return false;
        }

        if (applicability.MinimumGrossTonnage is { } minGt
            && (vessel.GrossTonnage is not { } gtMin || gtMin < minGt))
        {
            return false;
        }

        if (applicability.MaximumGrossTonnage is { } maxGt
            && (vessel.GrossTonnage is not { } gtMax || gtMax > maxGt))
        {
            return false;
        }

        if (applicability.InBallast is { } requiredBallast && vessel.IsInBallast != requiredBallast)
        {
            return false;
        }

        if (applicability.ShipTypes.Count > 0)
        {
            if (vessel.ShipType is not { } shipType || !ContainsCode(applicability.ShipTypes, shipType))
            {
                return false;
            }
        }

        if (applicability.CargoCategories.Count > 0)
        {
            var matched = Intersects(applicability.CargoCategories, vessel.CargoCategories)
                || (ContainsCode(applicability.CargoCategories, 7) && IsAisHazardousCargoShipType(vessel.ShipType));
            if (!matched)
            {
                return false;
            }
        }

        if (applicability.DangerousCargoCategories.Count > 0)
        {
            var matched = vessel.DangerousCargoCategories.Count > 0
                ? Intersects(applicability.DangerousCargoCategories, vessel.DangerousCargoCategories)
                : IsAisHazardousCargoShipType(vessel.ShipType);
            if (!matched)
            {
                return false;
            }
        }

        return true;
    }

    // AIS ship types 50–58 (ITU-R M.1371-5 Table 53): pilot, SAR, tug, port tender,
    // anti-pollution, law enforcement, local vessels, medical transport.
    private static bool IsServiceCraft(int? shipType) =>
        shipType is >= 50 and <= 58;

    // COLREGs Rule 10 exempt navigational statuses in TSS lanes:
    // 2=NUC, 3=RAM (dredging/buoy/cable), 6=Aground, 7=Fishing, 8=Sailing.
    private static bool IsTssLaneExemptStatus(int? navigationStatus) =>
        navigationStatus is 2 or 3 or 6 or 7 or 8;

    // COLREGs Rule 10(e)/(k)/(l) exempt navigational statuses in separation zones:
    // 2=NUC, 3=RAM, 6=Aground, 7=Fishing.
    private static bool IsSeparationZoneExemptStatus(int? navigationStatus) =>
        navigationStatus is 2 or 3 or 6 or 7;

    // AIS ship types 61–64, 71–74, 81–84, 91–94 indicate hazardous cargo categories A–D.
    private static bool IsAisHazardousCargoShipType(int? shipType) =>
        shipType is >= 61 and <= 94 && (shipType.Value % 10) is >= 1 and <= 4;

    private static bool HasRestriction(ComplianceZone zone, int code) =>
        ContainsCode(zone.Restrictions, code);

    private static bool ContainsCode(IReadOnlyList<int> list, int code)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] == code)
            {
                return true;
            }
        }

        return false;
    }

    private static bool Intersects(IReadOnlyList<int> required, IReadOnlyList<int> actual)
    {
        for (var i = 0; i < actual.Count; i++)
        {
            if (ContainsCode(required, actual[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static string ZoneLabel(ComplianceZone zone) =>
        !string.IsNullOrWhiteSpace(zone.Name) ? zone.Name : zone.Id;

    // ── Internal state types ─────────────────────────────────────────

    private readonly record struct LogEvent(
        TrafficLogEntryKind Kind,
        ComplianceViolation Violation,
        DateTimeOffset Time);

    private sealed class VesselTrack
    {
        public bool HasReport { get; set; }

        public DateTimeOffset LastReportedAt { get; set; }

        public DateTimeOffset LastHeardAt { get; set; }

        public Dictionary<ComplianceViolationKey, ViolationEntry> Violations { get; } = [];
    }

    private sealed class CandidateViolation
    {
        public required ComplianceZone Zone { get; init; }

        public required ComplianceRuleKind Rule { get; init; }

        public required ComplianceSeverity Severity { get; init; }

        public Speed? ObservedSpeed { get; init; }

        public Speed? SpeedLimit { get; init; }

        public Angle? ObservedCourse { get; init; }

        public Angle? ExpectedOrientation { get; init; }

        public Angle? CourseDeviation { get; init; }

        public Depth? ObservedDraught { get; init; }

        public Depth? MaximumPermittedDraught { get; init; }

        public Length? ObservedLength { get; init; }

        public Length? MaximumPermittedLength { get; init; }

        public string? Summary { get; init; }
    }

    private sealed class ViolationEntry(
        ComplianceViolationKey key,
        DateTimeOffset enteredAt,
        DateTimeOffset pendingSince)
    {
        public ComplianceViolationKey Key { get; } = key;

        public DateTimeOffset EnteredAt { get; set; } = enteredAt;

        public DateTimeOffset PendingSince { get; set; } = pendingSince;

        public DateTimeOffset RaisedAt { get; set; }

        public DateTimeOffset UpdatedAt { get; set; }

        public DateTimeOffset? ClearSince { get; set; }

        public DateTimeOffset? AcknowledgedAt { get; set; }

        public bool IsActive { get; set; }

        public ComplianceSeverity Severity { get; private set; }

        public ComplianceViolation? Violation { get; private set; }

        private ComplianceVessel? _vessel;
        private CandidateViolation? _candidate;
        private WatchLocation? _location;

        public void Apply(
            ComplianceVessel vessel,
            CandidateViolation candidate,
            WatchLocation? location,
            DateTimeOffset updatedAt)
        {
            _vessel = vessel;
            _candidate = candidate;
            _location = location;
            Severity = candidate.Severity;
            UpdatedAt = updatedAt;
        }

        public ComplianceViolation? RebuildViolation()
        {
            if (_vessel is null || _candidate is null)
            {
                return null;
            }

            Violation = new ComplianceViolation
            {
                ViolationKey = Key,
                VesselId = _vessel.Id,
                VesselName = _vessel.Name,
                ZoneId = _candidate.Zone.Id,
                ZoneName = _candidate.Zone.Name,
                ZoneKind = _candidate.Zone.Kind,
                Rule = _candidate.Rule,
                Severity = _candidate.Severity,
                Position = _vessel.Position,
                EnteredAt = EnteredAt,
                RaisedAt = RaisedAt,
                UpdatedAt = UpdatedAt,
                AcknowledgedAt = AcknowledgedAt,
                ObservedSpeed = _candidate.ObservedSpeed,
                SpeedLimit = _candidate.SpeedLimit,
                ObservedCourse = _candidate.ObservedCourse,
                ExpectedOrientation = _candidate.ExpectedOrientation,
                CourseDeviation = _candidate.CourseDeviation,
                ObservedDraught = _candidate.ObservedDraught,
                MaximumPermittedDraught = _candidate.MaximumPermittedDraught,
                ObservedLength = _candidate.ObservedLength,
                MaximumPermittedLength = _candidate.MaximumPermittedLength,
                Summary = _candidate.Summary,
                Location = _location,
                FleetIds = _vessel.FleetIds,
            };
            return Violation;
        }
    }
}
