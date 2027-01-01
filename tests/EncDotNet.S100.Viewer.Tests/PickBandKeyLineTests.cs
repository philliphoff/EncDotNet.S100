using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;
using EncDotNet.S100.Viewer.Services.Legends;
using EncDotNet.S100.Viewer.ViewModels;
using Mapsui.Layers;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The key line of a picked coverage value (#1697): the row of the band the
/// value falls in, found by the band's index, not its text. S-102's legend
/// labels a band with its range ("Shallow Water, 0–30 m") where the colour
/// scheme has the bare name, so matching on text left real S-102 picks with
/// no key line and no <b>In legend</b> link.
/// </summary>
public sealed class PickBandKeyLineTests
{
    private static string Fixture(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, "tests", "datasets", .. parts]);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return Path.Combine(["tests", "datasets", .. parts]);
    }

    private static void SkipUnlessPresent(string path) =>
        Assert.SkipUnless(File.Exists(path), $"Test data not found at {path}");

    private static Viewport OneCell => new()
    {
        MinLatitude = 10,
        MaxLatitude = 11,
        MinLongitude = 10,
        MaxLongitude = 11,
        WidthPixels = 1,
        HeightPixels = 1,
        ScaleDenominator = 1,
    };

    private static StyledCoverageLayer OneCellLayer(string field, float value, CoverageColorScheme? colors = null, CoverageSymbolScheme? symbols = null)
    {
        var metadata = new GridMetadata
        {
            NumRows = 1,
            NumColumns = 1,
            OriginLatitude = 10,
            OriginLongitude = 10,
            SpacingLatitudinal = 1,
            SpacingLongitudinal = 1,
        };
        return new StyledCoverageLayer
        {
            Coverage = new SampledCoverage
            {
                Region = GridRegion.Full,
                Metadata = metadata,
                Values = new Dictionary<string, float[]> { [field] = [value] },
            },
            ColorScheme = colors,
            SymbolScheme = symbols,
            NoDataValue = float.NaN,
            Georeferencer = new GridGeoreferencer(metadata, "EPSG:4326"),
        };
    }

    private static LayerStackEntry Entry(string datasetId, string spec, CoverageSubLayerBase subLayer) =>
        Entry(datasetId, new CoveragePortrayalResult
        {
            SubLayers = [subLayer],
            Spec = new SpecRef(spec, default),
            SourceDatasetId = datasetId,
            Summary = new PortrayalSummary(),
        }, subLayer);

    private static LayerStackEntry Entry(string datasetId, CoveragePortrayalResult result, CoverageSubLayerBase subLayer) =>
        new(
            new MemoryLayer(subLayer.LayerName),
            new SubLayerStackItem(new CoverageStackPayload(result, subLayer), subLayer.Plane, 0, datasetId, subLayer.SourceFeatureType));

    private static PickHit Hit(DatasetEntry dataset, string spec, string field, float value) => new()
    {
        FeatureType = "Coverage",
        FeatureRef = "(0,0)",
        DatasetId = dataset.Id.Value,
        ProductSpec = spec,
        Attributes = [new PickAttribute { Code = field, Name = field, RawValue = value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) }],
    };

    private static PickReportViewModel Report(LegendService service)
    {
        var report = TestPickReport.Create();
        report.AttachLegend(service);
        return report;
    }

    // ── Synthetic: CI covers the bug without real data ───────────────────

    [Fact]
    public void A_depth_pick_gets_the_band_row_whose_label_carries_its_range()
    {
        var scheme = new CoverageColorScheme
        {
            FieldName = "depth",
            Bands =
            [
                new() { MinValue = float.NegativeInfinity, MaxValue = 0, Color = "#76C277", Label = "Drying" },
                new() { MinValue = 0, MaxValue = 10, Color = "#61B7FF", Label = "Shallow Water" },
                new() { MinValue = 10, MaxValue = float.PositiveInfinity, Color = "#C9EDFF", Label = "Deep Water" },
            ],
        };
        // The legend S-102's processor builds, with relief on: a row per band
        // labelled with its range, then the relief row.
        IReadOnlyList<LegendEntry> legend = [.. S102PortrayalCatalogue.BuildDepthLegend(scheme), new SwatchLegendEntry("#61B7FF", "Relief shading")];
        var f = new LegendServiceTests.Fixture();
        var bathymetry = f.Add("102TEST.h5", "S-102", 10, 10, 11, 11);
        var surface = new GridCoverageSubLayer
        {
            LayerKey = "s102.surface",
            LayerName = "S-102: 102TEST.h5",
            Plane = S98DisplayPlane.Bathymetry,
            Coverage = OneCellLayer("depth", 5, colors: scheme),
            Viewport = OneCell,
            Legend = legend,
        };
        f.Loader.SetEntries(Entry(bathymetry.Id.Value, "S-102", surface));
        using var service = f.Create();
        var report = Report(service);

        report.SetPicks([Hit(bathymetry, "S-102", "depth", 5)]);

        var line = Assert.Single(report.LegendKey);
        Assert.Equal("Shallow Water, 0–10 m", line.RowLabel);
        Assert.Equal(1, line.Row.Entry.Band);
        Assert.Equal("Shallow Water, 0–10 m", service.FindRow(Hit(bathymetry, "S-102", "depth", 5), latitude: null)?.Row.Label);
        Assert.Equal("Deep Water, ≥ 10 m", service.FindRow(Hit(bathymetry, "S-102", "depth", 42), latitude: null)?.Row.Label);
        Assert.Equal("Drying, < 0 m", service.FindRow(Hit(bathymetry, "S-102", "depth", -1), latitude: null)?.Row.Label);

        // The band a hovered row tints is the same band, relief row or not.
        Assert.Equal(1, LegendBandTinter.BandIndex(legend, "Shallow Water, 0–10 m", [.. scheme.Bands.Select(b => b.Label)]));
    }

    [Fact]
    public void A_speed_pick_gets_its_band_row_south_of_the_equator_too()
    {
        // The legend shows the northern bands; south of the equator the arrows
        // come from the southern list, whose labels needn't be the legend's.
        var symbols = new CoverageSymbolScheme
        {
            ValueFieldName = "surfaceCurrentSpeed",
            RotationFieldName = "surfaceCurrentDirection",
            Bands =
            [
                new() { MinValue = 0, MaxValue = 1, SymbolRef = "SCAROW01", Label = "0.0–1.0" },
                new() { MinValue = 1, MaxValue = 2, SymbolRef = "SCAROW02", Label = "1.0–2.0" },
            ],
            SouthernHemisphereBands =
            [
                new() { MinValue = 0, MaxValue = 1, SymbolRef = "SCAROW51", Label = "Slow (south)" },
                new() { MinValue = 1, MaxValue = 2, SymbolRef = "SCAROW52", Label = "Fast (south)" },
            ],
        };
        IReadOnlyList<LegendEntry> legend =
        [
            new SwatchLegendEntry("#000000", "0.0–1.0 kn") { Band = 0 },
            new SwatchLegendEntry("#000000", "1.0–2.0 kn") { Band = 1 },
        ];
        var f = new LegendServiceTests.Fixture();
        var currents = f.Add("111TEST.h5", "S-111", 10, 10, 11, 11);
        var arrows = new ArrowCoverageSubLayer
        {
            LayerKey = "s111.arrows",
            LayerName = "S-111: 111TEST.h5",
            Plane = S98DisplayPlane.DynamicArrows,
            Coverage = OneCellLayer("surfaceCurrentSpeed", 1.5f, symbols: symbols),
            Viewport = OneCell,
            SymbolProvider = _ => null,
            FallbackExtent = new GeographicBounds(10, 10, 11, 11),
            Legend = legend,
        };
        f.Loader.SetEntries(Entry(currents.Id.Value, "S-111", arrows));
        using var service = f.Create();
        var hit = Hit(currents, "S-111", "surfaceCurrentSpeed", 1.5f);

        Assert.Equal("1.0–2.0 kn", service.FindRow(hit, latitude: 40)?.Row.Label);
        Assert.Equal("1.0–2.0 kn", service.FindRow(hit, latitude: -40)?.Row.Label);
        Assert.Equal("0.0–1.0 kn", service.FindRow(Hit(currents, "S-111", "surfaceCurrentSpeed", 0.5f), latitude: -40)?.Row.Label);
        Assert.Null(service.FindRow(Hit(currents, "S-111", "surfaceCurrentSpeed", 5), latitude: 40));
    }

    [Fact]
    public void A_legend_without_band_indices_is_matched_by_label()
    {
        IReadOnlyList<LegendEntry> rows = [new SwatchLegendEntry("#000000", "Deep Water"), new SwatchLegendEntry("#FFFFFF", "Shallow Water")];

        Assert.Same(rows[1], LegendService.RowOfBand(rows, 0, "Shallow Water"));
        Assert.Null(LegendService.RowOfBand(rows, 0, "Drying"));
        IReadOnlyList<LegendEntry> indexed = [new SwatchLegendEntry("#000000", "Shallow Water, 0–10 m") { Band = 0 }];
        Assert.Same(indexed[0], LegendService.RowOfBand(indexed, 0, "Shallow Water"));
        Assert.Null(LegendService.RowOfBand(indexed, 1, "Shallow Water, 0–10 m"));
    }

    // ── Real data ────────────────────────────────────────────────────────

    // The first value of a grid's field that its scheme paints, and its band.
    private static (float Value, int Band) FirstBanded(StyledCoverageLayer layer, string field, Func<float, int?> bandOf)
    {
        foreach (var value in layer.Coverage.GetValues(field))
        {
            if (float.IsFinite(value) && value != layer.NoDataValue && bandOf(value) is { } band)
                return (value, band);
        }
        throw new InvalidOperationException($"No banded value in {field}.");
    }

    [Fact]
    public async Task A_real_S102_depth_pick_gets_the_key_line_of_its_band()
    {
        var path = Fixture("S102", "102US004MI1CI262227.h5");
        SkipUnlessPresent(path);
        var catalogues = new PortrayalCatalogueManager();
        catalogues.SetSource("S-102", Specification.CreatePortrayalCatalogueSource("S-102"));
        using var processor = new S102DatasetProcessor(path, catalogues, TestLuaEngine.Create(), new ProjNetCrsTransformFactory());
        var coverage = await processor.BuildCoveragePortrayalAsync(
            new RenderContext { Palette = PaletteType.Day }, TestContext.Current.CancellationToken);
        var surface = coverage.SubLayers.OfType<GridCoverageSubLayer>().First();
        var scheme = surface.Coverage.ColorScheme ?? throw new InvalidOperationException("No colour scheme.");
        var (depth, band) = FirstBanded(surface.Coverage, scheme.FieldName,
            v => scheme.Bands.Select((b, i) => (b, i)).FirstOrDefault(x => v >= x.b.MinValue && v < x.b.MaxValue) is { b: not null } x ? x.i : null);

        var f = new LegendServiceTests.Fixture();
        var bathymetry = f.Add("102US004MI1CI262227.h5", "S-102", 42, -71, 43, -70);
        f.Loader.SetEntries([.. coverage.SubLayers.Select(sub => Entry(bathymetry.Id.Value, coverage, sub))]);
        using var service = f.Create();
        var report = Report(service);

        report.SetPicks([Hit(bathymetry, "S-102", scheme.FieldName, depth)]);

        var line = Assert.Single(report.LegendKey);
        // The Legend's row: the band's name and its range.
        Assert.StartsWith(scheme.Bands[band].Label + ", ", line.RowLabel, StringComparison.Ordinal);
        Assert.EndsWith(" m", line.RowLabel, StringComparison.Ordinal);
        Assert.Equal(band, line.Row.Entry.Band);
    }

    [Fact]
    public async Task A_real_S111_speed_pick_gets_the_key_line_of_its_band()
    {
        var path = Fixture("S111", "111US00_DBOFS_20260320T18Z_US4DE1BB.h5");
        SkipUnlessPresent(path);
        var catalogues = new PortrayalCatalogueManager();
        catalogues.SetSource("S-111", Specification.CreatePortrayalCatalogueSource("S-111"));
        using var processor = new S111DatasetProcessor(path, catalogues, new ProjNetCrsTransformFactory());
        var coverage = await processor.BuildCoveragePortrayalAsync(
            new RenderContext { Palette = PaletteType.Day }, TestContext.Current.CancellationToken);
        var arrows = coverage.SubLayers.OfType<ArrowCoverageSubLayer>().First();
        var symbols = arrows.Coverage.SymbolScheme ?? throw new InvalidOperationException("No symbol scheme.");
        var (speed, band) = FirstBanded(arrows.Coverage, symbols.ValueFieldName,
            v => symbols.Bands.Select((b, i) => (b, i)).FirstOrDefault(x => v >= x.b.MinValue && v < x.b.MaxValue) is { b: not null } x ? x.i : null);

        var f = new LegendServiceTests.Fixture();
        var currents = f.Add("111US00_DBOFS_20260320T18Z_US4DE1BB.h5", "S-111", 38, -76, 40, -74);
        f.Loader.SetEntries([.. coverage.SubLayers.Select(sub => Entry(currents.Id.Value, coverage, sub))]);
        using var service = f.Create();

        var match = service.FindRow(Hit(currents, "S-111", symbols.ValueFieldName, speed), latitude: 39);

        Assert.NotNull(match);
        Assert.Equal(band, match.Row.Band);
        Assert.Equal(arrows.Legend?[band].Label, match.Row.Label);
    }
}
