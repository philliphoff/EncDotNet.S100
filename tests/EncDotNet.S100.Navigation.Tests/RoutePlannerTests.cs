using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation.Tests;

/// <summary>The route planner (#1560) over fake masks and depths.</summary>
public sealed class RoutePlannerTests
{
    // Open water 10 m deep, with a land wall along 0.01° east from 0.004° north
    // to the top, and a gap below it: the way from west to east goes south of it.
    private static readonly RouteCheckSources Wall = Sources(
        p => Math.Abs(p.Longitude - 0.01) < 0.0011 && p.Latitude > 0.004 ? WaterMaskClass.Land : WaterMaskClass.Water,
        (_, _) => 10);

    [Fact]
    public void Open_water_is_one_straight_leg()
    {
        var plan = Plan(Sources(_ => WaterMaskClass.Water, (_, _) => 10), new(0.01, 0.0), new(0.01, 0.02));

        Assert.Equal(2, plan.Waypoints.Count);
        Assert.InRange(plan.DistanceMeters, 2_200, 2_250);
        Assert.All(plan.Stops, s => Assert.False(s.Moved));
    }

    [Fact]
    public void A_wall_is_rounded_with_few_waypoints()
    {
        var plan = Plan(Wall, new(0.012, 0.004), new(0.012, 0.016));

        Assert.InRange(plan.Waypoints.Count, 3, 5);
        Assert.All(plan.Waypoints.Skip(1).SkipLast(1), w => Assert.True(w.Latitude < 0.004));
        AssertNoLand(plan.Waypoints, Wall.WaterMask!);
        Assert.True(plan.DistanceMeters > 1_400);
    }

    [Fact]
    public void A_stop_on_land_moves_to_water_and_says_so()
    {
        var plan = Plan(Wall, new(0.012, 0.0101), new(0.012, 0.016));

        var from = plan.Stops[0];
        Assert.True(from.Moved);
        Assert.Equal("land", from.Reason);
        Assert.Equal(WaterMaskClass.Water, Wall.WaterMask!.Classify(from.Position));
        Assert.Equal(from.Position, plan.Waypoints[0]);
    }

    [Fact]
    public void Via_points_make_one_route_with_a_leg_each()
    {
        var plan = Plan(Wall, new(0.012, 0.004), new(0.012, 0.016), via: [new(0.002, 0.01)]);

        Assert.Equal(2, plan.Legs.Count);
        Assert.Equal((0, 1), (plan.Legs[0].From, plan.Legs[0].To));
        Assert.Equal(plan.Legs[0].Points[^1], plan.Legs[1].Points[0]);
        Assert.Equal(plan.Legs.Sum(l => l.Points.Count) - 1, plan.Waypoints.Count);
        Assert.Equal(plan.Legs.Sum(l => l.DistanceMeters), plan.DistanceMeters, 3);
    }

    [Fact]
    public void Shoal_water_is_avoided_away_from_the_stops_but_allowed_at_them()
    {
        // 1 m east of 0.015°: too shallow for 2 m, deep enough for a 0.8 m berth.
        var sources = Sources(_ => WaterMaskClass.Water, (_, lon) => lon > 0.015 ? 1 : 10);
        var into = new RoutePlanRequest([new(0.01, 0.0), new(0.01, 0.0165)], 2) { BerthDepthMeters = 0.8, BerthRadiusMeters = 300, CellMeters = 20 };

        var result = RoutePlanner.Plan(sources, into, TestContext.Current.CancellationToken);

        Assert.NotNull(result.Plan);
        Assert.False(result.Plan!.Stops[1].Moved);

        var across = RoutePlanner.Plan(sources, into with { Stops = [new(0.01, 0.0), new(0.01, 0.03)] }, TestContext.Current.CancellationToken);
        Assert.Null(across.Plan);
        Assert.Equal("no_navigable_way", across.Failure!.Reason);
        Assert.Equal(0, across.Failure.LegIndex);
    }

    [Fact]
    public void The_route_keeps_its_clearance_from_land()
    {
        // A 1.1 km wide channel between land north of 0.015° and south of 0.005°.
        var sources = Sources(p => p.Latitude > 0.015 || p.Latitude < 0.005 ? WaterMaskClass.Land : WaterMaskClass.Water, (_, _) => 10);

        var plan = Plan(sources, new(0.01, 0.0), new(0.01, 0.03), clearance: 300);

        Assert.All(plan.Legs, l => Assert.True(l.LeastClearanceMeters >= 300));
    }

    [Fact]
    public void A_preferred_area_draws_the_route_into_it()
    {
        // Open water; a fairway along the south side.
        var sources = Sources(_ => WaterMaskClass.Water, (_, _) => 10);
        var fairway = new SurfacePart(
            [new(0.0, 0.0), new(0.0, 0.03), new(0.003, 0.03), new(0.003, 0.0), new(0.0, 0.0)],
            []);
        var request = new RoutePlanRequest([new(0.006, 0.002), new(0.006, 0.028)], 2) { CellMeters = 20, PreferredAreas = [fairway], PreferredCostFactor = 0.3 };

        var plan = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken).Plan!;

        Assert.Contains(plan.Waypoints, w => w.Latitude < 0.003);
    }

    [Fact]
    public void A_low_bridge_blocks_a_tall_vessel_and_forces_a_detour_while_a_low_vessel_passes_underneath()
    {
        // Open water 10 m deep, with a 15 m vertical-clearance bridge span running
        // north from 0.004° along 0.01° east; open water continues south of 0.004°.
        var cell = new FakeCell("101BRIDGE", 12_000);
        var span = new RouteChartFeature(
            RouteChartFeatureKind.Alerted,
            cell,
            "1",
            "SpanFixed",
            [],
            [[new GeoPosition(0.004, 0.01), new GeoPosition(0.025, 0.01)]])
        {
            VerticalClearanceMeters = 15,
            Alerts = [new RouteChartAlert(RouteFindingAlert.NavHazard)],
        };
        var sources = new RouteCheckSources
        {
            WaterMask = new FakeMask(_ => WaterMaskClass.Water),
            Depth = new FakeDepth((_, _) => FakeDepth.DepthArea(10)),
            Charts = new FakeCharts([cell], [span]),
        };

        // Tall vessel (safety height 20 m > 15 m) detours south around the bridge.
        var tall = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.012, 0.004), new(0.012, 0.016)], 2) { CellMeters = 20, SafetyHeightMeters = 20 },
            TestContext.Current.CancellationToken).Plan!;
        Assert.InRange(tall.Waypoints.Count, 3, 5);
        Assert.All(tall.Waypoints.Skip(1).SkipLast(1), w => Assert.True(w.Latitude < 0.004));
        Assert.True(tall.DistanceMeters > 1_400);

        // Low vessel (safety height 10 m < 15 m) goes straight underneath.
        var low = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.012, 0.004), new(0.012, 0.016)], 2) { CellMeters = 20, SafetyHeightMeters = 10 },
            TestContext.Current.CancellationToken).Plan!;
        Assert.Equal(2, low.Waypoints.Count);
        Assert.InRange(low.DistanceMeters, 1_300, 1_360);

        // Without a safety height, the vessel passes straight underneath.
        var unset = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.012, 0.004), new(0.012, 0.016)], 2) { CellMeters = 20 },
            TestContext.Current.CancellationToken).Plan!;
        Assert.Equal(2, unset.Waypoints.Count);
        Assert.InRange(unset.DistanceMeters, 1_300, 1_360);

        // A stop requested right under the low bridge snaps clear for a tall vessel.
        var snapped = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.012, 0.01), new(0.012, 0.016)], 2) { CellMeters = 20, SafetyHeightMeters = 20 },
            TestContext.Current.CancellationToken).Plan!;
        Assert.True(snapped.Stops[0].Moved);
        Assert.Equal("hazard", snapped.Stops[0].Reason);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    public void Invalid_safety_height_is_refused(double safetyHeight)
    {
        Assert.Throws<ArgumentException>(() => RoutePlanner.Plan(
            Wall,
            new RoutePlanRequest([new(0.012, 0.004), new(0.012, 0.016)], 2) { SafetyHeightMeters = safetyHeight },
            TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentOutOfRangeException>(() => NavigableSnap.Snap(
            Wall,
            new(0.012, 0.004),
            new NavigableSnapRequest(2, SafetyHeightMeters: safetyHeight),
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Tidal_bar_opens_with_positive_water_level_and_stays_closed_on_datum_mismatch()
    {
        // Deep 10 m west and east, separated by a 1.5 m tidal bar across 0.008..0.012° (LAT datum).
        var barSources = Sources(
            _ => WaterMaskClass.Water,
            (_, lon) => lon is >= 0.008 and <= 0.012 ? 1.5 : 10.0);
        var baseRequest = new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], MinimumDepthMeters: 2.0) { CellMeters = 20 };

        // At static chart datum, the 1.5 m bar blocks the 2.0 m route.
        var staticResult = RoutePlanner.Plan(barSources, baseRequest, TestContext.Current.CancellationToken);
        Assert.Null(staticResult.Plan);
        Assert.Equal("no_navigable_way", staticResult.Failure!.Reason);

        // With +1.0 m water level on matching datum (LAT), the bar becomes 2.5 m and the route succeeds.
        var highTide = new WaterLevelSnapshot(FakeWater.Constant(1.0, Fixture.Lat), Fixture.Departure.UtcDateTime);
        var openedResult = RoutePlanner.Plan(barSources, baseRequest with { WaterLevel = highTide }, TestContext.Current.CancellationToken);
        Assert.NotNull(openedResult.Plan);
        Assert.Equal(2, openedResult.Plan!.Waypoints.Count);
        Assert.True(openedResult.Plan.Legs[0].LeastDepthMeters >= 2.5);

        // With +1.0 m water level on a mismatched datum (MLLW != LAT), the bar stays closed conservatively.
        var mismatchedTide = new WaterLevelSnapshot(FakeWater.Constant(1.0, Fixture.Mllw), Fixture.Departure.UtcDateTime);
        var mismatchedResult = RoutePlanner.Plan(barSources, baseRequest with { WaterLevel = mismatchedTide }, TestContext.Current.CancellationToken);
        Assert.Null(mismatchedResult.Plan);
        Assert.Equal("no_navigable_way", mismatchedResult.Failure!.Reason);
    }

    [Fact]
    public void Marginal_channel_closes_under_negative_tide()
    {
        // 2.2 m bar across 0.008..0.012°: passable at 2.0 m static chart datum, blocked at -0.5 m tide (1.7 m).
        var sources = Sources(
            _ => WaterMaskClass.Water,
            (_, lon) => lon is >= 0.008 and <= 0.012 ? 2.2 : 10.0);
        var request = new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], MinimumDepthMeters: 2.0) { CellMeters = 20 };

        var staticResult = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken);
        Assert.NotNull(staticResult.Plan);

        var lowTide = new WaterLevelSnapshot(FakeWater.Constant(-0.5, Fixture.Lat), Fixture.Departure.UtcDateTime);
        var closedResult = RoutePlanner.Plan(sources, request with { WaterLevel = lowTide }, TestContext.Current.CancellationToken);
        Assert.Null(closedResult.Plan);
        Assert.Equal("no_navigable_way", closedResult.Failure!.Reason);
    }

    [Fact]
    public void NavigableSnap_respects_water_level_when_judging_a_stop()
    {
        // Uniform 1.5 m water on LAT; minimum depth 2.0 m.
        var sources = Sources(_ => WaterMaskClass.Water, (_, _) => 1.5);
        var point = new GeoPosition(0.01, 0.01);

        var atDatum = NavigableSnap.Snap(sources, point, new NavigableSnapRequest(2.0, SearchRadiusMeters: 500), TestContext.Current.CancellationToken);
        Assert.Equal(NavigableSnapStatus.NotFound, atDatum.Status);
        Assert.Equal("shoal", atDatum.Reason);

        var highTide = new WaterLevelSnapshot(FakeWater.Constant(1.0, Fixture.Lat), Fixture.Departure.UtcDateTime);
        var withTide = NavigableSnap.Snap(sources, point, new NavigableSnapRequest(2.0, SearchRadiusMeters: 500, WaterLevel: highTide), TestContext.Current.CancellationToken);
        Assert.Equal(NavigableSnapStatus.Navigable, withTide.Status);
        Assert.Equal(2.5, withTide.DepthMeters);
    }

    [Fact]
    public void Fewer_than_two_stops_are_refused() =>
        Assert.Throws<ArgumentException>(() => RoutePlanner.Plan(Wall, new RoutePlanRequest([new(0, 0)], 2), TestContext.Current.CancellationToken));

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Directed_lane_with_non_finite_orientation_is_refused(double orientation)
    {
        var lane = new RouteDirectedLane(Rect(0.005, 0.005, 0.015, 0.010), orientation);
        var request = new RoutePlanRequest([new(0.002, 0.007), new(0.018, 0.007)], 2) { DirectedLanes = [lane] };

        Assert.Throws<ArgumentException>(() => RoutePlanner.Plan(Wall, request, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Parallel_opposing_tss_lanes_route_each_direction_into_its_matching_lane()
    {
        // Channel between land west of 0.004° and east of 0.016°, split into a
        // southbound west lane (180°) and a northbound east lane (0°).
        var sources = Sources(
            p => p.Longitude < 0.004 || p.Longitude > 0.016 ? WaterMaskClass.Land : WaterMaskClass.Water,
            (_, _) => 10);
        RouteDirectedLane[] lanes =
        [
            new(Rect(0.005, 0.004, 0.025, 0.010), 180),
            new(Rect(0.005, 0.010, 0.025, 0.016), 0),
        ];

        // Start/end aligned with the southbound west lane (0.007°): going north must
        // swing east into the northbound lane (>= 0.010°) rather than run up the west lane.
        var northbound = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.002, 0.007), new(0.028, 0.007)], 2) { CellMeters = 20, DirectedLanes = lanes },
            TestContext.Current.CancellationToken).Plan;
        Assert.NotNull(northbound);
        AssertInBand(northbound!.Waypoints, 0.008, 0.022, p => p.Longitude >= 0.010);

        // Start/end aligned with the northbound east lane (0.013°): going south must
        // swing west into the southbound lane (<= 0.010°) rather than run down the east lane.
        var southbound = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.028, 0.013), new(0.002, 0.013)], 2) { CellMeters = 20, DirectedLanes = lanes },
            TestContext.Current.CancellationToken).Plan;
        Assert.NotNull(southbound);
        AssertInBand(southbound!.Waypoints, 0.008, 0.022, p => p.Longitude <= 0.010);
    }

    [Fact]
    public void Crossing_a_tss_lane_avoids_cutting_diagonally_against_traffic()
    {
        // Open water with a northbound TSS lane (0°) along 0.010°..0.016° east.
        // Direct line from (0.026, 0.004) to (0.008, 0.022) runs ~135° (against traffic).
        var sources = Sources(_ => WaterMaskClass.Water, (_, _) => 10);
        var northboundLane = Rect(0.000, 0.010, 0.035, 0.016);
        var request = new RoutePlanRequest([new(0.026, 0.004), new(0.008, 0.022)], 2)
        {
            CellMeters = 20,
            DirectedLanes = [new(northboundLane, 0)],
        };

        var plan = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken).Plan;

        Assert.NotNull(plan);
        Assert.True(plan!.Waypoints.Count >= 3);
        AssertNoOpposingSegmentInLane(plan.Waypoints, northboundLane, orientationDegrees: 0);
    }

    [Fact]
    public void Simplification_preserves_lane_direction_around_a_bend()
    {
        // A dual-lane TSS with a 90° bend from north (0°) to east (90°): the
        // outer northbound/eastbound lane wraps around an inner opposing
        // westbound (270°) and southbound (180°) lane. Line-of-sight
        // simplification must keep the bend waypoint rather than cutting
        // diagonally across the opposing inner lane.
        var sources = Sources(_ => WaterMaskClass.Water, (_, _) => 10);
        var northOuter = Rect(0.002, 0.004, 0.020, 0.008);
        var eastOuter = Rect(0.016, 0.004, 0.020, 0.024);
        var southInner = Rect(0.002, 0.008, 0.010, 0.014);
        var cornerInner = Rect(0.010, 0.008, 0.016, 0.014);
        var westInner = Rect(0.010, 0.014, 0.016, 0.024);
        var request = new RoutePlanRequest([new(0.004, 0.006), new(0.018, 0.022)], 2)
        {
            CellMeters = 20,
            BerthRadiusMeters = 100,
            DirectedLanes =
            [
                new(northOuter, 0),
                new(eastOuter, 90),
                new(southInner, 180),
                new(cornerInner, 225),
                new(westInner, 270),
            ],
        };

        var plan = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken).Plan;

        Assert.NotNull(plan);
        Assert.True(plan!.Waypoints.Count >= 3);
        foreach (var sample in SampleRoute(plan.Waypoints, 25))
        {
            Assert.True(
                sample.Longitude <= 0.0081 || sample.Latitude >= 0.0159,
                $"Route cut inside the bend into opposing inner lanes at ({sample.Latitude:0.#####}, {sample.Longitude:0.#####}).");
        }
    }

    [Fact]
    public void Long_leg_approaches_and_coarse_grid_respect_directed_lanes()
    {
        // A ~14 km leg exceeds SingleGridCells on 5 m cells, exercising fineA,
        // coarse, fineB (reverse flood) and Smooth with directed lanes separated
        // by a central land strip (separation zone).
        var sources = Sources(
            p => p.Longitude < 0.004 || p.Longitude > 0.024
                || (p.Latitude > 0.012 && p.Latitude < 0.118 && p.Longitude > 0.013 && p.Longitude < 0.015)
                ? WaterMaskClass.Land
                : WaterMaskClass.Water,
            (_, _) => 10);
        RouteDirectedLane[] lanes =
        [
            new(Rect(0.010, 0.004, 0.120, 0.013), 180),
            new(Rect(0.010, 0.015, 0.120, 0.024), 0),
        ];

        var south = new GeoPosition(0.005, 0.014);
        var north = new GeoPosition(0.125, 0.014);

        var northbound = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([south, north], 2) { CellMeters = 50, DirectedLanes = lanes },
            TestContext.Current.CancellationToken).Plan;
        Assert.NotNull(northbound);
        AssertInBand(northbound!.Waypoints, 0.020, 0.110, p => p.Longitude > 0.015);

        var southbound = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([north, south], 2) { CellMeters = 50, DirectedLanes = lanes },
            TestContext.Current.CancellationToken).Plan;
        Assert.NotNull(southbound);
        AssertInBand(southbound!.Waypoints, 0.020, 0.110, p => p.Longitude < 0.013);
    }

    [Fact]
    public void Directed_lane_hole_is_not_restricted()
    {
        // A northbound lane (0°) covering the whole channel except a central
        // hole (e.g. an inner passage) where southbound travel is unrestricted.
        var sources = Sources(
            p => p.Longitude < 0.004 || p.Longitude > 0.016 ? WaterMaskClass.Land : WaterMaskClass.Water,
            (_, _) => 10);
        GeoPosition[] exterior = [new(0.005, 0.004), new(0.005, 0.016), new(0.025, 0.016), new(0.025, 0.004), new(0.005, 0.004)];
        GeoPosition[] hole = [new(0.004, 0.008), new(0.004, 0.012), new(0.026, 0.012), new(0.026, 0.008), new(0.004, 0.008)];
        var laneWithHole = new RouteDirectedLane(new SurfacePart(exterior, [hole]), 0);

        var plan = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.027, 0.010), new(0.003, 0.010)], 2) { CellMeters = 20, DirectedLanes = [laneWithHole] },
            TestContext.Current.CancellationToken).Plan;

        Assert.NotNull(plan);
        AssertInBand(plan!.Waypoints, 0.007, 0.023, p => p.Longitude >= 0.008 && p.Longitude <= 0.012);
    }

    [Fact]
    public void Stop_inside_a_directed_lane_is_not_stranded()
    {
        var sources = Sources(_ => WaterMaskClass.Water, (_, _) => 10);
        var lane = new RouteDirectedLane(Rect(0.000, 0.005, 0.030, 0.015), 0);

        // Both stops lie inside the northbound lane; going south across the berth
        // radius from one to another must still succeed within berth distance.
        var result = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.015, 0.010), new(0.013, 0.010)], 2) { CellMeters = 20, BerthRadiusMeters = 300, DirectedLanes = [lane] },
            TestContext.Current.CancellationToken);

        Assert.NotNull(result.Plan);
    }

    private static SurfacePart Rect(double south, double west, double north, double east) =>
        new([new(south, west), new(south, east), new(north, east), new(north, west), new(south, west)], []);

    private static IEnumerable<GeoPosition> SampleRoute(IReadOnlyList<GeoPosition> points, double stepMeters)
    {
        for (var k = 1; k < points.Count; k++)
        {
            var length = PassageGeodesy.RhumbDistanceMeters(points[k - 1], points[k]);
            var n = Math.Max(1, (int)Math.Ceiling(length / stepMeters));
            for (var i = 0; i <= n; i++)
            {
                yield return PassageGeodesy.RhumbInterpolate(points[k - 1], points[k], (double)i / n);
            }
        }
    }

    private static void AssertInBand(IReadOnlyList<GeoPosition> points, double southLat, double northLat, Func<GeoPosition, bool> predicate)
    {
        var checkedAny = false;
        foreach (var sample in SampleRoute(points, 25))
        {
            if (sample.Latitude >= southLat && sample.Latitude <= northLat)
            {
                checkedAny = true;
                Assert.True(predicate(sample), $"Sample ({sample.Latitude:0.#####}, {sample.Longitude:0.#####}) violated expected lane side.");
            }
        }

        Assert.True(checkedAny, "Expected route samples within the lane latitude band.");
    }

    private static void AssertNoOpposingSegmentInLane(IReadOnlyList<GeoPosition> points, SurfacePart lane, double orientationDegrees)
    {
        var rad = orientationDegrees * (Math.PI / 180);
        var laneEast = Math.Sin(rad);
        var laneNorth = Math.Cos(rad);
        for (var k = 1; k < points.Count; k++)
        {
            var a = points[k - 1];
            var b = points[k];
            var length = PassageGeodesy.RhumbDistanceMeters(a, b);
            var n = Math.Max(1, (int)Math.Ceiling(length / 20));
            var inLane = false;
            for (var i = 0; i <= n; i++)
            {
                if (GeoGeometry.Contains(lane, PassageGeodesy.RhumbInterpolate(a, b, (double)i / n)))
                {
                    inLane = true;
                    break;
                }
            }

            if (!inLane)
            {
                continue;
            }

            var bearingRad = NavigableSnap.InitialBearingDegrees(a, b) * (Math.PI / 180);
            var dot = (Math.Sin(bearingRad) * laneEast) + (Math.Cos(bearingRad) * laneNorth);
            Assert.True(dot > -0.35, $"Segment {k - 1}->{k} crossed lane against traffic (dot={dot:0.###}).");
        }
    }

    [Fact]
    public void Prohibited_area_is_detoured_around()
    {
        var box = Box(0.008, 0.008, 0.012, 0.012);
        var area = Area(RouteAreaKind.RestrictedArea, box, restrictions: [7], areaKind: RouteAreaKinds.RestrictedArea);
        var sources = OpenWater(areas: [area]);

        var plan = Plan(sources, new(0.01, 0.002), new(0.01, 0.018), at: ReferenceTime);

        Assert.True(plan.Waypoints.Count >= 3);
        AssertOutside(plan.Waypoints, box);
        AssertAreaCheckHasNoMustReview(plan, sources, ReferenceTime);
    }

    [Fact]
    public void Area_to_be_avoided_is_detoured_around()
    {
        var box = Box(0.008, 0.008, 0.012, 0.012);
        var area = Area(RouteAreaKind.RestrictedArea, box, restrictions: [14], areaKind: RouteAreaKinds.AreaToBeAvoided);
        var sources = OpenWater(areas: [area]);

        var plan = Plan(sources, new(0.01, 0.002), new(0.01, 0.018), at: ReferenceTime);

        Assert.True(plan.Waypoints.Count >= 3);
        AssertOutside(plan.Waypoints, box);
        AssertAreaCheckHasNoMustReview(plan, sources, ReferenceTime);
    }

    [Fact]
    public void Traffic_separation_zone_is_detoured_around()
    {
        var box = Box(0.008, 0.008, 0.012, 0.012);
        var area = Area(RouteAreaKind.SeparationZone, box, areaKind: RouteAreaKinds.TrafficSeparationZone);
        var sources = OpenWater(areas: [area]);

        var plan = Plan(sources, new(0.01, 0.002), new(0.01, 0.018), at: ReferenceTime);

        Assert.True(plan.Waypoints.Count >= 3);
        AssertOutside(plan.Waypoints, box);
        AssertAreaCheckHasNoMustReview(plan, sources, ReferenceTime);
    }

    [Fact]
    public void Polygon_hole_allows_passage_inside_prohibited_area()
    {
        // Prohibited area surrounds a navigable interior hole; both stops lie in the hole.
        var hole = Ring(0.005, 0.002, 0.015, 0.018);
        var surface = new SurfacePart(Ring(0.0, -0.002, 0.02, 0.022), [hole]);
        var area = Area(RouteAreaKind.RestrictedArea, surface, restrictions: [7], areaKind: RouteAreaKinds.RestrictedArea);
        var sources = OpenWater(areas: [area]);

        var plan = Plan(sources, new(0.01, 0.004), new(0.01, 0.016), at: ReferenceTime);

        Assert.Equal(2, plan.Waypoints.Count);
        AssertAreaCheckHasNoMustReview(plan, sources, ReferenceTime);
    }

    [Fact]
    public void Finest_cell_overrides_coarse_cell_prohibited_area()
    {
        var coarse = new TestCell("coarse", 90_000, _ => true);
        var fine = new TestCell("fine", 22_000, p => p.Latitude is >= 0.005 and <= 0.015 && p.Longitude is >= 0.005 and <= 0.015);
        var box = Box(0.008, 0.008, 0.012, 0.012);
        var area = Area(RouteAreaKind.RestrictedArea, box, restrictions: [7], areaKind: RouteAreaKinds.RestrictedArea) with { Cell = coarse };
        var sources = OpenWater(areas: [area], cells: [coarse, fine]);

        var plan = Plan(sources, new(0.01, 0.002), new(0.01, 0.018), at: ReferenceTime);

        Assert.Equal(2, plan.Waypoints.Count);
    }

    [Fact]
    public void Expired_and_out_of_season_areas_are_ignored_until_in_force()
    {
        var box = Box(0.008, 0.008, 0.012, 0.012);
        var expired = Area(RouteAreaKind.RestrictedArea, box, restrictions: [7], areaKind: RouteAreaKinds.RestrictedArea) with
        {
            FixedDateRange = new RouteAreaDateRange("2025-01-01", "2025-12-31"),
        };
        var seasonal = Area(RouteAreaKind.RestrictedArea, box, restrictions: [7], areaKind: RouteAreaKinds.RestrictedArea) with
        {
            PeriodicDateRanges = [new RouteAreaDateRange("--06-01", "--08-31")],
        };

        var expiredPlan = Plan(OpenWater(areas: [expired]), new(0.01, 0.002), new(0.01, 0.018), at: ReferenceTime);
        Assert.Equal(2, expiredPlan.Waypoints.Count);

        // ReferenceTime is March 1 (out of summer season) -> straight through.
        var offSeason = Plan(OpenWater(areas: [seasonal]), new(0.01, 0.002), new(0.01, 0.018), at: ReferenceTime);
        Assert.Equal(2, offSeason.Waypoints.Count);

        // July 15 (in summer season) -> detours around the seasonal prohibited area.
        var inSeason = Plan(OpenWater(areas: [seasonal]), new(0.01, 0.002), new(0.01, 0.018), at: new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero));
        Assert.True(inSeason.Waypoints.Count >= 3);
        AssertOutside(inSeason.Waypoints, box);
    }

    [Fact]
    public void AreaKindsOff_allows_routing_through_turned_off_area_kind()
    {
        var box = Box(0.008, 0.008, 0.012, 0.012);
        var tss = Area(RouteAreaKind.SeparationZone, box, areaKind: RouteAreaKinds.TrafficSeparationZone);
        var sources = OpenWater(areas: [tss]);

        var request = new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2)
        {
            CellMeters = 20,
            At = ReferenceTime,
            AreaKindsOff = [RouteAreaKinds.TrafficSeparationZone],
        };
        var plan = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken).Plan!;

        Assert.Equal(2, plan.Waypoints.Count);
    }

    [Fact]
    public void Stop_inside_prohibited_area_within_berth_radius_remains_reachable()
    {
        // Prohibited area west of 0.005°; stop 0 is 110 m inside it (within default 300 m berth radius).
        var box = Box(0.0, 0.0, 0.02, 0.005);
        var area = Area(RouteAreaKind.RestrictedArea, box, restrictions: [7], areaKind: RouteAreaKinds.RestrictedArea);
        var sources = OpenWater(areas: [area]);

        var request = new RoutePlanRequest([new(0.01, 0.004), new(0.01, 0.018)], 2)
        {
            CellMeters = 20,
            BerthRadiusMeters = 300,
            At = ReferenceTime,
        };
        var result = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken);

        Assert.NotNull(result.Plan);
        Assert.False(result.Plan!.Stops[0].Moved);
    }

    [Fact]
    public void Active_s124_warning_surface_is_detoured_around_and_checks_clean()
    {
        var box = Box(0.008, 0.008, 0.012, 0.012);
        var warning = Warning(WarningInfo(1, ReferenceTime.AddHours(-1), ReferenceTime.AddHours(6)), WarningBox(0.008, 0.008, 0.012, 0.012));
        var sources = OpenWater(warnings: [warning]);

        var plan = Plan(sources, new(0.01, 0.002), new(0.01, 0.018), at: ReferenceTime);

        Assert.True(plan.Waypoints.Count >= 3);
        AssertOutside(plan.Waypoints, box);
        var check = Checks.Warnings(sources.Warnings!, new PassagePlan([Fixture.Leg(plan.Waypoints)], ReferenceTime), Fixture.Settings(ReferenceTime));
        Assert.DoesNotContain(check.Findings, f => f.Group == RouteFindingGroup.MustReview);
    }

    [Fact]
    public void Active_s124_warning_curve_is_detoured_around()
    {
        var curve = new S100FeatureGeometry
        {
            Primitive = S100GeometryType.Curve,
            Curves = [[new(0.008, 0.01), new(0.012, 0.01)]],
        };
        var warning = Warning(WarningInfo(2), curve);
        var sources = OpenWater(warnings: [warning]);

        var plan = Plan(sources, new(0.01, 0.002), new(0.01, 0.018), at: ReferenceTime);

        Assert.True(plan.Waypoints.Count >= 3);
        var check = Checks.Warnings(sources.Warnings!, new PassagePlan([Fixture.Leg(plan.Waypoints)], ReferenceTime), Fixture.Settings(ReferenceTime));
        Assert.DoesNotContain(check.Findings, f => f.Group == RouteFindingGroup.MustReview);
    }

    [Fact]
    public void Cancelled_and_expired_s124_warnings_are_ignored()
    {
        var active = WarningInfo(10);
        var canceller = new NavigationalWarningInfo
        {
            Series = "TEST",
            Number = "011/26",
            Reference = new NavigationalWarningReference("TEST", 11, 2026),
            PublicationTime = ReferenceTime.AddMinutes(-30),
            Cancels = [active.Reference!],
        };
        var cancelledWarning = Warning(active, WarningBox(0.008, 0.008, 0.012, 0.012));
        var expiredWarning = Warning(
            WarningInfo(12, ReferenceTime.AddDays(-5), ReferenceTime.AddDays(-1)),
            WarningBox(0.008, 0.008, 0.012, 0.012));
        var sources = OpenWater(
            warnings: [cancelledWarning, expiredWarning],
            warningSet: new NavigationalWarningSet([active, canceller, expiredWarning.Info]));

        var plan = Plan(sources, new(0.01, 0.002), new(0.01, 0.018), at: ReferenceTime);

        Assert.Equal(2, plan.Waypoints.Count);
    }

    [Fact]
    public void Stop_inside_broad_s124_warning_is_not_stranded()
    {
        // Broad harbour/NAVAREA warning covering both stops and the whole surrounding water.
        var warning = Warning(WarningInfo(20), WarningBox(-0.5, -0.5, 0.5, 0.5));
        var sources = OpenWater(warnings: [warning]);

        var plan = Plan(sources, new(0.01, 0.002), new(0.01, 0.018), at: ReferenceTime);

        Assert.Equal(2, plan.Waypoints.Count);
    }

    [Fact]
    public void Avoid_none_disables_s124_warning_avoidance()
    {
        var warning = Warning(WarningInfo(30), WarningBox(0.008, 0.008, 0.012, 0.012));
        var sources = OpenWater(warnings: [warning]);
        var request = new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2)
        {
            CellMeters = 20,
            At = ReferenceTime,
            Avoid = RoutePlanAvoidance.None,
        };

        var plan = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken).Plan!;

        Assert.Equal(2, plan.Waypoints.Count);
    }

    [Theory]
    [InlineData(RouteAreaProduct.S101, RouteAreaKind.CautionArea, RoutePlanAvoidance.CautionAreas)]
    [InlineData(RouteAreaProduct.S101, RouteAreaKind.RestrictedArea, RoutePlanAvoidance.RestrictedAreas)]
    [InlineData(RouteAreaProduct.S101, RouteAreaKind.AnchorageArea, RoutePlanAvoidance.Anchorages)]
    [InlineData(RouteAreaProduct.S122, RouteAreaKind.MarineProtectedArea, RoutePlanAvoidance.ProtectedAreas)]
    public void Soft_avoid_options_steer_around_selected_area_kinds_only_when_enabled(
        RouteAreaProduct product,
        RouteAreaKind kind,
        RoutePlanAvoidance avoidance)
    {
        var box = Box(0.008, 0.008, 0.012, 0.012);
        var area = Area(kind, box, restrictions: kind == RouteAreaKind.RestrictedArea ? [8] : [], product: product);
        var sources = OpenWater(areas: [area]);

        // Default Avoid (Warnings only) does not detour around these Check-level areas.
        var straight = Plan(sources, new(0.01, 0.002), new(0.01, 0.018), at: ReferenceTime);
        Assert.Equal(2, straight.Waypoints.Count);

        // Opting in via Avoid steers cleanly around them.
        var request = new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2)
        {
            CellMeters = 20,
            At = ReferenceTime,
            Avoid = RoutePlanAvoidance.Warnings | avoidance,
        };
        var detoured = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken).Plan!;
        Assert.True(detoured.Waypoints.Count >= 3);
        AssertOutside(detoured.Waypoints, box);
    }

    [Fact]
    public void Multi_grid_coarse_leg_avoids_prohibited_area_and_warning_without_shortcutting()
    {
        // A ~6.6 km leg exercises BuildApproach + coarse grid + Smooth.
        var prohibited = Box(0.005, 0.02, 0.015, 0.03);
        var warningBox = Box(0.005, 0.04, 0.015, 0.05);
        var area = Area(RouteAreaKind.RestrictedArea, prohibited, restrictions: [7], areaKind: RouteAreaKinds.RestrictedArea);
        var warning = Warning(WarningInfo(40), WarningBox(0.005, 0.04, 0.015, 0.05));
        var sources = OpenWater(areas: [area], warnings: [warning]);

        var plan = Plan(sources, new(0.01, 0.0), new(0.01, 0.06), at: ReferenceTime);

        AssertOutside(plan.Waypoints, prohibited);
        AssertOutside(plan.Waypoints, warningBox);
        AssertAreaCheckHasNoMustReview(plan, sources, ReferenceTime);
        var warnCheck = Checks.Warnings(sources.Warnings!, new PassagePlan([Fixture.Leg(plan.Waypoints)], ReferenceTime), Fixture.Settings(ReferenceTime));
        Assert.DoesNotContain(warnCheck.Findings, f => f.Group == RouteFindingGroup.MustReview);
    }

    [Fact]
    public void Repair_pass_fixes_sub_cell_land_spit_missed_on_coarse_grid()
    {
        // A ~11 km diagonal leg exceeds SingleGridCells at 5 m, forcing the
        // coarse 80 m grid. A 16 m thick LandArea spit sits at 12..28 m inside
        // an 80 m cell row, missing both the 80 m cell corners (0/80 m) and
        // centre (40 m) so the initial coarse plan cuts straight across it.
        const double cell = 80;
        var stepLat = cell / PassageGeodesy.MetersPerDegreeLatitude;
        var stripMidLat = 50.25 * stepLat;
        var halfLat = 8.0 / PassageGeodesy.MetersPerDegreeLatitude;
        var spit = Box(stripMidLat - halfLat, 0.032, stripMidLat + halfLat, 0.044);

        var chartCell = new TestCell("101SPIT", 22_000, _ => true);
        var landFeature = new RouteChartFeature(RouteChartFeatureKind.Land, chartCell, "spit-1", "LandArea", [spit], []);
        var depthFeature = new RouteChartFeature(RouteChartFeatureKind.DepthArea, chartCell, "dep-1", "DepthArea", [Box(-0.1, -0.1, 0.2, 0.2)], [])
        {
            DepthMeters = 10,
        };
        var sources = new RouteCheckSources
        {
            WaterMask = new FakeMask(p => GeoGeometry.Contains(spit, p) ? WaterMaskClass.Land : WaterMaskClass.Water),
            Depth = new FakeDepth((lat, lon) => GeoGeometry.Contains(spit, new GeoPosition(lat, lon)) ? null : FakeDepth.DepthArea(10)),
            Charts = new FakeCharts([chartCell], [landFeature, depthFeature]),
        };

        var from = new GeoPosition(0.005, 0.005);
        var to = new GeoPosition(0.075, 0.075);
        var baseRequest = new RoutePlanRequest([from, to], 2) { CellMeters = cell, At = ReferenceTime };

        // Without vector repair, the coarse raster path cuts across the sub-cell spit.
        var unrepaired = RoutePlanner.Plan(sources, baseRequest with { RepairFindings = false }, TestContext.Current.CancellationToken).Plan!;
        var unrepairedFindings = ChartMustReviewAwayFromStops(sources, unrepaired, baseRequest, ReferenceTime);
        Assert.Contains(unrepairedFindings, f => f.Code == RouteFindingCodes.CrossesLand);

        // With vector repair (the default), the 5 m patch grid detects and detours cleanly around the spit.
        var repaired = RoutePlanner.Plan(sources, baseRequest, TestContext.Current.CancellationToken).Plan!;
        Assert.True(repaired.Waypoints.Count >= 3);
        AssertOutside(repaired.Waypoints, spit);
        Assert.Empty(ChartMustReviewAwayFromStops(sources, repaired, baseRequest, ReferenceTime));
    }

    [Fact]
    public void Repair_pass_fixes_sub_corridor_danger_rock_missed_by_grid_clearance()
    {
        // A 1 m rock sits 30 m north of the straight line between two stops in
        // 10 m water. With ClearanceMeters = 0 and ComfortMeters = 0, the grid
        // passes straight by within 30 m (inside ChartCheck's 50 m corridor),
        // triggering DangerInCorridor. RepairFindings shifts the leg > 50 m clear.
        var rockPos = new GeoPosition(0.01 + (30.0 / PassageGeodesy.MetersPerDegreeLatitude), 0.01);
        var chartCell = new TestCell("101ROCK", 12_000, _ => true);
        var rock = new RouteChartFeature(RouteChartFeatureKind.Danger, chartCell, "rock-1", "UnderwaterAwashRock", [], [])
        {
            Points = [rockPos],
            DepthMeters = 1,
        };
        var sources = new RouteCheckSources
        {
            WaterMask = new FakeMask(_ => WaterMaskClass.Water),
            Depth = new FakeDepth((_, _) => FakeDepth.DepthArea(10)),
            Charts = new FakeCharts([chartCell], [rock]),
        };

        var request = new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2)
        {
            CellMeters = 20,
            ComfortMeters = 0,
            At = ReferenceTime,
        };

        var unrepaired = RoutePlanner.Plan(sources, request with { RepairFindings = false }, TestContext.Current.CancellationToken).Plan!;
        var unrepairedFindings = ChartMustReviewAwayFromStops(sources, unrepaired, request, ReferenceTime);
        Assert.Contains(unrepairedFindings, f => f.Code == RouteFindingCodes.DangerInCorridor);

        var repaired = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken).Plan!;
        Assert.True(repaired.Waypoints.Count >= 3);
        Assert.Empty(ChartMustReviewAwayFromStops(sources, repaired, request, ReferenceTime));
    }

    [Fact]
    public void Clean_leg_returns_unchanged_with_no_extra_grid_builds()
    {
        var chartCell = new TestCell("101OPEN", 22_000, _ => true);
        var depthFeature = new RouteChartFeature(RouteChartFeatureKind.DepthArea, chartCell, "dep-1", "DepthArea", [Box(-0.1, -0.1, 0.1, 0.1)], [])
        {
            DepthMeters = 10,
        };

        var callsOff = 0;
        var sourcesOff = new RouteCheckSources
        {
            WaterMask = new FakeMask(_ =>
            {
                Interlocked.Increment(ref callsOff);
                return WaterMaskClass.Water;
            }),
            Depth = new FakeDepth((_, _) => FakeDepth.DepthArea(10)),
            Charts = new FakeCharts([chartCell], [depthFeature]),
        };

        var callsOn = 0;
        var sourcesOn = new RouteCheckSources
        {
            WaterMask = new FakeMask(_ =>
            {
                Interlocked.Increment(ref callsOn);
                return WaterMaskClass.Water;
            }),
            Depth = new FakeDepth((_, _) => FakeDepth.DepthArea(10)),
            Charts = new FakeCharts([chartCell], [depthFeature]),
        };

        var request = new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2)
        {
            CellMeters = 20,
            At = ReferenceTime,
        };

        var withoutRepair = RoutePlanner.Plan(sourcesOff, request with { RepairFindings = false }, TestContext.Current.CancellationToken).Plan!;
        var withRepair = RoutePlanner.Plan(sourcesOn, request with { RepairFindings = true }, TestContext.Current.CancellationToken).Plan!;

        Assert.Equal(withoutRepair.Waypoints, withRepair.Waypoints);
        Assert.Equal(withoutRepair.DistanceMeters, withRepair.DistanceMeters);
        Assert.Equal(callsOff, callsOn);
    }

    [Fact]
    public void Repair_pass_terminates_bounded_without_regression_when_channel_is_blocked()
    {
        // A narrow 90 m channel flanked by land to north and south, with a
        // coastline barrier charted across the full width (not in WaterMask) so
        // every route through the channel hits CrossesLand. Repair must cap at
        // 2 iterations, return cleanly, and never regress the MustReview count.
        var halfChannel = 45.0 / PassageGeodesy.MetersPerDegreeLatitude;
        var chartCell = new TestCell("101BLOCKED", 12_000, _ => true);
        var barrier = new RouteChartFeature(
            RouteChartFeatureKind.Coastline,
            chartCell,
            "bar-1",
            "Coastline",
            [],
            [[new GeoPosition(0.01 - (halfChannel * 2), 0.01), new GeoPosition(0.01 + (halfChannel * 2), 0.01)]]);

        var chartQueries = 0;
        var countingCharts = new CountingCharts(new FakeCharts([chartCell], [barrier]), () => Interlocked.Increment(ref chartQueries));
        var sources = new RouteCheckSources
        {
            WaterMask = new FakeMask(p => Math.Abs(p.Latitude - 0.01) > halfChannel ? WaterMaskClass.Land : WaterMaskClass.Water),
            Depth = new FakeDepth((lat, _) => Math.Abs(lat - 0.01) > halfChannel ? null : FakeDepth.DepthArea(10)),
            Charts = countingCharts,
        };

        var request = new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2)
        {
            CellMeters = 20,
            ComfortMeters = 0,
            At = ReferenceTime,
        };

        var unrepaired = RoutePlanner.Plan(sources, request with { RepairFindings = false }, TestContext.Current.CancellationToken).Plan!;
        var unrepairedCount = ChartMustReviewAwayFromStops(sources, unrepaired, request, ReferenceTime).Count;
        Assert.True(unrepairedCount >= 1);

        chartQueries = 0;
        var repairedResult = RoutePlanner.Plan(sources, request with { RepairFindings = true }, TestContext.Current.CancellationToken);
        Assert.NotNull(repairedResult.Plan);
        var repairedCount = ChartMustReviewAwayFromStops(sources, repairedResult.Plan!, request, ReferenceTime).Count;
        Assert.True(repairedCount <= unrepairedCount);
        // At most initial check + 2 repair iterations (plus patch grid hazard queries).
        Assert.InRange(chartQueries, 1, 20);
    }

    [Fact]
    public void Avoid_zone_polygon_hard_and_soft_detour_around_zone_and_soft_crosses_when_walled_off()
    {
        var box = Box(0.008, 0.008, 0.012, 0.012);
        var sources = OpenWater();

        // Hard polygon avoids the box completely.
        var hard = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2)
            {
                CellMeters = 20,
                AvoidZones = [RouteAvoidZone.FromSurface(box, RouteAvoidZoneMode.Hard)],
            },
            TestContext.Current.CancellationToken).Plan!;
        Assert.True(hard.Waypoints.Count >= 3);
        AssertOutside(hard.Waypoints, box);

        // Soft polygon also detours when open water exists.
        var softDetour = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2)
            {
                CellMeters = 20,
                AvoidZones = [RouteAvoidZone.FromSurface(box, RouteAvoidZoneMode.Soft)],
            },
            TestContext.Current.CancellationToken).Plan!;
        Assert.True(softDetour.Waypoints.Count >= 3);
        AssertOutside(softDetour.Waypoints, box);

        // In a channel walled off by a soft polygon, the route still crosses it rather than failing.
        var channel = Sources(p => p.Latitude < 0.005 || p.Latitude > 0.015 ? WaterMaskClass.Land : WaterMaskClass.Water, (_, _) => 10);
        var wall = Box(0.004, 0.008, 0.016, 0.012);
        var softCross = RoutePlanner.Plan(
            channel,
            new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2)
            {
                CellMeters = 20,
                AvoidZones = [RouteAvoidZone.FromSurface(wall, RouteAvoidZoneMode.Soft)],
            },
            TestContext.Current.CancellationToken);
        Assert.NotNull(softCross.Plan);
    }

    [Fact]
    public void Avoid_zone_circle_hard_and_soft_detour_around_circle_and_soft_crosses_when_walled_off()
    {
        var center = new GeoPosition(0.01, 0.01);
        const double radiusMeters = 300;
        var sources = OpenWater();

        // Hard circle forces a detour outside the radius.
        var hard = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2)
            {
                CellMeters = 20,
                AvoidZones = [RouteAvoidZone.FromCircle(center, radiusMeters, RouteAvoidZoneMode.Hard)],
            },
            TestContext.Current.CancellationToken).Plan!;
        Assert.True(hard.Waypoints.Count >= 3);
        AssertOutsideCircle(hard.Waypoints, center, radiusMeters);

        // Soft circle also detours in open water.
        var softDetour = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2)
            {
                CellMeters = 20,
                AvoidZones = [RouteAvoidZone.FromCircle(center, radiusMeters, RouteAvoidZoneMode.Soft)],
            },
            TestContext.Current.CancellationToken).Plan!;
        Assert.True(softDetour.Waypoints.Count >= 3);
        AssertOutsideCircle(softDetour.Waypoints, center, radiusMeters);

        // In a narrow channel completely spanned by a soft circle, the route crosses through.
        var channel = Sources(p => p.Latitude < 0.008 || p.Latitude > 0.012 ? WaterMaskClass.Land : WaterMaskClass.Water, (_, _) => 10);
        var softCross = RoutePlanner.Plan(
            channel,
            new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2)
            {
                CellMeters = 20,
                AvoidZones = [RouteAvoidZone.FromCircle(center, 400, RouteAvoidZoneMode.Soft)],
            },
            TestContext.Current.CancellationToken);
        Assert.NotNull(softCross.Plan);
    }

    [Fact]
    public void Stop_inside_hard_avoid_zone_within_berth_radius_is_not_stranded()
    {
        var sources = OpenWater();
        var zone = RouteAvoidZone.FromCircle(new GeoPosition(0.01, 0.003), 200, RouteAvoidZoneMode.Hard);
        var request = new RoutePlanRequest([new(0.01, 0.004), new(0.01, 0.018)], 2)
        {
            CellMeters = 20,
            BerthRadiusMeters = 300,
            AvoidZones = [zone],
        };

        var result = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken);

        Assert.NotNull(result.Plan);
        Assert.False(result.Plan!.Stops[0].Moved);
    }

    [Fact]
    public void Invalid_avoid_zones_are_refused()
    {
        var sources = OpenWater();
        RouteAvoidZone[] badZones =
        [
            new(),
            new() { Surface = Box(0, 0, 0.01, 0.01), Center = new GeoPosition(0.005, 0.005), RadiusMeters = 100 },
            new() { Surface = new SurfacePart([new(0, 0), new(0, 0.01)], []) },
            new() { Center = new GeoPosition(0.01, 0.01) },
            new() { RadiusMeters = 100 },
            RouteAvoidZone.FromCircle(new GeoPosition(0.01, 0.01), 0),
            RouteAvoidZone.FromCircle(new GeoPosition(0.01, 0.01), -50),
            RouteAvoidZone.FromCircle(new GeoPosition(0.01, 0.01), double.NaN),
            RouteAvoidZone.FromCircle(new GeoPosition(95, 0), 100),
            RouteAvoidZone.FromCircle(new GeoPosition(0.01, 0.01), 100, (RouteAvoidZoneMode)99),
        ];

        foreach (var zone in badZones)
        {
            var request = new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2) { AvoidZones = [zone] };
            Assert.Throws<ArgumentException>(() => RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken));
        }

        var withNull = new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2) { AvoidZones = [null!] };
        Assert.Throws<ArgumentException>(() => RoutePlanner.Plan(sources, withNull, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Failure_diagnostic_identifies_shoal_bar_and_controlling_depth_saddle()
    {
        // Channel between 0.004° and 0.016° lat, blocked by a shoal bar at 0.009..0.011° lon:
        // 0.8 m on the north/south flanks and a 1.6 m controlling saddle in the middle (0.009..0.011° lat).
        var sources = Sources(
            p => p.Latitude < 0.004 || p.Latitude > 0.016 ? WaterMaskClass.Land : WaterMaskClass.Water,
            (lat, lon) => lon is >= 0.009 and <= 0.011
                ? (lat is >= 0.009 and <= 0.011 ? 1.6 : 0.8)
                : 10);

        var result = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2.0) { CellMeters = 20 },
            TestContext.Current.CancellationToken);

        Assert.Null(result.Plan);
        Assert.Equal("no_navigable_way", result.Failure!.Reason);
        Assert.Equal(0, result.Failure.LegIndex);
        Assert.NotNull(result.Failure.Blockage);
        var blockage = result.Failure.Blockage!;
        Assert.Equal("shoal_bar", blockage.Kind);
        Assert.Equal(1.6, blockage.ControllingDepthMeters);
        Assert.InRange(blockage.Location.Longitude, 0.0085, 0.0115);
        Assert.InRange(blockage.Location.Latitude, 0.0085, 0.0115);
        Assert.NotNull(blockage.ClosestFrom);
        Assert.NotNull(blockage.ClosestTo);
        Assert.True(blockage.ClosestFrom!.Value.Longitude < blockage.Location.Longitude);
        Assert.True(blockage.ClosestTo!.Value.Longitude > blockage.Location.Longitude);
        Assert.Null(blockage.GapExtent);
        Assert.Contains("1.6 m", result.Failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Failure_diagnostic_identifies_uncharted_gap_and_extent()
    {
        // Two charted water boxes [0.004..0.016, 0.0..0.008] and [0.004..0.016, 0.012..0.020]
        // separated by an uncharted gap at 0.008..0.012° lon.
        var sources = Sources(
            p => p.Latitude is >= 0.004 and <= 0.016 && (p.Longitude is >= 0.0 and <= 0.008 || p.Longitude is >= 0.012 and <= 0.020)
                ? WaterMaskClass.Water
                : WaterMaskClass.Uncharted,
            (_, _) => 10);

        var result = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2) { CellMeters = 20 },
            TestContext.Current.CancellationToken);

        Assert.Null(result.Plan);
        Assert.NotNull(result.Failure!.Blockage);
        var blockage = result.Failure.Blockage!;
        Assert.Equal("uncharted_gap", blockage.Kind);
        Assert.InRange(blockage.Location.Longitude, 0.008, 0.012);
        Assert.NotNull(blockage.GapExtent);
        var gap = blockage.GapExtent!;
        Assert.InRange(gap.WestLongitude, 0.0075, 0.0085);
        Assert.InRange(gap.EastLongitude, 0.0115, 0.0125);
        Assert.InRange(gap.SouthLatitude, 0.0035, 0.0045);
        Assert.InRange(gap.NorthLatitude, 0.0155, 0.0165);
        Assert.Null(blockage.ControllingDepthMeters);
    }

    [Fact]
    public void Failure_diagnostic_identifies_prohibited_area_wall()
    {
        var channel = new RouteCheckSources
        {
            WaterMask = new FakeMask(p => p.Latitude < 0.005 || p.Latitude > 0.015 ? WaterMaskClass.Land : WaterMaskClass.Water),
            Depth = new FakeDepth((_, _) => FakeDepth.DepthArea(10)),
            Areas = new FakeAreas([Area(RouteAreaKind.RestrictedArea, Box(0.004, 0.009, 0.016, 0.011), restrictions: [7], areaKind: RouteAreaKinds.RestrictedArea)]),
        };

        var result = RoutePlanner.Plan(
            channel,
            new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2) { CellMeters = 20, At = ReferenceTime },
            TestContext.Current.CancellationToken);

        Assert.Null(result.Plan);
        Assert.NotNull(result.Failure!.Blockage);
        var blockage = result.Failure.Blockage!;
        Assert.Equal("prohibited_area", blockage.Kind);
        Assert.InRange(blockage.Location.Longitude, 0.0085, 0.0115);
    }

    [Fact]
    public void Failure_diagnostic_identifies_avoid_zone_wall()
    {
        var channel = Sources(p => p.Latitude < 0.005 || p.Latitude > 0.015 ? WaterMaskClass.Land : WaterMaskClass.Water, (_, _) => 10);
        var wall = RouteAvoidZone.FromSurface(Box(0.004, 0.009, 0.016, 0.011), RouteAvoidZoneMode.Hard);

        var result = RoutePlanner.Plan(
            channel,
            new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2) { CellMeters = 20, AvoidZones = [wall] },
            TestContext.Current.CancellationToken);

        Assert.Null(result.Plan);
        Assert.NotNull(result.Failure!.Blockage);
        var blockage = result.Failure.Blockage!;
        Assert.Equal("avoid_zone", blockage.Kind);
        Assert.InRange(blockage.Location.Longitude, 0.0085, 0.0115);
    }

    [Fact]
    public void Failure_diagnostic_identifies_clearance_too_wide_in_tight_channel()
    {
        // Wide open basins west (< 0.008°) and east (> 0.012°) connected by a ~220 m wide channel (0.009..0.011° lat).
        var sources = Sources(
            p => p.Longitude is >= 0.008 and <= 0.012 && (p.Latitude < 0.009 || p.Latitude > 0.011) ? WaterMaskClass.Land : WaterMaskClass.Water,
            (_, _) => 10);

        var result = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2) { CellMeters = 20, ClearanceMeters = 160 },
            TestContext.Current.CancellationToken);

        Assert.Null(result.Plan);
        Assert.NotNull(result.Failure!.Blockage);
        var blockage = result.Failure.Blockage!;
        Assert.Equal("clearance_too_wide", blockage.Kind);
        Assert.InRange(blockage.Location.Longitude, 0.0075, 0.0125);
        Assert.InRange(blockage.Location.Latitude, 0.0085, 0.0115);
    }

    [Fact]
    public void Failure_diagnostic_identifies_land_barrier()
    {
        var sources = Sources(p => p.Longitude is >= 0.009 and <= 0.011 ? WaterMaskClass.Land : WaterMaskClass.Water, (_, _) => 10);

        var result = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2) { CellMeters = 20 },
            TestContext.Current.CancellationToken);

        Assert.Null(result.Plan);
        Assert.NotNull(result.Failure!.Blockage);
        var blockage = result.Failure.Blockage!;
        Assert.Equal("land_barrier", blockage.Kind);
        Assert.InRange(blockage.Location.Longitude, 0.0085, 0.0115);
    }

    [Fact]
    public void Failure_diagnostic_distinguishes_bridge_clearance_from_hazard_or_structure()
    {
        var cell = new FakeCell("101DIAG", 12_000);
        var bridge = new RouteChartFeature(
            RouteChartFeatureKind.Alerted,
            cell,
            "1",
            "SpanFixed",
            [],
            [[new GeoPosition(0.004, 0.01), new GeoPosition(0.016, 0.01)]])
        {
            VerticalClearanceMeters = 15,
            Alerts = [new RouteChartAlert(RouteFindingAlert.NavHazard)],
        };
        var bridgeSources = new RouteCheckSources
        {
            WaterMask = new FakeMask(p => p.Latitude < 0.005 || p.Latitude > 0.015 ? WaterMaskClass.Land : WaterMaskClass.Water),
            Depth = new FakeDepth((_, _) => FakeDepth.DepthArea(10)),
            Charts = new FakeCharts([cell], [bridge]),
        };

        var bridgeResult = RoutePlanner.Plan(
            bridgeSources,
            new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2) { CellMeters = 20, SafetyHeightMeters = 20 },
            TestContext.Current.CancellationToken);
        Assert.Null(bridgeResult.Plan);
        Assert.NotNull(bridgeResult.Failure!.Blockage);
        Assert.Equal("bridge_clearance", bridgeResult.Failure.Blockage!.Kind);

        var breakwater = new RouteChartFeature(
            RouteChartFeatureKind.Alerted,
            cell,
            "2",
            "ShorelineConstruction",
            [],
            [[new GeoPosition(0.004, 0.01), new GeoPosition(0.016, 0.01)]])
        {
            Alerts = [new RouteChartAlert(RouteFindingAlert.SafetyContour)],
        };
        var structureSources = new RouteCheckSources
        {
            WaterMask = new FakeMask(p => p.Latitude < 0.005 || p.Latitude > 0.015 ? WaterMaskClass.Land : WaterMaskClass.Water),
            Depth = new FakeDepth((_, _) => FakeDepth.DepthArea(10)),
            Charts = new FakeCharts([cell], [breakwater]),
        };

        var structureResult = RoutePlanner.Plan(
            structureSources,
            new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2) { CellMeters = 20, SafetyHeightMeters = 20 },
            TestContext.Current.CancellationToken);
        Assert.Null(structureResult.Plan);
        Assert.NotNull(structureResult.Failure!.Blockage);
        Assert.Equal("hazard_or_structure", structureResult.Failure.Blockage!.Kind);
    }

    [Fact]
    public void Failure_diagnostic_identifies_mixed_when_multiple_causes_block_crossing()
    {
        // Channel sealed by a prohibited area adjacent to a hard caller avoid zone in series.
        var sources = new RouteCheckSources
        {
            WaterMask = new FakeMask(p => p.Latitude < 0.005 || p.Latitude > 0.015 ? WaterMaskClass.Land : WaterMaskClass.Water),
            Depth = new FakeDepth((_, _) => FakeDepth.DepthArea(10)),
            Areas = new FakeAreas([Area(RouteAreaKind.RestrictedArea, Box(0.004, 0.008, 0.016, 0.010), restrictions: [7], areaKind: RouteAreaKinds.RestrictedArea)]),
        };
        var avoidWall = RouteAvoidZone.FromSurface(Box(0.004, 0.010, 0.016, 0.012), RouteAvoidZoneMode.Hard);

        var result = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.01, 0.002), new(0.01, 0.018)], 2) { CellMeters = 20, At = ReferenceTime, AvoidZones = [avoidWall] },
            TestContext.Current.CancellationToken);

        Assert.Null(result.Plan);
        Assert.NotNull(result.Failure!.Blockage);
        Assert.Equal("mixed", result.Failure.Blockage!.Kind);
    }

    private static void AssertOutsideCircle(IReadOnlyList<GeoPosition> points, GeoPosition center, double radiusMeters)
    {
        for (var k = 1; k < points.Count; k++)
        {
            var length = PassageGeodesy.RhumbDistanceMeters(points[k - 1], points[k]);
            var n = Math.Max(1, (int)Math.Ceiling(length / 10));
            for (var i = 0; i <= n; i++)
            {
                var p = PassageGeodesy.RhumbInterpolate(points[k - 1], points[k], (double)i / n);
                var d = PassageGeodesy.GreatCircleDistanceMeters(center, p);
                Assert.True(d >= radiusMeters - 5, $"Route entered forbidden circle ({d:0.0} m < {radiusMeters:0} m) at ({p.Latitude:0.#####}, {p.Longitude:0.#####}).");
            }
        }
    }

    private static readonly DateTimeOffset ReferenceTime = new(2026, 3, 1, 6, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(4)]
    public void Out_of_range_alternatives_are_refused(int alternatives) =>
        Assert.Throws<ArgumentException>(() => RoutePlanner.Plan(
            Wall,
            new RoutePlanRequest([new(0.01, 0.0), new(0.01, 0.02)], 2) { Alternatives = alternatives },
            TestContext.Current.CancellationToken));

    [Fact]
    public void Island_with_north_and_south_passages_returns_both_distinct_routes()
    {
        // Island slightly south of lat 0.010 so the north passage is shorter than the south passage.
        var sources = Sources(
            p => p.Longitude is >= 0.008 and <= 0.016 && p.Latitude is >= 0.0065 and <= 0.0115
                ? WaterMaskClass.Land
                : WaterMaskClass.Water,
            (_, _) => 10);

        var request = new RoutePlanRequest([new(0.010, 0.002), new(0.010, 0.022)], 2)
        {
            CellMeters = 20,
            Alternatives = 2,
        };

        var result = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken);

        Assert.NotNull(result.Plan);
        var primary = result.Plan!;
        var alt = Assert.Single(result.Alternatives);

        AssertNoLand(primary.Waypoints, sources.WaterMask!);
        AssertNoLand(alt.Waypoints, sources.WaterMask!);

        // Primary takes the shorter north passage; alternative takes the south passage.
        Assert.True(primary.DistanceMeters < alt.DistanceMeters);
        Assert.Contains(primary.Waypoints, w => w.Latitude > 0.0115);
        Assert.DoesNotContain(primary.Waypoints, w => w.Latitude < 0.0065);
        Assert.Contains(alt.Waypoints, w => w.Latitude < 0.0065);
        Assert.DoesNotContain(alt.Waypoints, w => w.Latitude > 0.0115);
    }

    [Fact]
    public void Offset_island_still_yields_distinct_alternative_on_far_side()
    {
        // Island sits entirely north of the straight line lat = 0.010 (south passage is straight).
        var sources = Sources(
            p => p.Longitude is >= 0.008 and <= 0.016 && p.Latitude is >= 0.011 and <= 0.0145
                ? WaterMaskClass.Land
                : WaterMaskClass.Water,
            (_, _) => 10);

        var request = new RoutePlanRequest([new(0.010, 0.002), new(0.010, 0.022)], 2)
        {
            CellMeters = 20,
            Alternatives = 2,
        };

        var result = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken);

        Assert.NotNull(result.Plan);
        var alt = Assert.Single(result.Alternatives);
        AssertNoLand(result.Plan!.Waypoints, sources.WaterMask!);
        AssertNoLand(alt.Waypoints, sources.WaterMask!);
        Assert.All(result.Plan.Waypoints, w => Assert.True(w.Latitude < 0.011));
        Assert.Contains(alt.Waypoints, w => w.Latitude > 0.0145);
    }

    [Fact]
    public void Three_channel_two_island_geometry_returns_three_distinct_passages()
    {
        // Two islands create North (> 0.015), Middle (0.0085..0.0115) and South (< 0.005) channels.
        var sources = Sources(
            p => p.Longitude is >= 0.008 and <= 0.016
                 && (p.Latitude is >= 0.0115 and <= 0.015 || p.Latitude is >= 0.005 and <= 0.0085)
                ? WaterMaskClass.Land
                : WaterMaskClass.Water,
            (_, _) => 10);

        var request = new RoutePlanRequest([new(0.010, 0.002), new(0.010, 0.022)], 2)
        {
            CellMeters = 20,
            Alternatives = 3,
        };

        var result = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken);

        Assert.NotNull(result.Plan);
        Assert.Equal(2, result.Alternatives.Count);

        var all = new[] { result.Plan! }.Concat(result.Alternatives).ToList();
        foreach (var plan in all)
        {
            AssertNoLand(plan.Waypoints, sources.WaterMask!);
        }

        // Primary takes the middle channel; the two alternatives take north and south.
        Assert.All(result.Plan!.Waypoints, w => Assert.InRange(w.Latitude, 0.0085, 0.0115));
        Assert.Contains(result.Alternatives, a => a.Waypoints.Any(w => w.Latitude > 0.015));
        Assert.Contains(result.Alternatives, a => a.Waypoints.Any(w => w.Latitude < 0.005));
    }

    [Fact]
    public void Single_channel_and_open_water_return_no_duplicate_alternatives()
    {
        // Narrow single channel between land north of 0.012° and south of 0.008°.
        var channel = Sources(
            p => p.Latitude > 0.012 || p.Latitude < 0.008 ? WaterMaskClass.Land : WaterMaskClass.Water,
            (_, _) => 10);

        var channelResult = RoutePlanner.Plan(
            channel,
            new RoutePlanRequest([new(0.010, 0.002), new(0.010, 0.022)], 2) { CellMeters = 20, Alternatives = 3 },
            TestContext.Current.CancellationToken);

        Assert.NotNull(channelResult.Plan);
        Assert.Empty(channelResult.Alternatives);

        // Open water with no obstacles also produces no fake parallel detours.
        var openWater = Sources(_ => WaterMaskClass.Water, (_, _) => 10);
        var openResult = RoutePlanner.Plan(
            openWater,
            new RoutePlanRequest([new(0.010, 0.002), new(0.010, 0.022)], 2) { CellMeters = 20, Alternatives = 3 },
            TestContext.Current.CancellationToken);

        Assert.NotNull(openResult.Plan);
        Assert.Empty(openResult.Alternatives);
    }

    [Fact]
    public void Three_stop_itinerary_composes_distinct_multi_leg_alternatives()
    {
        // Leg 0 (lon 0.002 -> 0.022): island with north (shorter) and south passages.
        // Leg 1 (lon 0.022 -> 0.042): island with south (shorter) and north passages.
        var sources = Sources(
            p => (p.Longitude is >= 0.008 and <= 0.016 && p.Latitude is >= 0.0065 and <= 0.0115)
                 || (p.Longitude is >= 0.028 and <= 0.036 && p.Latitude is >= 0.0085 and <= 0.014)
                ? WaterMaskClass.Land
                : WaterMaskClass.Water,
            (_, _) => 10);

        var request = new RoutePlanRequest([new(0.010, 0.002), new(0.010, 0.022), new(0.010, 0.042)], 2)
        {
            CellMeters = 20,
            Alternatives = 3,
        };

        var result = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken);

        Assert.NotNull(result.Plan);
        Assert.Equal(2, result.Alternatives.Count);
        Assert.True(result.Alternatives[0].DistanceMeters <= result.Alternatives[1].DistanceMeters);

        foreach (var plan in new[] { result.Plan! }.Concat(result.Alternatives))
        {
            Assert.Equal(2, plan.Legs.Count);
            Assert.Equal(3, plan.Stops.Count);
            Assert.Equal(plan.Legs[0].Points[^1], plan.Legs[1].Points[0]);
            Assert.Equal(plan.Legs.Sum(l => l.DistanceMeters), plan.DistanceMeters, 3);
            AssertNoLand(plan.Waypoints, sources.WaterMask!);
        }

        // Primary takes north on leg 0 and south on leg 1; alternatives each switch a leg to the opposite side.
        Assert.Contains(result.Plan!.Legs[0].Points, w => w.Latitude > 0.0115);
        Assert.Contains(result.Plan.Legs[1].Points, w => w.Latitude < 0.0085);
        Assert.Contains(result.Alternatives, a => a.Legs[0].Points.Any(w => w.Latitude < 0.0065));
        Assert.Contains(result.Alternatives, a => a.Legs[1].Points.Any(w => w.Latitude > 0.014));
    }

    [Fact]
    public void Longer_leg_on_coarse_grid_returns_both_sides_of_island()
    {
        // 6.7 km leg forces the approach + coarse grid path; island sits in the middle.
        var sources = Sources(
            p => p.Longitude is >= 0.022 and <= 0.038 && p.Latitude is >= 0.004 and <= 0.013
                ? WaterMaskClass.Land
                : WaterMaskClass.Water,
            (_, _) => 10);

        var request = new RoutePlanRequest([new(0.010, 0.000), new(0.010, 0.060)], 2)
        {
            CellMeters = 40,
            Alternatives = 2,
        };

        var result = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken);

        Assert.NotNull(result.Plan);
        var alt = Assert.Single(result.Alternatives);
        AssertNoLand(result.Plan!.Waypoints, sources.WaterMask!);
        AssertNoLand(alt.Waypoints, sources.WaterMask!);
        Assert.Contains(result.Plan.Waypoints, w => w.Latitude > 0.013);
        Assert.Contains(alt.Waypoints, w => w.Latitude < 0.004);
    }

    [Fact]
    public void Repair_clean_multi_leg_route_returns_unchanged_and_builds_zero_grids()
    {
        var maskCalls = 0;
        var depthCalls = 0;
        var chartCell = new TestCell("101CLEAN", 22_000, _ => true);
        var depthArea = new RouteChartFeature(RouteChartFeatureKind.DepthArea, chartCell, "dep-1", "DepthArea", [Box(-0.1, -0.1, 0.1, 0.1)], [])
        {
            DepthMeters = 10,
        };
        var sources = new RouteCheckSources
        {
            WaterMask = new FakeMask(_ =>
            {
                Interlocked.Increment(ref maskCalls);
                return WaterMaskClass.Water;
            }),
            Depth = new FakeDepth((_, _) =>
            {
                Interlocked.Increment(ref depthCalls);
                return FakeDepth.DepthArea(10);
            }),
            Charts = new FakeCharts([chartCell], [depthArea]),
            Areas = new FakeAreas([], [chartCell]),
        };

        GeoPosition[] waypoints =
        [
            new(0.0101234, 0.0021234),
            new(0.0123456, 0.0123456),
            new(0.0145678, 0.0225678),
            new(0.0111111, 0.0321111),
        ];

        var result = RoutePlanner.Repair(
            sources,
            new RouteRepairRequest(waypoints, 2) { At = ReferenceTime },
            TestContext.Current.CancellationToken);

        Assert.False(result.Changed);
        Assert.Equal(0, result.InitialFindingCount);
        Assert.Equal(0, result.RemainingFindingCount);
        Assert.Equal(waypoints, result.Waypoints);
        Assert.Equal(3, result.Legs.Count);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(i, result.Legs[i].Index);
            Assert.False(result.Legs[i].Changed);
            Assert.Equal(0, result.Legs[i].InitialFindings);
            Assert.Equal(0, result.Legs[i].RemainingFindings);
            Assert.Equal([waypoints[i], waypoints[i + 1]], result.Legs[i].Points);
        }

        Assert.Equal(0, maskCalls);
        Assert.Equal(0, depthCalls);
    }

    [Fact]
    public void Repair_multi_leg_route_fixes_only_middle_leg_clipping_land_shoal_or_prohibited_area()
    {
        // Three-leg route: leg 0 (lon 0.002..0.012), leg 1 (lon 0.012..0.028), leg 2 (lon 0.028..0.038).
        // Leg 1 clips a land island + shoal collar + prohibited area around lon 0.019..0.021, lat 0.0085..0.0115.
        var island = Box(0.009, 0.019, 0.011, 0.021);
        var prohibited = Box(0.0085, 0.0185, 0.0115, 0.0215);
        var chartCell = new TestCell("101MID", 12_000, _ => true);
        var landFeature = new RouteChartFeature(RouteChartFeatureKind.Land, chartCell, "land-1", "LandArea", [island], []);
        var depthFeature = new RouteChartFeature(RouteChartFeatureKind.DepthArea, chartCell, "dep-1", "DepthArea", [Box(-0.1, -0.1, 0.1, 0.1)], [])
        {
            DepthMeters = 10,
        };
        var area = Area(RouteAreaKind.RestrictedArea, prohibited, restrictions: [7], areaKind: RouteAreaKinds.RestrictedArea);
        var sources = new RouteCheckSources
        {
            WaterMask = new FakeMask(p => GeoGeometry.Contains(island, p) ? WaterMaskClass.Land : WaterMaskClass.Water),
            Depth = new FakeDepth((lat, lon) => GeoGeometry.Contains(island, new GeoPosition(lat, lon)) ? null : FakeDepth.DepthArea(10)),
            Charts = new FakeCharts([chartCell], [landFeature, depthFeature]),
            Areas = new FakeAreas([area], [chartCell]),
        };

        // High-precision coordinates (7 decimals) to verify untouched legs are bit-for-bit preserved.
        GeoPosition[] waypoints =
        [
            new(0.0101234, 0.0021234),
            new(0.0102345, 0.0123456),
            new(0.0103456, 0.0284567),
            new(0.0104567, 0.0385678),
        ];

        var result = RoutePlanner.Repair(
            sources,
            new RouteRepairRequest(waypoints, 2) { At = ReferenceTime, CellMeters = 20 },
            TestContext.Current.CancellationToken);

        Assert.True(result.Changed);
        Assert.True(result.InitialFindingCount >= 2);
        Assert.Equal(0, result.RemainingFindingCount);
        Assert.Equal(3, result.Legs.Count);

        // Leg 0 and Leg 2 are bit-for-bit untouched.
        Assert.False(result.Legs[0].Changed);
        Assert.Equal(0, result.Legs[0].InitialFindings);
        Assert.Equal(0, result.Legs[0].RemainingFindings);
        Assert.Equal([waypoints[0], waypoints[1]], result.Legs[0].Points);

        Assert.False(result.Legs[2].Changed);
        Assert.Equal(0, result.Legs[2].InitialFindings);
        Assert.Equal(0, result.Legs[2].RemainingFindings);
        Assert.Equal([waypoints[2], waypoints[3]], result.Legs[2].Points);

        // Leg 1 was repaired cleanly around both the island and the prohibited area.
        Assert.True(result.Legs[1].Changed);
        Assert.True(result.Legs[1].InitialFindings >= 2);
        Assert.Equal(0, result.Legs[1].RemainingFindings);
        Assert.True(result.Legs[1].Points.Count >= 3);
        Assert.Equal(waypoints[1], result.Legs[1].Points[0]);
        Assert.Equal(waypoints[2], result.Legs[1].Points[^1]);
        AssertOutside(result.Waypoints, island);
        AssertOutside(result.Waypoints, prohibited);

        // Waypoints is the exact concatenation of Legs without duplicate joining points.
        var concatenated = new List<GeoPosition>();
        foreach (var leg in result.Legs)
        {
            concatenated.AddRange(concatenated.Count == 0 ? leg.Points : leg.Points.Skip(1));
        }

        Assert.Equal(concatenated, result.Waypoints);
        Assert.Equal(Math.Round(result.Legs.Sum(l => l.DistanceMeters), 1), result.DistanceMeters);
    }

    [Fact]
    public void Repair_bridges_across_an_intermediate_waypoint_inside_a_prohibited_area()
    {
        var prohibited = Box(0.0085, 0.013, 0.0115, 0.017);
        var area = Area(RouteAreaKind.RestrictedArea, prohibited, restrictions: [7], areaKind: RouteAreaKinds.RestrictedArea);
        var sources = OpenWater(areas: [area]);

        // Waypoint 1 sits right in the middle of the prohibited area (0.01, 0.015), away from route ends.
        GeoPosition[] waypoints =
        [
            new(0.01, 0.002),
            new(0.01, 0.015),
            new(0.01, 0.028),
            new(0.01, 0.040),
        ];

        var result = RoutePlanner.Repair(
            sources,
            new RouteRepairRequest(waypoints, 2) { At = ReferenceTime, CellMeters = 20 },
            TestContext.Current.CancellationToken);

        Assert.True(result.Changed);
        Assert.Equal(1, result.InitialFindingCount);
        Assert.Equal(0, result.RemainingFindingCount);
        AssertOutside(result.Waypoints, prohibited);

        // Leg 2 (0.028 -> 0.040) stays untouched.
        Assert.False(result.Legs[2].Changed);
        Assert.Equal([waypoints[2], waypoints[3]], result.Legs[2].Points);

        // Waypoints equals exact concatenation of Legs without duplicate joining points.
        var concatenated = new List<GeoPosition>();
        foreach (var leg in result.Legs)
        {
            Assert.True(leg.Points.Count >= 2);
            concatenated.AddRange(concatenated.Count == 0 ? leg.Points : leg.Points.Skip(1));
        }

        Assert.Equal(concatenated, result.Waypoints);
    }

    [Fact]
    public void Repair_detours_around_active_s124_warning_and_ignores_when_warnings_off()
    {
        var warningBox = Box(0.0085, 0.016, 0.0115, 0.020);
        var warning = Warning(
            WarningInfo(101, ReferenceTime.AddHours(-1), ReferenceTime.AddHours(6)),
            WarningBox(0.0085, 0.016, 0.0115, 0.020));
        var sources = OpenWater(warnings: [warning]);

        GeoPosition[] waypoints =
        [
            new(0.01, 0.002),
            new(0.01, 0.010),
            new(0.01, 0.026),
            new(0.01, 0.036),
        ];

        var repaired = RoutePlanner.Repair(
            sources,
            new RouteRepairRequest(waypoints, 2) { At = ReferenceTime, CellMeters = 20 },
            TestContext.Current.CancellationToken);

        Assert.True(repaired.Changed);
        Assert.Equal(1, repaired.InitialFindingCount);
        Assert.Equal(0, repaired.RemainingFindingCount);
        Assert.False(repaired.Legs[0].Changed);
        Assert.True(repaired.Legs[1].Changed);
        Assert.False(repaired.Legs[2].Changed);
        AssertOutside(repaired.Waypoints, warningBox);

        var check = Checks.Warnings(sources.Warnings!, new PassagePlan([Fixture.Leg(repaired.Waypoints)], ReferenceTime), Fixture.Settings(ReferenceTime));
        Assert.DoesNotContain(check.Findings, f => f.Code == RouteFindingCodes.WarningOnRoute);

        // With Warnings avoidance disabled, the route is left untouched.
        var ignored = RoutePlanner.Repair(
            sources,
            new RouteRepairRequest(waypoints, 2) { At = ReferenceTime, Avoid = RoutePlanAvoidance.None },
            TestContext.Current.CancellationToken);

        Assert.False(ignored.Changed);
        Assert.Equal(0, ignored.InitialFindingCount);
        Assert.Equal(waypoints, ignored.Waypoints);
    }

    [Theory]
    [InlineData(true, RouteAvoidZoneMode.Hard)]
    [InlineData(true, RouteAvoidZoneMode.Soft)]
    [InlineData(false, RouteAvoidZoneMode.Hard)]
    [InlineData(false, RouteAvoidZoneMode.Soft)]
    public void Repair_detours_around_caller_avoid_zone_polygon_and_circle_hard_and_soft(bool polygon, RouteAvoidZoneMode mode)
    {
        var sources = OpenWater();
        var box = Box(0.0085, 0.016, 0.0115, 0.020);
        var center = new GeoPosition(0.01, 0.018);
        const double radiusMeters = 250;
        var zone = polygon
            ? RouteAvoidZone.FromSurface(box, mode)
            : RouteAvoidZone.FromCircle(center, radiusMeters, mode);

        GeoPosition[] waypoints =
        [
            new(0.01, 0.002),
            new(0.01, 0.010),
            new(0.01, 0.026),
            new(0.01, 0.036),
        ];

        var result = RoutePlanner.Repair(
            sources,
            new RouteRepairRequest(waypoints, 2) { At = ReferenceTime, CellMeters = 20, AvoidZones = [zone] },
            TestContext.Current.CancellationToken);

        Assert.True(result.Changed);
        Assert.Equal(1, result.InitialFindingCount);
        Assert.Equal(0, result.RemainingFindingCount);
        Assert.False(result.Legs[0].Changed);
        Assert.Equal([waypoints[0], waypoints[1]], result.Legs[0].Points);
        Assert.True(result.Legs[1].Changed);
        Assert.False(result.Legs[2].Changed);
        Assert.Equal([waypoints[2], waypoints[3]], result.Legs[2].Points);

        if (polygon)
        {
            AssertOutside(result.Waypoints, box);
        }
        else
        {
            for (var k = 1; k < result.Waypoints.Count; k++)
            {
                var segLen = PassageGeodesy.RhumbDistanceMeters(result.Waypoints[k - 1], result.Waypoints[k]);
                var n = Math.Max(1, (int)Math.Ceiling(segLen / 10));
                for (var s = 0; s <= n; s++)
                {
                    var p = PassageGeodesy.RhumbInterpolate(result.Waypoints[k - 1], result.Waypoints[k], (double)s / n);
                    Assert.True(PassageGeodesy.GreatCircleDistanceMeters(center, p) > radiusMeters - 1);
                }
            }
        }
    }

    [Fact]
    public void Repair_validates_request_parameters()
    {
        var sources = OpenWater();
        var ct = TestContext.Current.CancellationToken;
        GeoPosition[] validWaypoints = [new(0.01, 0.002), new(0.01, 0.018)];

        Assert.Throws<ArgumentException>(() => RoutePlanner.Repair(sources, new RouteRepairRequest([new(0.01, 0.002)], 2), ct));
        Assert.Throws<ArgumentException>(() => RoutePlanner.Repair(sources, new RouteRepairRequest([new(95, 0), new(0.01, 0.018)], 2), ct));
        Assert.Throws<ArgumentException>(() => RoutePlanner.Repair(sources, new RouteRepairRequest(validWaypoints, double.NaN), ct));
        Assert.Throws<ArgumentException>(() => RoutePlanner.Repair(sources, new RouteRepairRequest(validWaypoints, 2) { MaxIterations = 0 }, ct));
        Assert.Throws<ArgumentException>(() => RoutePlanner.Repair(sources, new RouteRepairRequest(validWaypoints, 2) { MaxIterations = 6 }, ct));
        Assert.Throws<ArgumentException>(() => RoutePlanner.Repair(sources, new RouteRepairRequest(validWaypoints, 2) { SafetyHeightMeters = 0 }, ct));
        Assert.Throws<ArgumentException>(() => RoutePlanner.Repair(sources, new RouteRepairRequest(validWaypoints, 2) { SafetyHeightMeters = -5 }, ct));
        Assert.Throws<ArgumentException>(() => RoutePlanner.Repair(sources, new RouteRepairRequest(validWaypoints, 2) { CellMeters = 0.5 }, ct));
        Assert.Throws<ArgumentException>(() => RoutePlanner.Repair(sources, new RouteRepairRequest(validWaypoints, 2) { PreferredCostFactor = 0 }, ct));
        Assert.Throws<ArgumentException>(() => RoutePlanner.Repair(sources, new RouteRepairRequest(validWaypoints, 2) { AvoidZones = [null!] }, ct));
        Assert.Throws<ArgumentException>(() => RoutePlanner.Repair(sources, new RouteRepairRequest(validWaypoints, 2) { AvoidZones = [RouteAvoidZone.FromCircle(new(0.01, 0.01), -10)] }, ct));
    }

    [Fact]
    public void A_host_that_reads_on_request_is_asked_for_the_area_until_the_plan_is_the_same()
    {
        var request = new RoutePlanRequest([new(0.012, 0.004), new(0.012, 0.016)], 2) { CellMeters = 20 };
        var expected = RoutePlanner.Plan(Wall, request, TestContext.Current.CancellationToken).Plan!;

        var read = new List<BoundingBox>();
        var rounds = 0;
        RoutePlanResult result;
        do
        {
            result = RoutePlanner.Plan(Wall, request with { ReadArea = read }, TestContext.Current.CancellationToken);
            if (result.AreaToRead.Count > 0)
            {
                Assert.Null(result.Plan);
                Assert.Null(result.Failure);
                read.AddRange(result.AreaToRead);
            }

            Assert.True(++rounds < 20);
        }
        while (result.AreaToRead.Count > 0);

        Assert.True(rounds > 1);
        Assert.Equal(expected.Waypoints, result.Plan!.Waypoints);
    }

    [Fact]
    public void A_repair_asks_for_the_area_it_searches_too()
    {
        var island = Box(0.008, 0.018, 0.0125, 0.022);
        var cell = new TestCell("101WALL", 22_000, _ => true);
        var sources = new RouteCheckSources
        {
            WaterMask = new FakeMask(p => GeoGeometry.Contains(island, p) ? WaterMaskClass.Land : WaterMaskClass.Water),
            Depth = new FakeDepth((lat, lon) => GeoGeometry.Contains(island, new GeoPosition(lat, lon)) ? null : FakeDepth.DepthArea(10)),
            Charts = new FakeCharts([cell], [new RouteChartFeature(RouteChartFeatureKind.Land, cell, "island", "LandArea", [island], [])]),
        };
        GeoPosition[] across = [new(0.0101, 0.002), new(0.0103, 0.0285), new(0.0104, 0.0385)];
        var request = new RouteRepairRequest(across, 2) { CellMeters = 20 };
        var expected = RoutePlanner.Repair(sources, request, TestContext.Current.CancellationToken);
        Assert.True(expected.Changed);
        List<BoundingBox> read = [new(0.0095, 0.001, 0.011, 0.04)];

        var first = RoutePlanner.Repair(sources, request with { ReadArea = read }, TestContext.Current.CancellationToken);
        Assert.NotEmpty(first.AreaToRead);
        Assert.False(first.Changed);

        var result = first;
        for (var i = 0; i < 20 && result.AreaToRead.Count > 0; i++)
        {
            read.AddRange(result.AreaToRead);
            result = RoutePlanner.Repair(sources, request with { ReadArea = read }, TestContext.Current.CancellationToken);
        }

        Assert.Empty(result.AreaToRead);
        Assert.Equal(expected.Waypoints, result.Waypoints);
    }

    private static RoutePlan Plan(RouteCheckSources sources, GeoPosition from, GeoPosition to, GeoPosition[]? via = null, double clearance = 0, DateTimeOffset? at = null)
    {
        var stops = new List<GeoPosition> { from };
        stops.AddRange(via ?? []);
        stops.Add(to);
        var result = RoutePlanner.Plan(sources, new RoutePlanRequest(stops, 2) { CellMeters = 20, ClearanceMeters = clearance, At = at }, TestContext.Current.CancellationToken);
        Assert.True(result.Plan is not null, result.Failure?.Message);
        return result.Plan!;
    }

    private static IReadOnlyList<GeoPosition> Ring(double south, double west, double north, double east) =>
        [new(south, west), new(south, east), new(north, east), new(north, west), new(south, west)];

    private static SurfacePart Box(double south, double west, double north, double east) =>
        new(Ring(south, west, north, east), []);

    private static RouteArea Area(
        RouteAreaKind kind,
        SurfacePart surface,
        IReadOnlyList<int>? restrictions = null,
        RouteAreaProduct product = RouteAreaProduct.S101,
        int? areaKind = null) =>
        new(product, kind, kind.ToString(), [surface], new RouteFindingFeature("101TEST", kind.ToString()))
        {
            Restrictions = restrictions ?? [],
            AreaKind = areaKind,
        };

    private static NavigationalWarningInfo WarningInfo(int number, DateTimeOffset? from = null, DateTimeOffset? to = null) => new()
    {
        Series = "TEST",
        Number = $"{number:000}/26",
        Reference = new NavigationalWarningReference("TEST", number, 2026),
        Validity = from is null && to is null ? [] : [new NavigationalWarningValidity(from, to)],
    };

    private static S100FeatureGeometry WarningBox(double south, double west, double north, double east) => new()
    {
        Primitive = S100GeometryType.Surface,
        ExteriorRing = Ring(south, west, north, east),
    };

    private static RouteWarning Warning(NavigationalWarningInfo info, params S100FeatureGeometry[] shapes) =>
        new(info, shapes, new RouteFindingFeature("124TEST", $"part.{info.Reference!.Number}"));

    private static RouteCheckSources OpenWater(
        IReadOnlyList<RouteArea>? areas = null,
        IReadOnlyList<RouteChartCell>? cells = null,
        IReadOnlyList<RouteWarning>? warnings = null,
        NavigationalWarningSet? warningSet = null) => new()
        {
            WaterMask = new FakeMask(_ => WaterMaskClass.Water),
            Depth = new FakeDepth((_, _) => FakeDepth.DepthArea(10)),
            Areas = areas is null ? null : new FakeAreas(areas, cells),
            Warnings = warnings is null ? null : new FakeWarnings(warnings, warningSet),
        };

    // Every leg, walked at 10 m, stays outside the surface.
    private static void AssertOutside(IReadOnlyList<GeoPosition> points, SurfacePart surface)
    {
        for (var k = 1; k < points.Count; k++)
        {
            var length = PassageGeodesy.RhumbDistanceMeters(points[k - 1], points[k]);
            var n = Math.Max(1, (int)Math.Ceiling(length / 10));
            for (var i = 0; i <= n; i++)
            {
                var p = PassageGeodesy.RhumbInterpolate(points[k - 1], points[k], (double)i / n);
                Assert.False(GeoGeometry.Contains(surface, p), $"Route entered forbidden surface at ({p.Latitude:0.#####}, {p.Longitude:0.#####}).");
            }
        }
    }

    private static void AssertAreaCheckHasNoMustReview(RoutePlan plan, RouteCheckSources sources, DateTimeOffset at)
    {
        var outcome = Checks.Areas(sources.Areas!, new PassagePlan([Fixture.Leg(plan.Waypoints)], at), Fixture.Settings(at));
        Assert.DoesNotContain(outcome.Findings, f => f.Group == RouteFindingGroup.MustReview);
    }

    // Every leg, walked at 10 m, stays in water.
    private static void AssertNoLand(IReadOnlyList<GeoPosition> points, IWaterMask mask)
    {
        for (var k = 1; k < points.Count; k++)
        {
            var length = PassageGeodesy.RhumbDistanceMeters(points[k - 1], points[k]);
            var n = (int)Math.Ceiling(length / 10);
            for (var i = 0; i <= n; i++)
            {
                var p = PassageGeodesy.RhumbInterpolate(points[k - 1], points[k], (double)i / n);
                Assert.Equal(WaterMaskClass.Water, mask.Classify(p));
            }
        }
    }

    private static RouteCheckSources Sources(Func<GeoPosition, WaterMaskClass> mask, Func<double, double, double?> depth) => new()
    {
        WaterMask = new FakeMask(mask),
        Depth = new FakeDepth((lat, lon) => mask(new GeoPosition(lat, lon)) == WaterMaskClass.Land ? null : depth(lat, lon) is { } d ? FakeDepth.DepthArea(d) : null),
    };

    private static IReadOnlyList<RouteFinding> ChartMustReviewAwayFromStops(RouteCheckSources sources, RoutePlan plan, RoutePlanRequest request, DateTimeOffset at)
    {
        var legs = new PassageLeg[plan.Waypoints.Count - 1];
        for (var k = 1; k < plan.Waypoints.Count; k++)
        {
            legs[k - 1] = new PassageLeg { Points = [plan.Waypoints[k - 1], plan.Waypoints[k]] };
        }

        var settings = new RouteCheckSettings
        {
            At = at,
            SafetyContour = Depth.FromMetres(request.MinimumDepthMeters),
            SafetyDepth = Depth.FromMetres(request.MinimumDepthMeters),
            BerthRadius = Length.FromMetres(request.BerthRadiusMeters),
            AreaKindsOff = request.AreaKindsOff,
        };
        var outcome = new ChartCheck().Run(new RouteCheckContext(new PassagePlan(legs, at), settings, sources), TestContext.Current.CancellationToken);
        var berth = request.BerthRadiusMeters;
        var total = plan.DistanceMeters;
        return outcome.Findings
            .Where(f => f.Group == RouteFindingGroup.MustReview
                && (f.Location is { } loc
                    ? loc.StartDistanceMeters > berth && loc.EndDistanceMeters < total - berth
                    : f.Distance is not { } d || (d.TotalMetres > berth && d.TotalMetres < total - berth)))
            .ToList();
    }

    private sealed class FakeMask(Func<GeoPosition, WaterMaskClass> classify) : IWaterMask
    {
        public WaterMaskClass Classify(GeoPosition position) => classify(position);
    }

    private sealed class CountingCharts(IRouteChartSource inner, Action onQuery) : IRouteChartSource
    {
        public IReadOnlyList<RouteChartCell> CellsNear(BoundingBox extent) => inner.CellsNear(extent);

        public IReadOnlyList<RouteChartFeature> FeaturesInCorridor(IReadOnlyList<GeoPosition> corridor, BoundingBox extent, RouteChartQuery query)
        {
            onQuery();
            return inner.FeaturesInCorridor(corridor, extent, query);
        }
    }

    private sealed class TestCell(string id, int scale, Func<GeoPosition, bool> covers) : RouteChartCell(id)
    {
        public override CellRank? Rank { get; } = new CellRank(scale, null);

        public override bool Covers(GeoPosition position) => covers(position);
    }
}
