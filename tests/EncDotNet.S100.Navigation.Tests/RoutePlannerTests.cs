using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;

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
                if (PlanarGeometry.Contains([lane], PassageGeodesy.RhumbInterpolate(a, b, (double)i / n)))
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

    private static RoutePlan Plan(RouteCheckSources sources, GeoPosition from, GeoPosition to, GeoPosition[]? via = null, double clearance = 0)
    {
        var stops = new List<GeoPosition> { from };
        stops.AddRange(via ?? []);
        stops.Add(to);
        var result = RoutePlanner.Plan(sources, new RoutePlanRequest(stops, 2) { CellMeters = 20, ClearanceMeters = clearance }, TestContext.Current.CancellationToken);
        Assert.True(result.Plan is not null, result.Failure?.Message);
        return result.Plan!;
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

    private sealed class FakeMask(Func<GeoPosition, WaterMaskClass> classify) : IWaterMask
    {
        public WaterMaskClass Classify(GeoPosition position) => classify(position);
    }
}
