using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking;

/// <summary>
/// Cross-tracking and collision-avoidance analysis over tracked targets:
/// fast local ENU tangent-plane CPA/TCPA (with CTRV curved-path refinement),
/// Bow Crossing Range/Time (BCR/TBCR), projected track ray intersection,
/// COLREGs Rules 13–15 encounter classification, broad-phase spatial indexing,
/// and planned-route encounter checks.
/// </summary>
public static class EncounterAnalyzer
{
    private const double MetresPerDegreeLat = 111_320.0;
    private const double MinRelativeSpeedSquaredMps2 = 1e-8;
    private const double MinRayDeterminant = 1e-6;
    private const double MovingSpeedThresholdMps = 0.25; // ~0.5 kt
    private const double CtrvCoarseStepSeconds = 10.0;
    private const double RouteStepSeconds = 60.0;
    private const double SameDistanceMetres = 10.0;

    /// <summary>
    /// Evaluates the pairwise encounter between <paramref name="reference"/>
    /// and <paramref name="target"/> at <paramref name="evaluatedAt"/>.
    /// </summary>
    public static EncounterAssessment EvaluatePair(
        EncounterParticipant reference,
        EncounterParticipant target,
        DateTimeOffset evaluatedAt,
        EncounterThresholds? thresholds = null,
        TargetTrackerOptions? kinematicsOptions = null)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(target);

        var limits = thresholds ?? EncounterThresholds.Default;
        var kinOpts = kinematicsOptions ?? TargetTrackerOptions.Default;
        var horizonSeconds = Math.Max(0.0, limits.LookaheadHorizon.TotalSeconds);

        var currentRangeMetres = Wgs84Geodesy.GeodesicDistanceMetres(reference.Position, target.Position);
        var trueBearingDeg = Wgs84Geodesy.GeodesicInitialBearingDegrees(reference.Position, target.Position);

        var refBowDeg = (reference.Heading ?? reference.CourseOverGround)?.Normalized().TotalDegrees;
        Angle? relativeBearing = refBowDeg is { } bow
            ? Angle.FromDegrees(trueBearingDeg - bow).Normalized()
            : null;

        // Local ENU tangent plane centred on reference.Position.
        var (rx, ry) = ToLocalEnu(reference.Position, target.Position);
        var (vax, vay) = VelocityVectorEnu(reference.CourseOverGround ?? reference.Heading, reference.SpeedOverGround);
        var (vbx, vby) = VelocityVectorEnu(target.CourseOverGround ?? target.Heading, target.SpeedOverGround);
        var dvx = vbx - vax;
        var dvy = vby - vay;

        var useCtrv = HasActiveTurn(reference, kinOpts) || HasActiveTurn(target, kinOpts);

        double cpaMetres;
        double tcpaSeconds;
        bool isApproaching;
        GeoPosition refAtCpa;
        GeoPosition targetAtCpa;

        if (useCtrv && horizonSeconds > 0.0)
        {
            (cpaMetres, tcpaSeconds, isApproaching, refAtCpa, targetAtCpa) = EvaluateCtrvCpa(
                reference, target, evaluatedAt, currentRangeMetres, horizonSeconds, kinOpts);
        }
        else
        {
            var relSpeedSq = dvx * dvx + dvy * dvy;
            var rDotV = rx * dvx + ry * dvy;
            if (relSpeedSq > MinRelativeSpeedSquaredMps2 && rDotV < 0.0 && horizonSeconds > 0.0)
            {
                var rawTcpa = -rDotV / relSpeedSq;
                tcpaSeconds = Math.Min(rawTcpa, horizonSeconds);
                isApproaching = tcpaSeconds > 0.0;
                var cx = rx + dvx * tcpaSeconds;
                var cy = ry + dvy * tcpaSeconds;
                cpaMetres = double.Hypot(cx, cy);
                refAtCpa = OffsetFromEnu(reference.Position, vax * tcpaSeconds, vay * tcpaSeconds);
                targetAtCpa = OffsetFromEnu(reference.Position, rx + vbx * tcpaSeconds, ry + vby * tcpaSeconds);
            }
            else
            {
                tcpaSeconds = 0.0;
                isApproaching = false;
                cpaMetres = currentRangeMetres;
                refAtCpa = reference.Position;
                targetAtCpa = target.Position;
            }
        }

        // Bow Crossing Range (BCR) and Time to Bow Crossing (TBCR).
        Length? bcr = null;
        TimeSpan? tbcr = null;
        if (refBowDeg is { } refBow && horizonSeconds > 0.0)
        {
            var bowRad = refBow * Math.PI / 180.0;
            var (sinBow, cosBow) = Math.SinCos(bowRad);
            // Bow unit vector h = (sin, cos); starboard normal n = (cos, -sin).
            var rCross = rx * cosBow - ry * sinBow;
            var vCross = dvx * cosBow - dvy * sinBow;
            if (Math.Abs(vCross) > 1e-6)
            {
                var tCross = -rCross / vCross;
                if (tCross > 0.0 && tCross <= horizonSeconds)
                {
                    var bx = rx + dvx * tCross;
                    var by = ry + dvy * tCross;
                    var aheadMetres = bx * sinBow + by * cosBow;
                    bcr = Length.FromMetres(aheadMetres);
                    tbcr = TimeSpan.FromSeconds(tCross);
                }
            }
        }

        // Geometric forward ground-track ray intersection.
        GeoPosition? crossingPoint = null;
        TimeSpan? refTimeToCross = null;
        TimeSpan? targetTimeToCross = null;
        if (horizonSeconds > 0.0
            && double.Hypot(vax, vay) >= MovingSpeedThresholdMps
            && double.Hypot(vbx, vby) >= MovingSpeedThresholdMps)
        {
            var det = vay * vbx - vax * vby;
            if (Math.Abs(det) > MinRayDeterminant)
            {
                var ta = (ry * vbx - rx * vby) / det;
                var tb = (ry * vax - rx * vay) / det;
                if (ta > 0.0 && ta <= horizonSeconds && tb > 0.0 && tb <= horizonSeconds)
                {
                    crossingPoint = OffsetFromEnu(reference.Position, vax * ta, vay * ta);
                    refTimeToCross = TimeSpan.FromSeconds(ta);
                    targetTimeToCross = TimeSpan.FromSeconds(tb);
                }
            }
        }

        // Optional hull-clearance CPA adjustment.
        Length? hullClearanceCpa = null;
        if (reference.VesselGeometry is not null || target.VesselGeometry is not null)
        {
            var radiusA = EnvelopeRadiusMetres(reference.VesselGeometry);
            var radiusB = EnvelopeRadiusMetres(target.VesselGeometry);
            hullClearanceCpa = Length.FromMetres(Math.Max(0.0, cpaMetres - radiusA - radiusB));
        }

        var colregs = ClassifyColregs(reference, target, trueBearingDeg, isApproaching);
        var cpa = Length.FromMetres(cpaMetres);
        var tcpa = TimeSpan.FromSeconds(tcpaSeconds);

        return new EncounterAssessment
        {
            ReferenceId = reference.Id,
            TargetId = target.Id,
            EvaluatedAt = evaluatedAt,
            CurrentRange = Length.FromMetres(currentRangeMetres),
            TrueBearing = Angle.FromDegrees(trueBearingDeg).Normalized(),
            RelativeBearing = relativeBearing,
            Cpa = cpa,
            HullClearanceCpa = hullClearanceCpa,
            Tcpa = tcpa,
            IsApproaching = isApproaching,
            ReferencePositionAtCpa = refAtCpa,
            TargetPositionAtCpa = targetAtCpa,
            BowCrossingRange = bcr,
            TimeToBowCrossing = tbcr,
            PathCrossingPoint = crossingPoint,
            ReferenceTimeToCrossing = refTimeToCross,
            TargetTimeToCrossing = targetTimeToCross,
            ColregsKind = colregs,
            IsDangerous = IsDangerous(
                limits, isApproaching, Length.FromMetres(currentRangeMetres), cpa, hullClearanceCpa, tcpa, bcr, tbcr),
        };
    }

    /// <summary>
    /// Whether an assessment is dangerous by <paramref name="limits"/>: the
    /// closest approach is within the distance and time limits, the target is
    /// already within the distance limit, or it crosses ahead too close.
    /// Valid for limits with the lookahead horizon the assessment was made with.
    /// </summary>
    internal static bool IsDangerous(EncounterAssessment assessment, EncounterThresholds limits) =>
        IsDangerous(
            limits,
            assessment.IsApproaching,
            assessment.CurrentRange,
            assessment.Cpa,
            assessment.HullClearanceCpa,
            assessment.Tcpa,
            assessment.BowCrossingRange,
            assessment.TimeToBowCrossing);

    private static bool IsDangerous(
        EncounterThresholds limits,
        bool isApproaching,
        Length currentRange,
        Length cpa,
        Length? hullClearanceCpa,
        TimeSpan tcpa,
        Length? bowCrossingRange,
        TimeSpan? timeToBowCrossing)
    {
        var effectiveCpa = limits.UseHullClearance && hullClearanceCpa is { } hullCpa ? hullCpa : cpa;

        var isCpaDangerous = isApproaching
            && effectiveCpa <= limits.MaxCpa
            && tcpa <= limits.MaxTcpa;
        var isAlreadyInside = currentRange <= limits.MaxCpa
            && (isApproaching || effectiveCpa <= limits.MaxCpa);
        var isBcrDangerous = limits.MinBowCrossingRange is { } minBcr
            && bowCrossingRange is { } bcrVal
            && timeToBowCrossing is { } tbcrVal
            && bcrVal.TotalMetres >= 0.0
            && bcrVal <= minBcr
            && tbcrVal <= limits.MaxTcpa;

        return isCpaDangerous || isAlreadyInside || isBcrDangerous;
    }

    /// <summary>
    /// Evaluates <paramref name="reference"/> against every target within
    /// <see cref="EncounterThresholds.BroadPhaseRange"/>, returning results
    /// ordered dangerous-first, then shortest TCPA / smallest CPA.
    /// </summary>
    public static IReadOnlyList<EncounterAssessment> EvaluateAgainstReference(
        EncounterParticipant reference,
        IEnumerable<EncounterParticipant> targets,
        DateTimeOffset evaluatedAt,
        EncounterThresholds? thresholds = null,
        TargetTrackerOptions? kinematicsOptions = null)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(targets);

        var limits = thresholds ?? EncounterThresholds.Default;
        var broadPhaseMetres = limits.BroadPhaseRange.TotalMetres;
        var results = new List<EncounterAssessment>();

        foreach (var target in targets)
        {
            if (target.Id == reference.Id)
            {
                continue;
            }

            if (!PassesFastBoxCheck(reference.Position, target.Position, broadPhaseMetres))
            {
                continue;
            }

            var assessment = EvaluatePair(reference, target, evaluatedAt, limits, kinematicsOptions);
            if (assessment.CurrentRange.TotalMetres <= broadPhaseMetres)
            {
                results.Add(assessment);
            }
        }

        results.Sort(CompareAssessments);
        return results;
    }

    /// <summary>
    /// Evaluates all unique target pairs within
    /// <see cref="EncounterThresholds.BroadPhaseRange"/> using a spatial grid
    /// broad-phase filter.
    /// </summary>
    /// <param name="participants">All vessels to evaluate.</param>
    /// <param name="evaluatedAt">UTC evaluation timestamp.</param>
    /// <param name="thresholds">Optional danger and broad-phase thresholds.</param>
    /// <param name="kinematicsOptions">Optional CTRV kinematics options.</param>
    /// <param name="dangerousOnly">When <see langword="true"/>, returns only encounters where <see cref="EncounterAssessment.IsDangerous"/> is <see langword="true"/>.</param>
    public static IReadOnlyList<EncounterAssessment> EvaluateAllPairs(
        IReadOnlyList<EncounterParticipant> participants,
        DateTimeOffset evaluatedAt,
        EncounterThresholds? thresholds = null,
        TargetTrackerOptions? kinematicsOptions = null,
        bool dangerousOnly = false)
    {
        ArgumentNullException.ThrowIfNull(participants);
        if (participants.Count < 2)
        {
            return [];
        }

        var limits = thresholds ?? EncounterThresholds.Default;
        var broadPhaseMetres = limits.BroadPhaseRange.TotalMetres;
        var results = new List<EncounterAssessment>();

        // For small scenes or near-polar targets, direct O(n^2) avoids grid overhead and polar distortion.
        if (participants.Count <= 32 || HasHighLatitude(participants))
        {
            for (var i = 0; i < participants.Count; i++)
            {
                for (var j = i + 1; j < participants.Count; j++)
                {
                    EvaluateAndCollect(participants[i], participants[j], evaluatedAt, limits, kinematicsOptions, broadPhaseMetres, dangerousOnly, results);
                }
            }

            results.Sort(CompareAssessments);
            return results;
        }

        var cellSizeDeg = Math.Max(0.05, broadPhaseMetres / MetresPerDegreeLat);
        var grid = new Dictionary<(int LatCell, int LonCell), List<int>>();
        var maxLonCells = (int)Math.Ceiling(360.0 / cellSizeDeg);

        for (var i = 0; i < participants.Count; i++)
        {
            var cell = CellOf(participants[i].Position, cellSizeDeg);
            if (!grid.TryGetValue(cell, out var bucket))
            {
                bucket = [];
                grid[cell] = bucket;
            }

            bucket.Add(i);
        }

        var visitedPairs = new HashSet<long>();
        foreach (var ((latCell, lonCell), bucket) in grid)
        {
            // Expand longitudinal neighbor span for mid-latitude cos(lat) foreshortening.
            var approxLat = (latCell + 0.5) * cellSizeDeg;
            var cosLat = Math.Max(0.15, Math.Cos(approxLat * Math.PI / 180.0));
            var lonReach = (int)Math.Ceiling(1.0 / cosLat);

            for (var dLat = -1; dLat <= 1; dLat++)
            {
                for (var dLon = -lonReach; dLon <= lonReach; dLon++)
                {
                    var nLon = WrapCell(lonCell + dLon, maxLonCells);
                    if (!grid.TryGetValue((latCell + dLat, nLon), out var otherBucket))
                    {
                        continue;
                    }

                    foreach (var idxA in bucket)
                    {
                        foreach (var idxB in otherBucket)
                        {
                            if (idxA >= idxB)
                            {
                                continue;
                            }

                            var pairKey = ((long)idxA << 32) | (uint)idxB;
                            if (!visitedPairs.Add(pairKey))
                            {
                                continue;
                            }

                            EvaluateAndCollect(
                                participants[idxA],
                                participants[idxB],
                                evaluatedAt,
                                limits,
                                kinematicsOptions,
                                broadPhaseMetres,
                                dangerousOnly,
                                results);
                        }
                    }
                }
            }
        }

        results.Sort(CompareAssessments);
        return results;
    }

    /// <summary>
    /// Finds each target's closest approach to a vessel that follows the rest
    /// of its route from where it is now, at a steady speed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The vessel goes from its own position straight to the end of its leg,
    /// then along the remaining legs as rhumb lines or great circles.
    /// Targets hold their course and speed; one without either stays where
    /// it is. Prediction stops at <see cref="EncounterThresholds.LookaheadHorizon"/>
    /// or at the end of the route, after which the vessel's course isn't known.
    /// </para>
    /// <para>
    /// A target too far off to come within <see cref="EncounterThresholds.MaxCpa"/>
    /// before then is left out, so the number of results is the number of
    /// targets that could have. When a target closes more than once, its
    /// closest approach is reported.
    /// </para>
    /// </remarks>
    /// <param name="legs">The route's legs, in order.</param>
    /// <param name="progress">Where the vessel is on them, from <see cref="RouteProgress.Locate"/>.</param>
    /// <param name="speed">The vessel's speed along the route (must be positive).</param>
    /// <param name="targets">The targets at <paramref name="evaluatedAt"/>.</param>
    /// <param name="evaluatedAt">The time <paramref name="progress"/> and <paramref name="targets"/> are for.</param>
    /// <param name="thresholds">Optional danger and lookahead thresholds.</param>
    /// <returns>The assessments, dangerous ones first, then closest first.</returns>
    public static IReadOnlyList<RouteEncounterAssessment> EvaluateAgainstRoute(
        IReadOnlyList<EncounterRouteLeg> legs,
        RouteProgress progress,
        Speed speed,
        IEnumerable<EncounterParticipant> targets,
        DateTimeOffset evaluatedAt,
        EncounterThresholds? thresholds = null)
    {
        ArgumentNullException.ThrowIfNull(legs);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(targets);
        if (progress.LegIndex < 0 || progress.LegIndex >= legs.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(progress), progress.LegIndex, "The leg isn't one of the route's.");
        }

        var speedMps = speed.TotalMetresPerSecond;
        if (!(speedMps > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(speed), speed, "The speed along the route must be positive.");
        }

        var limits = thresholds ?? EncounterThresholds.Default;
        var steps = RouteSteps(legs, progress, speedMps, limits.LookaheadHorizon.TotalSeconds);
        if (steps.Count == 0)
        {
            return [];
        }

        var seconds = steps[^1].EndSeconds;
        var results = new List<RouteEncounterAssessment>();
        foreach (var target in targets)
        {
            var targetCourse = (target.CourseOverGround ?? target.Heading)?.TotalDegrees;
            var targetMps = targetCourse is null ? 0.0 : Math.Max(0.0, target.SpeedOverGround?.TotalMetresPerSecond ?? 0.0);
            var reach = ((speedMps + targetMps) * seconds) + limits.MaxCpa.TotalMetres;
            if (!PassesFastBoxCheck(progress.Position, target.Position, reach)
                || Wgs84Geodesy.GeodesicDistanceMetres(progress.Position, target.Position) > reach)
            {
                continue;
            }

            GeoPosition TargetAt(double t) => targetMps > 0.0
                ? Wgs84Geodesy.GeodesicDestination(target.Position, targetCourse ?? 0.0, targetMps * t)
                : target.Position;

            var bestMetres = double.PositiveInfinity;
            var bestSeconds = 0.0;
            var bestStep = steps[0];
            var from = target.Position;
            foreach (var step in steps)
            {
                // Over one step both move in a straight line at a steady speed.
                var to = TargetAt(step.EndSeconds);
                var (rx, ry) = OffsetMetres(step.Start, from);
                var (ex, ey) = OffsetMetres(step.End, to);
                var (dx, dy) = (ex - rx, ey - ry);
                var moved = (dx * dx) + (dy * dy);
                var f = moved > SameDistanceMetres * SameDistanceMetres ? Math.Clamp(-((rx * dx) + (ry * dy)) / moved, 0.0, 1.0) : 0.0;
                var metres = double.Hypot(rx + (dx * f), ry + (dy * f));
                // Of equal approaches, such as a target keeping station, the first counts.
                if (metres < bestMetres - SameDistanceMetres)
                {
                    bestMetres = metres;
                    bestSeconds = step.StartSeconds + (f * (step.EndSeconds - step.StartSeconds));
                    bestStep = step;
                }

                from = to;
            }

            var leg = legs[bestStep.LegIndex];
            var routeAtCpa = leg.Interpolate(
                bestStep.Start,
                bestStep.End,
                (bestSeconds - bestStep.StartSeconds) / (bestStep.EndSeconds - bestStep.StartSeconds));
            var targetAtCpa = TargetAt(bestSeconds);
            var cpa = Length.FromMetres(Wgs84Geodesy.GeodesicDistanceMetres(routeAtCpa, targetAtCpa));
            var tcpa = TimeSpan.FromSeconds(bestSeconds);
            var bearing = Wgs84Geodesy.GeodesicInitialBearingDegrees(routeAtCpa, target.Position);
            results.Add(new RouteEncounterAssessment
            {
                TargetId = target.Id,
                LegIndex = bestStep.LegIndex,
                TimeAtCpa = evaluatedAt + tcpa,
                Tcpa = tcpa,
                Cpa = cpa,
                RoutePositionAtCpa = routeAtCpa,
                TargetPositionAtCpa = targetAtCpa,
                ApproachBearing = Angle.FromDegrees(bearing - leg.BearingDegrees(bestStep.Start, bestStep.End)).Normalized(),
                IsDangerous = cpa <= limits.MaxCpa && tcpa <= limits.MaxTcpa,
            });
        }

        results.Sort((a, b) =>
        {
            var dangerCmp = b.IsDangerous.CompareTo(a.IsDangerous);
            return dangerCmp != 0 ? dangerCmp : a.Cpa.CompareTo(b.Cpa);
        });
        return results;
    }

    // The rest of the route in steps short enough to be straight, up to the horizon.
    private static List<RouteStep> RouteSteps(
        IReadOnlyList<EncounterRouteLeg> legs, RouteProgress progress, double speedMps, double horizonSeconds)
    {
        var steps = new List<RouteStep>();
        var time = 0.0;
        var start = progress.Position;
        for (var i = progress.LegIndex; i < legs.Count && time < horizonSeconds; i++)
        {
            var leg = legs[i];
            var legSeconds = leg.DistanceMetres(start, leg.End) / speedMps;
            if (legSeconds > 0.0)
            {
                var shown = Math.Min(legSeconds, horizonSeconds - time);
                var count = Math.Max(1, (int)Math.Ceiling(shown / RouteStepSeconds));
                var from = start;
                for (var k = 1; k <= count; k++)
                {
                    var to = leg.Interpolate(start, leg.End, shown * k / count / legSeconds);
                    steps.Add(new RouteStep(i, from, to, time + (shown * (k - 1) / count), time + (shown * k / count)));
                    from = to;
                }

                time += legSeconds;
            }

            start = leg.End;
        }

        return steps;
    }

    private static (double East, double North) OffsetMetres(GeoPosition origin, GeoPosition point)
    {
        var (north, east) = Wgs84Geodesy.MetresPerDegree((origin.Latitude + point.Latitude) / 2.0);
        return (
            TargetKinematics.ShortestSignedAngleDegrees(origin.Longitude, point.Longitude) * east,
            (point.Latitude - origin.Latitude) * north);
    }

    private readonly record struct RouteStep(
        int LegIndex, GeoPosition Start, GeoPosition End, double StartSeconds, double EndSeconds);

    private static void EvaluateAndCollect(
        EncounterParticipant a,
        EncounterParticipant b,
        DateTimeOffset evaluatedAt,
        EncounterThresholds limits,
        TargetTrackerOptions? kinOpts,
        double broadPhaseMetres,
        bool dangerousOnly,
        List<EncounterAssessment> results)
    {
        if (!PassesFastBoxCheck(a.Position, b.Position, broadPhaseMetres))
        {
            return;
        }

        var assessment = EvaluatePair(a, b, evaluatedAt, limits, kinOpts);
        if (assessment.CurrentRange.TotalMetres <= broadPhaseMetres && (!dangerousOnly || assessment.IsDangerous))
        {
            results.Add(assessment);
        }
    }

    private static (double CpaMetres, double TcpaSeconds, bool IsApproaching, GeoPosition RefPos, GeoPosition TargetPos) EvaluateCtrvCpa(
        EncounterParticipant reference,
        EncounterParticipant target,
        DateTimeOffset evaluatedAt,
        double initialRangeMetres,
        double horizonSeconds,
        TargetTrackerOptions kinOpts)
    {
        var refSnap = ToSyntheticSnapshot(reference, evaluatedAt);
        var tgtSnap = ToSyntheticSnapshot(target, evaluatedAt);

        var steps = Math.Max(1, (int)Math.Ceiling(horizonSeconds / CtrvCoarseStepSeconds));
        var dt = horizonSeconds / steps;

        var bestT = 0.0;
        var bestDist = initialRangeMetres;
        var bestRef = reference.Position;
        var bestTgt = target.Position;

        for (var i = 1; i <= steps; i++)
        {
            var t = i * dt;
            var pA = TargetKinematics.Project(refSnap, evaluatedAt + TimeSpan.FromSeconds(t), kinOpts).Position;
            var pB = TargetKinematics.Project(tgtSnap, evaluatedAt + TimeSpan.FromSeconds(t), kinOpts).Position;
            var dist = Wgs84Geodesy.GeodesicDistanceMetres(pA, pB);
            if (dist < bestDist)
            {
                bestDist = dist;
                bestT = t;
                bestRef = pA;
                bestTgt = pB;
            }
        }

        // Golden-section refinement around bestT within [bestT - dt, bestT + dt].
        var lo = Math.Max(0.0, bestT - dt);
        var hi = Math.Min(horizonSeconds, bestT + dt);
        const double invPhi = 0.6180339887498949;
        for (var iter = 0; iter < 12 && hi - lo > 0.25; iter++)
        {
            var m1 = hi - (hi - lo) * invPhi;
            var m2 = lo + (hi - lo) * invPhi;
            var d1 = DistanceAt(refSnap, tgtSnap, evaluatedAt, m1, kinOpts, out var r1, out var t1);
            var d2 = DistanceAt(refSnap, tgtSnap, evaluatedAt, m2, kinOpts, out var r2, out var t2);
            if (d1 < d2)
            {
                hi = m2;
                if (d1 < bestDist)
                {
                    bestDist = d1;
                    bestT = m1;
                    bestRef = r1;
                    bestTgt = t1;
                }
            }
            else
            {
                lo = m1;
                if (d2 < bestDist)
                {
                    bestDist = d2;
                    bestT = m2;
                    bestRef = r2;
                    bestTgt = t2;
                }
            }
        }

        var isApproaching = bestT > 0.0 && bestDist < initialRangeMetres;
        return (bestDist, isApproaching ? bestT : 0.0, isApproaching, bestRef, bestTgt);
    }

    private static double DistanceAt(
        TrackedTargetSnapshot a,
        TrackedTargetSnapshot b,
        DateTimeOffset t0,
        double seconds,
        TargetTrackerOptions kinOpts,
        out GeoPosition posA,
        out GeoPosition posB)
    {
        var t = t0 + TimeSpan.FromSeconds(seconds);
        posA = TargetKinematics.Project(a, t, kinOpts).Position;
        posB = TargetKinematics.Project(b, t, kinOpts).Position;
        return Wgs84Geodesy.GeodesicDistanceMetres(posA, posB);
    }

    private static TrackedTargetSnapshot ToSyntheticSnapshot(EncounterParticipant p, DateTimeOffset time) =>
        new(
            p.Id,
            time,
            time,
            p.Position,
            p.CourseOverGround,
            p.Heading,
            p.SpeedOverGround,
            p.RateOfTurnDegPerMin,
            positionAccuracy: null,
            isKinematicsDerived: false,
            isStationary: (p.SpeedOverGround?.TotalMetresPerSecond ?? 0.0) < MovingSpeedThresholdMps,
            TargetLifecycleState.Active,
            TargetAnomaly.None,
            "encounter",
            ["encounter"],
            [],
            1);

    private static ColregsEncounterKind ClassifyColregs(
        EncounterParticipant reference,
        EncounterParticipant target,
        double bearingRefToTargetDeg,
        bool isApproaching)
    {
        if (!isApproaching)
        {
            return ColregsEncounterKind.None;
        }

        var refSpeed = reference.SpeedOverGround?.TotalMetresPerSecond ?? 0.0;
        var tgtSpeed = target.SpeedOverGround?.TotalMetresPerSecond ?? 0.0;
        var refCourse = (reference.Heading ?? reference.CourseOverGround)?.Normalized().TotalDegrees;
        var tgtCourse = (target.Heading ?? target.CourseOverGround)?.Normalized().TotalDegrees;

        if (refSpeed < MovingSpeedThresholdMps || tgtSpeed < MovingSpeedThresholdMps || refCourse is null || tgtCourse is null)
        {
            return ColregsEncounterKind.None;
        }

        // Relative bearing of target from reference's bow [0, 360).
        var relBearingOfTarget = Angle.FromDegrees(bearingRefToTargetDeg - refCourse.Value).Normalized().TotalDegrees;
        // Relative bearing of reference from target's bow [0, 360) (target aspect).
        var bearingTargetToRef = (bearingRefToTargetDeg + 180.0) % 360.0;
        var targetAspect = Angle.FromDegrees(bearingTargetToRef - tgtCourse.Value).Normalized().TotalDegrees;

        // COLREGs Rule 13: Overtaking (> 22.5° abaft beam = 112.5°..247.5°).
        if (targetAspect is >= 112.5 and <= 247.5 && refSpeed > tgtSpeed)
        {
            return ColregsEncounterKind.Overtaking;
        }

        if (relBearingOfTarget is >= 112.5 and <= 247.5 && tgtSpeed > refSpeed)
        {
            return ColregsEncounterKind.BeingOvertaken;
        }

        // COLREGs Rule 14: Head-on (nearly reciprocal courses, both roughly ahead within 10°).
        var courseDiff = Math.Abs(TargetKinematics.ShortestSignedAngleDegrees(refCourse.Value, tgtCourse.Value));
        var aheadOfRef = relBearingOfTarget <= 10.0 || relBearingOfTarget >= 350.0;
        var aheadOfTgt = targetAspect <= 10.0 || targetAspect >= 350.0;
        if (courseDiff >= 165.0 && aheadOfRef && aheadOfTgt)
        {
            return ColregsEncounterKind.HeadOn;
        }

        // COLREGs Rule 15: Crossing. Target on starboard bow (0°..112.5°) -> give-way; port bow (247.5°..360°) -> stand-on.
        if (relBearingOfTarget < 112.5)
        {
            return ColregsEncounterKind.CrossingGiveWay;
        }

        if (relBearingOfTarget > 247.5)
        {
            return ColregsEncounterKind.CrossingStandOn;
        }

        return ColregsEncounterKind.None;
    }

    private static bool HasActiveTurn(EncounterParticipant participant, TargetTrackerOptions options) =>
        participant.RateOfTurnDegPerMin is { } rot
        && double.IsFinite(rot)
        && Math.Abs(rot) >= options.MinTurnRateDegPerMin
        && (participant.SpeedOverGround?.TotalMetresPerSecond ?? 0.0) >= MovingSpeedThresholdMps;

    private static (double EastMetres, double NorthMetres) ToLocalEnu(GeoPosition origin, GeoPosition point)
    {
        var dLat = point.Latitude - origin.Latitude;
        var dLon = TargetKinematics.ShortestSignedAngleDegrees(origin.Longitude, point.Longitude);
        var north = dLat * MetresPerDegreeLat;
        var east = dLon * MetresPerDegreeLat * Math.Cos(origin.Latitude * Math.PI / 180.0);
        return (east, north);
    }

    private static GeoPosition OffsetFromEnu(GeoPosition origin, double eastMetres, double northMetres)
    {
        var dist = double.Hypot(eastMetres, northMetres);
        if (dist < 1e-6)
        {
            return origin;
        }

        var bearingDeg = Math.Atan2(eastMetres, northMetres) * 180.0 / Math.PI;
        if (bearingDeg < 0.0)
        {
            bearingDeg += 360.0;
        }

        return Wgs84Geodesy.GeodesicDestination(origin, bearingDeg, dist);
    }

    private static (double EastMps, double NorthMps) VelocityVectorEnu(Angle? course, Speed? speed)
    {
        if (course is null || speed is null || speed.Value.TotalMetresPerSecond <= 0.0)
        {
            return (0.0, 0.0);
        }

        var rad = course.Value.TotalRadians;
        var (sin, cos) = Math.SinCos(rad);
        var mps = speed.Value.TotalMetresPerSecond;
        return (mps * sin, mps * cos);
    }

    private static double EnvelopeRadiusMetres(DynamicVesselGeometry? geometry)
    {
        if (geometry is null || geometry.LengthMetres <= 0.0)
        {
            return 0.0;
        }

        return Math.Max(geometry.LengthMetres, geometry.BeamMetres) * 0.5;
    }

    private static bool PassesFastBoxCheck(GeoPosition a, GeoPosition b, double maxMetres)
    {
        var maxLatDeg = maxMetres / MetresPerDegreeLat + 0.05;
        if (Math.Abs(a.Latitude - b.Latitude) > maxLatDeg)
        {
            return false;
        }

        var cosLat = Math.Max(0.1, Math.Cos((a.Latitude + b.Latitude) * 0.5 * Math.PI / 180.0));
        var maxLonDeg = maxLatDeg / cosLat;
        var dLon = Math.Abs(TargetKinematics.ShortestSignedAngleDegrees(a.Longitude, b.Longitude));
        return dLon <= maxLonDeg;
    }

    private static bool HasHighLatitude(IReadOnlyList<EncounterParticipant> participants)
    {
        for (var i = 0; i < participants.Count; i++)
        {
            if (Math.Abs(participants[i].Position.Latitude) > 80.0)
            {
                return true;
            }
        }

        return false;
    }

    private static (int LatCell, int LonCell) CellOf(GeoPosition pos, double cellSizeDeg)
    {
        var latCell = (int)Math.Floor(pos.Latitude / cellSizeDeg);
        var lonCell = (int)Math.Floor((pos.Longitude + 180.0) / cellSizeDeg);
        return (latCell, lonCell);
    }

    private static int WrapCell(int cell, int count)
    {
        var mod = cell % count;
        return mod < 0 ? mod + count : mod;
    }

    private static int CompareAssessments(EncounterAssessment a, EncounterAssessment b)
    {
        var dangerCmp = b.IsDangerous.CompareTo(a.IsDangerous);
        if (dangerCmp != 0)
        {
            return dangerCmp;
        }

        var cpaCmp = a.Cpa.CompareTo(b.Cpa);
        return cpaCmp != 0 ? cpaCmp : a.Tcpa.CompareTo(b.Tcpa);
    }
}
