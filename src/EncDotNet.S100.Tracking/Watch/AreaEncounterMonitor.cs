using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// Close approaches between vessels inside watch areas: all pairs of moving
/// vessels, kept when the predicted closest-approach position falls inside a
/// watch area, with one alert state per pair.
/// </summary>
/// <remarks>
/// <para>
/// Each <see cref="Update"/> evaluates all pairs with
/// <see cref="EncounterAnalyzer.EvaluateAllPairs"/> and its spatial-grid broad
/// phase. A pair counts when the point midway between the two vessels at the
/// time of closest approach is inside a watch area; two vessels passing
/// outside every area don't count, even if one of them is inside now.
/// </para>
/// <para>
/// Where areas overlap at that point, the pair is listed once and attributed
/// to the area with the tightest limits (the smallest
/// <see cref="EncounterThresholds.MaxCpa"/>, then the smallest
/// <see cref="EncounterThresholds.MaxTcpa"/>; on a tie the first area in the
/// set) and to that area's sector there. The pair is assessed and alerted by
/// that area's limits, with the same dwell to alert and to clear as
/// <see cref="EncounterAlertTracker"/>.
/// </para>
/// <para>
/// Stationary vessels take part only with
/// <see cref="AreaEncounterOptions.IncludeStationary"/>. A pair is quiet when
/// exactly one of the two is a service craft
/// (<see cref="AreaEncounterOptions.QuietServicePairs"/>), or when the
/// operator ignored it (<see cref="IgnorePair"/>). Quiet pairs never alert.
/// </para>
/// <para>The monitor is thread-safe.</para>
/// </remarks>
public sealed class AreaEncounterMonitor
{
    private readonly Lock _lock = new();
    private readonly Dictionary<TargetPair, PairEntry> _entries = [];
    private readonly Dictionary<TargetPair, IgnoreEntry> _ignored = [];
    private readonly Dictionary<TargetId, GeoPosition> _lastPositions = [];
    private WatchAreaSet _areas;
    private EncounterThresholds _envelope;
    private AreaEncounterOptions _options;
    private IReadOnlyList<AreaEncounter> _encounters = [];

    /// <summary>Creates a monitor over <paramref name="areas"/>.</summary>
    /// <param name="areas">The watch areas.</param>
    /// <param name="options">Optional settings; <see cref="AreaEncounterOptions.Default"/> when omitted.</param>
    public AreaEncounterMonitor(WatchAreaSet areas, AreaEncounterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(areas);
        _areas = areas;
        _envelope = Envelope(areas);
        _options = options ?? AreaEncounterOptions.Default;
    }

    /// <summary>
    /// The watch areas. Setting new areas takes effect at the next
    /// <see cref="Update"/>; a pair whose area is gone clears with the dwell,
    /// and an ignore in a removed area ends.
    /// </summary>
    public WatchAreaSet Areas
    {
        get
        {
            lock (_lock)
            {
                return _areas;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            var envelope = Envelope(value);
            lock (_lock)
            {
                _areas = value;
                _envelope = envelope;
            }
        }
    }

    /// <summary>The settings. A change takes effect at the next <see cref="Update"/>.</summary>
    public AreaEncounterOptions Options
    {
        get
        {
            lock (_lock)
            {
                return _options;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            lock (_lock)
            {
                _options = value;
            }
        }
    }

    /// <summary>The encounters from the last <see cref="Update"/>.</summary>
    public IReadOnlyList<AreaEncounter> Encounters
    {
        get
        {
            lock (_lock)
            {
                return _encounters;
            }
        }
    }

    /// <summary>The pairs the operator ignored that are still ignored.</summary>
    public IReadOnlyList<IgnoredPair> IgnoredPairs
    {
        get
        {
            lock (_lock)
            {
                return _ignored.Values.Select(i => i.ToPublic()).ToArray();
            }
        }
    }

    /// <summary>
    /// Evaluates all pairs of <paramref name="vessels"/> at <paramref name="now"/>
    /// and advances each pair's alert state.
    /// </summary>
    /// <param name="now">The time the vessels' positions are for.</param>
    /// <param name="vessels">Every vessel the watch sees, stationary ones included; ids must be unique.</param>
    /// <returns>
    /// The pairs in a watch area that are dangerous now or not yet clear:
    /// alerting first, then closest first. Quiet pairs are listed only while
    /// dangerous, with <see cref="AreaEncounter.Quiet"/> set and
    /// <see cref="EncounterAlertState.Clear"/>.
    /// </returns>
    public IReadOnlyList<AreaEncounter> Update(DateTimeOffset now, IReadOnlyList<WatchVessel> vessels)
    {
        ArgumentNullException.ThrowIfNull(vessels);

        lock (_lock)
        {
            var areas = _areas;
            var options = _options;

            _lastPositions.Clear();
            var byId = new Dictionary<TargetId, WatchVessel>(vessels.Count);
            foreach (var vessel in vessels)
            {
                ArgumentNullException.ThrowIfNull(vessel, nameof(vessels));
                byId[vessel.Id] = vessel;
                _lastPositions[vessel.Id] = vessel.Participant.Position;
            }

            ExpireIgnores(now, areas);

            var participants = new List<EncounterParticipant>(byId.Count);
            foreach (var vessel in byId.Values)
            {
                if (options.IncludeStationary || !vessel.IsStationary)
                {
                    participants.Add(vessel.Participant);
                }
            }

            // Sorted by id, so each assessment's reference is the pair's First.
            participants.Sort(static (a, b) => a.Id.CompareTo(b.Id));

            var results = new List<AreaEncounter>();
            var seen = new HashSet<TargetPair>();
            if (areas.Areas.Count > 0 && participants.Count >= 2)
            {
                var assessments = EncounterAnalyzer.EvaluateAllPairs(
                    participants, now, _envelope, options.KinematicsOptions);

                foreach (var first in assessments)
                {
                    var position = Midpoint(first.ReferencePositionAtCpa, first.TargetPositionAtCpa);
                    if (Tightest(areas.Locate(position)) is not { } location)
                    {
                        continue;
                    }

                    var pair = new TargetPair(first.ReferenceId, first.TargetId);
                    var thresholds = location.Area.Limits.Thresholds;
                    var assessment = first;
                    if (assessment.ReferenceId == pair.First
                        && thresholds.LookaheadHorizon == _envelope.LookaheadHorizon)
                    {
                        // Same geometry: only the danger test depends on the area's limits.
                        if (!ReferenceEquals(thresholds, _envelope))
                        {
                            assessment = assessment with { IsDangerous = EncounterAnalyzer.IsDangerous(assessment, thresholds) };
                        }
                    }
                    else
                    {
                        assessment = EncounterAnalyzer.EvaluatePair(
                            byId[pair.First].Participant,
                            byId[pair.Second].Participant,
                            now,
                            thresholds,
                            options.KinematicsOptions);
                    }

                    seen.Add(pair);
                    var quiet = QuietReason(pair, byId, options);
                    if (quiet != AreaEncounterQuiet.None)
                    {
                        _entries.Remove(pair);
                        if (assessment.IsDangerous)
                        {
                            results.Add(new AreaEncounter
                            {
                                Pair = pair,
                                Location = location,
                                ClosestApproachPosition = position,
                                Assessment = assessment,
                                State = EncounterAlertState.Clear,
                                Quiet = quiet,
                            });
                        }

                        continue;
                    }

                    if (!_entries.TryGetValue(pair, out var entry))
                    {
                        if (!assessment.IsDangerous)
                        {
                            continue;
                        }

                        entry = new PairEntry(new EncounterAlertEntry(assessment));
                        _entries[pair] = entry;
                    }

                    entry.Location = location;
                    entry.Position = position;
                    entry.Alert.Advance(assessment, now, thresholds);
                    if (entry.Alert.State == EncounterAlertState.Clear)
                    {
                        _entries.Remove(pair);
                        if (!assessment.IsDangerous)
                        {
                            continue;
                        }
                    }

                    results.Add(entry.ToEncounter(pair));
                }
            }

            // Pairs no longer assessed in an area clear with the dwell, by their last area's limits.
            List<TargetPair>? cleared = null;
            foreach (var (pair, entry) in _entries)
            {
                if (seen.Contains(pair))
                {
                    continue;
                }

                entry.Alert.AdvanceMissing(now, entry.Location.Area.Limits.Thresholds);
                if (entry.Alert.State == EncounterAlertState.Clear)
                {
                    (cleared ??= []).Add(pair);
                }
                else
                {
                    results.Add(entry.ToEncounter(pair));
                }
            }

            if (cleared is not null)
            {
                foreach (var pair in cleared)
                {
                    _entries.Remove(pair);
                }
            }

            results.Sort(Compare);
            _encounters = results;
            return results;
        }
    }

    /// <summary>
    /// Ignores a pair the last <see cref="Update"/> listed, until either
    /// vessel leaves the pair's area, or until <paramref name="duration"/>
    /// has passed, whichever comes first. The pair stops alerting at once.
    /// </summary>
    /// <param name="pair">The pair, as listed in <see cref="Encounters"/>.</param>
    /// <param name="now">The time of the operator's choice.</param>
    /// <param name="duration">How long to ignore the pair, or <see langword="null"/> to ignore it until a vessel leaves the area.</param>
    /// <returns><see langword="true"/> if the pair was listed and is now ignored.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> is not positive.</exception>
    public bool IgnorePair(TargetPair pair, DateTimeOffset now, TimeSpan? duration = null)
    {
        if (duration is { } d)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(d, TimeSpan.Zero, nameof(duration));
        }

        lock (_lock)
        {
            AreaEncounter? listed = null;
            foreach (var encounter in _encounters)
            {
                if (encounter.Pair == pair)
                {
                    listed = encounter;
                    break;
                }
            }

            if (listed is null)
            {
                return false;
            }

            var area = listed.Area;
            var ignore = new IgnoreEntry(pair, area.Id, now + duration)
            {
                FirstWasInside = IsInside(area, pair.First),
                SecondWasInside = IsInside(area, pair.Second),
            };
            _ignored[pair] = ignore;
            _entries.Remove(pair);
            return true;
        }
    }

    /// <summary>Stops ignoring a pair.</summary>
    /// <param name="pair">The pair.</param>
    /// <returns><see langword="true"/> if the pair was ignored.</returns>
    public bool UnignorePair(TargetPair pair)
    {
        lock (_lock)
        {
            return _ignored.Remove(pair);
        }
    }

    /// <summary>
    /// Forgets a vessel that has gone: drops the alert state and ignores of
    /// every pair it is in, without the clearing dwell.
    /// </summary>
    /// <param name="id">The vessel.</param>
    public void Remove(TargetId id)
    {
        lock (_lock)
        {
            foreach (var pair in _entries.Keys.Where(p => p.Contains(id)).ToArray())
            {
                _entries.Remove(pair);
            }

            foreach (var pair in _ignored.Keys.Where(p => p.Contains(id)).ToArray())
            {
                _ignored.Remove(pair);
            }
        }
    }

    /// <summary>Forgets every alert state and ignored pair.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _entries.Clear();
            _ignored.Clear();
            _encounters = [];
        }
    }

    private AreaEncounterQuiet QuietReason(
        TargetPair pair, Dictionary<TargetId, WatchVessel> byId, AreaEncounterOptions options)
    {
        if (_ignored.ContainsKey(pair))
        {
            return AreaEncounterQuiet.Ignored;
        }

        if (options.QuietServicePairs
            && IsService(byId[pair.First], options) != IsService(byId[pair.Second], options))
        {
            return AreaEncounterQuiet.ServiceCraft;
        }

        return AreaEncounterQuiet.None;
    }

    private static bool IsService(WatchVessel vessel, AreaEncounterOptions options) =>
        vessel.ShipType is { } type && options.ServiceShipTypes.Contains(type);

    private void ExpireIgnores(DateTimeOffset now, WatchAreaSet areas)
    {
        List<TargetPair>? ended = null;
        foreach (var (pair, ignore) in _ignored)
        {
            if (ignore.Until <= now || areas.Find(ignore.AreaId) is not { } area || HasLeft(ignore, area))
            {
                (ended ??= []).Add(pair);
            }
        }

        if (ended is not null)
        {
            foreach (var pair in ended)
            {
                _ignored.Remove(pair);
            }
        }
    }

    // A vessel leaves the area once it has been inside since the ignore began and is now outside.
    // A vessel missing from an update keeps the ignore: Remove is how a host says it has gone.
    private bool HasLeft(IgnoreEntry ignore, WatchArea area)
    {
        if (_lastPositions.TryGetValue(ignore.Pair.First, out var first))
        {
            if (area.Contains(first))
            {
                ignore.FirstWasInside = true;
            }
            else if (ignore.FirstWasInside)
            {
                return true;
            }
        }

        if (_lastPositions.TryGetValue(ignore.Pair.Second, out var second))
        {
            if (area.Contains(second))
            {
                ignore.SecondWasInside = true;
            }
            else if (ignore.SecondWasInside)
            {
                return true;
            }
        }

        return false;
    }

    private bool IsInside(WatchArea area, TargetId id) =>
        _lastPositions.TryGetValue(id, out var position) && area.Contains(position);

    // Midway in latitude and longitude, across the antimeridian if shorter: within metres of the
    // geodesic midpoint at close-approach distances, and much cheaper per pair.
    private static GeoPosition Midpoint(GeoPosition a, GeoPosition b)
    {
        var lon = a.Longitude + TargetKinematics.ShortestSignedAngleDegrees(a.Longitude, b.Longitude) / 2.0;
        if (lon > 180.0)
        {
            lon -= 360.0;
        }
        else if (lon < -180.0)
        {
            lon += 360.0;
        }

        return new GeoPosition((a.Latitude + b.Latitude) / 2.0, lon);
    }

    private static WatchLocation? Tightest(IReadOnlyList<WatchLocation> locations)
    {
        if (locations.Count == 0)
        {
            return null;
        }

        var best = locations[0];
        for (var i = 1; i < locations.Count; i++)
        {
            var candidate = locations[i].Area.Limits.Thresholds;
            var current = best.Area.Limits.Thresholds;
            var order = candidate.MaxCpa.CompareTo(current.MaxCpa);
            if (order < 0 || (order == 0 && candidate.MaxTcpa < current.MaxTcpa))
            {
                best = locations[i];
            }
        }

        return best;
    }

    // The widest of every area's thresholds: the first pass must find every pair that any area could keep.
    private static EncounterThresholds Envelope(WatchAreaSet areas)
    {
        var all = areas.Areas.Select(a => a.Limits.Thresholds).Distinct().ToArray();
        if (all.Length == 0)
        {
            return EncounterThresholds.Default;
        }

        if (all.Length == 1)
        {
            return all[0];
        }

        var bowRanges = all.Where(t => t.MinBowCrossingRange is not null).Select(t => t.MinBowCrossingRange.GetValueOrDefault()).ToArray();
        return all[0] with
        {
            MaxCpa = all.Max(t => t.MaxCpa),
            MaxTcpa = all.Max(t => t.MaxTcpa),
            ExitCpa = all.Max(t => t.ExitCpa),
            ExitTcpa = all.Max(t => t.ExitTcpa),
            LookaheadHorizon = all.Max(t => t.LookaheadHorizon),
            BroadPhaseRange = all.Max(t => t.BroadPhaseRange),
            MinBowCrossingRange = bowRanges.Length == 0 ? null : bowRanges.Max(),
        };
    }

    private static int Compare(AreaEncounter a, AreaEncounter b)
    {
        var alerting = b.IsAlerting.CompareTo(a.IsAlerting);
        if (alerting != 0)
        {
            return alerting;
        }

        var cpa = a.Assessment.Cpa.CompareTo(b.Assessment.Cpa);
        return cpa != 0 ? cpa : a.Assessment.Tcpa.CompareTo(b.Assessment.Tcpa);
    }

    private sealed class PairEntry(EncounterAlertEntry alert)
    {
        public EncounterAlertEntry Alert { get; } = alert;

        public WatchLocation Location { get; set; }

        public GeoPosition Position { get; set; }

        public AreaEncounter ToEncounter(TargetPair pair) =>
            new()
            {
                Pair = pair,
                Location = Location,
                ClosestApproachPosition = Position,
                Assessment = Alert.Latest,
                State = Alert.State,
                TriggeredAt = Alert.TriggeredAt,
            };
    }

    private sealed class IgnoreEntry(TargetPair pair, string areaId, DateTimeOffset? until)
    {
        public TargetPair Pair { get; } = pair;

        public string AreaId { get; } = areaId;

        public DateTimeOffset? Until { get; } = until;

        public bool FirstWasInside { get; set; }

        public bool SecondWasInside { get; set; }

        public IgnoredPair ToPublic() => new(Pair, AreaId, Until);
    }
}
