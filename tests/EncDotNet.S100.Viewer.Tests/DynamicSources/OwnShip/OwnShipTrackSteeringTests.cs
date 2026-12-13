using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;

/// <summary>
/// Own ship following a route by Track (own-ship UX design P6, decision Q8):
/// joining, leg speeds, turns at waypoints, stopping at the end and handing
/// back to Heading, on a fake clock.
/// </summary>
public sealed class OwnShipTrackSteeringTests
{
    // East about 7.2 km, then north about 5.6 km.
    private static readonly GeoPosition Wp1 = new(50.0, 0.0);
    private static readonly GeoPosition Wp2 = new(50.0, 0.1);
    private static readonly GeoPosition Wp3 = new(50.05, 0.1);

    private static OwnShipTrack Track(double? firstKnots = 6.0, double? secondKnots = 12.0) => new(
        "route-1",
        "Test route",
        [
            new OwnShipTrackLeg(Wp1, Wp2, IsGreatCircle: false, 463.0, 463.0, firstKnots),
            new OwnShipTrackLeg(Wp2, Wp3, IsGreatCircle: false, 463.0, 463.0, secondKnots),
        ],
        ["WP 1", "WP 2", "WP 3"]);

    private static SteerableOwnShipPositionProvider Ship(GeoPosition at, double courseDeg = 90.0, double knots = 0.0) =>
        SteerableOwnShipPositionProvider.CreateManual(new OwnShipPosition(
            at.Latitude, at.Longitude, Angle.FromDegrees(courseDeg), Speed.FromKnots(knots), DateTimeOffset.UnixEpoch));

    private static void Run(SteerableOwnShipPositionProvider ship, TimeSpan time, Func<bool>? until = null)
    {
        for (var t = TimeSpan.Zero; t < time; t += TimeSpan.FromSeconds(1))
        {
            ship.Tick(TimeSpan.FromSeconds(1));
            if (until?.Invoke() == true)
                return;
        }
    }

    private static GeoPosition Where(SteerableOwnShipPositionProvider ship) =>
        new(ship.Current!.Latitude, ship.Current.Longitude);

    [Fact]
    public void Join_inside_the_limit_steers_onto_the_leg_at_its_speed()
    {
        // 0.1 NM north of the first leg, a third of the way along.
        var at = Wgs84Geodesy.GeodesicDestination(new GeoPosition(50.0, 0.03), 0.0, 185.0);
        using var ship = Ship(at, courseDeg: 90.0, knots: 6.0);

        ship.FollowTrack(Track(), OwnShipTrackJoin.NearestPoint);

        Assert.Equal(OwnShipSteerBy.Track, ship.SteerBy);
        Assert.Equal(0, ship.Track!.LegIndex);
        Assert.Equal("WP 2", ship.Track.NextWaypointLabel);
        Assert.InRange(ship.Track.CrossTrackMetres, -190.0, -180.0);
        // North of an eastbound leg is to port, so it steers to starboard of the leg's course.
        Assert.InRange(SteerableOwnShipPositionProvider.SignedDifference(90.0, ship.OrderedCourseDeg), 1.0, 60.0);
        Assert.Equal(EngineOrder.Slow, ship.EngineOrder);

        Run(ship, TimeSpan.FromMinutes(5));

        Assert.Equal(0, ship.Track!.LegIndex);
        Assert.InRange(Math.Abs(ship.Track.CrossTrackMetres), 0.0, 15.0);
        Assert.InRange(ship.Current!.CourseOverGround!.Value.TotalDegrees, 88.0, 92.0);
        Assert.NotNull(ship.Track.TimeToNext);
    }

    [Fact]
    public void Join_past_a_waypoint_takes_the_next_leg()
    {
        // Beyond WP 2 to the east: the nearest point is the end of leg 1.
        var at = Wgs84Geodesy.GeodesicDestination(Wp2, 90.0, 100.0);
        using var ship = Ship(at, courseDeg: 0.0, knots: 6.0);

        ship.FollowTrack(Track(), OwnShipTrackJoin.NearestPoint);

        Assert.Equal(1, ship.Track!.LegIndex);
        Assert.Equal("WP 3", ship.Track.NextWaypointLabel);
    }

    [Fact]
    public void Start_at_first_waypoint_puts_own_ship_there_on_the_first_leg()
    {
        using var ship = Ship(new GeoPosition(49.9, -0.2), courseDeg: 200.0);
        ship.Hold();

        ship.FollowTrack(Track(), OwnShipTrackJoin.FirstWaypoint);

        Assert.Equal(Wp1.Latitude, ship.Current!.Latitude, 9);
        Assert.Equal(Wp1.Longitude, ship.Current.Longitude, 9);
        Assert.InRange(ship.Current.CourseOverGround!.Value.TotalDegrees, 89.9, 90.1);
        Assert.False(ship.IsHeld);
        Assert.Equal(0, ship.Track!.LegIndex);
    }

    [Fact]
    public void Each_leg_goes_at_its_passage_speed()
    {
        using var ship = Ship(Wp1);
        ship.FollowTrack(Track(firstKnots: 6.0, secondKnots: 12.0), OwnShipTrackJoin.FirstWaypoint);
        Assert.Equal(6.0, Speed.FromMetresPerSecond(ship.OrderedSpeedMs).TotalKnots, 6);

        Run(ship, TimeSpan.FromHours(1), () => ship.Track?.LegIndex == 1);

        Assert.Equal(1, ship.Track!.LegIndex);
        Assert.Equal(12.0, Speed.FromMetresPerSecond(ship.OrderedSpeedMs).TotalKnots, 6);
        Assert.Equal(EngineOrder.Full, ship.EngineOrder);
    }

    [Fact]
    public void A_leg_without_a_speed_goes_at_the_speed_ordered_before()
    {
        using var ship = Ship(Wp1, knots: 9.0);

        ship.FollowTrack(Track(firstKnots: null, secondKnots: null), OwnShipTrackJoin.FirstWaypoint);

        Assert.Equal(9.0, Speed.FromMetresPerSecond(ship.OrderedSpeedMs).TotalKnots, 6);
    }

    [Fact]
    public void Turns_at_a_waypoint_at_the_turn_rate_onto_the_next_leg()
    {
        using var ship = Ship(Wp1);
        ship.SetTurnRate(1.0);
        ship.FollowTrack(Track(firstKnots: 12.0, secondKnots: 12.0), OwnShipTrackJoin.FirstWaypoint);

        var maxRot = 0.0;
        Run(ship, TimeSpan.FromHours(1), () =>
        {
            maxRot = Math.Max(maxRot, Math.Abs(ship.RateOfTurnDegPerMin));
            return ship.Track is { LegIndex: 1 } && ship.Current!.CourseOverGround!.Value.TotalDegrees is < 5.0 or > 355.0;
        });

        // Starts the turn before the waypoint, at the wheel-over point, and turns at 1°/s.
        Assert.Equal(1, ship.Track!.LegIndex);
        Assert.Equal(60.0, maxRot, 6);
        Run(ship, TimeSpan.FromMinutes(3));
        Assert.InRange(Math.Abs(ship.Track!.CrossTrackMetres), 0.0, 60.0);
        Assert.InRange(SteerableOwnShipPositionProvider.SignedDifference(0.0, ship.Current!.CourseOverGround!.Value.TotalDegrees), -5.0, 5.0);
    }

    [Fact]
    public void Stops_held_at_the_last_waypoint_and_steers_by_heading_again()
    {
        using var ship = Ship(Wp1);
        ship.FollowTrack(Track(), OwnShipTrackJoin.FirstWaypoint);

        Run(ship, TimeSpan.FromHours(2), () => ship.SteerBy == OwnShipSteerBy.Heading);
        Assert.Equal(OwnShipSteerBy.Heading, ship.SteerBy);
        Assert.Null(ship.Track);
        Assert.True(ship.IsHeld);
        Assert.Equal(EngineOrder.Full, ship.ResumeEngineOrder);

        Run(ship, TimeSpan.FromMinutes(2));
        Assert.Equal(0.0, ship.Current!.SpeedOverGround!.Value.TotalMetresPerSecond);
        Assert.InRange(Wgs84Geodesy.GeodesicDistanceMetres(Where(ship), Wp3), 0.0, 60.0);
    }

    [Fact]
    public void Steer_by_heading_takes_control_at_the_current_heading_and_speed()
    {
        using var ship = Ship(Wp1);
        ship.FollowTrack(Track(), OwnShipTrackJoin.FirstWaypoint);
        Run(ship, TimeSpan.FromMinutes(2));
        var course = ship.Current!.CourseOverGround!.Value.TotalDegrees;

        ship.SteerByHeading();

        Assert.Equal(OwnShipSteerBy.Heading, ship.SteerBy);
        Assert.Null(ship.Track);
        Assert.Equal(course, ship.OrderedCourseDeg, 6);
        Assert.Equal(EngineOrder.Slow, ship.EngineOrder);
        Assert.Equal(0.0, ship.RateOfTurnDegPerMin);
    }

    [Fact]
    public void Ordering_a_course_or_speed_hands_back_to_heading()
    {
        using var ship = Ship(Wp1);
        ship.FollowTrack(Track(), OwnShipTrackJoin.FirstWaypoint);

        ship.StepEngineOrder(1);

        Assert.Equal(OwnShipSteerBy.Heading, ship.SteerBy);
        Assert.Equal(EngineOrder.Half, ship.EngineOrder);

        ship.FollowTrack(Track(), OwnShipTrackJoin.FirstWaypoint);
        ship.SetCourse(180.0);

        Assert.Equal(OwnShipSteerBy.Heading, ship.SteerBy);
        Assert.Equal(180.0, ship.OrderedCourseDeg);
    }

    [Fact]
    public void Moving_own_ship_keeps_track_and_rejoins_from_there()
    {
        using var ship = Ship(Wp1);
        ship.FollowTrack(Track(), OwnShipTrackJoin.FirstWaypoint);

        var beside = Wgs84Geodesy.GeodesicDestination(new GeoPosition(50.03, 0.1), 270.0, 100.0);
        ship.SetState(beside.Latitude, beside.Longitude);

        Assert.Equal(OwnShipSteerBy.Track, ship.SteerBy);
        Assert.Equal(1, ship.Track!.LegIndex);
    }

    [Fact]
    public void Update_track_follows_an_edited_route()
    {
        using var ship = Ship(Wp1);
        ship.FollowTrack(Track(), OwnShipTrackJoin.FirstWaypoint);

        ship.UpdateTrack(Track(firstKnots: 3.0));

        Assert.Equal(EngineOrder.DeadSlow, ship.EngineOrder);
    }

    [Fact]
    public void Track_from_route_uses_effective_speeds_limits_and_labels()
    {
        var route = new Routing.Route(name: "Solent");
        route.AppendWaypoint(Wp1);
        route.AppendWaypoint(Wp2).Name = "Fairway";
        route.AppendWaypoint(Wp3);
        route.SetPassageValue(Routing.RoutePassageField.Speed, 8.0);
        route.SetLegOverride(1, Routing.RoutePassageField.Speed, 10.0);

        var track = OwnShipTrack.From(route)!;

        Assert.Equal(["WP 1", "Fairway", "WP 3"], track.WaypointLabels);
        Assert.Equal(8.0, track.Legs[0].SpeedKnots);
        Assert.Equal(10.0, track.Legs[1].SpeedKnots);
        Assert.Equal(OwnShipTrack.DefaultCrossTrackLimitMetres, track.Legs[0].PortLimitMetres);
    }

    [Fact]
    public void Following_keeps_own_ship_on_the_route_for_Traffic_ahead()
    {
        // Traffic ahead places own ship with RouteProgress.Locate on the active route's legs.
        EncounterRouteLeg[] legs =
        [
            new() { Start = Wp1, End = Wp2 },
            new() { Start = Wp2, End = Wp3 },
        ];
        using var ship = Ship(new GeoPosition(50.003, 0.02), courseDeg: 300.0, knots: 6.0);
        ship.FollowTrack(Track(), OwnShipTrackJoin.NearestPoint);

        for (var minute = 0; minute < 20; minute++)
        {
            Run(ship, TimeSpan.FromMinutes(1));
            var fix = ship.Current!;
            var progress = RouteProgress.Locate(legs, new EncounterParticipant
            {
                Id = TargetId.OwnShip,
                Position = Where(ship),
                CourseOverGround = fix.CourseOverGround,
                SpeedOverGround = fix.SpeedOverGround,
            });
            Assert.NotNull(progress);
            Assert.Equal(ship.Track!.LegIndex, progress.LegIndex);
        }
    }
}
