using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Features;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.Testing.Scenarios.Writers;
using EncDotNet.S100.TestSupport;
using static EncDotNet.S100.Testing.Scenarios.Writers.S101DocumentBuilder;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// One S-101 cell rendered with two water level adjustments in turn, as two
/// panes of a split map at two times do (split map step 3, slice 0a, #1795;
/// <c>docs/design/dual-map/dual-map-step3.md</c> §2.4). The adjusted display
/// lists stay cached side by side (S-98 Appendix D), and each render's pick
/// report says the water level that render applied (S-98 Appendix D-3).
/// </summary>
public sealed class S101DepthAdjustmentPerRenderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "encdotnet-s101-adjust-tests", Path.GetRandomFileName());

    public S101DepthAdjustmentPerRenderTests() => Directory.CreateDirectory(_root);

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
    public async Task Two_adjustments_rendered_in_turn_re_portray_the_depths_once_each()
    {
        var ct = TestContext.Current.CancellationToken;
        using var features = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
        var processor = OpenCell(features);
        var lowWater = new FixedWaterLevel("low", -0.5);
        var highWater = new FixedWaterLevel("high", 1.0);

        foreach (var adjustment in new[] { lowWater, highWater, lowWater, highWater })
            await processor.BuildVectorPortrayalAsync(new RenderContext { DepthAdjustment = adjustment }, ct);

        Assert.Equal(2, processor.DepthAdjustmentPasses);
    }

    [Fact]
    public async Task The_least_recently_used_adjustment_is_dropped_past_the_capacity()
    {
        var ct = TestContext.Current.CancellationToken;
        using var features = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
        var processor = OpenCell(features);
        var levels = Enumerable.Range(0, S101DatasetProcessor.AdjustedPortrayalCapacity + 1)
            .Select(i => new FixedWaterLevel($"level{i}", 0.5 + i))
            .ToList();

        foreach (var level in levels)
            await processor.BuildVectorPortrayalAsync(new RenderContext { DepthAdjustment = level }, ct);
        // The newest four are cached; the first was dropped.
        await processor.BuildVectorPortrayalAsync(new RenderContext { DepthAdjustment = levels[^1] }, ct);
        Assert.Equal(levels.Count, processor.DepthAdjustmentPasses);
        await processor.BuildVectorPortrayalAsync(new RenderContext { DepthAdjustment = levels[0] }, ct);
        Assert.Equal(levels.Count + 1, processor.DepthAdjustmentPasses);
    }

    [Fact]
    public async Task A_pick_after_two_renders_reports_the_adjustment_of_the_render_it_asks()
    {
        var ct = TestContext.Current.CancellationToken;
        using var features = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
        var processor = OpenCell(features);
        var depthArea = processor.EnumerateFeatures().Single(f => f.FeatureType == "DepthArea").FeatureRef;

        var low = await processor.BuildVectorPortrayalAsync(new RenderContext { DepthAdjustment = new FixedWaterLevel("low", -0.5) }, ct);
        var high = await processor.BuildVectorPortrayalAsync(new RenderContext { DepthAdjustment = new FixedWaterLevel("high", 1.0) }, ct);

        Assert.Equal("-0.5", WaterLevel(low.DrawnFeatures?.GetFeatureInfo(depthArea)));
        Assert.Equal("1.0", WaterLevel(high.DrawnFeatures?.GetFeatureInfo(depthArea)));

        // The processor itself reports the charted feature: it keeps no
        // render's water level.
        Assert.Null(WaterLevel(processor.GetFeatureInfo(depthArea)));
        var info = Assert.IsType<FeatureInfo>(high.DrawnFeatures?.GetFeatureInfo(depthArea));
        Assert.NotNull(info.DrawingPriority);
        Assert.Equal(info.DrawingPriority, processor.GetFeatureInfo(depthArea)?.DrawingPriority);
    }

    [Fact]
    public async Task A_render_without_an_adjustment_reports_none_after_an_adjusted_one()
    {
        var ct = TestContext.Current.CancellationToken;
        using var features = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
        var processor = OpenCell(features);
        var depthArea = processor.EnumerateFeatures().Single(f => f.FeatureType == "DepthArea").FeatureRef;

        var adjusted = await processor.BuildVectorPortrayalAsync(new RenderContext { DepthAdjustment = new FixedWaterLevel("high", 1.0) }, ct);
        var charted = await processor.BuildVectorPortrayalAsync(new RenderContext(), ct);

        Assert.Null(WaterLevel(charted.DrawnFeatures?.GetFeatureInfo(depthArea)));
        Assert.Equal("1.0", WaterLevel(adjusted.DrawnFeatures?.GetFeatureInfo(depthArea)));
    }

    private static string? WaterLevel(FeatureInfo? info)
    {
        Assert.NotNull(info);
        return info.Attributes.SingleOrDefault(a => a.Code == "waterLevelAdjustment")?.RawValue;
    }

    // A cell with one depth area, 10–20 m, and no declared sounding datum.
    private S101DatasetProcessor OpenCell(FeatureCatalogueManager features)
    {
        var builder = new S101DocumentBuilder(agency: 550, subdivision: 1);
        builder.AddSurface(
            "DepthArea",
            [new GeoPosition(50.0, 0.0), new GeoPosition(50.1, 0.0), new GeoPosition(50.1, 0.1), new GeoPosition(50.0, 0.1), new GeoPosition(50.0, 0.0)],
            [],
            FeatureAttribute.Number("depthRangeMinimumValue", 10),
            FeatureAttribute.Number("depthRangeMaximumValue", 20));
        var document = builder.Build(new S101DatasetIdentification
        {
            RecordName = 10,
            RecordId = 1,
            EncodingSpecification = "S-100 Part 10a",
            EncodingSpecificationEdition = "5.2",
            ProductSpecification = "INT.IHO.S-101.2.0",
            ProductSpecificationEdition = "2.0.0",
            ApplicationProfile = "1",
            DatasetName = "101AA00ADJUST.000",
            DatasetTitle = "Synthetic adjustment cell",
            DatasetReferenceDate = "20260101",
            DatasetLanguage = "eng",
            DatasetAbstract = "SYNTHETIC test data. Not for navigation.",
            DatasetEdition = "1",
        });
        var path = Path.Combine(_root, "101AA00ADJUST.000");
        S101DocumentWriter.WriteToFile(path, document);

        var catalogues = new PortrayalCatalogueManager();
        catalogues.SetSource("S-101", Specification.CreatePortrayalCatalogueSource("S-101"));
        return new S101DatasetProcessor(path, catalogues, TestLuaEngine.Create(), features);
    }

    // The same water level everywhere around the cell, on any datum.
    private sealed class FixedWaterLevel(string key, double height) : IDepthAdjustment
    {
        public string Key => key + "|" + height.ToString(CultureInfo.InvariantCulture);

        public IReadOnlyList<CoverageArea> Footprint { get; } =
        [
            new CoverageArea
            {
                ExteriorRing =
                [
                    new GeoPosition(49.0, -1.0),
                    new GeoPosition(51.0, -1.0),
                    new GeoPosition(51.0, 1.0),
                    new GeoPosition(49.0, 1.0),
                    new GeoPosition(49.0, -1.0),
                ],
            },
        ];

        public DepthAdjustmentSample? At(double latitude, double longitude, int? depthDatum) => new(height);

        public bool Accepts(int? depthDatum) => true;

        public DepthAdjustmentSample? ClearanceWaterLevelAt(double latitude, double longitude, int? soundingDatum) => null;
    }
}
