using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Navigation.Tests;

/// <summary>The navigability grid (#1558) over fake masks and depths.</summary>
public sealed class NavigabilityGridTests
{
    // About 1.1 km square near the equator, in 100 m cells (11 x 11).
    private static readonly BoundingBox Box = new(0, 0, 0.01, 0.01);

    [Fact]
    public void Cells_take_the_mask_and_the_least_depth_at_the_centre_and_corners()
    {
        // Land west of 0.002°; 10 m everywhere else except a 3 m shoal east of 0.008°.
        var grid = Build(
            mask: p => p.Longitude < 0.002 ? WaterMaskClass.Land : WaterMaskClass.Water,
            depth: (lat, lon) => lon > 0.008 ? 3 : 10,
            minimumDepth: 5);

        Assert.Equal(NavigabilityCellClass.Land, grid.ClassAt(5, 0));
        Assert.Equal(NavigabilityCellClass.Navigable, grid.ClassAt(5, 5));
        Assert.Equal(NavigabilityCellClass.Shoal, grid.ClassAt(5, grid.Columns - 1));
        Assert.Equal(10, grid.LeastDepthAt(5, 5));

        // The cell whose east corners are past the shoal line takes the 3 m.
        var edge = Enumerable.Range(0, grid.Columns).First(c => grid.ClassAt(5, c) == NavigabilityCellClass.Shoal);
        Assert.True(grid.CenterOf(new NavigabilityCell(5, edge)).Longitude < 0.008 + (0.0009 / 2));
        Assert.Equal(3, grid.LeastDepthAt(5, edge));
    }

    [Fact]
    public void Water_with_no_depth_and_uncharted_cells_are_not_navigable()
    {
        var grid = Build(
            mask: p => p.Latitude > 0.008 ? WaterMaskClass.Uncharted : WaterMaskClass.Water,
            depth: (lat, lon) => lon > 0.005 ? null : 20,
            minimumDepth: 2);

        Assert.Equal(NavigabilityCellClass.Uncharted, grid.ClassAt(grid.Rows - 1, 0));
        Assert.Equal(NavigabilityCellClass.NoDepth, grid.ClassAt(0, grid.Columns - 1));
        Assert.Equal(NavigabilityCellClass.Navigable, grid.ClassAt(0, 0));
    }

    [Fact]
    public void A_wall_separates_two_basins_until_a_gap_joins_them()
    {
        // 2.2 km square; a land wall along 0.01° with, in the second grid, a
        // 200 m gap in the middle.
        var box = new BoundingBox(0, 0, 0.02, 0.02);
        var walled = Build(mask: Wall(gap: false), depth: (_, _) => 10, minimumDepth: 2, box);
        var gapped = Build(mask: Wall(gap: true), depth: (_, _) => 10, minimumDepth: 2, box);
        GeoPosition west = new(0.004, 0.005), east = new(0.004, 0.015);

        var blocked = walled.Connect(west, east);
        Assert.False(blocked.Connected);
        Assert.Equal("no_navigable_way", blocked.Reason);
        Assert.Equal(2, walled.ComponentSizes.Count);

        var open = gapped.Connect(west, east);
        Assert.True(open.Connected);
        Assert.Single(gapped.ComponentSizes);

        // The narrowest place is in the gap, not beside the wall on the way to it.
        var narrowest = gapped.CenterOf(open.Narrowest!.Value);
        Assert.InRange(narrowest.Longitude, 0.009, 0.011);
        Assert.InRange(narrowest.Latitude, 0.009, 0.011);
        Assert.InRange(open.NarrowestClearanceMeters!.Value, 50, 250);
    }

    [Fact]
    public void Connect_says_why_an_end_is_not_navigable()
    {
        var grid = Build(mask: p => p.Longitude < 0.002 ? WaterMaskClass.Land : WaterMaskClass.Water, depth: (_, _) => 10, minimumDepth: 2);

        Assert.Equal("from_not_navigable", grid.Connect(new(0.005, 0.001), new(0.005, 0.009)).Reason);
        Assert.Equal("to_not_navigable", grid.Connect(new(0.005, 0.009), new(0.005, 0.001)).Reason);
        Assert.Equal("from_off_grid", grid.Connect(new(1, 1), new(0.005, 0.009)).Reason);
    }

    [Fact]
    public void Clearance_grows_away_from_land()
    {
        var grid = Build(mask: p => p.Longitude < 0.002 ? WaterMaskClass.Land : WaterMaskClass.Water, depth: (_, _) => 10, minimumDepth: 2);

        var firstWater = Enumerable.Range(0, grid.Columns).First(c => grid.IsNavigable(5, c));
        Assert.Equal(0, grid.ClearanceMeters(5, firstWater - 1));
        Assert.True(grid.ClearanceMeters(5, firstWater + 3) > grid.ClearanceMeters(5, firstWater + 1));
    }

    [Fact]
    public void Dangers_mark_their_cells_unless_deeper_than_the_hazard_depth()
    {
        var cell = new FakeCell("101AA", new CellRank(12000));
        RouteChartFeature Danger(string id, double lat, double lon, double? depth) =>
            new(RouteChartFeatureKind.Danger, cell, id, "Wreck", [], []) { Points = [new GeoPosition(lat, lon)], DepthMeters = depth };
        var charts = new FakeCharts([cell], [Danger("1", 0.003, 0.003, 1.5), Danger("2", 0.007, 0.007, 30), Danger("3", 0.005, 0.005, null)]);

        var grid = NavigabilityGrid.Build(
            new RouteCheckSources { WaterMask = new FakeMask(_ => WaterMaskClass.Water), Depth = new FakeDepth((_, _) => FakeDepth.DepthArea(20)), Charts = charts },
            new NavigabilityGridRequest(Box, 100, 5),
            TestContext.Current.CancellationToken);

        Assert.Equal(NavigabilityCellClass.Hazard, Class(grid, 0.003, 0.003));
        Assert.Equal(NavigabilityCellClass.Navigable, Class(grid, 0.007, 0.007));
        Assert.Equal(NavigabilityCellClass.Hazard, Class(grid, 0.005, 0.005));
        Assert.Equal(["101AA"], grid.HazardDatasets);
    }

    [Fact]
    public void Structures_the_chart_check_flags_mark_their_cells_but_aids_and_bridges_do_not()
    {
        // #1560: a breakwater (SafetyContour) and a pile (NavHazard structure)
        // block their cells; a buoy (an aid) and a bridge (overhead) don't.
        var cell = new FakeCell("101AA", new CellRank(12000));
        RouteChartFeature Alerted(string id, string type, double lat, double lon, RouteFindingAlert alert) =>
            new(RouteChartFeatureKind.Alerted, cell, id, type, [], []) { Points = [new GeoPosition(lat, lon)], Alerts = [new RouteChartAlert(alert)] };
        var charts = new FakeCharts(
            [cell],
            [
                Alerted("1", "ShorelineConstruction", 0.002, 0.002, RouteFindingAlert.SafetyContour),
                Alerted("2", "Pile", 0.004, 0.004, RouteFindingAlert.NavHazard),
                Alerted("3", "LateralBuoy", 0.006, 0.006, RouteFindingAlert.NavHazard),
                Alerted("4", "Bridge", 0.008, 0.008, RouteFindingAlert.NavHazard),
            ]);

        var grid = NavigabilityGrid.Build(
            new RouteCheckSources { WaterMask = new FakeMask(_ => WaterMaskClass.Water), Depth = new FakeDepth((_, _) => FakeDepth.DepthArea(20)), Charts = charts },
            new NavigabilityGridRequest(Box, 100, 5),
            TestContext.Current.CancellationToken);

        Assert.Equal(NavigabilityCellClass.Hazard, Class(grid, 0.002, 0.002));
        Assert.Equal(NavigabilityCellClass.Hazard, Class(grid, 0.004, 0.004));
        Assert.Equal(NavigabilityCellClass.Navigable, Class(grid, 0.006, 0.006));
        Assert.Equal(NavigabilityCellClass.Navigable, Class(grid, 0.008, 0.008));
    }

    [Fact]
    public void A_danger_in_a_coarser_cell_does_not_count_where_a_finer_cell_charts()
    {
        var fine = new FakeCell("101FINE", new CellRank(12000));
        var coarse = new FakeCell("101COARSE", new CellRank(90000));
        var danger = new RouteChartFeature(RouteChartFeatureKind.Danger, coarse, "9", "Obstruction", [], []) { Points = [new GeoPosition(0.005, 0.005)], DepthMeters = 1 };

        var grid = NavigabilityGrid.Build(
            new RouteCheckSources { WaterMask = new FakeMask(_ => WaterMaskClass.Water), Depth = new FakeDepth((_, _) => FakeDepth.DepthArea(20)), Charts = new FakeCharts([fine, coarse], [danger]) },
            new NavigabilityGridRequest(Box, 100, 5),
            TestContext.Current.CancellationToken);

        Assert.Equal(NavigabilityCellClass.Navigable, Class(grid, 0.005, 0.005));
    }

    [Fact]
    public void Overhead_spans_at_or_below_safety_height_mark_their_cells_as_hazard()
    {
        var cell = new FakeCell("101AA", new CellRank(12000));
        RouteChartFeature Span(string id, double lat, double lon, double? clearance) =>
            new(RouteChartFeatureKind.Alerted, cell, id, "SpanFixed", [], [])
            {
                Points = [new GeoPosition(lat, lon)],
                VerticalClearanceMeters = clearance,
                Alerts = [new RouteChartAlert(RouteFindingAlert.NavHazard)],
            };
        var charts = new CountingCharts(new FakeCharts(
            [cell],
            [
                Span("low", 0.002, 0.002, 15),
                Span("equal", 0.004, 0.004, 20),
                Span("high", 0.006, 0.006, 25),
                Span("unknown", 0.008, 0.008, null),
            ]));
        var sources = new RouteCheckSources
        {
            WaterMask = new FakeMask(_ => WaterMaskClass.Water),
            Depth = new FakeDepth((_, _) => FakeDepth.DepthArea(20)),
            Charts = charts,
        };

        var withHeight = NavigabilityGrid.Build(
            sources,
            new NavigabilityGridRequest(Box, 100, 5, SafetyHeightMeters: 20),
            TestContext.Current.CancellationToken);

        Assert.Equal(20, charts.LastQuery?.SafetyHeightMeters);
        Assert.Equal(NavigabilityCellClass.Hazard, Class(withHeight, 0.002, 0.002));
        Assert.Equal(NavigabilityCellClass.Hazard, Class(withHeight, 0.004, 0.004));
        Assert.Equal(NavigabilityCellClass.Navigable, Class(withHeight, 0.006, 0.006));
        Assert.Equal(NavigabilityCellClass.Navigable, Class(withHeight, 0.008, 0.008));

        var withoutHeight = NavigabilityGrid.Build(
            sources,
            new NavigabilityGridRequest(Box, 100, 5),
            TestContext.Current.CancellationToken);

        Assert.Null(charts.LastQuery?.SafetyHeightMeters);
        Assert.Equal(NavigabilityCellClass.Navigable, Class(withoutHeight, 0.002, 0.002));
        Assert.Equal(NavigabilityCellClass.Navigable, Class(withoutHeight, 0.004, 0.004));
        Assert.Equal(NavigabilityCellClass.Navigable, Class(withoutHeight, 0.006, 0.006));
        Assert.Equal(NavigabilityCellClass.Navigable, Class(withoutHeight, 0.008, 0.008));
    }

    [Fact]
    public void A_low_span_in_a_coarser_cell_does_not_count_where_a_finer_cell_charts()
    {
        var fine = new FakeCell("101FINE", new CellRank(12000));
        var coarse = new FakeCell("101COARSE", new CellRank(90000));
        var lowSpan = new RouteChartFeature(RouteChartFeatureKind.Alerted, coarse, "9", "SpanFixed", [], [])
        {
            Points = [new GeoPosition(0.005, 0.005)],
            VerticalClearanceMeters = 10,
            Alerts = [new RouteChartAlert(RouteFindingAlert.NavHazard)],
        };

        var grid = NavigabilityGrid.Build(
            new RouteCheckSources { WaterMask = new FakeMask(_ => WaterMaskClass.Water), Depth = new FakeDepth((_, _) => FakeDepth.DepthArea(20)), Charts = new FakeCharts([fine, coarse], [lowSpan]) },
            new NavigabilityGridRequest(Box, 100, 5, SafetyHeightMeters: 20),
            TestContext.Current.CancellationToken);

        Assert.Equal(NavigabilityCellClass.Navigable, Class(grid, 0.005, 0.005));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-5.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Non_positive_or_non_finite_safety_height_is_refused(double safetyHeight) =>
        Assert.Throws<ArgumentException>(() => NavigabilityGrid.Build(
            RouteCheckSources.Empty,
            new NavigabilityGridRequest(Box, 100, 5, SafetyHeightMeters: safetyHeight),
            TestContext.Current.CancellationToken));

    [Fact]
    public void The_cell_cap_rejects_big_grids_and_suggests_a_size_that_fits()
    {
        var request = new NavigabilityGridRequest(new BoundingBox(48, -124, 49, -122), 10, 2);
        Assert.True(request.CellCount() > NavigabilityGridRequest.MaxCells);
        Assert.Throws<ArgumentException>(() => NavigabilityGrid.Build(RouteCheckSources.Empty, request, TestContext.Current.CancellationToken));

        var fits = request.CellMetersFor(NavigabilityGridRequest.MaxCells);
        Assert.True((request with { CellMeters = fits }).CellCount() <= NavigabilityGridRequest.MaxCells);
        Assert.True((request with { CellMeters = fits * 0.9 }).CellCount() > NavigabilityGridRequest.MaxCells);
    }

    [Fact]
    public void Cells_are_found_by_position()
    {
        var grid = Build(mask: _ => WaterMaskClass.Water, depth: (_, _) => 10, minimumDepth: 2);
        var cell = new NavigabilityCell(3, 7);

        Assert.Equal(cell, grid.CellAt(grid.CenterOf(cell)));
        Assert.Null(grid.CellAt(new GeoPosition(-0.01, 0.005)));
    }

    [Fact]
    public void Positive_water_level_opens_a_tidal_bar_and_negative_tide_closes_marginal_water()
    {
        // West and east are 10 m deep; middle bar (0.004..0.006°) is 1.5 m charted.
        var barSources = new RouteCheckSources
        {
            WaterMask = new FakeMask(_ => WaterMaskClass.Water),
            Depth = new FakeDepth((_, lon) => FakeDepth.DepthArea(lon is >= 0.004 and <= 0.006 ? 1.5 : 10.0, Fixture.Lat)),
        };

        var atDatum = NavigabilityGrid.Build(barSources, new NavigabilityGridRequest(Box, 100, MinimumDepthMeters: 2.0), TestContext.Current.CancellationToken);
        Assert.Equal(NavigabilityCellClass.Shoal, Class(atDatum, 0.005, 0.005));
        Assert.Equal(1.5, atDatum.LeastDepthAt(atDatum.CellAt(new GeoPosition(0.005, 0.005))!.Value.Row, atDatum.CellAt(new GeoPosition(0.005, 0.005))!.Value.Column));

        // +1.0 m tide opens the 1.5 m bar to 2.5 m (>= 2.0 m).
        var highTide = new WaterLevelSnapshot(FakeWater.Constant(1.0, Fixture.Lat), Fixture.Departure.UtcDateTime);
        var opened = NavigabilityGrid.Build(barSources, new NavigabilityGridRequest(Box, 100, MinimumDepthMeters: 2.0, WaterLevel: highTide), TestContext.Current.CancellationToken);
        var barCell = opened.CellAt(new GeoPosition(0.005, 0.005))!.Value;
        Assert.Equal(NavigabilityCellClass.Navigable, opened.ClassAt(barCell.Row, barCell.Column));
        Assert.Equal(2.5, opened.LeastDepthAt(barCell.Row, barCell.Column)!.Value, 3);
        Assert.True(opened.Connect(new(0.005, 0.001), new(0.005, 0.009)).Connected);

        // Marginal 2.2 m channel passable at chart datum closes under a -0.5 m negative tide (1.7 m < 2.0 m).
        var marginalSources = new RouteCheckSources
        {
            WaterMask = new FakeMask(_ => WaterMaskClass.Water),
            Depth = new FakeDepth((_, _) => FakeDepth.DepthArea(2.2, Fixture.Lat)),
        };
        var marginalStatic = NavigabilityGrid.Build(marginalSources, new NavigabilityGridRequest(Box, 100, MinimumDepthMeters: 2.0), TestContext.Current.CancellationToken);
        Assert.Equal(NavigabilityCellClass.Navigable, Class(marginalStatic, 0.005, 0.005));

        var lowTide = new WaterLevelSnapshot(FakeWater.Constant(-0.5, Fixture.Lat), Fixture.Departure.UtcDateTime);
        var closed = NavigabilityGrid.Build(marginalSources, new NavigabilityGridRequest(Box, 100, MinimumDepthMeters: 2.0, WaterLevel: lowTide), TestContext.Current.CancellationToken);
        var midCell = closed.CellAt(new GeoPosition(0.005, 0.005))!.Value;
        Assert.Equal(NavigabilityCellClass.Shoal, closed.ClassAt(midCell.Row, midCell.Column));
        Assert.Equal(1.7, closed.LeastDepthAt(midCell.Row, midCell.Column)!.Value, 3);
    }

    [Fact]
    public void Mismatched_vertical_datum_and_missing_coverage_fall_back_conservatively_to_chart_datum()
    {
        // West half on LAT (23, matches water level), east half on MLLW (12, mismatches LAT water level).
        var sources = new RouteCheckSources
        {
            WaterMask = new FakeMask(_ => WaterMaskClass.Water),
            Depth = new FakeDepth((_, lon) => FakeDepth.DepthArea(1.5, lon < 0.005 ? Fixture.Lat : Fixture.Mllw)),
        };
        var highTideOnLat = new WaterLevelSnapshot(FakeWater.Constant(1.0, Fixture.Lat), Fixture.Departure.UtcDateTime);

        var grid = NavigabilityGrid.Build(sources, new NavigabilityGridRequest(Box, 100, MinimumDepthMeters: 2.0, WaterLevel: highTideOnLat), TestContext.Current.CancellationToken);

        // West side (LAT == LAT) opens to 2.5 m.
        var westCell = grid.CellAt(new GeoPosition(0.005, 0.002))!.Value;
        Assert.Equal(NavigabilityCellClass.Navigable, grid.ClassAt(westCell.Row, westCell.Column));
        Assert.Equal(2.5, grid.LeastDepthAt(westCell.Row, westCell.Column)!.Value, 3);

        // East side (MLLW != LAT) NEVER adds the mismatched tide — stays conservatively at 1.5 m (Shoal).
        var eastCell = grid.CellAt(new GeoPosition(0.005, 0.008))!.Value;
        Assert.Equal(NavigabilityCellClass.Shoal, grid.ClassAt(eastCell.Row, eastCell.Column));
        Assert.Equal(1.5, grid.LeastDepthAt(eastCell.Row, eastCell.Column)!.Value, 3);

        // Missing coverage (empty Locate) and NoData also fall back conservatively to chart datum.
        var noCoverage = new WaterLevelSnapshot(new FakeWater((_, _) => []), Fixture.Departure.UtcDateTime);
        var noCoverageGrid = NavigabilityGrid.Build(sources, new NavigabilityGridRequest(Box, 100, MinimumDepthMeters: 2.0, WaterLevel: noCoverage), TestContext.Current.CancellationToken);
        Assert.Equal(NavigabilityCellClass.Shoal, Class(noCoverageGrid, 0.005, 0.002));

        var noData = new WaterLevelSnapshot(
            new FakeWater((_, _) => [new FakeSeries(Fixture.Departure.UtcDateTime.AddHours(-1), Fixture.Departure.UtcDateTime.AddHours(1), _ => null, Fixture.Lat)]),
            Fixture.Departure.UtcDateTime);
        var noDataGrid = NavigabilityGrid.Build(sources, new NavigabilityGridRequest(Box, 100, MinimumDepthMeters: 2.0, WaterLevel: noData), TestContext.Current.CancellationToken);
        Assert.Equal(NavigabilityCellClass.Shoal, Class(noDataGrid, 0.005, 0.002));
    }

    [Fact]
    public void Dangers_remain_conservatively_at_static_chart_datum_when_water_level_is_applied()
    {
        var cell = new FakeCell("101AA", new CellRank(12000));
        var wreck = new RouteChartFeature(RouteChartFeatureKind.Danger, cell, "w1", "Wreck", [], [])
        {
            Points = [new GeoPosition(0.005, 0.005)],
            DepthMeters = 1.8,
        };
        var sources = new RouteCheckSources
        {
            WaterMask = new FakeMask(_ => WaterMaskClass.Water),
            Depth = new FakeDepth((_, _) => FakeDepth.DepthArea(10, Fixture.Lat)),
            Charts = new FakeCharts([cell], [wreck]),
        };
        var highTide = new WaterLevelSnapshot(FakeWater.Constant(2.0, Fixture.Lat), Fixture.Departure.UtcDateTime);

        var grid = NavigabilityGrid.Build(sources, new NavigabilityGridRequest(Box, 100, MinimumDepthMeters: 2.0, WaterLevel: highTide), TestContext.Current.CancellationToken);

        Assert.Equal(NavigabilityCellClass.Hazard, Class(grid, 0.005, 0.005));
    }

    private static NavigabilityCellClass Class(NavigabilityGrid grid, double lat, double lon)
    {
        var cell = grid.CellAt(new GeoPosition(lat, lon))!.Value;
        return grid.ClassAt(cell.Row, cell.Column);
    }

    private static Func<GeoPosition, WaterMaskClass> Wall(bool gap) =>
        p => Math.Abs(p.Longitude - 0.01) < 0.0011 && (!gap || Math.Abs(p.Latitude - 0.01) > 0.0011) ? WaterMaskClass.Land : WaterMaskClass.Water;

    private static NavigabilityGrid Build(Func<GeoPosition, WaterMaskClass> mask, Func<double, double, double?> depth, double minimumDepth, BoundingBox? box = null) =>
        NavigabilityGrid.Build(
            new RouteCheckSources
            {
                WaterMask = new FakeMask(mask),
                Depth = new FakeDepth((lat, lon) => depth(lat, lon) is { } d ? FakeDepth.DepthArea(d) : null),
            },
            new NavigabilityGridRequest(box ?? Box, 100, minimumDepth),
            TestContext.Current.CancellationToken);

    private sealed class FakeMask(Func<GeoPosition, WaterMaskClass> classify) : IWaterMask
    {
        public WaterMaskClass Classify(GeoPosition position) => classify(position);
    }

    private sealed class FakeCell(string id, CellRank rank) : RouteChartCell(id)
    {
        public override CellRank? Rank => rank;

        public override bool Covers(GeoPosition position) => true;
    }
}
