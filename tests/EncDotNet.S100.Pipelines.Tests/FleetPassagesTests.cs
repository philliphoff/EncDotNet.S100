using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary><see cref="FleetPassages"/> (#2153): a fleet vessel, its route and what it has left of it.</summary>
public class FleetPassagesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly GeoPosition A = new(47.0, -122.0);
    private static readonly GeoPosition B = new(47.2, -122.0);
    private static readonly GeoPosition C = new(47.2, -121.5);
    private static readonly TargetId Id = TargetId.ForMmsi(5);

    private static readonly PassagePlan Plan = new(
        [
            new PassageLeg { Points = [A, B], Speed = Speed.FromKnots(12), PortLimit = Length.FromMetres(200), StarboardLimit = Length.Zero },
            new PassageLeg { Points = [B, C], Speed = Speed.FromKnots(12), Geometry = LegGeometry.GreatCircle },
        ],
        T0);

    [Fact]
    public void An_assignment_has_the_plans_legs_limits_and_times()
    {
        var assignment = FleetPassages.ToAssignment(Plan, VesselKey.ForMmsi(5), "route", "North");

        Assert.NotNull(assignment);
        Assert.Equal(("route", "North", (DateTimeOffset?)T0), (assignment.VoyageId, assignment.RouteName, assignment.Departure));
        Assert.Equal(2, assignment.Legs.Count);
        Assert.Equal(200, assignment.Legs[0].Leg.PortLimit?.TotalMetres);
        // Zero means the route sets no limit.
        Assert.Null(assignment.Legs[0].Leg.StarboardLimit);
        Assert.True(assignment.Legs[1].Leg.IsGreatCircle);
        // 12 NM at 12 knots.
        Assert.Equal(60, (assignment.Legs[0].PlannedArrival!.Value - T0).TotalMinutes, 1.0);
        Assert.Null(FleetPassages.ToAssignment(new PassagePlan([]), VesselKey.ForMmsi(5), "route"));
    }

    [Fact]
    public void A_vessel_never_heard_has_the_whole_route_left_with_its_own_draft()
    {
        var limits = FleetPassages.LimitsOf(new VesselProfile { Key = VesselKey.ForMmsi(5), Draft = Depth.FromMetres(7), MaxWindSpeed = Speed.FromKnots(30) });

        var left = FleetPassages.Remaining(Plan, assessment: null, target: null, T0.AddDays(1), limits);

        Assert.NotNull(left);
        Assert.Equal((0, 2, (DateTimeOffset?)T0), (left.FirstLegIndex, left.Legs.Count, left.Departure));
        Assert.All(left.Legs, l => Assert.Equal(7, l.Draft?.TotalMetres));
        Assert.Equal(30, left.VesselLimits!.MaxWind!.Value.TotalKnots, 3);
    }

    [Theory]
    [InlineData(10, 10)]
    [InlineData(0.1, 12)]
    public void Under_way_the_rest_starts_at_the_vessel_at_its_speed_unless_it_is_drifting(double knots, double expected)
    {
        var at = new GeoPosition(47.2, -121.8);
        var (assessment, target) = Follow(at, knots);

        var left = FleetPassages.Remaining(Plan, assessment, target, T0.AddHours(2), limits: null);

        Assert.NotNull(left);
        Assert.Equal((1, (DateTimeOffset?)T0.AddHours(2)), (left.FirstLegIndex, left.Departure));
        Assert.Equal(at, Assert.Single(left.Legs).Points[0]);
        Assert.Equal(expected, left.Legs[0].Speed!.Value.TotalKnots, 2);
    }

    [Fact]
    public void Nothing_is_left_after_arrival()
    {
        var (assessment, target) = Follow(C, 0);

        Assert.Equal(VoyageStatus.Arrived, assessment.Status);
        Assert.Null(FleetPassages.Remaining(Plan, assessment, target, T0.AddHours(3), limits: null));
    }

    private static (VoyageAssessment Assessment, TrackedTargetSnapshot Target) Follow(GeoPosition at, double knots)
    {
        var tracker = new TargetTracker();
        tracker.Ingest(new TargetObservation
        {
            Id = Id,
            SourceId = "ais",
            Timestamp = T0.AddHours(2),
            Position = at,
            CourseOverGround = Angle.FromDegrees(90),
            SpeedOverGround = Speed.FromKnots(knots),
        });
        Assert.True(tracker.TryGetTarget(Id, out var target));
        var assignment = FleetPassages.ToAssignment(Plan, VesselKey.ForMmsi(5), "route")!;
        return (new VoyageMonitor().Evaluate(assignment, target, T0.AddHours(2)), target!);
    }
}
