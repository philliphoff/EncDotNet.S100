using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Watch;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S127;
using EncDotNet.S100.Testing.Scenarios.Writers;
using EncDotNet.S100.Tracking.Watch;
using static EncDotNet.S100.Testing.Scenarios.Writers.S101DocumentBuilder;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// The shore watch's chart features (issue #2042): S-101 FC 2.0.0/2.1.0
/// <c>VesselTrafficServiceArea</c>, <c>RadioCallingInPoint</c>,
/// <c>AnchorageArea</c>, fairways and TSS parts, and S-127 FC 2.0.0
/// <c>VesselTrafficServiceArea</c>, <c>ShipReportingService</c> and
/// <c>RadioCallingInPoint</c>, from small synthetic datasets.
/// </summary>
public sealed class ChartWatchFeatureSourceTests
{
    private static readonly BoundingBox Everywhere = new(-90, -180, 90, 180);

    [Fact]
    public void S101_watch_features_are_found_and_others_are_not()
    {
        var source = ChartWatchFeatureSource.FromDatasets([S101Cell()]);

        Assert.Equal(
            [
                ("VesselTrafficServiceArea", ChartWatchFeatureKind.VesselTrafficServiceArea),
                ("AnchorageArea", ChartWatchFeatureKind.AnchorageArea),
                ("Fairway", ChartWatchFeatureKind.Fairway),
                ("TrafficSeparationSchemeLanePart", ChartWatchFeatureKind.TrafficSeparationSchemePart),
                ("SeparationZoneOrLine", ChartWatchFeatureKind.TrafficSeparationSchemePart),
                ("RadioCallingInPoint", ChartWatchFeatureKind.RadioCallingInPoint),
                ("RadioCallingInPoint", ChartWatchFeatureKind.RadioCallingInPoint),
            ],
            source.Features.Select(f => (f.FeatureType, f.Kind)).ToList());
        Assert.All(source.Features, f => Assert.Equal("cell", f.DatasetId));
    }

    [Fact]
    public void An_S101_VTS_area_keeps_its_name_and_hole_and_makes_a_watch_area()
    {
        var vts = Assert.Single(ChartWatchFeatureSource.FromDatasets([S101Cell()]).Features, f => f.Kind == ChartWatchFeatureKind.VesselTrafficServiceArea);

        Assert.Equal("Synthetic VTS", vts.Name);
        var surface = Assert.Single(vts.Surfaces);
        Assert.Single(surface.InteriorRings);
        Assert.Equal(50.0, vts.Bounds.SouthLatitude, 6);
        Assert.Equal(0.2, vts.Bounds.EastLongitude, 6);

        var area = vts.ToWatchArea();
        Assert.NotNull(area);
        Assert.Equal($"cell/{vts.FeatureId}", area.Id);
        Assert.Equal("Synthetic VTS", area.Name);
        Assert.Equal(new WatchFeatureLink("cell", vts.FeatureId, "VesselTrafficServiceArea"), area.Source);
        Assert.Equal(WatchLimits.Standard, area.Limits);
        Assert.True(area.Contains(new GeoPosition(50.02, 0.02)));
        Assert.False(area.Contains(new GeoPosition(50.05, 0.10)));
    }

    [Fact]
    public void An_S101_calling_in_point_reads_orientation_flow_and_channels()
    {
        var points = ChartWatchFeatureSource.FromDatasets([S101Cell()]).Features
            .Where(f => f.Kind == ChartWatchFeatureKind.RadioCallingInPoint)
            .ToList();

        var point = Assert.Single(points, p => p.Points.Count == 1);
        Assert.Equal("Calling-in point Alpha", point.Name);
        Assert.Equal([45.0], point.Orientations.Select(o => o.TotalDegrees));
        Assert.Equal(TrafficFlow.Inbound, point.TrafficFlow);
        Assert.Equal(["14", "16"], point.CommunicationChannels);
        Assert.Null(point.CallSign);
        Assert.Empty(point.CategoriesOfVessel);
        Assert.Null(point.ToWatchArea());

        var line = Assert.Single(points, p => p.Curves.Count == 1);
        Assert.Empty(line.Points);
        Assert.Equal(TrafficFlow.TwoWay, line.TrafficFlow);
    }

    [Fact]
    public void An_S101_anchorage_reads_its_categories()
    {
        var anchorage = Assert.Single(ChartWatchFeatureSource.FromDatasets([S101Cell()]).Features, f => f.Kind == ChartWatchFeatureKind.AnchorageArea);

        Assert.Equal([1, 4], anchorage.CategoriesOfAnchorage);
        Assert.Equal([7], anchorage.CategoriesOfCargo);
    }

    [Fact]
    public void Translated_S57_acronyms_are_read_where_S101_codes_are_absent()
    {
        var builder = new S101DocumentBuilder(agency: 550, subdivision: 1);
        builder.AddPoint("RadioCallingInPoint", new GeoPosition(50.02, 0.05),
            new FeatureAttribute("OBJNAM", "Charlie"),
            new FeatureAttribute("ORIENT", "120"),
            new FeatureAttribute("TRAFIC", "3"),
            new FeatureAttribute("COMCHA", "12;16"));
        builder.AddSurface("AnchorageArea", Box(50.0, 0.0, 50.1, 0.1), [], new FeatureAttribute("CATACH", "2,8"));

        var features = ChartWatchFeatureSource.FromDatasets([Loaded("s57", "S-57/3.1", builder)]).Features;

        var point = Assert.Single(features, f => f.Kind == ChartWatchFeatureKind.RadioCallingInPoint);
        Assert.Equal("Charlie", point.Name);
        Assert.Equal([120.0], point.Orientations.Select(o => o.TotalDegrees));
        Assert.Equal(TrafficFlow.OneWay, point.TrafficFlow);
        Assert.Equal(["12", "16"], point.CommunicationChannels);
        Assert.Equal([2, 8], Assert.Single(features, f => f.Kind == ChartWatchFeatureKind.AnchorageArea).CategoriesOfAnchorage);
    }

    [Fact]
    public void S127_service_areas_and_calling_in_points_are_found()
    {
        var source = ChartWatchFeatureSource.FromDatasets([S127Watch()]);

        Assert.Equal(
            [
                ("vts1", ChartWatchFeatureKind.VesselTrafficServiceArea),
                ("rcp1", ChartWatchFeatureKind.RadioCallingInPoint),
                ("rcp2", ChartWatchFeatureKind.RadioCallingInPoint),
                ("srs1", ChartWatchFeatureKind.ShipReportingService),
                ("rcp3", ChartWatchFeatureKind.RadioCallingInPoint),
            ],
            source.Features.Select(f => (f.FeatureId, f.Kind)).ToList());
    }

    [Fact]
    public void An_S127_VTS_area_lists_its_parts_and_each_part_names_its_area()
    {
        var source = ChartWatchFeatureSource.FromDatasets([S127Watch()]);

        var vts = source.Find("s127", "vts1");
        Assert.NotNull(vts);
        Assert.Equal("Synthetic VTS", vts.Name);
        Assert.Equal(["rcp1", "rcp2"], vts.ComponentIds);
        Assert.Single(Assert.Single(vts.Surfaces).InteriorRings);
        Assert.Equal("vts1", source.Find("s127", "rcp1")?.ComponentOfId);
        Assert.Equal("vts1", source.Find("s127", "rcp2")?.ComponentOfId);
        Assert.Equal("srs1", source.Find("s127", "rcp3")?.ComponentOfId);
        Assert.Null(source.Find("s127", "pbp1"));
    }

    [Fact]
    public void An_S127_calling_in_point_keeps_every_value_of_its_multi_valued_attributes()
    {
        var point = ChartWatchFeatureSource.FromDatasets([S127Watch()]).Find("s127", "rcp1");

        Assert.NotNull(point);
        Assert.Equal("Calling-in point Alpha", point.Name);
        Assert.Equal(new GeoPosition(50.02, 0.05), Assert.Single(point.Points));
        Assert.Equal([45.0, 225.0], point.Orientations.Select(o => o.TotalDegrees));
        Assert.Equal(TrafficFlow.Inbound, point.TrafficFlow);
        Assert.Equal(["14", "16"], point.CommunicationChannels);
        Assert.Equal("SYNTH VTS", point.CallSign);
        Assert.Equal([3, 5], point.CategoriesOfVessel);
        Assert.Equal([7], point.CategoriesOfCargo);
    }

    [Fact]
    public void An_S127_calling_in_point_may_be_a_curve()
    {
        var line = ChartWatchFeatureSource.FromDatasets([S127Watch()]).Find("s127", "rcp2");

        Assert.NotNull(line);
        Assert.Empty(line.Points);
        Assert.Equal([new GeoPosition(50.08, 0.15), new GeoPosition(50.08, 0.19)], Assert.Single(line.Curves));
        Assert.Equal(TrafficFlow.TwoWay, line.TrafficFlow);
    }

    [Fact]
    public void An_S127_calling_in_point_makes_a_dashed_reporting_line_with_its_charted_rule()
    {
        // Issue #2046: a point becomes a line across its first orientation;
        // categoryOfVessel 3 (tanker), 5 (passenger) and categoryOfCargo 7
        // (dangerous) seed the rule's AIS ship types.
        var point = ChartWatchFeatureSource.FromDatasets([S127Watch()]).Find("s127", "rcp1");
        Assert.NotNull(point);

        var line = Assert.Single(point.ToReportingLines());

        Assert.Equal("s127/rcp1", line.Id);
        Assert.Equal("Calling-in point Alpha", line.Name);
        Assert.True(line.IsFromPoint);
        Assert.Equal([45.0, 225.0], line.Directions.Select(d => d.TotalDegrees));
        Assert.Equal(TrafficFlow.Inbound, line.TrafficFlow);
        Assert.Equal(["14", "16"], line.CommunicationChannels);
        Assert.Equal("SYNTH VTS", line.CallSign);
        Assert.Equal(point.Link, line.Source);
        Assert.Null(line.Rule.MinimumLength);
        Assert.Equal(
            [21, 22, 23, 24, 41, 42, 43, 44, .. Enumerable.Range(60, 10), 71, 72, 73, 74, .. Enumerable.Range(80, 10), 91, 92, 93, 94],
            line.Rule.ShipTypes);
        Assert.True(line.Rule.Applies(null, 84));
        Assert.False(line.Rule.Applies(null, 70));
    }

    [Fact]
    public void An_S127_calling_in_curve_makes_a_solid_line_for_all_vessels()
    {
        var curve = ChartWatchFeatureSource.FromDatasets([S127Watch()]).Find("s127", "rcp2");
        Assert.NotNull(curve);

        var line = Assert.Single(curve.ToReportingLines("gate"));

        Assert.Equal("gate", line.Id);
        Assert.False(line.IsFromPoint);
        Assert.Equal(curve.Curves[0], line.Positions);
        Assert.Same(ReportingRule.All, line.Rule);
        Assert.Equal(TrafficFlow.TwoWay, line.TrafficFlow);
    }

    [Fact]
    public void Only_calling_in_points_make_reporting_lines()
    {
        var area = ChartWatchFeatureSource.FromDatasets([S127Watch()]).Find("s127", "srs1");
        Assert.NotNull(area);

        Assert.Empty(area.ToReportingLines());
    }

    [Theory]
    [InlineData(3, new[] { 80, 81, 82, 83, 84, 85, 86, 87, 88, 89 })]
    [InlineData(8, new[] { 30 })]
    [InlineData(10, new[] { 35 })]
    [InlineData(12, new[] { 31, 32, 52 })]
    [InlineData(13, new[] { 36, 37 })]
    [InlineData(14, new int[0])]
    [InlineData(99, new int[0])]
    public void CategoryOfVessel_maps_to_ais_ship_types(int code, int[] expected) =>
        Assert.Equal(expected, ChartReportingRules.ShipTypesForCategoryOfVessel(code));

    [Theory]
    [InlineData(4, new[] { 80, 81, 82, 83, 84, 85, 86, 87, 88, 89 })]
    [InlineData(5, new[] { 60, 61, 62, 63, 64, 65, 66, 67, 68, 69 })]
    [InlineData(9, new int[0])]
    public void CategoryOfCargo_maps_to_ais_ship_types(int code, int[] expected) =>
        Assert.Equal(expected, ChartReportingRules.ShipTypesForCategoryOfCargo(code));

    [Fact]
    public void Categories_that_dont_map_leave_the_rule_at_all_vessels()
    {
        Assert.Same(ReportingRule.All, ChartReportingRules.FromCategories([], []));
        Assert.Same(ReportingRule.All, ChartReportingRules.FromCategories([14, 15], [9]));
        Assert.Equal([30, 35], ChartReportingRules.FromCategories([10, 8, 14], []).ShipTypes);
    }

    [Fact]
    public void A_ship_reporting_service_makes_a_watch_area_and_finds_its_calling_in_point()
    {
        var source = ChartWatchFeatureSource.FromDatasets([S127Watch()]);
        var area = source.Find("s127", "srs1")?.ToWatchArea("mine");

        Assert.NotNull(area);
        Assert.Equal("mine", area.Id);
        Assert.Equal("Synthetic reporting area", area.Name);
        Assert.Equal(["rcp3"], source.In(area, ChartWatchFeatureKind.RadioCallingInPoint).Select(f => f.FeatureId));
    }

    [Fact]
    public void Near_and_In_filter_by_place_and_kind()
    {
        var source = ChartWatchFeatureSource.FromDatasets([S127Watch(), S101Cell()]);

        Assert.Equal(12, source.Near(Everywhere).Count);
        Assert.Equal(["srs1", "rcp3"], source.Near(new BoundingBox(50.15, -1, 51, 1)).Select(f => f.FeatureId));

        var vts = source.Find("s127", "vts1")?.ToWatchArea();
        Assert.NotNull(vts);
        // The S-127 parts and the S-101 cell's calling-in points, all inside the VTS area.
        var inside = source.In(vts, ChartWatchFeatureKind.RadioCallingInPoint);
        Assert.Equal(["rcp1", "rcp2"], inside.Where(f => f.DatasetId == "s127").Select(f => f.FeatureId));
        Assert.Equal(2, inside.Count(f => f.DatasetId == "cell"));
        Assert.Empty(source.In(vts, ChartWatchFeatureKind.ShipReportingService));
    }

    [Fact]
    public void An_areas_reporting_lines_are_its_calling_in_points_each_once()
    {
        var source = ChartWatchFeatureSource.FromDatasets([S127Watch(), S101Cell()]);
        var vts = source.Find("s127", "vts1")?.ToWatchArea();
        Assert.NotNull(vts);

        var area = source.AddReportingLines(vts);

        // rcp1 and the cell's Alpha are at one place but report different ways, so both stay.
        Assert.Equal(4, area.ReportingLines.Count);
        Assert.Same(area, source.AddReportingLines(area));

        // The operator's change to a line stays.
        var changed = new ReportingLine(area.ReportingLines[0]) { Name = "Mine", OverdueAfter = TimeSpan.FromMinutes(9) };
        var edited = new WatchArea(area) { ReportingLines = [changed] };
        Assert.Same(changed, source.AddReportingLines(edited).ReportingLines[0]);
        Assert.Equal(4, source.AddReportingLines(edited).ReportingLines.Count);

        // The same cell loaded twice adds nothing.
        var twice = ChartWatchFeatureSource.FromDatasets([S101Cell(), S101Cell("copy")]);
        Assert.Equal(2, twice.AddReportingLines(vts).ReportingLines.Count);
    }

    [Fact]
    public void A_service_areas_own_calling_in_points_count_when_outside_it()
    {
        var source = ChartWatchFeatureSource.FromDatasets([S127Watch()]);
        var area = new WatchArea("a", "Elsewhere", Box(50.28, 0.0, 50.29, 0.1)) { Source = source.Find("s127", "srs1")?.Link };

        Assert.Equal("rcp3", Assert.Single(source.AddReportingLines(area).ReportingLines).Source?.FeatureId);
    }

    [Fact]
    public void A_new_area_over_an_anchorage_or_fairway_starts_at_harbour_limits()
    {
        var source = ChartWatchFeatureSource.FromDatasets([S101Cell()]);

        // Reaches into the anchorage (50.0–50.03 N, 0.0–0.03 E).
        var overAnchorage = new WatchArea("a", "Over the anchorage", Box(50.02, 0.02, 50.04, 0.04));
        // Wholly inside the fairway (50.05–50.07 N), no fairway corner inside it.
        var inFairway = new WatchArea("b", "In the fairway", Box(50.055, 0.05, 50.065, 0.06));
        // Open water south of the cell.
        var open = new WatchArea("c", "Open water", Box(49.0, 0.0, 49.1, 0.1));

        Assert.Equal(WatchLimits.Harbour, source.SuggestLimits(overAnchorage));
        Assert.Equal(WatchLimits.Harbour, source.SuggestLimits(inFairway));
        Assert.Equal(WatchLimits.Standard, source.SuggestLimits(open));
    }

    [Fact]
    public void Anchor_grounds_are_the_charted_areas_near_the_watch_areas()
    {
        var builder = new S101DocumentBuilder(agency: 550, subdivision: 1);
        builder.AddPoint("AnchorageArea", new GeoPosition(50.02, 0.05));
        builder.AddPoint("Berth", new GeoPosition(50.02, 0.10));
        builder.AddCurve("Berth", [new GeoPosition(50.03, 0.10), new GeoPosition(50.03, 0.12)]);
        builder.AddSurface("MooringArea", Box(50.04, 0.10, 50.05, 0.12), []);
        builder.AddSurface("Berth", Box(51.04, 0.10, 51.05, 0.12), []);
        var source = ChartWatchFeatureSource.FromDatasets([S101Cell(), Loaded("berths", "S-101/2.0.0", builder), S127Watch()]);

        var grounds = source.GetAnchorGrounds(new WatchAreaSet([new WatchArea("a", "A", Box(50.0, 0.0, 50.1, 0.2))]));

        Assert.Single(grounds.Anchorages);
        Assert.NotNull(grounds.AnchorageAt(new GeoPosition(50.01, 0.01)));
        Assert.Equal(3, grounds.Fairways.Count);
        Assert.NotNull(grounds.FairwayAt(new GeoPosition(50.06, 0.1)));
        Assert.NotNull(grounds.FairwayAt(new GeoPosition(50.075, 0.1)));
        Assert.Equal(3, grounds.Berths.Count);

        var elsewhere = source.GetAnchorGrounds(new WatchAreaSet([new WatchArea("b", "B", Box(10, 10, 11, 11))]));
        Assert.Empty(elsewhere.Anchorages);
        Assert.Empty(elsewhere.Berths);
    }

    [Fact]
    public void A_dataset_is_read_once_for_every_source_that_has_it()
    {
        var cell = S101Cell();

        var first = ChartWatchFeatureSource.FromDatasets([cell]).Features;
        var second = ChartWatchFeatureSource.FromDatasets([cell, S127Watch()]).Features;

        Assert.All(first, f => Assert.Contains(second, s => ReferenceEquals(f, s)));
    }

    [Fact]
    public void Other_products_are_ignored()
    {
        var source = ChartWatchFeatureSource.FromDatasets([]);

        Assert.Empty(source.Features);
        Assert.Empty(source.Near(Everywhere));
    }

    private static LoadedDataset S101Cell(string id = "cell")
    {
        var builder = new S101DocumentBuilder(agency: 550, subdivision: 1);
        builder.AddSurface("VesselTrafficServiceArea", Box(50.0, 0.0, 50.1, 0.2), [Box(50.04, 0.08, 50.06, 0.12)], FeatureAttribute.FeatureName("Synthetic VTS"));
        builder.AddSurface("AnchorageArea", Box(50.0, 0.0, 50.03, 0.03), [],
            new FeatureAttribute("categoryOfAnchorage", "1"),
            new FeatureAttribute("categoryOfAnchorage", "4"),
            new FeatureAttribute("categoryOfCargo", "7"));
        builder.AddSurface("Fairway", Box(50.05, 0.0, 50.07, 0.2), [], new FeatureAttribute("trafficFlow", "4"));
        builder.AddSurface("TrafficSeparationSchemeLanePart", Box(50.07, 0.0, 50.08, 0.2), [], FeatureAttribute.Number("orientationValue", 90));
        builder.AddSurface("SeparationZoneOrLine", Box(50.08, 0.0, 50.085, 0.2), []);
        builder.AddCurve("SeparationZoneOrLine", [new GeoPosition(50.09, 0.0), new GeoPosition(50.09, 0.2)]);
        builder.AddPoint("RadioCallingInPoint", new GeoPosition(50.02, 0.05),
            FeatureAttribute.FeatureName("Calling-in point Alpha"),
            FeatureAttribute.Number("orientationValue", 45),
            new FeatureAttribute("trafficFlow", "1"),
            new FeatureAttribute("communicationChannel", "14"),
            new FeatureAttribute("communicationChannel", "16"));
        builder.AddCurve("RadioCallingInPoint", [new GeoPosition(50.09, 0.15), new GeoPosition(50.09, 0.19)], new FeatureAttribute("trafficFlow", "4"));
        builder.AddPoint("Wreck", new GeoPosition(50.01, 0.01));
        return Loaded(id, "S-101/2.0.0", builder);
    }

    private static LoadedDataset Loaded(string id, string spec, S101DocumentBuilder builder)
    {
        var document = builder.Build(new S101DatasetIdentification
        {
            DatasetName = "101AA00WATCH.000",
            DatasetTitle = "SYNTHETIC watch cell. Not for navigation.",
            ProductSpecification = "INT.IHO.S-101.2.0",
            ProductSpecificationEdition = "2.0.0",
        });
        return new LoadedDataset(
            new DatasetId(id),
            SpecRef.Parse(spec),
            new BoundingBox(50.0, 0.0, 50.1, 0.2),
            null,
            new S101DatasetData(S101Dataset.FromDocument(document)));
    }

    private static LoadedDataset S127Watch() => new(
        new DatasetId("s127"),
        SpecRef.Parse("S-127/2.0.0"),
        new BoundingBox(50.0, 0.0, 50.3, 0.2),
        null,
        new S127DatasetData(S127Dataset.Open(Path.Combine(AppContext.BaseDirectory, "TestData", "S127", "watch_vts.gml"))));

    private static GeoPosition[] Box(double south, double west, double north, double east) =>
        [new(south, west), new(north, west), new(north, east), new(south, east), new(south, west)];
}
