using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.McpTools;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;
using ModelContextProtocol.Protocol;
using SkiaSharp;
using ChartTheme = EncDotNet.S100.Pipelines.ChartTheme;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Tests <see cref="ChartSheetExportService"/>,
/// <see cref="ExportChartSheetDialogViewModel"/>,
/// <see cref="ExportChartSheetDialogView"/>, and MCP
/// <see cref="ExportChartSheetTool"/> / <see cref="ExportChartSheetMcpAdapter"/>.
/// </summary>
public sealed class ChartSheetExportTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"viewer-sheet-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public async Task Service_ExportsPngWithExactDimensionsAndBounds()
    {
        var ct = TestContext.Current.CancellationToken;
        var service = CreateService(palette: PaletteType.Day, theme: ChartTheme.PaperChart);

        var result = await service.ExportAsync(
            new ChartSheetExportRequest(
                Format: ChartSheetExportFormat.Png,
                Width: 1200,
                Height: 900,
                Dpi: 150f,
                Title: "Puget Sound Approaches",
                MagneticVariationDegrees: 15.25),
            ct);

        Assert.True(result.TryGetValue(out var sheet));
        Assert.NotNull(sheet);
        Assert.Equal(ChartSheetExportFormat.Png, sheet.Format);
        Assert.Equal(1200, sheet.Width);
        Assert.Equal(900, sheet.Height);
        Assert.Equal(ChartTheme.PaperChart, sheet.ChartTheme);
        Assert.Equal(PaletteType.Day, sheet.Palette);
        Assert.Equal("Puget Sound Approaches", sheet.Title);
        Assert.True(sheet.ScaleDenominator > 0);
        Assert.True(sheet.Bounds.EastLongitude > sheet.Bounds.WestLongitude);
        Assert.True(sheet.Bounds.NorthLatitude > sheet.Bounds.SouthLatitude);

        using var decoded = SKBitmap.Decode(sheet.Bytes);
        Assert.NotNull(decoded);
        Assert.Equal(1200, decoded.Width);
        Assert.Equal(900, decoded.Height);
    }

    [Fact]
    public async Task Service_ExportsValidVectorPdf()
    {
        var ct = TestContext.Current.CancellationToken;
        var service = CreateService(palette: PaletteType.Dusk, theme: ChartTheme.PaperChart);

        var result = await service.ExportAsync(
            new ChartSheetExportRequest(
                Format: ChartSheetExportFormat.Pdf,
                Width: 1200,
                Height: 900,
                Dpi: 200f,
                Title: "Elliot Bay Sheet"),
            ct);

        Assert.True(result.TryGetValue(out var sheet));
        Assert.NotNull(sheet);
        Assert.Equal(ChartSheetExportFormat.Pdf, sheet.Format);
        Assert.True(sheet.Bytes.Length > 1000);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(sheet.Bytes, 0, 5), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Service_ResolvesSplitMapAndReportsMapNotFound()
    {
        var ct = TestContext.Current.CancellationToken;
        var renderers = new MapCapabilityAccessor<IImageRenderer>();
        var coords = new MapCapabilityAccessor<IMapCoordinateConverter>();
        var map2Renderer = new FakeMapRenderer();
        var map2Coords = new FakeCoordinateConverter(-122.45, 47.55, -122.30, 47.65);
        renderers.BindMaps(() => ["map-1", "map-2"], id => id == "map-2" ? map2Renderer : null);
        coords.BindMaps(() => ["map-1", "map-2"], id => id == "map-2" ? map2Coords : null);

        var service = new ChartSheetExportService(
            renderers,
            coords,
            new FakeCatalog(),
            () => PaletteType.Day,
            () => ChartTheme.PaperChart);

        var ok = await service.ExportAsync(new ChartSheetExportRequest(Width: 800, Height: 600, MapId: "map-2"), ct);
        Assert.True(ok.TryGetValue(out var sheet));
        Assert.Equal("map-2", sheet!.MapId);

        var missing = await service.ExportAsync(new ChartSheetExportRequest(Width: 800, Height: 600, MapId: "map-99"), ct);
        Assert.True(missing.TryGetError(out var err));
        Assert.IsType<MapNotFound>(err);
    }

    [Fact]
    public void Service_ExtractDefaults_ReadsS101TitleDatumAndMagneticVariation()
    {
        var doc = new S101Document
        {
            Identification = new S101DatasetIdentification
            {
                DatasetName = "101US00TEST.000",
                DatasetTitle = "Nantucket Sound",
                DatasetEdition = "3",
                UpdateNumber = 1,
                DatasetReferenceDate = "20260415",
            },
            StructureInfo = new S101DatasetStructureInfo(),
            CoordinateReferenceSystems =
            [
                new S101CoordinateReferenceSystem
                {
                    Index = 2,
                    Name = "MLLW",
                    Type = S101CoordinateReferenceSystem.VerticalType,
                    VerticalDatum = new S101VerticalDatum
                    {
                        Source = S101VerticalDatum.FeatureCatalogueSource,
                        Identifier = "12",
                        Name = "mean lower low water",
                    },
                },
            ],
            FeatureTypeCatalogue = new Dictionary<ushort, string> { [10] = "MagneticVariation" },
            AttributeTypeCatalogue = new Dictionary<ushort, string>
            {
                [1] = "valueOfMagneticVariation",
                [2] = "referenceYearForMagneticVariation",
                [3] = "valueOfAnnualChangeInMagneticVariation",
            },
            InformationTypeCatalogue = new Dictionary<ushort, string>(),
            InformationAssociationCatalogue = new Dictionary<ushort, string>(),
            FeatureAssociationCatalogue = new Dictionary<ushort, string>(),
            RoleCatalogue = new Dictionary<ushort, string>(),
            Points = new Dictionary<uint, S101PointRecord>(),
            CurveSegments = new Dictionary<uint, S101CurveSegmentRecord>(),
            CompositeCurves = new Dictionary<uint, S101CompositeCurveRecord>(),
            Surfaces = new Dictionary<uint, S101SurfaceRecord>(),
            InformationTypes = new Dictionary<uint, S101InformationRecord>(),
            Features =
            [
                new S101FeatureRecord
                {
                    RecordId = 1,
                    FeatureTypeCode = 10,
                    Attributes =
                    [
                        new S101Attribute { NumericCode = 1, Value = "-14.25" },
                        new S101Attribute { NumericCode = 2, Value = "2025----" },
                        new S101Attribute { NumericCode = 3, Value = "6.5" },
                    ],
                },
            ],
        };

        var dataset = new LoadedDataset(
            new DatasetId("101US00TEST.000"),
            new SpecRef("S-101", new SpecVersion(2, 1, 0)),
            new BoundingBox(41.2, -70.4, 41.4, -70.1),
            TimeRange: null,
            new S101DatasetData(S101Dataset.FromDocument(doc)));

        var defaults = ChartSheetExportService.ExtractDefaults([dataset], new BoundingBox(41.25, -70.35, 41.35, -70.20));

        Assert.Equal("Nantucket Sound", defaults.SuggestedTitle);
        Assert.Equal("101US00TEST", defaults.ChartNumber);
        Assert.Equal("S-101 · Edition 3, Update 1 (2026-04-15)", defaults.Subtitle);
        Assert.Equal("Mean Lower Low Water", defaults.VerticalDatum);
        Assert.Equal(-14.25, defaults.MagneticVariationDegrees);
        Assert.Equal(2025, defaults.MagneticVariationYear);
        Assert.Equal(6.5, defaults.MagneticAnnualChangeArcMinutes);
        Assert.Equal("101US00TEST", defaults.SuggestedFileNameBase);
    }

    [Fact]
    public async Task DialogViewModel_ValidatesMagVarAndWritesPdfOnConfirm()
    {
        var service = CreateService();
        var savedFile = Path.Combine(_tempDir, "exported.pdf");
        string? exportedNotificationPath = null;
        bool closed = false;

        var vm = new ExportChartSheetDialogViewModel(
            service,
            pickSaveFileAsync: (_, _) => Task.FromResult<string?>(savedFile),
            close: _ => closed = true,
            onExported: p => exportedNotificationPath = p);

        // Reject invalid magnetic variation without opening file picker.
        vm.MagneticVariationText = "999";
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)vm.ExportCommand).ExecuteAsync(null);
        Assert.True(vm.HasError);
        Assert.False(closed);
        Assert.False(File.Exists(savedFile));

        // Valid variation writes a real PDF and closes dialog.
        vm.MagneticVariationText = "-14.25";
        vm.Title = "Harbour Print Sheet";
        vm.SelectedSizePreset = vm.SizePresets[1]; // 1600x1200
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)vm.ExportCommand).ExecuteAsync(null);

        Assert.False(vm.HasError);
        Assert.True(closed);
        Assert.Equal(savedFile, exportedNotificationPath);
        Assert.True(File.Exists(savedFile));
        var pdfBytes = await File.ReadAllBytesAsync(savedFile, TestContext.Current.CancellationToken);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(pdfBytes, 0, 5), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void DialogView_BindsAllControlsAndTriggersCancel()
    {
        var service = CreateService();
        bool cancelled = false;
        var vm = new ExportChartSheetDialogViewModel(
            service,
            pickSaveFileAsync: (_, _) => Task.FromResult<string?>(null),
            close: _ => cancelled = true);

        using var host = ViewHost.Show(new ExportChartSheetDialogView { DataContext = vm });

        var pdfRadio = host.Find<RadioButton>("ExportChartSheet.Format.Pdf");
        var pngRadio = host.Find<RadioButton>("ExportChartSheet.Format.Png");
        var titleBox = host.Find<TextBox>("ExportChartSheet.Title");
        var sizeCombo = host.Find<ComboBox>("ExportChartSheet.SizePreset");
        var magVarBox = host.Find<TextBox>("ExportChartSheet.MagneticVariation");
        var compassCheck = host.Find<CheckBox>("ExportChartSheet.ShowCompassRose");
        var scaleCheck = host.Find<CheckBox>("ExportChartSheet.ShowScaleBar");
        var titleBlockCheck = host.Find<CheckBox>("ExportChartSheet.ShowTitleBlock");
        var cancelButton = host.Find<Button>("ExportChartSheet.Cancel");
        var confirmButton = host.Find<Button>("ExportChartSheet.Confirm");

        Assert.True(pdfRadio.IsChecked);
        Assert.NotNull(sizeCombo.SelectedItem);
        Assert.NotNull(confirmButton);

        pngRadio.IsChecked = true;
        titleBox.Text = "Custom Chart Title";
        magVarBox.Text = "12.5";
        compassCheck.IsChecked = false;
        scaleCheck.IsChecked = false;
        titleBlockCheck.IsChecked = false;
        host.Settle();

        Assert.Equal(ChartSheetExportFormat.Png, vm.SelectedFormat);
        Assert.Equal("Custom Chart Title", vm.Title);
        Assert.Equal("12.5", vm.MagneticVariationText);
        Assert.False(vm.ShowCompassRose);
        Assert.False(vm.ShowScaleBar);
        Assert.False(vm.ShowTitleBlock);

        cancelButton.Command!.Execute(null);
        Assert.True(cancelled);
    }

    [Fact]
    public async Task McpTool_InlinePng_ReturnsImageAndMetadataBlocks()
    {
        var ct = TestContext.Current.CancellationToken;
        var tool = new ExportChartSheetTool(CreateService(theme: ChartTheme.PaperChart));

        var result = await tool.InvokeAsync(
            new ExportChartSheetToolRequest(Width: 800, Height: 600, Title: "MCP Inline"),
            ct);

        var callResult = ExportChartSheetMcpAdapter.TranslateResult(result);
        Assert.False(callResult.IsError ?? false);
        Assert.Equal(2, callResult.Content.Count);

        var imageBlock = Assert.IsType<ImageContentBlock>(callResult.Content[0]);
        Assert.Equal("image/png", imageBlock.MimeType);
        Assert.True(imageBlock.Data.Length > 0);

        var textBlock = Assert.IsType<TextContentBlock>(callResult.Content[1]);
        using var json = JsonDocument.Parse(textBlock.Text);
        Assert.Equal("png", json.RootElement.GetProperty("format").GetString());
        Assert.Equal("paper", json.RootElement.GetProperty("chartTheme").GetString());
        Assert.Equal(800, json.RootElement.GetProperty("width").GetInt32());
        Assert.Equal(600, json.RootElement.GetProperty("height").GetInt32());
        Assert.Equal("MCP Inline", json.RootElement.GetProperty("title").GetString());
    }

    [Fact]
    public async Task McpTool_PdfRequiresOutputPath_AndWritesFileWhenProvided()
    {
        var ct = TestContext.Current.CancellationToken;
        var tool = new ExportChartSheetTool(CreateService());

        var missingPath = await tool.InvokeAsync(
            new ExportChartSheetToolRequest(Format: "pdf", Width: 800, Height: 600),
            ct);
        Assert.True(missingPath.TryGetError(out var err));
        var invalid = Assert.IsType<InvalidArgument>(err);
        Assert.Equal("outputPath", invalid.Parameter);

        var outPath = Path.Combine(_tempDir, "mcp-sheet.pdf");
        var ok = await tool.InvokeAsync(
            new ExportChartSheetToolRequest(OutputPath: outPath, Width: 800, Height: 600),
            ct);

        var callResult = ExportChartSheetMcpAdapter.TranslateResult(ok);
        Assert.False(callResult.IsError ?? false);
        var textBlock = Assert.IsType<TextContentBlock>(Assert.Single(callResult.Content));
        using var json = JsonDocument.Parse(textBlock.Text);
        Assert.Equal("pdf", json.RootElement.GetProperty("format").GetString());
        Assert.Equal(Path.GetFullPath(outPath), json.RootElement.GetProperty("outputPath").GetString());
        Assert.True(File.Exists(outPath));
        var bytes = await File.ReadAllBytesAsync(outPath, ct);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5), StringComparison.Ordinal);
    }

    private static ChartSheetExportService CreateService(
        PaletteType palette = PaletteType.Day,
        ChartTheme theme = ChartTheme.PaperChart) =>
        new(
            new StaticCapabilityAccessor<IImageRenderer>(new FakeMapRenderer()),
            new StaticCapabilityAccessor<IMapCoordinateConverter>(new FakeCoordinateConverter(-122.45, 47.55, -122.30, 47.65)),
            new FakeCatalog(),
            () => palette,
            () => theme);

    private sealed class FakeCatalog : IDatasetCatalog
    {
        public IReadOnlyList<LoadedDataset> Datasets => [];
        public event EventHandler<DatasetCatalogChangedEventArgs>? Changed { add { } remove { } }
    }

    private sealed class FakeMapRenderer : IImageRenderer
    {
        public Task<byte[]?> RenderToPngAsync(int widthPx, int heightPx, double pixelDensity, CancellationToken cancellationToken = default)
        {
            using var bitmap = new SKBitmap(widthPx, heightPx, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(new SKColor(226, 243, 252));
            using var landPaint = new SKPaint { Color = new SKColor(242, 232, 192), Style = SKPaintStyle.Fill };
            canvas.DrawRect(new SKRect(0, 0, widthPx * 0.25f, heightPx * 0.35f), landPaint);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            return Task.FromResult<byte[]?>(data.ToArray());
        }
    }

    private sealed class FakeCoordinateConverter(double minLon, double minLat, double maxLon, double maxLat) : IMapCoordinateConverter
    {
        public (double Width, double Height)? TryGetViewportSizePx() => (1200, 900);

        public GeoPosition? TryScreenToWgs84(double xPx, double yPx) => new((minLat + maxLat) / 2.0, (minLon + maxLon) / 2.0);

        public GeoPosition? TryImagePixelToWgs84(double xPx, double yPx, int imageWidthPx, int imageHeightPx)
        {
            double lon = minLon + (xPx / imageWidthPx) * (maxLon - minLon);
            double lat = maxLat - (yPx / imageHeightPx) * (maxLat - minLat);
            return new GeoPosition(lat, lon);
        }
    }
}
