using System.Collections.Concurrent;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Navigation.Tests;

/// <summary>
/// Tiled base-layer caching on <see cref="RouteCheckSources"/> and shared
/// intermediate stop approaches in <see cref="RoutePlanner"/> (#1968).
/// </summary>
public sealed class NavigabilityTileCacheTests
{
    [Fact]
    public void Repeat_route_plan_calls_reuse_cached_tiles_with_zero_redundant_rasterization()
    {
        var mask = new CountingWaterMask(p => Math.Abs(p.Longitude - 0.01) < 0.0011 && p.Latitude > 0.004 ? WaterMaskClass.Land : WaterMaskClass.Water);
        var depth = new CountingDepthSource((lat, lon) => mask.Classify(new GeoPosition(lat, lon)) == WaterMaskClass.Land ? float.NaN : 10f);
        var cell = new TestChartCell("101AA", new CellRank(12000));
        var danger = new RouteChartFeature(RouteChartFeatureKind.Danger, cell, "w1", "Wreck", [], [])
        {
            Points = [new GeoPosition(0.003, 0.01)],
            DepthMeters = 1.0,
        };
        var charts = new CountingChartSource([cell], [danger]);
        var sources = new RouteCheckSources { WaterMask = mask, Depth = depth, Charts = charts };
        var request = new RoutePlanRequest([new(0.012, 0.004), new(0.012, 0.016)], 2) { CellMeters = 20 };

        var first = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken);
        Assert.NotNull(first.Plan);
        var maskAfterFirst = mask.GridCalls;
        var depthAfterFirst = depth.GridCalls;
        var chartsAfterFirst = charts.CorridorCalls;
        Assert.True(maskAfterFirst > 0);
        Assert.True(depthAfterFirst > 0);
        Assert.True(chartsAfterFirst > 0);

        var second = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken);
        Assert.NotNull(second.Plan);
        Assert.Equal(first.Plan!.Waypoints, second.Plan!.Waypoints);
        Assert.Equal(first.Plan.DistanceMeters, second.Plan.DistanceMeters);

        // Zero additional mask, depth or chart-hazard queries on the repeat call.
        Assert.Equal(maskAfterFirst, mask.GridCalls);
        Assert.Equal(depthAfterFirst, depth.GridCalls);
        Assert.Equal(chartsAfterFirst, charts.CorridorCalls);
    }

    [Fact]
    public void Different_minimum_depths_reuse_depth_independent_base_tiles()
    {
        // Deep 10 m everywhere except a 4 m shoal north of 0.006°.
        var mask = new CountingWaterMask(_ => WaterMaskClass.Water);
        var depth = new CountingDepthSource((lat, _) => lat > 0.006 ? 4f : 10f);
        var sources = new RouteCheckSources { WaterMask = mask, Depth = depth };
        var box = new BoundingBox(0.0, 0.0, 0.01, 0.01);

        var shallow = NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(box, 20, MinimumDepthMeters: 2), TestContext.Current.CancellationToken);
        var maskAfterShallow = mask.GridCalls;
        var depthAfterShallow = depth.GridCalls;
        Assert.True(maskAfterShallow > 0);
        Assert.True(depthAfterShallow > 0);

        var deep = NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(box, 20, MinimumDepthMeters: 6), TestContext.Current.CancellationToken);

        // Same base tiles reused; zero extra rasterization.
        Assert.Equal(maskAfterShallow, mask.GridCalls);
        Assert.Equal(depthAfterShallow, depth.GridCalls);

        // Classification reflects the new minimum depth.
        var shoalCell = shallow.CellAt(new GeoPosition(0.008, 0.005))!.Value;
        Assert.Equal(NavigabilityCellClass.Navigable, shallow.ClassAt(shoalCell.Row, shoalCell.Column));
        Assert.Equal(NavigabilityCellClass.Shoal, deep.ClassAt(shoalCell.Row, shoalCell.Column));

        // Same holds across RoutePlanner.Plan calls with different MinimumDepthMeters.
        var planSources = new RouteCheckSources { WaterMask = new CountingWaterMask(_ => WaterMaskClass.Water), Depth = new CountingDepthSource((_, lon) => lon > 0.008 && lon < 0.012 ? 4f : 10f) };
        var planMask = (CountingWaterMask)planSources.WaterMask!;
        var planDepth = (CountingDepthSource)planSources.Depth!;

        var p1 = RoutePlanner.Plan(planSources, new RoutePlanRequest([new(0.005, 0.002), new(0.005, 0.018)], MinimumDepthMeters: 2) { CellMeters = 20 }, TestContext.Current.CancellationToken);
        Assert.NotNull(p1.Plan);
        var planMaskAfter1 = planMask.GridCalls;
        var planDepthAfter1 = planDepth.GridCalls;

        var p2 = RoutePlanner.Plan(planSources, new RoutePlanRequest([new(0.005, 0.002), new(0.005, 0.018)], MinimumDepthMeters: 3) { CellMeters = 20 }, TestContext.Current.CancellationToken);
        Assert.NotNull(p2.Plan);
        Assert.Equal(planMaskAfter1, planMask.GridCalls);
        Assert.Equal(planDepthAfter1, planDepth.GridCalls);
    }

    [Fact]
    public void Different_hazard_thresholds_reuse_base_tiles_while_applying_the_new_threshold()
    {
        var mask = new CountingWaterMask(_ => WaterMaskClass.Water);
        var depth = new CountingDepthSource((_, _) => 20f);
        var cell = new TestChartCell("101AA", new CellRank(12000));
        var wreck = new RouteChartFeature(RouteChartFeatureKind.Danger, cell, "w1", "Wreck", [], [])
        {
            Points = [new GeoPosition(0.005, 0.005)],
            DepthMeters = 4.0,
        };
        var charts = new CountingChartSource([cell], [wreck]);
        var sources = new RouteCheckSources { WaterMask = mask, Depth = depth, Charts = charts };
        var box = new BoundingBox(0.0, 0.0, 0.01, 0.01);

        var safe = NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(box, 20, MinimumDepthMeters: 2, HazardDepthMeters: 3), TestContext.Current.CancellationToken);
        var maskAfterSafe = mask.GridCalls;
        var depthAfterSafe = depth.GridCalls;
        var wreckCell = safe.CellAt(new GeoPosition(0.005, 0.005))!.Value;
        Assert.Equal(NavigabilityCellClass.Navigable, safe.ClassAt(wreckCell.Row, wreckCell.Column));
        Assert.Empty(safe.HazardDatasets);

        var blocked = NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(box, 20, MinimumDepthMeters: 2, HazardDepthMeters: 5), TestContext.Current.CancellationToken);
        Assert.Equal(maskAfterSafe, mask.GridCalls);
        Assert.Equal(depthAfterSafe, depth.GridCalls);
        Assert.Equal(NavigabilityCellClass.Hazard, blocked.ClassAt(wreckCell.Row, wreckCell.Column));
        Assert.Equal(["101AA"], blocked.HazardDatasets);
    }

    [Fact]
    public void Different_safety_heights_reuse_base_tiles_without_cross_contaminating_bridge_hazards()
    {
        var mask = new CountingWaterMask(_ => WaterMaskClass.Water);
        var depth = new CountingDepthSource((_, _) => 20f);
        var cell = new TestChartCell("101BR", new CellRank(12000));
        var span = new RouteChartFeature(RouteChartFeatureKind.Alerted, cell, "b1", "SpanFixed", [], [])
        {
            Points = [new GeoPosition(0.005, 0.005)],
            VerticalClearanceMeters = 15.0,
            Alerts = [new RouteChartAlert(RouteFindingAlert.NavHazard)],
        };
        var charts = new CountingChartSource([cell], [span]);
        var sources = new RouteCheckSources { WaterMask = mask, Depth = depth, Charts = charts };
        var box = new BoundingBox(0.0, 0.0, 0.01, 0.01);

        var unset = NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(box, 20, MinimumDepthMeters: 2, SafetyHeightMeters: null), TestContext.Current.CancellationToken);
        var maskAfterFirst = mask.GridCalls;
        var depthAfterFirst = depth.GridCalls;
        Assert.True(maskAfterFirst > 0);
        Assert.True(depthAfterFirst > 0);
        Assert.Null(charts.LastQuery?.SafetyHeightMeters);
        var spanCell = unset.CellAt(new GeoPosition(0.005, 0.005))!.Value;
        Assert.Equal(NavigabilityCellClass.Navigable, unset.ClassAt(spanCell.Row, spanCell.Column));
        Assert.Empty(unset.HazardDatasets);

        var low = NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(box, 20, MinimumDepthMeters: 2, SafetyHeightMeters: 10), TestContext.Current.CancellationToken);
        Assert.Equal(maskAfterFirst, mask.GridCalls);
        Assert.Equal(depthAfterFirst, depth.GridCalls);
        Assert.Equal(10, charts.LastQuery?.SafetyHeightMeters);
        Assert.Equal(NavigabilityCellClass.Navigable, low.ClassAt(spanCell.Row, spanCell.Column));
        Assert.Empty(low.HazardDatasets);

        var tall = NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(box, 20, MinimumDepthMeters: 2, SafetyHeightMeters: 25), TestContext.Current.CancellationToken);
        Assert.Equal(maskAfterFirst, mask.GridCalls);
        Assert.Equal(depthAfterFirst, depth.GridCalls);
        Assert.Equal(25, charts.LastQuery?.SafetyHeightMeters);
        Assert.Equal(NavigabilityCellClass.Hazard, tall.ClassAt(spanCell.Row, spanCell.Column));
        Assert.Equal(["101BR"], tall.HazardDatasets);

        // Repeating previous safety heights hits both base and hazard caches without cross-contamination.
        var chartsBeforeRepeats = charts.CorridorCalls;
        var repeatUnset = NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(box, 20, MinimumDepthMeters: 2, SafetyHeightMeters: null), TestContext.Current.CancellationToken);
        var repeatTall = NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(box, 20, MinimumDepthMeters: 2, SafetyHeightMeters: 25), TestContext.Current.CancellationToken);
        Assert.Equal(maskAfterFirst, mask.GridCalls);
        Assert.Equal(depthAfterFirst, depth.GridCalls);
        Assert.Equal(chartsBeforeRepeats, charts.CorridorCalls);
        Assert.Equal(NavigabilityCellClass.Navigable, repeatUnset.ClassAt(spanCell.Row, spanCell.Column));
        Assert.Equal(NavigabilityCellClass.Hazard, repeatTall.ClassAt(spanCell.Row, spanCell.Column));

        // Same holds across RoutePlanner.Plan calls on one RouteCheckSources instance.
        var planMask = new CountingWaterMask(_ => WaterMaskClass.Water);
        var planDepth = new CountingDepthSource((_, _) => 10f);
        var bridgeSpan = new RouteChartFeature(
            RouteChartFeatureKind.Alerted,
            cell,
            "b2",
            "SpanFixed",
            [],
            [[new GeoPosition(0.004, 0.01), new GeoPosition(0.025, 0.01)]])
        {
            VerticalClearanceMeters = 15.0,
            Alerts = [new RouteChartAlert(RouteFindingAlert.NavHazard)],
        };
        var planCharts = new CountingChartSource([cell], [bridgeSpan]);
        var planSources = new RouteCheckSources { WaterMask = planMask, Depth = planDepth, Charts = planCharts };
        GeoPosition[] stops = [new(0.012, 0.004), new(0.012, 0.016)];

        var planUnset = RoutePlanner.Plan(planSources, new RoutePlanRequest(stops, 2) { CellMeters = 20 }, TestContext.Current.CancellationToken).Plan!;
        var planMaskAfter1 = planMask.GridCalls;
        var planDepthAfter1 = planDepth.GridCalls;
        Assert.Equal(2, planUnset.Waypoints.Count);

        var planLow = RoutePlanner.Plan(planSources, new RoutePlanRequest(stops, 2) { CellMeters = 20, SafetyHeightMeters = 10 }, TestContext.Current.CancellationToken).Plan!;
        Assert.Equal(planMaskAfter1, planMask.GridCalls);
        Assert.Equal(planDepthAfter1, planDepth.GridCalls);
        Assert.Equal(2, planLow.Waypoints.Count);

        var planTall = RoutePlanner.Plan(planSources, new RoutePlanRequest(stops, 2) { CellMeters = 20, SafetyHeightMeters = 25 }, TestContext.Current.CancellationToken).Plan!;
        Assert.Equal(planMaskAfter1, planMask.GridCalls);
        Assert.Equal(planDepthAfter1, planDepth.GridCalls);
        Assert.InRange(planTall.Waypoints.Count, 3, 5);
        Assert.All(planTall.Waypoints.Skip(1).SkipLast(1), w => Assert.True(w.Latitude < 0.004));

        var planChartsBeforeRepeat = planCharts.CorridorCalls;
        var planTallRepeat = RoutePlanner.Plan(planSources, new RoutePlanRequest(stops, 2) { CellMeters = 20, SafetyHeightMeters = 25 }, TestContext.Current.CancellationToken).Plan!;
        Assert.Equal(planMaskAfter1, planMask.GridCalls);
        Assert.Equal(planDepthAfter1, planDepth.GridCalls);
        Assert.Equal(planChartsBeforeRepeat, planCharts.CorridorCalls);
        Assert.Equal(planTall.Waypoints, planTallRepeat.Waypoints);
    }

    [Fact]
    public void Different_water_level_snapshots_reuse_cached_base_tiles_with_zero_redundant_rasterization()
    {
        // 1.5 m tidal bar across the whole box; 2.0 m minimum depth.
        var mask = new CountingWaterMask(_ => WaterMaskClass.Water);
        var depth = new CountingDepthSource((_, _) => 1.5f);
        var sources = new RouteCheckSources { WaterMask = mask, Depth = depth };
        var box = new BoundingBox(0.0, 0.0, 0.01, 0.01);
        var probe = new GeoPosition(0.005, 0.005);

        // First call populates base tiles at static chart datum.
        var staticGrid = NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(box, 20, MinimumDepthMeters: 2.0), TestContext.Current.CancellationToken);
        var maskAfterFirst = mask.GridCalls;
        var depthAfterFirst = depth.GridCalls;
        Assert.True(maskAfterFirst > 0);
        Assert.True(depthAfterFirst > 0);
        var cell = staticGrid.CellAt(probe)!.Value;
        Assert.Equal(NavigabilityCellClass.Shoal, staticGrid.ClassAt(cell.Row, cell.Column));
        Assert.Equal(1.5, staticGrid.LeastDepthAt(cell.Row, cell.Column)!.Value, 3);

        // High tide (+1.0 m) reuses base tiles and opens the bar without mutating cached charted depths.
        var highTide = new WaterLevelSnapshot(FakeWater.Constant(1.0, Fixture.Lat), Fixture.Departure.UtcDateTime);
        var highGrid = NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(box, 20, MinimumDepthMeters: 2.0, WaterLevel: highTide), TestContext.Current.CancellationToken);
        Assert.Equal(maskAfterFirst, mask.GridCalls);
        Assert.Equal(depthAfterFirst, depth.GridCalls);
        Assert.Equal(NavigabilityCellClass.Navigable, highGrid.ClassAt(cell.Row, cell.Column));
        Assert.Equal(2.5, highGrid.LeastDepthAt(cell.Row, cell.Column)!.Value, 3);

        // Low tide (-0.5 m) reuses the exact same base tiles and drops effective depth to 1.0 m.
        var lowTide = new WaterLevelSnapshot(FakeWater.Constant(-0.5, Fixture.Lat), Fixture.Departure.UtcDateTime);
        var lowGrid = NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(box, 20, MinimumDepthMeters: 2.0, WaterLevel: lowTide), TestContext.Current.CancellationToken);
        Assert.Equal(maskAfterFirst, mask.GridCalls);
        Assert.Equal(depthAfterFirst, depth.GridCalls);
        Assert.Equal(NavigabilityCellClass.Shoal, lowGrid.ClassAt(cell.Row, cell.Column));
        Assert.Equal(1.0, lowGrid.LeastDepthAt(cell.Row, cell.Column)!.Value, 3);

        // Subsequent static call still sees the original unmutated 1.5 m charted depth from the cache.
        var staticAgain = NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(box, 20, MinimumDepthMeters: 2.0), TestContext.Current.CancellationToken);
        Assert.Equal(maskAfterFirst, mask.GridCalls);
        Assert.Equal(depthAfterFirst, depth.GridCalls);
        Assert.Equal(1.5, staticAgain.LeastDepthAt(cell.Row, cell.Column)!.Value, 3);
    }

    [Fact]
    public void Multi_stop_itinerary_builds_intermediate_stop_approach_once_and_shares_tiles_between_legs()
    {
        // Two diagonal ~7.8 km legs (0.05° × 0.05° each): each leg's single fine
        // grid exceeds SingleGridCells (1,500,000), so RoutePlanner uses the
        // two-level Approach + coarse grid path for both legs.
        GeoPosition a = new(0.0, 0.0);
        GeoPosition b = new(0.05, 0.05);
        GeoPosition c = new(0.10, 0.0);

        // First disable the tile cache (maxBytes = 0) to isolate Win A: verify
        // stop B's 5 m approach is built once on A -> B -> C, matching the
        // exact 5 m tile count near B on the single-leg route A -> B.
        var oneLegMask = new CountingWaterMask(_ => WaterMaskClass.Water);
        var oneLegSources = new RouteCheckSources { WaterMask = oneLegMask, Depth = new CountingDepthSource((_, _) => 10f) };
        oneLegSources.SetTileCache(new NavigabilityTileCache(maxBytes: 0));
        var oneLegPlan = RoutePlanner.Plan(
            oneLegSources,
            new RoutePlanRequest([a, b], 2) { CellMeters = 50 },
            TestContext.Current.CancellationToken);
        Assert.NotNull(oneLegPlan.Plan);

        var uncachedMask = new CountingWaterMask(_ => WaterMaskClass.Water);
        var uncachedDepth = new CountingDepthSource((_, _) => 10f);
        var uncachedSources = new RouteCheckSources { WaterMask = uncachedMask, Depth = uncachedDepth };
        uncachedSources.SetTileCache(new NavigabilityTileCache(maxBytes: 0));

        var uncachedPlan = RoutePlanner.Plan(
            uncachedSources,
            new RoutePlanRequest([a, b, c], 2) { CellMeters = 50 },
            TestContext.Current.CancellationToken);
        Assert.NotNull(uncachedPlan.Plan);
        Assert.Equal(2, uncachedPlan.Plan!.Legs.Count);

        // Stop B is an endpoint of both legs (A->B and B->C), yet its 5 m
        // approach is built and flooded only once — identical 5 m tile count
        // near B as the single-leg route A->B.
        var fineTilesNearBOneLeg = oneLegMask.FineTileCallsNear(b, maxDistanceMeters: 1_500);
        var fineTilesNearBTwoLegs = uncachedMask.FineTileCallsNear(b, maxDistanceMeters: 1_500);
        Assert.True(fineTilesNearBOneLeg > 0);
        Assert.Equal(fineTilesNearBOneLeg, fineTilesNearBTwoLegs);

        // Now run with the tile cache enabled on the same 3-stop itinerary:
        // stop snaps warm the 5 m tiles for approaches AND legs share overlapping
        // coarse tiles, so total mask calls are strictly lower than uncached.
        var cachedMask = new CountingWaterMask(_ => WaterMaskClass.Water);
        var cachedDepth = new CountingDepthSource((_, _) => 10f);
        var cachedSources = new RouteCheckSources { WaterMask = cachedMask, Depth = cachedDepth };

        var cachedPlan = RoutePlanner.Plan(
            cachedSources,
            new RoutePlanRequest([a, b, c], 2) { CellMeters = 50 },
            TestContext.Current.CancellationToken);
        Assert.NotNull(cachedPlan.Plan);
        Assert.Equal(2, cachedPlan.Plan!.Legs.Count);
        Assert.True(cachedMask.GridCalls < uncachedMask.GridCalls, $"Expected cached calls ({cachedMask.GridCalls}) < uncached ({uncachedMask.GridCalls}).");

        // Planning the reverse leg C -> B -> A hits the exact same cached tiles.
        var callsBeforeReverse = cachedMask.GridCalls;
        var reversePlan = RoutePlanner.Plan(
            cachedSources,
            new RoutePlanRequest([c, b, a], 2) { CellMeters = 50 },
            TestContext.Current.CancellationToken);
        Assert.NotNull(reversePlan.Plan);
        Assert.Equal(callsBeforeReverse, cachedMask.GridCalls);
    }

    [Fact]
    public void Cached_results_match_uncached_results_including_antimeridian_boxes()
    {
        // Antimeridian-crossing box in the southern hemisphere: land east of
        // +179.99° / west of -179.99° north of -9.995°, shoal south of -10.005°,
        // plus a wreck on the -179.98° side.
        WaterMaskClass MaskFn(GeoPosition p) =>
            p.Latitude > -9.995 && (p.Longitude > 179.99 || p.Longitude < -179.99)
                ? WaterMaskClass.Land
                : WaterMaskClass.Water;

        float DepthFn(double lat, double lon) =>
            MaskFn(new GeoPosition(lat, lon)) == WaterMaskClass.Land ? float.NaN : lat < -10.005 ? 2f : 12f;

        var cell = new TestChartCell("101ANTI", new CellRank(12000));
        var wreck = new RouteChartFeature(RouteChartFeatureKind.Danger, cell, "w1", "Wreck", [], [])
        {
            Points = [new GeoPosition(-10.0, -179.98)],
            DepthMeters = 1.0,
        };
        var charts = new CountingChartSource([cell], [wreck]);
        var sources = new RouteCheckSources
        {
            WaterMask = new CountingWaterMask(MaskFn),
            Depth = new CountingDepthSource(DepthFn),
            Charts = charts,
        };

        var box = new BoundingBox(-10.015, 179.97, -9.985, -179.97);
        var request = new NavigabilityGridRequest(box, 50, MinimumDepthMeters: 5);
        var tiled = NavigabilityGrid.BuildTiled(sources, request, TestContext.Current.CancellationToken);
        var exact = NavigabilityGrid.Build(sources, request, TestContext.Current.CancellationToken);

        // Both sides of the antimeridian map to valid cells and agree on class and depth.
        GeoPosition[] probes =
        [
            new(-10.0, 179.98),    // deep water, west of 180°
            new(-10.0, -179.975),  // deep water, east of 180°
            new(-9.99, 179.995),   // land, west of 180°
            new(-9.99, -179.995),  // land, east of 180°
            new(-10.01, 179.985),  // shoal, west of 180°
            new(-10.01, -179.985), // shoal, east of 180°
            new(-10.0, -179.98),   // wreck, east of 180°
        ];
        foreach (var probe in probes)
        {
            var tiledCell = tiled.CellAt(probe);
            var exactCell = exact.CellAt(probe);
            Assert.NotNull(tiledCell);
            Assert.NotNull(exactCell);
            Assert.Equal(
                exact.ClassAt(exactCell!.Value.Row, exactCell.Value.Column),
                tiled.ClassAt(tiledCell!.Value.Row, tiledCell.Value.Column));
        }

        Assert.Equal(["101ANTI"], tiled.HazardDatasets);

        // A route crossing the antimeridian succeeds and produces the same plan cached vs uncached.
        var routeReq = new RoutePlanRequest([new(-10.0, 179.985), new(-10.0, -179.975)], 5) { CellMeters = 50 };
        var cachedRoute = RoutePlanner.Plan(sources, routeReq, TestContext.Current.CancellationToken);
        Assert.NotNull(cachedRoute.Plan);

        var uncachedSources = new RouteCheckSources
        {
            WaterMask = new CountingWaterMask(MaskFn),
            Depth = new CountingDepthSource(DepthFn),
            Charts = new CountingChartSource([cell], [wreck]),
        };
        uncachedSources.SetTileCache(new NavigabilityTileCache(maxBytes: 0));
        var uncachedRoute = RoutePlanner.Plan(uncachedSources, routeReq, TestContext.Current.CancellationToken);
        Assert.NotNull(uncachedRoute.Plan);
        Assert.Equal(uncachedRoute.Plan!.Waypoints, cachedRoute.Plan!.Waypoints);
        Assert.Equal(uncachedRoute.Plan.DistanceMeters, cachedRoute.Plan.DistanceMeters);
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(5, 5)]
    [InlineData(6, 10)]
    [InlineData(10, 10)]
    [InlineData(11, 20)]
    [InlineData(20, 20)]
    [InlineData(23, 40)]
    [InlineData(40, 40)]
    [InlineData(65, 80)]
    [InlineData(120, 160)]
    public void Adaptive_cell_sizes_snap_up_to_canonical_tiers(double rawMeters, double expectedTier) =>
        Assert.Equal(expectedTier, RoutePlanner.SnapToCanonicalCellMeters(rawMeters));

    [Fact]
    public void Consecutive_legs_of_different_lengths_snap_to_a_shared_canonical_tier()
    {
        // Two diagonal legs of different lengths (0.05° × 0.05° and 0.06° × 0.07°)
        // whose adaptive cell sizes (with a tight MaxCellsPerLeg) both fall in
        // (20, 40] -> both snap to 40 m and share cached 40 m tiles.
        var mask = new CountingWaterMask(_ => WaterMaskClass.Water);
        var depth = new CountingDepthSource((_, _) => 10f);
        var sources = new RouteCheckSources { WaterMask = mask, Depth = depth };
        var request = new RoutePlanRequest(
            [new(0.0, 0.0), new(0.05, 0.05), new(0.11, 0.12)],
            2)
        {
            MaxCellsPerLeg = 150_000,
        };

        var result = RoutePlanner.Plan(sources, request, TestContext.Current.CancellationToken);
        Assert.NotNull(result.Plan);
        Assert.Equal(2, result.Plan!.Legs.Count);
        Assert.Equal(40, result.Plan.Legs[0].CellMeters);
        Assert.Equal(40, result.Plan.Legs[1].CellMeters);
    }

    [Fact]
    public void Lru_eviction_bounds_memory_and_keeps_recently_used_tiles()
    {
        var singleTileBytes = new NavigabilityTileCache.BaseTile(
            new byte[NavigabilityTileCache.TileCells],
            new float[NavigabilityTileCache.TileCells]).EstimatedBytes;

        // Budget allows exactly 2 base tiles.
        var cache = new NavigabilityTileCache(maxBytes: singleTileBytes * 2);
        var mask = new CountingWaterMask(_ => WaterMaskClass.Water);
        var depth = new CountingDepthSource((_, _) => 10f);
        var sources = new RouteCheckSources { WaterMask = mask, Depth = depth };
        sources.SetTileCache(cache);

        // Three disjoint 1-tile regions at 20 m (tile width ~0.023°).
        var boxA = new BoundingBox(0.001, 0.001, 0.002, 0.002);
        var boxB = new BoundingBox(0.001, 0.101, 0.002, 0.102);
        var boxC = new BoundingBox(0.001, 0.201, 0.002, 0.202);

        NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(boxA, 20, 2), TestContext.Current.CancellationToken);
        NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(boxB, 20, 2), TestContext.Current.CancellationToken);
        Assert.Equal(2, cache.BaseTileCount);
        Assert.True(cache.TotalBytes <= cache.MaxBytes);

        // Touch A so B becomes the least-recently-used tile.
        var callsBeforeTouch = mask.GridCalls;
        NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(boxA, 20, 2), TestContext.Current.CancellationToken);
        Assert.Equal(callsBeforeTouch, mask.GridCalls);

        // Loading C must evict B (oldest), keeping A and C within budget.
        NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(boxC, 20, 2), TestContext.Current.CancellationToken);
        Assert.Equal(2, cache.BaseTileCount);
        Assert.True(cache.TotalBytes <= cache.MaxBytes);

        // A is still cached (0 extra calls); B was evicted (> 0 extra calls).
        var callsBeforeA = mask.GridCalls;
        NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(boxA, 20, 2), TestContext.Current.CancellationToken);
        Assert.Equal(callsBeforeA, mask.GridCalls);

        var callsBeforeB = mask.GridCalls;
        NavigabilityGrid.BuildTiled(sources, new NavigabilityGridRequest(boxB, 20, 2), TestContext.Current.CancellationToken);
        Assert.True(mask.GridCalls > callsBeforeB);
        Assert.True(cache.TotalBytes <= cache.MaxBytes);
    }

    [Fact]
    public async Task Concurrent_builds_deduplicate_same_tile_and_stay_within_lru_budget()
    {
        // Part 1: single-flight deduplication across 16 concurrent threads on the same box.
        var singleFlightMask = new CountingWaterMask(_ => WaterMaskClass.Water, delayMs: 15);
        var singleFlightDepth = new CountingDepthSource((_, _) => 10f);
        var singleFlightSources = new RouteCheckSources { WaterMask = singleFlightMask, Depth = singleFlightDepth };
        var sharedBox = new BoundingBox(0.001, 0.001, 0.002, 0.002);

        using var gate = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(0, 16)
            .Select(_ => Task.Run(
                () =>
                {
                    gate.Wait(TestContext.Current.CancellationToken);
                    return NavigabilityGrid.BuildTiled(
                        singleFlightSources,
                        new NavigabilityGridRequest(sharedBox, 20, 2),
                        TestContext.Current.CancellationToken);
                },
                TestContext.Current.CancellationToken))
            .ToArray();
        gate.Set();
        var grids = await Task.WhenAll(tasks);

        Assert.All(grids, g => Assert.Equal(NavigabilityCellClass.Navigable, g.ClassAt(0, 0)));
        Assert.Equal(1, singleFlightSources.TileCache.BaseTileCount);
        Assert.Equal(1, singleFlightMask.GridCalls);

        // Part 2: concurrent builds + LRU evictions under a tight budget (3 tiles).
        var tileBytes = new NavigabilityTileCache.BaseTile(
            new byte[NavigabilityTileCache.TileCells],
            new float[NavigabilityTileCache.TileCells]).EstimatedBytes;
        var tightCache = new NavigabilityTileCache(maxBytes: tileBytes * 3);
        var stressSources = new RouteCheckSources
        {
            WaterMask = new CountingWaterMask(_ => WaterMaskClass.Water),
            Depth = new CountingDepthSource((_, _) => 10f),
        };
        stressSources.SetTileCache(tightCache);

        var stressTasks = Enumerable.Range(0, 16)
            .Select(worker => Task.Run(
                () =>
                {
                    for (var step = 0; step < 12; step++)
                    {
                        var offset = ((worker + step) % 8) * 0.1;
                        var box = new BoundingBox(0.001, 0.001 + offset, 0.002, 0.002 + offset);
                        var grid = NavigabilityGrid.BuildTiled(
                            stressSources,
                            new NavigabilityGridRequest(box, 20, 2),
                            TestContext.Current.CancellationToken);
                        Assert.Equal(NavigabilityCellClass.Navigable, grid.ClassAt(0, 0));
                    }
                },
                TestContext.Current.CancellationToken))
            .ToArray();
        await Task.WhenAll(stressTasks);

        Assert.True(tightCache.TotalBytes <= tightCache.MaxBytes);
        Assert.True(tightCache.BaseTileCount <= 3);
    }

    [Fact]
    public void Parallel_multi_stop_itinerary_matches_single_leg_plans_with_directed_lanes_and_alternatives()
    {
        // Four stops forming three ~7.8 km legs (each exceeding SingleGridCells at 5 m
        // so both parallel approach prebuilding and parallel coarse leg planning run),
        // with an island on each leg to produce distinct alternatives and a directed
        // traffic lane spanning leg 1.
        GeoPosition s0 = new(0.00, 0.00);
        GeoPosition s1 = new(0.05, 0.05);
        GeoPosition s2 = new(0.00, 0.10);
        GeoPosition s3 = new(0.05, 0.15);

        static bool InIsland(GeoPosition p, double lat, double lon) =>
            Math.Abs(p.Latitude - lat) < 0.005 && Math.Abs(p.Longitude - lon) < 0.005;

        WaterMaskClass MaskFn(GeoPosition p) =>
            InIsland(p, 0.025, 0.025) || InIsland(p, 0.025, 0.075) || InIsland(p, 0.025, 0.125)
                ? WaterMaskClass.Land
                : WaterMaskClass.Water;

        float DepthFn(double lat, double lon) =>
            MaskFn(new GeoPosition(lat, lon)) == WaterMaskClass.Land ? float.NaN : 12f;

        var directedLane = new RouteDirectedLane(
            new SurfacePart(
                [
                    new GeoPosition(0.015, 0.060),
                    new GeoPosition(0.035, 0.060),
                    new GeoPosition(0.035, 0.090),
                    new GeoPosition(0.015, 0.090),
                    new GeoPosition(0.015, 0.060),
                ],
                []),
            135);

        // First verify deterministic match against single-leg planning (including alternatives and directed lanes).
        var multiSources = new RouteCheckSources
        {
            WaterMask = new CountingWaterMask(MaskFn),
            Depth = new CountingDepthSource(DepthFn),
        };
        var multiRequest = new RoutePlanRequest([s0, s1, s2, s3], 2)
        {
            CellMeters = 50,
            DirectedLanes = [directedLane],
            Alternatives = 3,
        };
        var multi = RoutePlanner.Plan(multiSources, multiRequest, TestContext.Current.CancellationToken);
        Assert.NotNull(multi.Plan);
        Assert.Equal(3, multi.Plan!.Legs.Count);
        Assert.Equal(2, multi.Alternatives.Count);

        GeoPosition[] stops = [s0, s1, s2, s3];
        for (var i = 0; i < 3; i++)
        {
            var singleSources = new RouteCheckSources
            {
                WaterMask = new CountingWaterMask(MaskFn),
                Depth = new CountingDepthSource(DepthFn),
            };
            var single = RoutePlanner.Plan(
                singleSources,
                new RoutePlanRequest([stops[i], stops[i + 1]], 2)
                {
                    CellMeters = 50,
                    DirectedLanes = [directedLane],
                    Alternatives = 3,
                },
                TestContext.Current.CancellationToken);
            Assert.NotNull(single.Plan);
            Assert.Equal(single.Plan!.Legs[0].Points, multi.Plan.Legs[i].Points);
            Assert.Equal(single.Plan.Legs[0].DistanceMeters, multi.Plan.Legs[i].DistanceMeters);
        }

        // Repeating the parallel multi-stop plan reuses every cached tile with zero extra rasterization.
        var multiMask = (CountingWaterMask)multiSources.WaterMask!;
        var callsAfterFirst = multiMask.GridCalls;
        var repeat = RoutePlanner.Plan(multiSources, multiRequest, TestContext.Current.CancellationToken);
        Assert.NotNull(repeat.Plan);
        Assert.Equal(multi.Plan.Waypoints, repeat.Plan!.Waypoints);
        Assert.Equal(multi.Alternatives.Select(a => a.Waypoints), repeat.Alternatives.Select(a => a.Waypoints));
        Assert.Equal(callsAfterFirst, multiMask.GridCalls);

        // Without directed lanes and with tile caching disabled, each intermediate stop's
        // 5 m approach is still built strictly once across concurrent leg threads.
        var uncachedMask = new CountingWaterMask(MaskFn);
        var uncachedSources = new RouteCheckSources
        {
            WaterMask = uncachedMask,
            Depth = new CountingDepthSource(DepthFn),
        };
        uncachedSources.SetTileCache(new NavigabilityTileCache(maxBytes: 0));
        var uncached = RoutePlanner.Plan(
            uncachedSources,
            new RoutePlanRequest([s0, s1, s2, s3], 2) { CellMeters = 50 },
            TestContext.Current.CancellationToken);
        Assert.NotNull(uncached.Plan);

        var singleLegMask = new CountingWaterMask(MaskFn);
        var singleLegSources = new RouteCheckSources
        {
            WaterMask = singleLegMask,
            Depth = new CountingDepthSource(DepthFn),
        };
        singleLegSources.SetTileCache(new NavigabilityTileCache(maxBytes: 0));
        var singleLeg = RoutePlanner.Plan(
            singleLegSources,
            new RoutePlanRequest([s0, s1], 2) { CellMeters = 50 },
            TestContext.Current.CancellationToken);
        Assert.NotNull(singleLeg.Plan);
        Assert.Equal(
            singleLegMask.FineTileCallsNear(s1, maxDistanceMeters: 1_500),
            uncachedMask.FineTileCallsNear(s1, maxDistanceMeters: 1_500));
    }

    [Fact]
    public void Parallel_multi_leg_failure_deterministically_reports_earliest_failing_leg()
    {
        // Four legs spread along longitude:
        // - Leg 0 (0.00 -> 0.01): open water (passes)
        // - Leg 1 (0.01 -> 0.02): blocked by a full north-south land wall around lon 0.015,
        //   artificially slowed so leg 3 finishes failing first
        // - Leg 2 (0.02 -> 0.03): open water (passes or cancelled)
        // - Leg 3 (0.03 -> 0.04): blocked by a full north-south shoal bar around lon 0.035 (fails fast)
        GeoPosition[] stops =
        [
            new(0.005, 0.002),
            new(0.005, 0.012),
            new(0.005, 0.022),
            new(0.005, 0.032),
            new(0.005, 0.042),
        ];

        WaterMaskClass MaskFn(GeoPosition p) =>
            Math.Abs(p.Longitude - 0.017) < 0.001 ? WaterMaskClass.Land : WaterMaskClass.Water;

        float DepthFn(double lat, double lon) =>
            Math.Abs(lon - 0.017) < 0.001
                ? float.NaN
                : Math.Abs(lon - 0.037) < 0.001
                    ? 0.5f
                    : 10f;

        for (var run = 0; run < 3; run++)
        {
            var mask = new DelayedZoneWaterMask(
                MaskFn,
                delayPredicate: grid =>
                {
                    var midLon = grid.West + (grid.Columns * 0.5 * grid.LongitudeStep);
                    return midLon is > 0.010 and < 0.024;
                },
                delayMs: 35);
            var sources = new RouteCheckSources
            {
                WaterMask = mask,
                Depth = new CountingDepthSource(DepthFn),
            };
            sources.SetTileCache(new NavigabilityTileCache(maxBytes: 0));

            var result = RoutePlanner.Plan(
                sources,
                new RoutePlanRequest(stops, MinimumDepthMeters: 5) { CellMeters = 40 },
                TestContext.Current.CancellationToken);

            Assert.Null(result.Plan);
            Assert.NotNull(result.Failure);
            Assert.Equal("no_navigable_way", result.Failure!.Reason);
            Assert.Equal(1, result.Failure.LegIndex);
            Assert.NotNull(result.Failure.Blockage);
            Assert.Equal("land_barrier", result.Failure.Blockage!.Kind);
        }
    }

    [Fact]
    public void Parallel_multi_leg_planning_propagates_cancellation()
    {
        GeoPosition[] stops =
        [
            new(0.00, 0.00),
            new(0.05, 0.05),
            new(0.00, 0.10),
            new(0.05, 0.15),
        ];

        var sources = new RouteCheckSources
        {
            WaterMask = new CountingWaterMask(_ => WaterMaskClass.Water),
            Depth = new CountingDepthSource((_, _) => 10f),
        };

        using var preCancelled = new CancellationTokenSource();
        preCancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            RoutePlanner.Plan(sources, new RoutePlanRequest(stops, 2) { CellMeters = 50 }, preCancelled.Token));

        using var midFlight = new CancellationTokenSource();
        var cancelMask = new CancellingWaterMask(midFlight, cancelAfterCalls: 2);
        var cancelSources = new RouteCheckSources
        {
            WaterMask = cancelMask,
            Depth = new CountingDepthSource((_, _) => 10f),
        };
        cancelSources.SetTileCache(new NavigabilityTileCache(maxBytes: 0));
        Assert.ThrowsAny<OperationCanceledException>(() =>
            RoutePlanner.Plan(cancelSources, new RoutePlanRequest(stops, 2) { CellMeters = 50 }, midFlight.Token));
    }

    private sealed class DelayedZoneWaterMask(
        Func<GeoPosition, WaterMaskClass> classify,
        Func<WaterMaskGrid, bool> delayPredicate,
        int delayMs) : IWaterMask
    {
        public WaterMaskClass Classify(GeoPosition position) => classify(position);

        public void Classify(WaterMaskGrid grid, Span<WaterMaskClass> result)
        {
            if (delayPredicate(grid))
            {
                Thread.Sleep(delayMs);
            }

            for (var row = 0; row < grid.Rows; row++)
            {
                var lat = grid.South + (row * grid.LatitudeStep);
                for (var col = 0; col < grid.Columns; col++)
                {
                    var lon = (((grid.West + (col * grid.LongitudeStep)) + 540) % 360) - 180;
                    result[(row * grid.Columns) + col] = classify(new GeoPosition(lat, lon));
                }
            }
        }
    }

    private sealed class CancellingWaterMask(CancellationTokenSource cts, int cancelAfterCalls) : IWaterMask
    {
        private int _calls;

        public WaterMaskClass Classify(GeoPosition position) => WaterMaskClass.Water;

        public void Classify(WaterMaskGrid grid, Span<WaterMaskClass> result)
        {
            if (Interlocked.Increment(ref _calls) >= cancelAfterCalls)
            {
                cts.Cancel();
            }

            result.Fill(WaterMaskClass.Water);
        }
    }

    private sealed class CountingWaterMask(Func<GeoPosition, WaterMaskClass> classify, int delayMs = 0) : IWaterMask
    {
        private int _gridCalls;
        private readonly ConcurrentBag<WaterMaskGrid> _grids = [];

        public int GridCalls => Volatile.Read(ref _gridCalls);

        public WaterMaskClass Classify(GeoPosition position) => classify(position);

        public void Classify(WaterMaskGrid grid, Span<WaterMaskClass> result)
        {
            if (delayMs > 0)
            {
                Thread.Sleep(delayMs);
            }

            Interlocked.Increment(ref _gridCalls);
            _grids.Add(grid);
            for (var row = 0; row < grid.Rows; row++)
            {
                var lat = grid.South + (row * grid.LatitudeStep);
                for (var col = 0; col < grid.Columns; col++)
                {
                    var lon = (((grid.West + (col * grid.LongitudeStep)) + 540) % 360) - 180;
                    result[(row * grid.Columns) + col] = classify(new GeoPosition(lat, lon));
                }
            }
        }

        public int FineTileCallsNear(GeoPosition target, double maxDistanceMeters)
        {
            var fineStep = 6.0 / PassageGeodesy.MetersPerDegreeLatitude;
            var count = 0;
            foreach (var grid in _grids)
            {
                if (grid.LatitudeStep > fineStep)
                {
                    continue;
                }

                var mid = grid.PositionAt(grid.Rows / 2, grid.Columns / 2);
                if (PassageGeodesy.GreatCircleDistanceMeters(target, mid) <= maxDistanceMeters)
                {
                    count++;
                }
            }

            return count;
        }
    }

    private sealed class CountingDepthSource(Func<double, double, float> depthAt) : IChartedDepthSource
    {
        private int _gridCalls;

        public int GridCalls => Volatile.Read(ref _gridCalls);

        public double? FinestGridSpacingMeters(BoundingBox extent) => null;

        public ChartedDepth? Sample(GeoPosition position)
        {
            var d = depthAt(position.Latitude, position.Longitude);
            return float.IsNaN(d) ? null : new ChartedDepth(d, ChartedDepthKind.DepthArea);
        }

        public ChartedDepth? SampleBathymetry(GeoPosition position) => null;

        public void Sample(WaterMaskGrid grid, Span<float> depthMeters)
        {
            Interlocked.Increment(ref _gridCalls);
            for (var row = 0; row < grid.Rows; row++)
            {
                var lat = grid.South + (row * grid.LatitudeStep);
                for (var col = 0; col < grid.Columns; col++)
                {
                    var lon = (((grid.West + (col * grid.LongitudeStep)) + 540) % 360) - 180;
                    depthMeters[(row * grid.Columns) + col] = depthAt(lat, lon);
                }
            }
        }
    }

    private sealed class CountingChartSource(IReadOnlyList<RouteChartCell> cells, IReadOnlyList<RouteChartFeature> features) : IRouteChartSource
    {
        private int _corridorCalls;
        private RouteChartQuery? _lastQuery;

        public int CorridorCalls => Volatile.Read(ref _corridorCalls);

        public RouteChartQuery? LastQuery => Volatile.Read(ref _lastQuery);

        public IReadOnlyList<RouteChartCell> CellsNear(BoundingBox extent) => cells;

        public IReadOnlyList<RouteChartFeature> FeaturesInCorridor(IReadOnlyList<GeoPosition> corridor, BoundingBox extent, RouteChartQuery query)
        {
            Volatile.Write(ref _lastQuery, query);
            Interlocked.Increment(ref _corridorCalls);
            return features;
        }
    }

    private sealed class TestChartCell(string id, CellRank rank) : RouteChartCell(id)
    {
        public override CellRank? Rank => rank;

        public override bool Covers(GeoPosition position) => true;
    }
}
