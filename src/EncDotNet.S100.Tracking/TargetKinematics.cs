using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking;

/// <summary>
/// Pure WGS-84 kinematic projection and historical interpolation routines for
/// tracked targets: stationary hold, constant velocity (CV), damped constant
/// turn rate and velocity (CTRV), and uncertainty radius growth.
/// </summary>
public static class TargetKinematics
{
    private const double CtrvMaxSubstepSeconds = 5.0;

    /// <summary>
    /// Evaluates <paramref name="target"/> at <paramref name="time"/> by
    /// interpolating along retained history (when <paramref name="time"/> is
    /// before <see cref="TrackedTargetSnapshot.LastObserved"/>) or dead
    /// reckoning forward (when after).
    /// </summary>
    /// <param name="target">The tracked target snapshot.</param>
    /// <param name="time">The UTC timestamp to evaluate.</param>
    /// <param name="options">Optional projection options; defaults to <see cref="TargetTrackerOptions.Default"/>.</param>
    public static ProjectedTargetState Project(
        TrackedTargetSnapshot target,
        DateTimeOffset time,
        TargetTrackerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        var opts = options ?? TargetTrackerOptions.Default;

        if (time <= target.LastObserved)
        {
            return EvaluateHistoricalOrObserved(target, time, opts);
        }

        var coasting = time - target.LastObserved;
        var effectiveState = ComputeEffectiveLifecycleState(target, coasting, opts);
        var clampedSeconds = Math.Min(coasting.TotalSeconds, Math.Max(0.0, opts.MaxProjectionHorizon.TotalSeconds));
        var baseUncertaintyMetres = target.PositionAccuracy?.TotalMetres ?? opts.BasePositionUncertainty.TotalMetres;

        var sog = target.SpeedOverGround;
        var cog = target.CourseOverGround ?? target.Heading;

        if (target.LifecycleState == TargetLifecycleState.Silent)
        {
            var baseUncertainty = target.PositionAccuracy ?? opts.BasePositionUncertainty;
            return new ProjectedTargetState
            {
                Id = target.Id,
                Time = time,
                Position = target.LastPosition,
                CourseOverGround = target.CourseOverGround,
                Heading = target.Heading,
                SpeedOverGround = target.SpeedOverGround,
                RateOfTurnDegPerMin = target.RateOfTurnDegPerMin,
                LifecycleState = TargetLifecycleState.Silent,
                CoastingDuration = coasting,
                UncertaintyRadius = baseUncertainty,
                IsExtrapolated = false,
                IsTurnProjected = false,
            };
        }

        if (target.IsStationary
            || sog is null
            || cog is null
            || sog.Value.TotalMetresPerSecond <= opts.StationarySpeedThreshold.TotalMetresPerSecond
            || clampedSeconds <= 0.0)
        {
            var uncertainty = baseUncertaintyMetres + opts.MinimumUncertaintyGrowthRate.TotalMetresPerSecond * coasting.TotalSeconds;
            return new ProjectedTargetState
            {
                Id = target.Id,
                Time = time,
                Position = target.LastPosition,
                CourseOverGround = target.CourseOverGround,
                Heading = target.Heading,
                SpeedOverGround = target.SpeedOverGround,
                RateOfTurnDegPerMin = target.RateOfTurnDegPerMin,
                LifecycleState = effectiveState,
                CoastingDuration = coasting,
                UncertaintyRadius = Length.FromMetres(uncertainty),
                IsExtrapolated = true,
                IsTurnProjected = false,
            };
        }

        var speedMps = sog.Value.TotalMetresPerSecond;
        var initialCourseDeg = cog.Value.Normalized().TotalDegrees;
        var headingOffsetDeg = target.Heading is { } hdg
            ? ShortestSignedAngleDegrees(initialCourseDeg, hdg.Normalized().TotalDegrees)
            : (double?)null;

        var rawRot = target.RateOfTurnDegPerMin;
        var useCtrv = rawRot is { } r
            && double.IsFinite(r)
            && Math.Abs(r) >= opts.MinTurnRateDegPerMin;

        GeoPosition projectedPosition;
        double finalCourseDeg;
        double? effectiveRot;

        if (useCtrv)
        {
            var clampedRotDegPerMin = Math.Clamp(rawRot!.Value, -opts.MaxTurnRateDegPerMin, opts.MaxTurnRateDegPerMin);
            (projectedPosition, finalCourseDeg, effectiveRot) = IntegrateCtrv(
                target.LastPosition,
                initialCourseDeg,
                speedMps,
                clampedRotDegPerMin,
                clampedSeconds,
                opts.TurnRateDecayTimeConstant.TotalSeconds);
        }
        else
        {
            var distanceMetres = speedMps * clampedSeconds;
            projectedPosition = Wgs84Geodesy.GeodesicDestination(target.LastPosition, initialCourseDeg, distanceMetres);
            finalCourseDeg = initialCourseDeg;
            effectiveRot = rawRot;
        }

        var projectedDistanceMetres = speedMps * clampedSeconds;
        var uncertaintyMetres = baseUncertaintyMetres
            + Math.Max(
                projectedDistanceMetres * opts.UncertaintyGrowthFactor,
                opts.MinimumUncertaintyGrowthRate.TotalMetresPerSecond * coasting.TotalSeconds);

        Angle? projectedHeading = headingOffsetDeg is { } offset
            ? Angle.FromDegrees(finalCourseDeg + offset).Normalized()
            : target.Heading;

        return new ProjectedTargetState
        {
            Id = target.Id,
            Time = time,
            Position = projectedPosition,
            CourseOverGround = Angle.FromDegrees(finalCourseDeg).Normalized(),
            Heading = projectedHeading,
            SpeedOverGround = sog,
            RateOfTurnDegPerMin = effectiveRot,
            LifecycleState = effectiveState,
            CoastingDuration = coasting,
            UncertaintyRadius = Length.FromMetres(uncertaintyMetres),
            IsExtrapolated = true,
            IsTurnProjected = useCtrv,
        };
    }

    /// <summary>
    /// Samples a forward predicted polyline from <see cref="TrackedTargetSnapshot.LastPosition"/>
    /// over <paramref name="horizon"/> at increments of <paramref name="step"/>.
    /// Useful for rendering straight CV vectors or curved CTRV prediction arcs.
    /// </summary>
    /// <param name="target">The tracked target snapshot.</param>
    /// <param name="horizon">How far ahead of <see cref="TrackedTargetSnapshot.LastObserved"/> to sample.</param>
    /// <param name="step">Sampling step duration (must be positive).</param>
    /// <param name="options">Optional kinematics options.</param>
    public static IReadOnlyList<GeoPosition> SamplePredictedPath(
        TrackedTargetSnapshot target,
        TimeSpan horizon,
        TimeSpan step,
        TargetTrackerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (horizon <= TimeSpan.Zero)
        {
            return [target.LastPosition];
        }

        if (step <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(step), step, "Sampling step must be positive.");
        }

        var opts = options ?? TargetTrackerOptions.Default;
        var clampedHorizon = horizon > opts.MaxProjectionHorizon ? opts.MaxProjectionHorizon : horizon;
        if (clampedHorizon <= TimeSpan.Zero)
        {
            return [target.LastPosition];
        }

        var sog = target.SpeedOverGround;
        var cog = target.CourseOverGround ?? target.Heading;
        if (target.LifecycleState == TargetLifecycleState.Silent
            || target.IsStationary
            || sog is null
            || cog is null
            || sog.Value.TotalMetresPerSecond <= opts.StationarySpeedThreshold.TotalMetresPerSecond)
        {
            return [target.LastPosition];
        }

        var isTurning = target.RateOfTurnDegPerMin is { } rot
            && double.IsFinite(rot)
            && Math.Abs(rot) >= opts.MinTurnRateDegPerMin;

        if (!isTurning)
        {
            var end = Project(target, target.LastObserved + clampedHorizon, opts);
            return [target.LastPosition, end.Position];
        }

        var points = new List<GeoPosition> { target.LastPosition };
        var elapsed = TimeSpan.Zero;
        while (elapsed < clampedHorizon)
        {
            elapsed += step;
            if (elapsed > clampedHorizon)
            {
                elapsed = clampedHorizon;
            }

            var state = Project(target, target.LastObserved + elapsed, opts);
            points.Add(state.Position);
        }

        return points;
    }

    internal static TargetLifecycleState ComputeEffectiveLifecycleState(
        bool isStationary,
        TimeSpan silenceDuration,
        TargetTrackerOptions options)
    {
        if (silenceDuration <= TimeSpan.Zero)
        {
            return TargetLifecycleState.Active;
        }

        if (isStationary)
        {
            if (silenceDuration >= options.StationaryLostAfter)
            {
                return TargetLifecycleState.Lost;
            }

            if (silenceDuration >= options.StationarySleepingAfter)
            {
                return TargetLifecycleState.Sleeping;
            }

            return TargetLifecycleState.Active;
        }

        if (silenceDuration >= options.MovingLostAfter)
        {
            return TargetLifecycleState.Lost;
        }

        if (silenceDuration >= options.MovingCoastingAfter)
        {
            return TargetLifecycleState.Coasting;
        }

        return TargetLifecycleState.Active;
    }

    internal static double ShortestSignedAngleDegrees(double fromDegrees, double toDegrees)
    {
        var delta = (toDegrees - fromDegrees) % 360.0;
        if (delta > 180.0)
        {
            delta -= 360.0;
        }
        else if (delta <= -180.0)
        {
            delta += 360.0;
        }

        return delta;
    }

    private static TargetLifecycleState ComputeEffectiveLifecycleState(
        TrackedTargetSnapshot target,
        TimeSpan coasting,
        TargetTrackerOptions options)
    {
        if (target.LifecycleState is TargetLifecycleState.Lost or TargetLifecycleState.Silent)
        {
            return target.LifecycleState;
        }

        return ComputeEffectiveLifecycleState(target.IsStationary, coasting, options);
    }

    private static ProjectedTargetState EvaluateHistoricalOrObserved(
        TrackedTargetSnapshot target,
        DateTimeOffset time,
        TargetTrackerOptions options)
    {
        var baseUncertainty = target.PositionAccuracy ?? options.BasePositionUncertainty;

        if (time == target.LastObserved || target.History.Count == 0)
        {
            return new ProjectedTargetState
            {
                Id = target.Id,
                Time = time,
                Position = target.LastPosition,
                CourseOverGround = target.CourseOverGround,
                Heading = target.Heading,
                SpeedOverGround = target.SpeedOverGround,
                RateOfTurnDegPerMin = target.RateOfTurnDegPerMin,
                LifecycleState = target.LifecycleState,
                CoastingDuration = TimeSpan.Zero,
                UncertaintyRadius = baseUncertainty,
                IsExtrapolated = false,
                IsTurnProjected = false,
            };
        }

        // Search retained segments for an enclosing interval [sample_i, sample_{i+1}].
        TrackSample? nearestBefore = null;
        foreach (var segment in target.History)
        {
            var samples = segment.Samples;
            if (time < segment.StartTime)
            {
                break;
            }

            if (time > segment.EndTime)
            {
                nearestBefore = samples[^1];
                continue;
            }

            for (var i = 0; i < samples.Count; i++)
            {
                var current = samples[i];
                if (current.Timestamp == time)
                {
                    return HistoricalState(target, time, current.Position, current.CourseOverGround, current.SpeedOverGround, baseUncertainty);
                }

                if (i + 1 < samples.Count && current.Timestamp < time && time < samples[i + 1].Timestamp)
                {
                    var next = samples[i + 1];
                    var totalTicks = (double)(next.Timestamp - current.Timestamp).Ticks;
                    var fraction = totalTicks > 0.0
                        ? (time - current.Timestamp).Ticks / totalTicks
                        : 0.0;
                    var position = Wgs84Geodesy.GeodesicInterpolate(current.Position, next.Position, fraction);
                    var bearing = Wgs84Geodesy.GeodesicInitialBearingDegrees(current.Position, next.Position);
                    var speed = current.SpeedOverGround ?? next.SpeedOverGround;
                    return HistoricalState(
                        target,
                        time,
                        position,
                        current.CourseOverGround ?? Angle.FromDegrees(bearing),
                        speed,
                        baseUncertainty);
                }
            }
        }

        // Time fell in a gap between segments or before the first retained sample.
        var fallback = nearestBefore ?? target.History[0].Samples[0];
        return HistoricalState(target, time, fallback.Position, fallback.CourseOverGround, fallback.SpeedOverGround, baseUncertainty);
    }

    private static ProjectedTargetState HistoricalState(
        TrackedTargetSnapshot target,
        DateTimeOffset time,
        GeoPosition position,
        Angle? cog,
        Speed? sog,
        Length uncertainty) =>
        new()
        {
            Id = target.Id,
            Time = time,
            Position = position,
            CourseOverGround = cog,
            Heading = null,
            SpeedOverGround = sog,
            RateOfTurnDegPerMin = null,
            LifecycleState = TargetLifecycleState.Active,
            CoastingDuration = TimeSpan.Zero,
            UncertaintyRadius = uncertainty,
            IsExtrapolated = false,
            IsTurnProjected = false,
        };

    private static (GeoPosition Position, double FinalCourseDeg, double EffectiveRotDegPerMin) IntegrateCtrv(
        GeoPosition start,
        double initialCourseDeg,
        double speedMps,
        double initialRotDegPerMin,
        double totalSeconds,
        double decayTauSeconds)
    {
        var steps = Math.Max(1, (int)Math.Ceiling(totalSeconds / CtrvMaxSubstepSeconds));
        var dt = totalSeconds / steps;
        var omega0DegPerSec = initialRotDegPerMin / 60.0;
        var hasDecay = decayTauSeconds > 0.0 && double.IsFinite(decayTauSeconds);

        var pos = start;
        for (var i = 0; i < steps; i++)
        {
            var tMid = (i + 0.5) * dt;
            var midCourseDeg = CourseAt(initialCourseDeg, omega0DegPerSec, tMid, hasDecay, decayTauSeconds);
            pos = Wgs84Geodesy.GeodesicDestination(pos, midCourseDeg, speedMps * dt);
        }

        var finalCourseDeg = CourseAt(initialCourseDeg, omega0DegPerSec, totalSeconds, hasDecay, decayTauSeconds);
        var effectiveRot = hasDecay
            ? initialRotDegPerMin * Math.Exp(-totalSeconds / decayTauSeconds)
            : initialRotDegPerMin;

        return (pos, finalCourseDeg, effectiveRot);
    }

    private static double CourseAt(
        double initialCourseDeg,
        double omega0DegPerSec,
        double tSeconds,
        bool hasDecay,
        double tauSeconds)
    {
        var deltaDeg = hasDecay
            ? omega0DegPerSec * tauSeconds * (1.0 - Math.Exp(-tSeconds / tauSeconds))
            : omega0DegPerSec * tSeconds;
        var course = (initialCourseDeg + deltaDeg) % 360.0;
        return course < 0.0 ? course + 360.0 : course;
    }
}
