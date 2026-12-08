using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Tests;

/// <summary>Where a vessel is on its route (<see cref="RouteProgress"/>), and whom it meets on the rest of it.</summary>
public sealed class RouteEncounterTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 14, 0, 0, TimeSpan.Zero);
    private static readonly GeoPosition Origin = new(47.60, -122.40);
    private static readonly EncounterThresholds HalfHour = EncounterThresholds.Default with { MaxTcpa = TimeSpan.FromMinutes(30) };

    [Fact]
    public void A_vessel_beside_a_leg_is_on_it_within_the_limit_of_its_side()
    {
        // North, 5 NM; 0.1 NM to port, 0.4 NM to starboard.
        var legs = new[]
        {
            Leg(Origin, At(Origin, 0, 5)) with
            {
                PortLimit = Length.FromNauticalMiles(0.1),
                StarboardLimit = Length.FromNauticalMiles(0.4),
            },
        };
        var middle = At(Origin, 0, 2);

        Assert.Null(RouteProgress.Locate(legs, Vessel(At(middle, 270, 0.2), 0)));
        Assert.Null(RouteProgress.Locate(legs, Vessel(At(middle, 90, 0.5), 0)));
        var starboard = Located(legs, Vessel(At(middle, 90, 0.3), 0));
        Assert.Equal(0.3, starboard.CrossTrack.TotalNauticalMiles, 3);
        Assert.Equal(-0.05, Located(legs, Vessel(At(middle, 270, 0.05), 0)).CrossTrack.TotalNauticalMiles, 3);
    }

    [Fact]
    public void A_side_without_a_limit_allows_a_quarter_mile()
    {
        var legs = Route(Origin, At(Origin, 0, 5));
        var middle = At(Origin, 0, 2);

        Assert.NotNull(RouteProgress.Locate(legs, Vessel(At(middle, 90, 0.24), 0)));
        Assert.Null(RouteProgress.Locate(legs, Vessel(At(middle, 90, 0.26), 0)));
        Assert.Null(RouteProgress.Locate(legs, Vessel(At(middle, 90, 0.2), 0), defaultLimit: Length.FromNauticalMiles(0.1)));
    }

    [Fact]
    public void The_distance_to_go_runs_over_the_remaining_legs()
    {
        var turn = At(Origin, 0, 5);
        var legs = Route(Origin, turn, At(turn, 90, 3));

        Assert.Equal(6, Located(legs, Vessel(At(Origin, 0, 2), 0)).DistanceToGo.TotalNauticalMiles, 2);
        Assert.Equal(2, Located(legs, Vessel(At(turn, 90, 1), 90)).DistanceToGo.TotalNauticalMiles, 2);
    }

    [Fact]
    public void A_vessel_going_the_other_way_isnt_on_the_route()
    {
        var legs = Route(Origin, At(Origin, 0, 5));
        var middle = At(Origin, 0, 2);

        Assert.Null(RouteProgress.Locate(legs, Vessel(middle, 180)));
        Assert.NotNull(RouteProgress.Locate(legs, Vessel(middle, 80)));
        // Drifting: the course says nothing.
        Assert.NotNull(RouteProgress.Locate(legs, Vessel(middle, 180, knots: 0.1)));
    }

    [Fact]
    public void A_vessel_past_the_last_waypoint_isnt_on_the_route()
    {
        var end = At(Origin, 0, 5);
        var legs = Route(Origin, end);

        var before = Located(legs, Vessel(At(end, 180, 0.05), 0));
        Assert.Null(RouteProgress.Locate(legs, Vessel(At(end, 0, 0.05), 0), before));
        Assert.Null(RouteProgress.Locate(legs, Vessel(At(end, 0, 0.05), 0)));
    }

    [Fact]
    public void A_vessel_just_short_of_the_first_waypoint_is_on_the_first_leg()
    {
        var legs = Route(Origin, At(Origin, 0, 5));

        Assert.Equal(5.1, Located(legs, Vessel(At(Origin, 180, 0.1), 0)).DistanceToGo.TotalNauticalMiles, 2);
        Assert.Null(RouteProgress.Locate(legs, Vessel(At(Origin, 180, 0.5), 0)));
    }

    [Fact]
    public void Where_the_route_doubles_back_the_course_tells_the_legs_apart()
    {
        var far = At(Origin, 0, 5);
        var legs = Route(Origin, far, Origin);
        var middle = At(Origin, 0, 2);

        Assert.Equal(0, Located(legs, Vessel(middle, 0)).LegIndex);
        Assert.Equal(1, Located(legs, Vessel(middle, 180)).LegIndex);
    }

    [Fact]
    public void Where_the_route_crosses_itself_the_vessel_stays_on_its_leg()
    {
        // East, then a loop round to cross the first leg northward.
        var a = Origin;
        var b = At(a, 90, 4);
        var c = At(b, 180, 2);
        var d = At(c, 270, 2);
        var e = At(d, 0, 4);
        var legs = Route(a, b, c, d, e);
        var crossing = At(a, 90, 2);

        Assert.Equal(0, Located(legs, Vessel(crossing, 90)).LegIndex);
        Assert.Equal(3, Located(legs, Vessel(crossing, 0)).LegIndex);

        // A 60° swing right on the crossing, such as avoiding someone, doesn't move it.
        var before = Located(legs, Vessel(At(crossing, 270, 0.1), 90));
        Assert.Equal(0, Located(legs, Vessel(crossing, 30), before).LegIndex);
    }

    [Fact]
    public void A_second_lap_over_the_same_legs_keeps_its_leg()
    {
        var b = At(Origin, 90, 3);
        var c = At(b, 0, 3);
        var legs = Route(Origin, b, c, Origin, b, c);
        var middle = At(Origin, 90, 1.5);

        Assert.Equal(0, Located(legs, Vessel(middle, 90)).LegIndex);
        var secondLap = Located(legs, Vessel(At(Origin, 90, 1), 90)) with { LegIndex = 3 };
        Assert.Equal(3, Located(legs, Vessel(middle, 90), secondLap).LegIndex);
    }

    [Fact]
    public void The_leg_changes_once_in_a_turn()
    {
        var turn = At(Origin, 0, 5);
        var legs = Route(Origin, turn, At(turn, 90, 5));
        RouteProgress? progress = null;
        var seen = new List<int>();

        // Up to the corner, cut it with a steady turn and a jittering course, and away east.
        for (var i = -20; i <= 20; i++)
        {
            var position = i < 0 ? At(turn, 180, -i * 0.02) : At(turn, 90, i * 0.02);
            var course = Math.Clamp(45 + (i * 9), 0, 90) + (i % 2 == 0 ? 6 : -6);
            progress = Located(legs, Vessel(position, course), progress);
            seen.Add(progress.LegIndex);
        }

        Assert.Equal(0, seen[0]);
        Assert.Equal(1, seen[^1]);
        Assert.Equal(seen.Order(), seen);
    }

    [Fact]
    public void A_vessel_turning_at_a_hairpin_stays_on_the_leg_it_comes_from()
    {
        var far = At(Origin, 0, 5);
        var legs = Route(Origin, far, At(far, 170, 5));
        var before = Located(legs, Vessel(At(far, 180, 0.05), 0));

        // 0.05 NM past the waypoint, not turned yet.
        var past = Located(legs, Vessel(At(far, 0, 0.05), 0), before);
        Assert.Equal(0, past.LegIndex);
        Assert.Equal(1, Located(legs, Vessel(At(far, 0, 0.05), 170), past).LegIndex);
    }

    [Fact]
    public void Short_legs_passed_between_two_fixes_are_skipped()
    {
        var b = At(Origin, 0, 1);
        var c = At(b, 10, 0.05);
        var d = At(c, 20, 0.05);
        var legs = Route(Origin, b, c, d, At(d, 30, 3));
        var before = Located(legs, Vessel(At(Origin, 0, 0.95), 0));

        Assert.Equal(3, Located(legs, Vessel(At(d, 30, 0.1), 30), before).LegIndex);
    }

    [Fact]
    public void A_vessel_moved_elsewhere_on_the_route_is_found_again()
    {
        var b = At(Origin, 0, 5);
        var c = At(b, 90, 5);
        var legs = Route(Origin, b, c, At(c, 0, 5));
        var before = Located(legs, Vessel(At(Origin, 0, 1), 0));

        Assert.Equal(2, Located(legs, Vessel(At(c, 0, 2), 0), before).LegIndex);
    }

    [Fact]
    public void A_long_leg_is_followed_as_a_rhumb_line_or_a_great_circle()
    {
        // Along 50° N across the Atlantic the great circle runs far north of the parallel.
        var west = new GeoPosition(50, -60);
        var east = new GeoPosition(50, -10);
        var rhumb = new[] { Leg(west, east) };
        var greatCircle = new[] { Leg(west, east) with { IsGreatCircle = true } };
        var onRhumb = Vessel(new GeoPosition(50, -35), 90);
        var onGreatCircle = Vessel(Wgs84Geodesy.GeodesicInterpolate(west, east, 0.5), 90);

        Assert.Equal(0, Located(rhumb, onRhumb).CrossTrack.TotalMetres, 0);
        Assert.Null(RouteProgress.Locate(greatCircle, onRhumb));
        Assert.Equal(0, Located(greatCircle, onGreatCircle).CrossTrack.TotalMetres, 0);
        Assert.Null(RouteProgress.Locate(rhumb, onGreatCircle));
    }

    [Fact]
    public void A_leg_across_the_antimeridian_is_followed()
    {
        var legs = Route(new GeoPosition(10, 179.9), new GeoPosition(10, -179.9));

        var progress = Located(legs, Vessel(new GeoPosition(10.001, -179.99), 90));
        Assert.InRange(progress.CrossTrack.TotalMetres, -112, -109);
        Assert.InRange(progress.DistanceToGo.TotalNauticalMiles, 5.2, 5.4);
    }

    [Fact]
    public void A_route_without_legs_or_with_a_repeated_waypoint_is_tolerated()
    {
        Assert.Null(RouteProgress.Locate([], Vessel(Origin, 0)));
        var b = At(Origin, 0, 2);
        var legs = Route(Origin, b, b, At(b, 0, 2));
        Assert.Equal(2, Located(legs, Vessel(At(b, 0, 1), 0), Located(legs, Vessel(At(Origin, 0, 1), 0))).LegIndex);
    }

    [Fact]
    public void Encounters_start_from_the_vessel_not_the_first_waypoint()
    {
        // 1 NM short of the turn at 12 kn: the turn in 5 minutes, 1 NM down the next leg in 10.
        var turn = At(Origin, 0, 6);
        var legs = Route(Origin, turn, At(turn, 90, 4));
        var own = Vessel(At(turn, 180, 1), 0);
        var meeting = At(turn, 90, 1);
        var target = Vessel(At(meeting, 180, 2), 0, mmsi: 2);

        var hit = Assert.Single(Evaluate(legs, own, [target]));

        Assert.Equal(1, hit.LegIndex);
        Assert.InRange(hit.Tcpa.TotalMinutes, 9.9, 10.1);
        Assert.Equal(Now + hit.Tcpa, hit.TimeAtCpa);
        Assert.InRange(hit.Cpa.TotalMetres, 0, 15);
        Assert.InRange(Wgs84Geodesy.GeodesicDistanceMetres(meeting, hit.RoutePositionAtCpa), 0, 30);
        Assert.True(hit.IsDangerous);
    }

    [Theory]
    [InlineData(0, 270)] // From the north, port of an eastbound leg.
    [InlineData(180, 90)]
    [InlineData(90, 0)]
    [InlineData(270, 180)]
    public void The_approach_bearing_is_from_the_routes_course(double from, double expected)
    {
        var legs = Route(Origin, At(Origin, 90, 10));
        var own = Vessel(Origin, 90, knots: 6);
        var meeting = At(Origin, 90, 1);
        // 10 minutes to the meeting point. One from astern covers 3 NM.
        var target = Vessel(At(meeting, from, 3), from + 180, knots: 18, mmsi: 2);

        var hit = Assert.Single(Evaluate(legs, own, [target]));
        var off = Math.Abs(hit.ApproachBearing.TotalDegrees - expected);
        Assert.InRange(Math.Min(off, 360 - off), 0, 3);
    }

    [Fact]
    public void The_vessels_own_offset_from_the_leg_counts()
    {
        // 0.2 NM to starboard of a long leg north, meeting one stopped 0.3 NM to starboard of it.
        var legs = Route(Origin, At(Origin, 0, 20));
        var own = Vessel(At(At(Origin, 0, 5), 90, 0.2), 0);
        var stopped = Vessel(At(At(Origin, 0, 6), 90, 0.3), 0, knots: 0, mmsi: 2);

        var hit = Assert.Single(Evaluate(legs, own, [stopped]));
        Assert.InRange(hit.Cpa.TotalNauticalMiles, 0.1, 0.13);
    }

    [Fact]
    public void Prediction_stops_at_the_end_of_the_route()
    {
        // Arrives after 5 minutes with the target 1 NM off. Were the route longer, it would come within 0.71 NM.
        var end = At(Origin, 0, 1);
        var target = Vessel(At(At(end, 0, 1), 90, 1), 270, mmsi: 2);
        var limits = HalfHour with { MaxCpa = Length.FromNauticalMiles(0.8) };

        var hit = Assert.Single(Evaluate(Route(Origin, end), Vessel(Origin, 0), [target], limits));
        Assert.Equal(5, hit.Tcpa.TotalMinutes, 1);
        Assert.False(hit.IsDangerous);
        Assert.True(Assert.Single(Evaluate(Route(Origin, At(end, 0, 5)), Vessel(Origin, 0), [target], limits)).IsDangerous);
    }

    [Fact]
    public void Prediction_stops_at_the_horizon()
    {
        var legs = Route(Origin, At(Origin, 0, 20));
        // Met head on after 40 minutes: 16 NM at 12 + 12 kn.
        var target = Vessel(At(Origin, 0, 16), 180, mmsi: 2);

        Assert.Empty(Evaluate(legs, Vessel(Origin, 0), [target]));
        var longer = HalfHour with { LookaheadHorizon = TimeSpan.FromMinutes(45), MaxTcpa = TimeSpan.FromMinutes(45) };
        Assert.True(Assert.Single(Evaluate(legs, Vessel(Origin, 0), [target], longer)).IsDangerous);
    }

    [Fact]
    public void Targets_that_cant_come_close_are_left_out()
    {
        var legs = Route(Origin, At(Origin, 0, 20));
        var near = Vessel(At(Origin, 270, 2), 270, mmsi: 2);
        var far = Vessel(At(Origin, 270, 40), 90, mmsi: 3);

        Assert.Equal(TargetId.ForMmsi(2), Assert.Single(Evaluate(legs, Vessel(Origin, 0), [near, far])).TargetId);
    }

    [Fact]
    public void A_target_already_going_away_is_closest_now()
    {
        var legs = Route(Origin, At(Origin, 0, 20));
        var astern = Vessel(At(Origin, 180, 0.3), 180, mmsi: 2);

        var hit = Assert.Single(Evaluate(legs, Vessel(Origin, 0), [astern]));
        Assert.Equal(TimeSpan.Zero, hit.Tcpa);
        Assert.Equal(0.3, hit.Cpa.TotalNauticalMiles, 2);
    }

    [Fact]
    public void A_target_keeping_station_is_closest_now()
    {
        var legs = Route(Origin, At(Origin, 0, 20));
        var abeam = Vessel(At(Origin, 90, 0.3), 0, mmsi: 2);

        Assert.Equal(TimeSpan.Zero, Assert.Single(Evaluate(legs, Vessel(Origin, 0), [abeam])).Tcpa);
    }

    [Fact]
    public void A_target_without_a_course_stays_where_it_is()
    {
        var legs = Route(Origin, At(Origin, 0, 20));
        var buoyed = new EncounterParticipant
        {
            Id = TargetId.ForMmsi(2),
            Position = At(Origin, 0, 2),
            SpeedOverGround = Speed.FromKnots(5),
        };

        var hit = Assert.Single(Evaluate(legs, Vessel(Origin, 0), [buoyed]));
        Assert.Equal(buoyed.Position, hit.TargetPositionAtCpa);
        Assert.Equal(10, hit.Tcpa.TotalMinutes, 1);
    }

    [Fact]
    public void A_great_circle_leg_at_high_latitude_bends_away_from_the_rhumb_line()
    {
        // 70° N, 40 kn for 30 minutes along a leg of 40° of longitude.
        var start = new GeoPosition(70, 0);
        var end = new GeoPosition(70, 40);
        var rhumb = Leg(start, end);
        var greatCircle = rhumb with { IsGreatCircle = true };
        var along = Wgs84Geodesy.GeodesicInterpolate(start, end, 15 * 1852 / Wgs84Geodesy.GeodesicDistanceMetres(start, end));
        var stopped = Vessel(along, 0, knots: 0, mmsi: 2);
        var bearing = Wgs84Geodesy.GeodesicInitialBearingDegrees(start, end);

        Assert.InRange(Assert.Single(Evaluate([greatCircle], Vessel(start, bearing, knots: 40), [stopped])).Cpa.TotalMetres, 0, 5);
        Assert.InRange(Assert.Single(Evaluate([rhumb], Vessel(start, 90, knots: 40), [stopped])).Cpa.TotalNauticalMiles, 4, 6);
    }

    [Fact]
    public void A_speed_of_nil_and_a_leg_outside_the_route_are_refused()
    {
        var legs = Route(Origin, At(Origin, 0, 5));
        var progress = Located(legs, Vessel(Origin, 0));

        Assert.Throws<ArgumentOutOfRangeException>(() => EncounterAnalyzer.EvaluateAgainstRoute(legs, progress, default, [], Now));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            EncounterAnalyzer.EvaluateAgainstRoute(legs, progress with { LegIndex = 1 }, Speed.FromKnots(5), [], Now));
    }

    private static IReadOnlyList<RouteEncounterAssessment> Evaluate(
        IReadOnlyList<EncounterRouteLeg> legs,
        EncounterParticipant own,
        IEnumerable<EncounterParticipant> targets,
        EncounterThresholds? thresholds = null) =>
        EncounterAnalyzer.EvaluateAgainstRoute(
            legs,
            Located(legs, own),
            Assert.NotNull(own.SpeedOverGround),
            targets,
            Now,
            thresholds ?? HalfHour);

    private static RouteProgress Located(
        IReadOnlyList<EncounterRouteLeg> legs, EncounterParticipant vessel, RouteProgress? previous = null)
    {
        var progress = RouteProgress.Locate(legs, vessel, previous);
        Assert.NotNull(progress);
        return progress;
    }

    private static EncounterRouteLeg[] Route(params GeoPosition[] waypoints) =>
        [.. waypoints.Zip(waypoints.Skip(1), Leg)];

    private static EncounterRouteLeg Leg(GeoPosition start, GeoPosition end) => new() { Start = start, End = end };

    private static GeoPosition At(GeoPosition from, double bearing, double nauticalMiles) =>
        Wgs84Geodesy.RhumbDestination(from, bearing, nauticalMiles * 1852);

    private static EncounterParticipant Vessel(GeoPosition position, double course, double knots = 12, uint mmsi = 1) => new()
    {
        Id = TargetId.ForMmsi(mmsi),
        Position = position,
        CourseOverGround = Angle.FromDegrees(course),
        SpeedOverGround = Speed.FromKnots(knots),
    };
}
