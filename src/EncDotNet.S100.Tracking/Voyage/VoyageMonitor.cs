using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Fleet;

namespace EncDotNet.S100.Tracking.Voyage;

/// <summary>
/// Thread-safe, stateful monitor that evaluates vessels against assigned
/// <see cref="VoyageAssignment"/> routes, tracking monotonic leg progression,
/// signed cross-track deviation, Schmitt-trigger off-track/diversion hysteresis,
/// arrival, signal loss, ETAs, and schedule variance.
/// </summary>
public sealed class VoyageMonitor
{
    // Below this speed (~0.5 kn) course over ground is noise; matches RouteProgress.
    private const double MovingMetresPerSecond = 0.25;

    // A vessel proceeding further than this from a leg's bearing is not following it.
    private const double MaxOnTrackCourseDifferenceDegrees = 90.0;

    private const double SearchStepMetres = 20_000.0;
    private const double DistanceTieEpsilonMetres = 1e-3;

    private readonly Lock _lock = new();
    private readonly Dictionary<VesselKey, VoyageAssignment> _assignments = [];
    private readonly Dictionary<(VesselKey VesselKey, string VoyageId), VesselMonitorState> _states = [];

    /// <summary>Gets a snapshot of all currently registered voyage assignments.</summary>
    public IReadOnlyList<VoyageAssignment> Assignments
    {
        get
        {
            lock (_lock)
            {
                if (_assignments.Count == 0)
                {
                    return [];
                }

                var snapshot = new VoyageAssignment[_assignments.Count];
                var i = 0;
                foreach (var assignment in _assignments.Values)
                {
                    snapshot[i++] = assignment;
                }

                Array.Sort(snapshot, static (a, b) => a.VesselKey.CompareTo(b.VesselKey));
                return snapshot;
            }
        }
    }

    /// <summary>
    /// Registers or replaces the active voyage assignment for
    /// <see cref="VoyageAssignment.VesselKey"/>. Replacing an assignment resets
    /// prior progression and hysteresis state for that vessel.
    /// </summary>
    /// <param name="assignment">The voyage assignment to register.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="assignment"/> is <see langword="null"/>.</exception>
    public void SetAssignment(VoyageAssignment assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);

        lock (_lock)
        {
            if (_assignments.TryGetValue(assignment.VesselKey, out var previous)
                && !ReferenceEquals(previous, assignment))
            {
                _states.Remove((previous.VesselKey, previous.VoyageId));
                _states.Remove((assignment.VesselKey, assignment.VoyageId));
            }

            _assignments[assignment.VesselKey] = assignment;
        }
    }

    /// <summary>
    /// Removes the voyage assignment and any associated monitoring state for
    /// <paramref name="key"/>.
    /// </summary>
    /// <param name="key">Durable key of the vessel to remove.</param>
    /// <returns><see langword="true"/> if an assignment existed and was removed; otherwise <see langword="false"/>.</returns>
    public bool RemoveAssignment(VesselKey key)
    {
        lock (_lock)
        {
            var removed = _assignments.Remove(key);
            RemoveStatesForVesselLocked(key);
            return removed;
        }
    }

    /// <summary>Looks up the currently registered voyage assignment for <paramref name="key"/>.</summary>
    /// <param name="key">Durable vessel key.</param>
    /// <param name="assignment">The registered assignment when found; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if an assignment is registered for <paramref name="key"/>; otherwise <see langword="false"/>.</returns>
    public bool TryGetAssignment(VesselKey key, out VoyageAssignment? assignment)
    {
        lock (_lock)
        {
            return _assignments.TryGetValue(key, out assignment);
        }
    }

    /// <summary>Removes all registered voyage assignments and clears all monitoring state.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _assignments.Clear();
            _states.Clear();
        }
    }

    /// <summary>
    /// Evaluates every registered voyage assignment against the latest target
    /// snapshots in <paramref name="tracker"/> at <paramref name="now"/>.
    /// </summary>
    /// <param name="tracker">Target tracker supplying latest kinematic snapshots.</param>
    /// <param name="now">UTC evaluation timestamp.</param>
    /// <returns>One <see cref="VoyageAssessment"/> per registered assignment, ordered by <see cref="VesselKey"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="tracker"/> is <see langword="null"/>.</exception>
    public IReadOnlyList<VoyageAssessment> Evaluate(TargetTracker tracker, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tracker);

        var assignments = Assignments;
        if (assignments.Count == 0)
        {
            return [];
        }

        var results = new VoyageAssessment[assignments.Count];
        for (var i = 0; i < assignments.Count; i++)
        {
            var assignment = assignments[i];
            var target = ResolveTarget(tracker, assignment);
            results[i] = Evaluate(assignment, target, now);
        }

        return results;
    }

    /// <summary>
    /// Evaluates a single <paramref name="assignment"/> against an optional
    /// <paramref name="target"/> snapshot at <paramref name="now"/>, updating
    /// monotonic leg progression and hysteresis state for that vessel and voyage.
    /// </summary>
    /// <param name="assignment">The voyage assignment to evaluate.</param>
    /// <param name="target">The vessel's latest tracked snapshot, or <see langword="null"/> if untracked.</param>
    /// <param name="now">UTC evaluation timestamp.</param>
    /// <returns>A point-in-time <see cref="VoyageAssessment"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="assignment"/> is <see langword="null"/>.</exception>
    public VoyageAssessment Evaluate(
        VoyageAssignment assignment,
        TrackedTargetSnapshot? target,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(assignment);

        lock (_lock)
        {
            var stateKey = (assignment.VesselKey, assignment.VoyageId);
            if (!_states.TryGetValue(stateKey, out var state) || state.LegCount != assignment.Legs.Count)
            {
                state = new VesselMonitorState(assignment.Legs.Count);
                _states[stateKey] = state;
            }

            return EvaluateLocked(assignment, target, now, state);
        }
    }

    private static TrackedTargetSnapshot? ResolveTarget(TargetTracker tracker, VoyageAssignment assignment)
    {
        if (assignment.BoundTargetId is { } boundId)
        {
            return tracker.TryGetTarget(boundId, out var boundTarget) ? boundTarget : null;
        }

        if (assignment.VesselKey.Mmsi is { } mmsi)
        {
            return tracker.TryGetTarget(TargetId.ForMmsi(mmsi), out var mmsiTarget) ? mmsiTarget : null;
        }

        return null;
    }

    private void RemoveStatesForVesselLocked(VesselKey key)
    {
        List<(VesselKey, string)>? toRemove = null;
        foreach (var stateKey in _states.Keys)
        {
            if (stateKey.VesselKey == key)
            {
                (toRemove ??= []).Add(stateKey);
            }
        }

        if (toRemove is not null)
        {
            foreach (var stateKey in toRemove)
            {
                _states.Remove(stateKey);
            }
        }
    }

    private static VoyageAssessment EvaluateLocked(
        VoyageAssignment assignment,
        TrackedTargetSnapshot? target,
        DateTimeOffset now,
        VesselMonitorState state)
    {
        var thresholds = assignment.Thresholds;
        var legs = assignment.Legs;
        var totalDistanceMetres = assignment.TotalDistanceMetres;

        if (target is null)
        {
            state.ResetDwellTimers();
            var fallbackLegIndex = state.HasLastGeometry ? state.LastLegIndex : 0;
            var fallbackPoint = state.HasLastGeometry ? state.LastPointOnRoute : legs[0].Start;
            var fallbackCrossTrack = state.HasLastGeometry ? state.LastCrossTrack : Length.Zero;
            var fallbackLimit = state.HasLastGeometry
                ? state.LastActiveLimit
                : legs[0].StarboardLimit ?? legs[0].PortLimit ?? thresholds.DefaultCrossTrackLimit;
            var fallbackDistanceToGoMetres = state.HasLastGeometry
                ? state.LastDistanceToGoMetres
                : totalDistanceMetres;

            return new VoyageAssessment
            {
                VesselKey = assignment.VesselKey,
                VoyageId = assignment.VoyageId,
                RouteName = assignment.RouteName,
                EvaluatedAt = now,
                Status = VoyageStatus.SignalLost,
                NearestLegIndex = fallbackLegIndex,
                NearestPointOnRoute = fallbackPoint,
                CrossTrack = fallbackCrossTrack,
                ActiveCrossTrackLimit = fallbackLimit,
                DistanceToGo = Length.FromMetres(fallbackDistanceToGoMetres),
                TotalRouteDistance = assignment.TotalDistance,
                ProgressFraction = ComputeProgressFraction(fallbackDistanceToGoMetres, totalDistanceMetres, isArrived: false),
                NextWaypointIndex = fallbackLegIndex + 1,
                EstimatedNextWaypointTime = null,
                EstimatedArrival = null,
                PlannedArrival = assignment.PlannedArrival,
                ScheduleVariance = null,
                IsScheduleDelayed = false,
                SilenceDuration = null,
            };
        }

        var rawSilence = now - target.LastObserved;
        var silenceDuration = rawSilence >= TimeSpan.Zero ? rawSilence : TimeSpan.Zero;
        var isSignalLost = target.LifecycleState is TargetLifecycleState.Lost or TargetLifecycleState.Silent
            || rawSilence >= thresholds.SignalLostAfter;

        var participant = new EncounterParticipant
        {
            Id = target.Id,
            Position = target.LastPosition,
            CourseOverGround = target.CourseOverGround,
            Heading = target.Heading,
            SpeedOverGround = target.SpeedOverGround,
            RateOfTurnDegPerMin = target.RateOfTurnDegPerMin,
        };

        var located = RouteProgress.Locate(
            assignment.EncounterLegs,
            participant,
            state.PreviousProgress,
            thresholds.DefaultCrossTrackLimit);

        int nearestLegIndex;
        LegProjection projection;
        if (located is not null)
        {
            nearestLegIndex = located.LegIndex;
            projection = ProjectOntoLeg(legs[nearestLegIndex].Leg, target.LastPosition);
        }
        else
        {
            var preferredLeg = state.PreviousProgress?.LegIndex ?? (state.HasLastGeometry ? state.LastLegIndex : (int?)null);
            (nearestLegIndex, projection) = FindNearestLeg(legs, target.LastPosition, preferredLeg);
        }

        var nearestLeg = legs[nearestLegIndex];
        var activeLimit = GetActiveLimit(nearestLeg, projection.CrossTrackMetres, thresholds);
        var distanceToGoMetres = located is not null
            ? located.DistanceToGo.TotalMetres
            : ComputeDistanceToGoMetres(legs, nearestLegIndex, target.LastPosition);

        state.RecordGeometry(
            nearestLegIndex,
            projection.NearestPoint,
            Length.FromMetres(projection.CrossTrackMetres),
            activeLimit,
            distanceToGoMetres);

        if (isSignalLost)
        {
            state.ResetDwellTimers();
            return new VoyageAssessment
            {
                VesselKey = assignment.VesselKey,
                VoyageId = assignment.VoyageId,
                RouteName = assignment.RouteName,
                EvaluatedAt = now,
                Status = VoyageStatus.SignalLost,
                NearestLegIndex = nearestLegIndex,
                NearestPointOnRoute = projection.NearestPoint,
                CrossTrack = Length.FromMetres(projection.CrossTrackMetres),
                ActiveCrossTrackLimit = activeLimit,
                DistanceToGo = Length.FromMetres(distanceToGoMetres),
                TotalRouteDistance = assignment.TotalDistance,
                ProgressFraction = ComputeProgressFraction(distanceToGoMetres, totalDistanceMetres, isArrived: false),
                NextWaypointIndex = nearestLegIndex + 1,
                EstimatedNextWaypointTime = null,
                EstimatedArrival = null,
                PlannedArrival = assignment.PlannedArrival,
                ScheduleVariance = null,
                IsScheduleDelayed = false,
                SilenceDuration = silenceDuration,
            };
        }

        double? courseDiffDegrees = null;
        if (!IsStationaryOrDrifting(target) && (target.CourseOverGround ?? target.Heading) is { } courseAngle)
        {
            courseDiffDegrees = Math.Abs(
                TargetKinematics.ShortestSignedAngleDegrees(
                    projection.LegCourseDegrees,
                    courseAngle.Normalized().TotalDegrees));
        }

        // Check arrival at or past the final waypoint.
        var finalLegIndex = legs.Count - 1;
        var finalLeg = legs[finalLegIndex];
        var finalLegProjection = nearestLegIndex == finalLegIndex
            ? projection
            : ProjectOntoLeg(finalLeg.Leg, target.LastPosition);
        var distanceToStartMetres = Wgs84Geodesy.GeodesicDistanceMetres(target.LastPosition, legs[0].Start);
        var distanceToFinalMetres = Wgs84Geodesy.GeodesicDistanceMetres(target.LastPosition, finalLeg.End);

        if (IsArrived(
            assignment,
            state,
            nearestLegIndex,
            finalLegProjection,
            distanceToStartMetres,
            distanceToFinalMetres,
            thresholds))
        {
            state.CurrentStatus = VoyageStatus.Arrived;
            state.HasReachedFinalLeg = true;
            state.ArrivedAt ??= now;
            state.ResetDwellTimers();

            var finalActiveLimit = GetActiveLimit(finalLeg, finalLegProjection.CrossTrackMetres, thresholds);
            state.RecordGeometry(
                finalLegIndex,
                finalLegProjection.NearestPoint,
                Length.FromMetres(finalLegProjection.CrossTrackMetres),
                finalActiveLimit,
                0.0);

            var arrivedAt = state.ArrivedAt.Value;
            var arrivalVariance = assignment.PlannedArrival is { } plannedAtArrival
                ? arrivedAt - plannedAtArrival
                : (TimeSpan?)null;
            var arrivalDelayed = arrivalVariance is { } av && av >= thresholds.ScheduleSlipThreshold;

            return new VoyageAssessment
            {
                VesselKey = assignment.VesselKey,
                VoyageId = assignment.VoyageId,
                RouteName = assignment.RouteName,
                EvaluatedAt = now,
                Status = VoyageStatus.Arrived,
                NearestLegIndex = finalLegIndex,
                NearestPointOnRoute = finalLegProjection.NearestPoint,
                CrossTrack = Length.FromMetres(finalLegProjection.CrossTrackMetres),
                ActiveCrossTrackLimit = finalActiveLimit,
                DistanceToGo = Length.Zero,
                TotalRouteDistance = assignment.TotalDistance,
                ProgressFraction = 1.0,
                NextWaypointIndex = legs.Count,
                EstimatedNextWaypointTime = arrivedAt,
                EstimatedArrival = arrivedAt,
                PlannedArrival = assignment.PlannedArrival,
                ScheduleVariance = arrivalVariance,
                IsScheduleDelayed = arrivalDelayed,
                SilenceDuration = silenceDuration,
            };
        }

        // Evaluate diversion and off-track instantaneous conditions.
        var isBeyondDiversionDistance = projection.AwayMetres > thresholds.DiversionCrossTrack.TotalMetres;
        var isHeadingAway = courseDiffDegrees is { } diffDeg
            && diffDeg >= thresholds.DiversionCourseDifference.TotalDegrees;
        var isDiversionCondition = isBeyondDiversionDistance || isHeadingAway;

        var leg0Projection = nearestLegIndex == 0
            ? projection
            : ProjectOntoLeg(legs[0].Leg, target.LastPosition);

        if (IsBeforeStart(
            state,
            leg0Projection,
            distanceToStartMetres,
            located,
            target,
            thresholds,
            isDiversionCondition))
        {
            state.CurrentStatus = VoyageStatus.BeforeStart;
            state.ResetDwellTimers();

            var leg0ActiveLimit = GetActiveLimit(legs[0], leg0Projection.CrossTrackMetres, thresholds);
            var leg0DistanceToGoMetres = ComputeDistanceToGoMetres(legs, 0, target.LastPosition);
            state.RecordGeometry(
                0,
                leg0Projection.NearestPoint,
                Length.FromMetres(leg0Projection.CrossTrackMetres),
                leg0ActiveLimit,
                leg0DistanceToGoMetres);

            var (beforeNextEta, beforeFinalEta) = ComputeEtas(legs, 0, target, now);
            var beforeVariance = beforeFinalEta is { } bEta && assignment.PlannedArrival is { } bPlanned
                ? bEta - bPlanned
                : (TimeSpan?)null;
            var beforeDelayed = beforeVariance is { } bv && bv >= thresholds.ScheduleSlipThreshold;

            return new VoyageAssessment
            {
                VesselKey = assignment.VesselKey,
                VoyageId = assignment.VoyageId,
                RouteName = assignment.RouteName,
                EvaluatedAt = now,
                Status = VoyageStatus.BeforeStart,
                NearestLegIndex = 0,
                NearestPointOnRoute = leg0Projection.NearestPoint,
                CrossTrack = Length.FromMetres(leg0Projection.CrossTrackMetres),
                ActiveCrossTrackLimit = leg0ActiveLimit,
                DistanceToGo = Length.FromMetres(leg0DistanceToGoMetres),
                TotalRouteDistance = assignment.TotalDistance,
                ProgressFraction = ComputeProgressFraction(leg0DistanceToGoMetres, totalDistanceMetres, isArrived: false),
                NextWaypointIndex = 1,
                EstimatedNextWaypointTime = beforeNextEta,
                EstimatedArrival = beforeFinalEta,
                PlannedArrival = assignment.PlannedArrival,
                ScheduleVariance = beforeVariance,
                IsScheduleDelayed = beforeDelayed,
                SilenceDuration = silenceDuration,
            };
        }

        // Vessel has entered the route (or departed outside start zone).
        if (located is not null)
        {
            state.PreviousProgress = located;
            if (located.LegIndex == finalLegIndex)
            {
                state.HasReachedFinalLeg = true;
            }
        }
        else if (nearestLegIndex == finalLegIndex
            && state.PreviousProgress is not null
            && projection.AwayMetres <= activeLimit.TotalMetres)
        {
            state.HasReachedFinalLeg = true;
        }

        var status = AdvanceRouteStatus(
            state,
            projection,
            activeLimit.TotalMetres,
            courseDiffDegrees,
            isDiversionCondition,
            thresholds,
            now);

        var (estimatedNextWaypointTime, estimatedArrival) = ComputeEtas(legs, nearestLegIndex, target, now);
        var scheduleVariance = estimatedArrival is { } eta && assignment.PlannedArrival is { } planned
            ? eta - planned
            : (TimeSpan?)null;
        var isScheduleDelayed = scheduleVariance is { } variance && variance >= thresholds.ScheduleSlipThreshold;

        return new VoyageAssessment
        {
            VesselKey = assignment.VesselKey,
            VoyageId = assignment.VoyageId,
            RouteName = assignment.RouteName,
            EvaluatedAt = now,
            Status = status,
            NearestLegIndex = nearestLegIndex,
            NearestPointOnRoute = projection.NearestPoint,
            CrossTrack = Length.FromMetres(projection.CrossTrackMetres),
            ActiveCrossTrackLimit = activeLimit,
            DistanceToGo = Length.FromMetres(distanceToGoMetres),
            TotalRouteDistance = assignment.TotalDistance,
            ProgressFraction = ComputeProgressFraction(distanceToGoMetres, totalDistanceMetres, isArrived: false),
            NextWaypointIndex = nearestLegIndex + 1,
            EstimatedNextWaypointTime = estimatedNextWaypointTime,
            EstimatedArrival = estimatedArrival,
            PlannedArrival = assignment.PlannedArrival,
            ScheduleVariance = scheduleVariance,
            IsScheduleDelayed = isScheduleDelayed,
            SilenceDuration = silenceDuration,
        };
    }

    private static bool IsArrived(
        VoyageAssignment assignment,
        VesselMonitorState state,
        int nearestLegIndex,
        LegProjection finalLegProjection,
        double distanceToStartMetres,
        double distanceToFinalMetres,
        VoyageThresholds thresholds)
    {
        var legs = assignment.Legs;
        var finalLegIndex = legs.Count - 1;
        var finalLeg = legs[finalLegIndex];
        var onOrReachedFinalLeg = state.HasReachedFinalLeg
            || nearestLegIndex == finalLegIndex
            || state.PreviousProgress?.LegIndex == finalLegIndex;

        var arrivalRadiusMetres = thresholds.ArrivalRadius.TotalMetres;
        if (distanceToFinalMetres <= arrivalRadiusMetres)
        {
            if (legs.Count == 1)
            {
                if (state.PreviousProgress is not null
                    || state.CurrentStatus == VoyageStatus.Arrived
                    || distanceToFinalMetres < distanceToStartMetres)
                {
                    return true;
                }
            }
            else
            {
                var startToEndMetres = Wgs84Geodesy.GeodesicDistanceMetres(legs[0].Start, finalLeg.End);
                var isLoopRoute = startToEndMetres <= thresholds.StartRadius.TotalMetres + arrivalRadiusMetres;
                if (!isLoopRoute || onOrReachedFinalLeg)
                {
                    return true;
                }
            }
        }

        if (onOrReachedFinalLeg && finalLegProjection.Fraction >= 1.0 && finalLegProjection.AlongMetres > 0.0)
        {
            var finalLimit = GetActiveLimit(finalLeg, finalLegProjection.CrossTrackMetres, thresholds).TotalMetres;
            if (Math.Abs(finalLegProjection.CrossTrackMetres) <= finalLimit
                || state.CurrentStatus == VoyageStatus.Arrived)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsBeforeStart(
        VesselMonitorState state,
        LegProjection leg0Projection,
        double distanceToStartMetres,
        RouteProgress? located,
        TrackedTargetSnapshot target,
        VoyageThresholds thresholds,
        bool isDiversionCondition)
    {
        if (state.PreviousProgress is not null || isDiversionCondition)
        {
            return false;
        }

        if (leg0Projection.Fraction <= 0.0 && leg0Projection.AlongMetres < 0.0)
        {
            return true;
        }

        if (distanceToStartMetres <= thresholds.StartRadius.TotalMetres
            && (located is null
                || IsStationaryOrDrifting(target)
                || leg0Projection.Fraction <= 0.0))
        {
            return true;
        }

        return false;
    }

    private static VoyageStatus AdvanceRouteStatus(
        VesselMonitorState state,
        LegProjection projection,
        double activeLimitMetres,
        double? courseDiffDegrees,
        bool isDiversionCondition,
        VoyageThresholds thresholds,
        DateTimeOffset now)
    {
        var isOffTrackCondition = projection.AwayMetres > activeLimitMetres
            || (courseDiffDegrees is { } courseDiff && courseDiff > MaxOnTrackCourseDifferenceDegrees);

        var clearFactor = Math.Clamp(thresholds.OffTrackClearFactor, 0.0, 1.0);
        var clearLimitMetres = activeLimitMetres * clearFactor;
        var isInsideClearBand = projection.AwayMetres <= clearLimitMetres
            && (courseDiffDegrees is not { } diff || diff <= MaxOnTrackCourseDifferenceDegrees);

        if (state.CurrentStatus == VoyageStatus.Arrived)
        {
            state.ArrivedAt = null;
            state.CurrentStatus = VoyageStatus.OnTrack;
        }

        switch (state.CurrentStatus)
        {
            case VoyageStatus.OffTrack:
                state.OffTrackSince = null;
                state.DiversionSince = isDiversionCondition
                    ? AdvanceSince(state.DiversionSince, now)
                    : null;
                state.ClearSince = isInsideClearBand
                    ? AdvanceSince(state.ClearSince, now)
                    : null;

                if (state.DiversionSince is { } divStartFromOffTrack
                    && HasDwelled(divStartFromOffTrack, now, thresholds.DiversionDwell))
                {
                    state.CurrentStatus = VoyageStatus.Diverted;
                    state.DiversionSince = null;
                    state.ClearSince = null;
                }
                else if (state.ClearSince is { } clearStartFromOffTrack
                    && HasDwelled(clearStartFromOffTrack, now, thresholds.OffTrackClearDwell))
                {
                    state.CurrentStatus = VoyageStatus.OnTrack;
                    state.ClearSince = null;
                    state.DiversionSince = null;
                }

                break;

            case VoyageStatus.Diverted:
                state.OffTrackSince = null;
                state.DiversionSince = null;
                if (isInsideClearBand)
                {
                    var clearStart = AdvanceSince(state.ClearSince, now);
                    state.ClearSince = clearStart;
                    if (HasDwelled(clearStart, now, thresholds.OffTrackClearDwell))
                    {
                        state.CurrentStatus = VoyageStatus.OnTrack;
                        state.ClearSince = null;
                    }
                }
                else
                {
                    state.ClearSince = null;
                }

                break;

            default:
                state.ClearSince = null;
                state.DiversionSince = isDiversionCondition
                    ? AdvanceSince(state.DiversionSince, now)
                    : null;
                state.OffTrackSince = (isOffTrackCondition || isDiversionCondition)
                    ? AdvanceSince(state.OffTrackSince, now)
                    : null;

                if (state.DiversionSince is { } divStart
                    && HasDwelled(divStart, now, thresholds.DiversionDwell))
                {
                    state.CurrentStatus = VoyageStatus.Diverted;
                    state.OffTrackSince = null;
                    state.DiversionSince = null;
                }
                else if (state.OffTrackSince is { } offStart
                    && HasDwelled(offStart, now, thresholds.OffTrackDwell))
                {
                    state.CurrentStatus = VoyageStatus.OffTrack;
                    state.OffTrackSince = null;
                }
                else
                {
                    state.CurrentStatus = VoyageStatus.OnTrack;
                }

                break;
        }

        return state.CurrentStatus ?? VoyageStatus.OnTrack;
    }

    private static DateTimeOffset AdvanceSince(DateTimeOffset? existing, DateTimeOffset now) =>
        existing is { } started && started <= now ? started : now;

    private static bool HasDwelled(DateTimeOffset started, DateTimeOffset now, TimeSpan dwell) =>
        dwell <= TimeSpan.Zero || now - started >= dwell;

    private static bool IsStationaryOrDrifting(TrackedTargetSnapshot target) =>
        target.IsStationary
        || target.SpeedOverGround is not { } sog
        || !double.IsFinite(sog.TotalMetresPerSecond)
        || sog.TotalMetresPerSecond < MovingMetresPerSecond;

    private static (DateTimeOffset? NextWaypointEta, DateTimeOffset? FinalArrivalEta) ComputeEtas(
        IReadOnlyList<VoyageLeg> legs,
        int currentLegIndex,
        TrackedTargetSnapshot target,
        DateTimeOffset now)
    {
        double? actualSpeedMps = !IsStationaryOrDrifting(target) && target.SpeedOverGround is { } sog
            ? sog.TotalMetresPerSecond
            : null;

        var currentLeg = legs[currentLegIndex];
        var currentLegSpeedMps = actualSpeedMps ?? currentLeg.PlannedSpeed?.TotalMetresPerSecond;
        if (currentLegSpeedMps is not { } curSpeed || curSpeed <= 0.0)
        {
            return (null, null);
        }

        var currentRemainingMetres = currentLeg.Leg.DistanceMetres(target.LastPosition, currentLeg.End);
        var currentLegSeconds = currentRemainingMetres / curSpeed;
        var nextWaypointEta = SafeAddSeconds(now, currentLegSeconds);
        if (nextWaypointEta is null)
        {
            return (null, null);
        }

        var totalSeconds = currentLegSeconds;
        for (var i = currentLegIndex + 1; i < legs.Count; i++)
        {
            var leg = legs[i];
            var legSpeedMps = leg.PlannedSpeed?.TotalMetresPerSecond ?? actualSpeedMps;
            if (legSpeedMps is not { } spd || spd <= 0.0)
            {
                return (nextWaypointEta, null);
            }

            totalSeconds += leg.LengthMetres / spd;
        }

        var finalArrivalEta = SafeAddSeconds(now, totalSeconds);
        return (nextWaypointEta, finalArrivalEta);
    }

    private static DateTimeOffset? SafeAddSeconds(DateTimeOffset start, double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0.0)
        {
            return null;
        }

        var maxSeconds = (DateTimeOffset.MaxValue - start).TotalSeconds;
        if (seconds > maxSeconds || seconds > TimeSpan.MaxValue.TotalSeconds)
        {
            return null;
        }

        return start + TimeSpan.FromSeconds(seconds);
    }

    private static double ComputeDistanceToGoMetres(
        IReadOnlyList<VoyageLeg> legs,
        int legIndex,
        GeoPosition position)
    {
        var leg = legs[legIndex];
        var toGo = leg.Leg.DistanceMetres(position, leg.End);
        for (var i = legIndex + 1; i < legs.Count; i++)
        {
            toGo += legs[i].LengthMetres;
        }

        return toGo;
    }

    private static double ComputeProgressFraction(
        double distanceToGoMetres,
        double totalDistanceMetres,
        bool isArrived)
    {
        if (isArrived)
        {
            return 1.0;
        }

        if (!(totalDistanceMetres > 0.0))
        {
            return 0.0;
        }

        return Math.Clamp(1.0 - (distanceToGoMetres / totalDistanceMetres), 0.0, 1.0);
    }

    private static Length GetActiveLimit(VoyageLeg leg, double crossTrackMetres, VoyageThresholds thresholds) =>
        (crossTrackMetres < 0.0 ? leg.PortLimit : leg.StarboardLimit) ?? thresholds.DefaultCrossTrackLimit;

    private static (int LegIndex, LegProjection Projection) FindNearestLeg(
        IReadOnlyList<VoyageLeg> legs,
        GeoPosition position,
        int? preferredLegIndex)
    {
        var bestIndex = 0;
        var bestProjection = ProjectOntoLeg(legs[0].Leg, position);

        for (var i = 1; i < legs.Count; i++)
        {
            var candidate = ProjectOntoLeg(legs[i].Leg, position);
            var delta = candidate.AwayMetres - bestProjection.AwayMetres;
            if (delta < -DistanceTieEpsilonMetres
                || (Math.Abs(delta) <= DistanceTieEpsilonMetres
                    && IsPreferredTie(i, bestIndex, preferredLegIndex)))
            {
                bestIndex = i;
                bestProjection = candidate;
            }
        }

        return (bestIndex, bestProjection);
    }

    private static bool IsPreferredTie(int candidateIndex, int currentBestIndex, int? preferredLegIndex)
    {
        if (preferredLegIndex is not { } pref)
        {
            return false;
        }

        if (candidateIndex == pref)
        {
            return true;
        }

        if (currentBestIndex == pref)
        {
            return false;
        }

        var candidateForward = candidateIndex >= pref;
        var bestForward = currentBestIndex >= pref;
        if (candidateForward != bestForward)
        {
            return candidateForward;
        }

        return Math.Abs(candidateIndex - pref) < Math.Abs(currentBestIndex - pref);
    }

    private static LegProjection ProjectOntoLeg(EncounterRouteLeg leg, GeoPosition position)
    {
        var length = leg.LengthMetres;
        if (!(length > 0.0))
        {
            var distance = Wgs84Geodesy.GeodesicDistanceMetres(leg.Start, position);
            return new LegProjection(leg.Start, 0.0, 0.0, 0.0, distance, distance);
        }

        var steps = Math.Clamp((int)Math.Ceiling(length / SearchStepMetres), 1, 500);
        var fraction = 0.0;
        var nearest = double.PositiveInfinity;
        for (var k = 0; k <= steps; k++)
        {
            var f = (double)k / steps;
            var distance = Wgs84Geodesy.GeodesicDistanceMetres(leg.Interpolate(leg.Start, leg.End, f), position);
            if (distance < nearest)
            {
                (nearest, fraction) = (distance, f);
            }
        }

        GeoPosition point;
        double legCourse, along, across;
        for (var pass = 0; ; pass++)
        {
            point = leg.Interpolate(leg.Start, leg.End, fraction);
            legCourse = leg.BearingDegrees(leg.Interpolate(leg.Start, leg.End, Math.Min(fraction, 0.999)), leg.End);
            var offset = Wgs84Geodesy.GeodesicDistanceMetres(point, position);
            var (sin, cos) = Math.SinCos(
                (Wgs84Geodesy.GeodesicInitialBearingDegrees(point, position) - legCourse) * Math.PI / 180.0);
            (along, across) = (offset * cos, offset * sin);
            var refined = Math.Clamp(fraction + (along / length), 0.0, 1.0);
            if (pass == 5 || Math.Abs(refined - fraction) * length < 0.1)
            {
                break;
            }

            fraction = refined;
        }

        var away = double.Hypot(along, across);
        return new LegProjection(point, fraction, legCourse, along, across, away);
    }

    private readonly record struct LegProjection(
        GeoPosition NearestPoint,
        double Fraction,
        double LegCourseDegrees,
        double AlongMetres,
        double CrossTrackMetres,
        double AwayMetres);

    private sealed class VesselMonitorState(int legCount)
    {
        public int LegCount { get; } = legCount;

        public RouteProgress? PreviousProgress { get; set; }

        public VoyageStatus? CurrentStatus { get; set; }

        public bool HasReachedFinalLeg { get; set; }

        public DateTimeOffset? ArrivedAt { get; set; }

        public DateTimeOffset? OffTrackSince { get; set; }

        public DateTimeOffset? ClearSince { get; set; }

        public DateTimeOffset? DiversionSince { get; set; }

        public bool HasLastGeometry { get; private set; }

        public int LastLegIndex { get; private set; }

        public GeoPosition LastPointOnRoute { get; private set; }

        public Length LastCrossTrack { get; private set; }

        public Length LastActiveLimit { get; private set; }

        public double LastDistanceToGoMetres { get; private set; }

        public void RecordGeometry(
            int legIndex,
            GeoPosition pointOnRoute,
            Length crossTrack,
            Length activeLimit,
            double distanceToGoMetres)
        {
            HasLastGeometry = true;
            LastLegIndex = legIndex;
            LastPointOnRoute = pointOnRoute;
            LastCrossTrack = crossTrack;
            LastActiveLimit = activeLimit;
            LastDistanceToGoMetres = distanceToGoMetres;
        }

        public void ResetDwellTimers()
        {
            OffTrackSince = null;
            ClearSince = null;
            DiversionSince = null;
        }
    }
}
