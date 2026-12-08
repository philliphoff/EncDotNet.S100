using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Features;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.Testing.Scenarios.Writers;
using EncDotNet.S100.TestSupport;
using NetTopologySuite.Geometries;
using static EncDotNet.S100.Testing.Scenarios.Writers.S101DocumentBuilder;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Water level adjustment of S-101 vertical clearances, phase 1
/// (<c>docs/design/clearance-water-level-adjustment.md</c>): the datum each
/// clearance is measured from, the water level above it, and the pick
/// report's rows. The drawn chart doesn't change yet.
/// </summary>
public sealed class S101ClearanceAdjustmentTests : IDisposable
{
    private const int Lat = 23;
    private const int Mhws = 17;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "encdotnet-s101-clearance-tests", Path.GetRandomFileName());

    public S101ClearanceAdjustmentTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }

    [Fact]
    public void A_clearance_datum_comes_from_the_complex_then_the_feature_then_the_meta_feature()
    {
        var own = new S101VerticalClearance("verticalClearanceFixed", 23, DatumCode: Mhws, DatumSeparationMeters: 4.6, DatumStationName: "A");
        var bare = new S101VerticalClearance("verticalClearanceFixed", 23);

        Assert.Equal(new ClearanceDatum(Mhws, 4.6, ClearanceDatumOrigin.DatumDifferenceInformation, "A"), S101ClearanceAdjustment.DatumOf(own, 16, 30));
        Assert.Equal(new ClearanceDatum(16, null, ClearanceDatumOrigin.FeatureVerticalDatum), S101ClearanceAdjustment.DatumOf(bare, 16, 30));
        Assert.Equal(new ClearanceDatum(30, null, ClearanceDatumOrigin.VerticalDatumOfData), S101ClearanceAdjustment.DatumOf(bare, null, 30));
        Assert.Same(ClearanceDatum.NotDeclared, S101ClearanceAdjustment.DatumOf(bare, null, null));
    }

    [Fact]
    public void A_feature_gets_the_highest_water_level_over_it_rounded_up()
    {
        var factory = new GeometryFactory();
        var span = factory.CreateLineString([new Coordinate(0.01, 50.05), new Coordinate(0.03, 50.05)]);
        var clearance = new S101VerticalClearance("verticalClearanceFixed", 23.0, DatumCode: Mhws, DatumSeparationMeters: 4.6);
        // Water rises eastward: 5.0 m at 0.01°E, 5.32 m at 0.03°E.
        var water = new SlopedWaterLevel(lon => 5.0 + ((lon - 0.01) * 16), Lat);

        var row = Assert.Single(S101ClearanceAdjustment.Apply(span, Footprint(factory), [clearance], null, (_, _) => null, (_, _) => Lat, water)!);

        Assert.Equal(ClearanceAdjustmentStatus.Adjusted, row.Status);
        Assert.Equal(0.8, row.AboveClearanceDatum!.Value, 6); // 5.32 − 4.6 = 0.72 → 0.8
        Assert.Equal(22.2, row.AdjustedMeters!.Value, 6);
    }

    [Fact]
    public void A_feature_partly_outside_the_footprint_is_not_adjusted_and_one_outside_has_no_rows()
    {
        var factory = new GeometryFactory();
        var clearance = new S101VerticalClearance("verticalClearanceFixed", 23.0, DatumCode: Mhws, DatumSeparationMeters: 4.6);
        var water = new SlopedWaterLevel(_ => 3.2, Lat);
        var straddling = factory.CreateLineString([new Coordinate(0.9, 50.05), new Coordinate(1.1, 50.05)]);
        var outside = factory.CreateLineString([new Coordinate(2.0, 50.05), new Coordinate(2.1, 50.05)]);

        var row = Assert.Single(S101ClearanceAdjustment.Apply(straddling, Footprint(factory), [clearance], null, (_, _) => null, (_, _) => Lat, water)!);

        Assert.Equal(ClearanceAdjustmentStatus.PartlyOutsideWaterLevel, row.Status);
        Assert.Null(S101ClearanceAdjustment.Apply(outside, Footprint(factory), [clearance], null, (_, _) => null, (_, _) => Lat, water));
    }

    [Fact]
    public async Task The_pick_report_lists_the_water_level_and_adjusted_clearance_and_the_chart_is_unchanged()
    {
        var ct = TestContext.Current.CancellationToken;
        using var features = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
        var processor = OpenCell(features);
        var spans = processor.EnumerateFeatures().Where(f => f.FeatureType == "SpanFixed").Select(f => f.FeatureRef).ToList();
        var water = new SlopedWaterLevel(_ => 3.2, Lat);

        var charted = await processor.BuildVectorPortrayalAsync(new RenderContext(), ct);
        var adjusted = await processor.BuildVectorPortrayalAsync(new RenderContext { DepthAdjustment = water }, ct);

        Assert.Equal(Count(charted), Count(adjusted));

        // 2.1.0 span: 23.0 m above MHWS, MHWS 4.6 m above LAT, water 3.2 m above LAT.
        var related = Rows(adjusted.DrawnFeatures?.GetFeatureInfo(spans[0]));
        Assert.Equal("+3.2 m above Lowest Astronomical Tide", related["waterLevelAdjustment.verticalClearanceFixed.waterLevel"]);
        Assert.StartsWith("-1.4 m above Mean High Water Springs", related["waterLevelAdjustment.verticalClearanceFixed.aboveClearanceDatum"]);
        Assert.Equal("24.4 m ±0.2 m (charted 23.0 m)", related["waterLevelAdjustment.verticalClearanceFixed"]);

        // 2.0.0-style span: its datum comes from VerticalDatumOfData, with no separation.
        var unrelated = Rows(adjusted.DrawnFeatures?.GetFeatureInfo(spans[1]));
        Assert.Equal(
            "Not adjusted: the chart doesn't give the clearance datum's height above the sounding datum. The charted 24.0 m is shown.",
            unrelated["waterLevelAdjustment.verticalClearanceFixed"]);

        // Without an adjustment the pick has no adjustment rows.
        Assert.DoesNotContain(Rows(charted.DrawnFeatures?.GetFeatureInfo(spans[0])).Keys, k => k.StartsWith("waterLevelAdjustment", StringComparison.Ordinal));
    }

    private static int Count(VectorPortrayalResult result) =>
        result.SubLayers.Sum(l => l.Instructions.Count);

    private static Dictionary<string, string?> Rows(FeatureInfo? info)
    {
        Assert.NotNull(info);
        return info.Attributes.ToDictionary(a => a.Code, a => a.DisplayValue);
    }

    private static Polygon Footprint(GeometryFactory factory) =>
        factory.CreatePolygon([new Coordinate(-1, 49), new Coordinate(1, 49), new Coordinate(1, 51), new Coordinate(-1, 51), new Coordinate(-1, 49)]);

    // A cell on LAT with two fixed spans: one charting a 2.1.0 datum
    // difference, one relying on a VerticalDatumOfData area (MHWS).
    private S101DatasetProcessor OpenCell(FeatureCatalogueManager features)
    {
        var builder = new S101DocumentBuilder(agency: 550, subdivision: 1);
        IReadOnlyList<GeoPosition> cell = [new(50.0, 0.0), new(50.1, 0.0), new(50.1, 0.1), new(50.0, 0.1), new(50.0, 0.0)];
        builder.AddSurface("SoundingDatum", cell, [], FeatureAttribute.Number("verticalDatum", Lat));
        builder.AddSurface("VerticalDatumOfData", cell, [], FeatureAttribute.Number("verticalDatum", Mhws));
        builder.AddCurve(
            "SpanFixed",
            [new GeoPosition(50.05, 0.01), new GeoPosition(50.05, 0.03)],
            new FeatureAttribute("verticalClearanceFixed", "",
            [
                FeatureAttribute.Number("verticalClearanceValue", 23.0),
                new FeatureAttribute("verticalUncertainty", "", [FeatureAttribute.Number("uncertaintyFixed", 0.2)]),
                new FeatureAttribute("datumDifferenceInformation", "",
                [
                    FeatureAttribute.Number("datumSeparationValue", 4.6),
                    FeatureAttribute.Number("verticalDatum", Mhws),
                ]),
            ]));
        builder.AddCurve(
            "SpanFixed",
            [new GeoPosition(50.07, 0.01), new GeoPosition(50.07, 0.03)],
            new FeatureAttribute("verticalClearanceFixed", "", [FeatureAttribute.Number("verticalClearanceValue", 24.0)]));
        var document = builder.Build(new S101DatasetIdentification
        {
            RecordName = 10,
            RecordId = 1,
            EncodingSpecification = "S-100 Part 10a",
            EncodingSpecificationEdition = "5.2",
            ProductSpecification = "INT.IHO.S-101.2.1",
            ProductSpecificationEdition = "2.1.0",
            ApplicationProfile = "1",
            DatasetName = "101AA00CLEAR.000",
            DatasetTitle = "Synthetic clearance cell",
            DatasetReferenceDate = "20260101",
            DatasetLanguage = "eng",
            DatasetAbstract = "SYNTHETIC test data. Not for navigation.",
            DatasetEdition = "1",
        });
        var path = Path.Combine(_root, "101AA00CLEAR.000");
        S101DocumentWriter.WriteToFile(path, document);

        var catalogues = new PortrayalCatalogueManager();
        catalogues.SetSource("S-101", Specification.CreatePortrayalCatalogueSource("S-101"));
        return new S101DatasetProcessor(path, catalogues, TestLuaEngine.Create(), features);
    }

    // A water level on one datum around the cell, varying with longitude.
    private sealed class SlopedWaterLevel(Func<double, double> height, int datum) : IDepthAdjustment
    {
        public string Key => "sloped|" + height(0).ToString(CultureInfo.InvariantCulture);

        public IReadOnlyList<CoverageArea> Footprint { get; } =
        [
            new CoverageArea
            {
                ExteriorRing = [new(49.0, -1.0), new(51.0, -1.0), new(51.0, 1.0), new(49.0, 1.0), new(49.0, -1.0)],
            },
        ];

        public DepthAdjustmentSample? At(double latitude, double longitude, int? depthDatum) => new(height(longitude), null, datum);

        public bool Accepts(int? depthDatum) => true;

        public DepthAdjustmentSample? ClearanceWaterLevelAt(double latitude, double longitude, int? soundingDatum) => new(height(longitude), null, datum);
    }
}
