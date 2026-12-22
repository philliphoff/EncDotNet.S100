using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Tests;

public sealed class TargetKinematicsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TargetId Vessel = TargetId.ForMmsi(366000001);

    [Fact]
    public void Constant_velocity_projection_matches_wgs84_geodesic_and_grows_uncertainty()
    {
        var tracker = new TargetTracker();
        var start = new GeoPosition(47.60, -122.40);
        var speed = Speed.FromKnots(12);
        tracker.Ingest(new TargetObservation
        {
            Id = Vessel,
            SourceId = "vhf",
            Timestamp = T0,
            Position = start,
            CourseOverGround = Angle.FromDegrees(45),
            Heading = Angle.FromDegrees(47),
            SpeedOverGround = speed,
        });

        Assert.True(tracker.TryGetTarget(Vessel, out var snap));
        var dt = TimeSpan.FromMinutes(5);
        var projected = snap!.ProjectAt(T0 + dt);

        var expected = Wgs84Geodesy.GeodesicDestination(start, 45.0, speed.DistanceOver(dt).TotalMetres);
        var errorMetres = Wgs84Geodesy.GeodesicDistanceMetres(expected, projected.Position);

        Assert.True(errorMetres < 0.01, $"Expected exact geodesic projection, error was {errorMetres} m.");
        Assert.True(projected.IsExtrapolated);
        Assert.False(projected.IsTurnProjected);
        Assert.Equal(dt, projected.CoastingDuration);
        Assert.Equal(TargetLifecycleState.Lost, projected.LifecycleState);
        Assert.True(projected.UncertaintyRadius > TargetTrackerOptions.Default.BasePositionUncertainty);
    }

    [Fact]
    public void Ctrv_projection_curves_starboard_and_damps_turn_rate_over_time()
    {
        var options = new TargetTrackerOptions
        {
            TurnRateDecayTimeConstant = TimeSpan.FromMinutes(2),
        };
        var tracker = new TargetTracker(options);
        var start = new GeoPosition(47.60, -122.40);

        tracker.Ingest(new TargetObservation
        {
            Id = Vessel,
            SourceId = "vhf",
            Timestamp = T0,
            Position = start,
            CourseOverGround = Angle.FromDegrees(0),
            Heading = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(12),
            RateOfTurnDegPerMin = 15.0, // turning starboard at 15 deg/min
        });

        Assert.True(tracker.TryGetTarget(Vessel, out var snap));
        var projected = snap!.ProjectAt(T0 + TimeSpan.FromMinutes(2), options);

        Assert.True(projected.IsExtrapolated);
        Assert.True(projected.IsTurnProjected);
        // Starboard turn from North -> east of initial longitude!
        Assert.True(projected.Position.Longitude > start.Longitude);
        // With tau = 2 min, deltaCourse = 15 * 2 * (1 - e^-1) ≈ 18.96 deg.
        Assert.InRange(projected.CourseOverGround!.Value.TotalDegrees, 18.5, 19.5);
        Assert.InRange(projected.RateOfTurnDegPerMin!.Value, 5.4, 5.7);

        // Predicted path returns multi-point curve for turning vessels.
        var path = TargetKinematics.SamplePredictedPath(snap, TimeSpan.FromMinutes(2), TimeSpan.FromSeconds(30), options);
        Assert.Equal(5, path.Count); // t=0, 30s, 60s, 90s, 120s
        Assert.True(path[^1].Longitude > path[1].Longitude);
    }

    [Fact]
    public void Ctrv_with_zero_decay_turns_at_constant_angular_rate()
    {
        var options = new TargetTrackerOptions
        {
            TurnRateDecayTimeConstant = TimeSpan.Zero,
        };
        var tracker = new TargetTracker(options);
        tracker.Ingest(new TargetObservation
        {
            Id = Vessel,
            SourceId = "vhf",
            Timestamp = T0,
            Position = new GeoPosition(47.60, -122.40),
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(10),
            RateOfTurnDegPerMin = 30.0,
        });

        Assert.True(tracker.TryGetTarget(Vessel, out var snap));
        var projected = snap!.ProjectAt(T0 + TimeSpan.FromMinutes(3), options);

        Assert.True(projected.IsTurnProjected);
        Assert.InRange(projected.CourseOverGround!.Value.TotalDegrees, 89.9, 90.1);
        Assert.Equal(30.0, projected.RateOfTurnDegPerMin!.Value, precision: 6);
    }

    [Fact]
    public void Historical_time_query_interpolates_along_retained_track()
    {
        var tracker = new TargetTracker();
        var start = new GeoPosition(47.60, -122.40);
        var speed = Speed.FromKnots(10);
        var end = Wgs84Geodesy.GeodesicDestination(start, 0.0, speed.DistanceOver(TimeSpan.FromSeconds(60)).TotalMetres);

        tracker.Ingest(new TargetObservation
        {
            Id = Vessel,
            SourceId = "vhf",
            Timestamp = T0,
            Position = start,
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = speed,
        });
        tracker.Ingest(new TargetObservation
        {
            Id = Vessel,
            SourceId = "vhf",
            Timestamp = T0 + TimeSpan.FromSeconds(60),
            Position = end,
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = speed,
        });

        Assert.True(tracker.TryGetTarget(Vessel, out var snap));
        var mid = snap!.ProjectAt(T0 + TimeSpan.FromSeconds(30));
        var expectedMid = Wgs84Geodesy.GeodesicInterpolate(start, end, 0.5);

        Assert.False(mid.IsExtrapolated);
        Assert.Equal(TimeSpan.Zero, mid.CoastingDuration);
        Assert.True(Wgs84Geodesy.GeodesicDistanceMetres(expectedMid, mid.Position) < 0.01);
    }

    [Fact]
    public void Projection_clamps_to_max_horizon_and_holds_stationary_targets()
    {
        var options = new TargetTrackerOptions
        {
            MaxProjectionHorizon = TimeSpan.FromMinutes(10),
        };
        var tracker = new TargetTracker(options);
        var start = new GeoPosition(47.60, -122.40);
        var speed = Speed.FromKnots(10);

        tracker.Ingest(new TargetObservation
        {
            Id = Vessel,
            SourceId = "vhf",
            Timestamp = T0,
            Position = start,
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = speed,
        });

        Assert.True(tracker.TryGetTarget(Vessel, out var snap));
        var at10 = snap!.ProjectAt(T0 + TimeSpan.FromMinutes(10), options);
        var at60 = snap.ProjectAt(T0 + TimeSpan.FromMinutes(60), options);

        // Position is clamped at the 10-minute horizon while uncertainty keeps growing.
        Assert.Equal(at10.Position, at60.Position);
        Assert.True(at60.UncertaintyRadius > at10.UncertaintyRadius);

        // Stationary target does not drift.
        var moored = TargetId.ForMmsi(366000002);
        tracker.Ingest(new TargetObservation
        {
            Id = moored,
            SourceId = "vhf",
            Timestamp = T0,
            Position = start,
            CourseOverGround = Angle.FromDegrees(90),
            SpeedOverGround = Speed.FromKnots(0.1),
            IsStationaryStatus = true,
        });
        Assert.True(tracker.TryGetTarget(moored, out var mSnap));
        var mProj = mSnap!.ProjectAt(T0 + TimeSpan.FromMinutes(5), options);
        Assert.Equal(start, mProj.Position);
    }
}
