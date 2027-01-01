using System.Net;
using System.Text.Json;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Mcp.MutableTools;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Mcp.Tests;

public class S100MutableToolsTests
{
    [Fact]
    public void Create_WithNoCapabilities_ReturnsEmpty()
    {
        Assert.Empty(S100MutableTools.Create(presentation: null));
    }

    [Fact]
    public void Create_WithPresentation_AddsTheThreePresentationTools()
    {
        var tools = S100MutableTools.Create(PresentationAccessor(new FakeController()));

        Assert.Equal(
            new[] { "set_palette", "set_display_category", "set_display_mode" },
            tools.Select(t => t.ProtocolTool.Name).ToArray());
    }

    [Fact]
    public void Create_AddsTimeStepToolWhenTimeAccessorSupplied()
    {
        var tools = S100MutableTools.Create(
            PresentationAccessor(new FakeController()),
            time: new StaticCapabilityAccessor<ITimeController>(new FakeTime()));

        Assert.Equal(
            new[] { "set_palette", "set_display_category", "set_display_mode", "set_time_step" },
            tools.Select(t => t.ProtocolTool.Name).ToArray());
    }

    [Fact]
    public void Create_WithOnlyTime_AddsOnlyTimeStep()
    {
        var tools = S100MutableTools.Create(
            time: new StaticCapabilityAccessor<ITimeController>(new FakeTime()));

        Assert.Equal(new[] { "set_time_step" }, tools.Select(t => t.ProtocolTool.Name).ToArray());
    }

    [Fact]
    public void Create_WithCatalog_AddsOpenCloseTools()
    {
        var tools = S100MutableTools.Create(catalog: new FakeMutableCatalog());

        Assert.Equal(
            new[] { "open_dataset", "close_dataset", "close_all_datasets" },
            tools.Select(t => t.ProtocolTool.Name).ToArray());
    }

    [Fact]
    public void Create_AddsViewportToolWhenViewportAccessorSupplied()
    {
        var tools = S100MutableTools.Create(
            viewport: new StaticCapabilityAccessor<IViewportController>(new FakeViewport()));

        Assert.Equal(new[] { "set_viewport" }, tools.Select(t => t.ProtocolTool.Name).ToArray());
    }

    [Fact]
    public async Task SetViewport_RoundTripsOverTheWireAndMutatesTheController()
    {
        var host = new FakeViewport();
        var catalog = McpTestHelpers.NewCatalog();

        await using var server = new S100McpServer(catalog, new S100McpServerOptions
        {
            BindAddress = IPAddress.Loopback,
            Port = 0,
            AdditionalTools = S100MutableTools.Create(
                viewport: new StaticCapabilityAccessor<IViewportController>(host)),
        });
        await server.StartAsync(TestContext.Current.CancellationToken);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains(tools, t => t.Name == "set_viewport");

        var result = await client.CallToolAsync(
            "set_viewport",
            new Dictionary<string, object?>
            {
                ["centerLongitude"] = -1.25,
                ["centerLatitude"] = 50.5,
                ["scaleDenominator"] = 50000,
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        var json = JsonDocument.Parse(GetText(result)).RootElement;
        Assert.Equal("center", json.GetProperty("mode").GetString());
        Assert.Equal(50000, json.GetProperty("scaleDenominator").GetDouble());
        Assert.NotNull(host.Current);
        Assert.Equal(-1.25, host.Current!.CenterLongitude);
    }

    [Fact]
    public async Task RenderToImage_RoundTripsAsImageBlockPlusMetadata()
    {
        var png = new byte[] { 9, 8, 7, 6, 5 };
        var catalog = McpTestHelpers.NewCatalog();

        await using var server = new S100McpServer(catalog, new S100McpServerOptions
        {
            BindAddress = IPAddress.Loopback,
            Port = 0,
            AdditionalTools = S100MutableTools.Create(
                renderer: new StaticCapabilityAccessor<IImageRenderer>(new FakeRenderer(png))),
        });
        await server.StartAsync(TestContext.Current.CancellationToken);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains(tools, t => t.Name == "render_to_image");

        var result = await client.CallToolAsync(
            "render_to_image",
            new Dictionary<string, object?> { ["width"] = 320, ["height"] = 240 },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        var image = Assert.IsType<ModelContextProtocol.Protocol.ImageContentBlock>(result.Content[0]);
        Assert.Equal("image/png", image.MimeType);
        // The wire carries the image as base64 text; decode it back to the raw PNG bytes.
        var decoded = Convert.FromBase64String(
            System.Text.Encoding.ASCII.GetString(image.Data.Span));
        Assert.Equal(png, decoded);

        var meta = Assert.IsType<ModelContextProtocol.Protocol.TextContentBlock>(result.Content[1]);
        var json = JsonDocument.Parse(meta.Text).RootElement;
        Assert.Equal(320, json.GetProperty("width").GetInt32());
        Assert.Equal(240, json.GetProperty("height").GetInt32());
        Assert.Equal(png.Length, json.GetProperty("byteLength").GetInt32());
    }

    [Fact]
    public async Task SetPalette_RoundTripsOverTheWireAndMutatesTheController()
    {
        var host = new FakeController();
        var catalog = McpTestHelpers.NewCatalog();

        await using var server = new S100McpServer(catalog, new S100McpServerOptions
        {
            BindAddress = IPAddress.Loopback,
            Port = 0,
            AdditionalTools = S100MutableTools.Create(PresentationAccessor(host)),
        });
        await server.StartAsync(TestContext.Current.CancellationToken);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains(tools, t => t.Name == "set_palette");

        var result = await client.CallToolAsync(
            "set_palette",
            new Dictionary<string, object?> { ["palette"] = "Night" },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        var json = JsonDocument.Parse(GetText(result)).RootElement;
        Assert.Equal("Night", json.GetProperty("palette").GetString());
        Assert.Equal("Day", json.GetProperty("previous").GetString());
        Assert.Equal(PaletteType.Night, host.Current.Palette);
    }

    [Fact]
    public async Task SetPalette_InvalidValue_ReturnsStructuredError()
    {
        var host = new FakeController();
        var catalog = McpTestHelpers.NewCatalog();

        await using var server = new S100McpServer(catalog, new S100McpServerOptions
        {
            BindAddress = IPAddress.Loopback,
            Port = 0,
            AdditionalTools = S100MutableTools.Create(PresentationAccessor(host)),
        });
        await server.StartAsync(TestContext.Current.CancellationToken);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync(
            "set_palette",
            new Dictionary<string, object?> { ["palette"] = "Purple" },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        var json = JsonDocument.Parse(GetText(result)).RootElement;
        Assert.Equal("invalid_argument", json.GetProperty("code").GetString());
        Assert.Equal(PaletteType.Day, host.Current.Palette); // unchanged
    }

    [Fact]
    public async Task SetCatalogueVersion_RoundTripsOverTheWireWithEachChartsEdition()
    {
        var host = new FakeEditions();
        var catalog = McpTestHelpers.NewCatalog();

        await using var server = new S100McpServer(catalog, new S100McpServerOptions
        {
            BindAddress = IPAddress.Loopback,
            Port = 0,
            AdditionalTools = S100MutableTools.Create(
                catalogueEditions: new StaticCapabilityAccessor<ICatalogueEditionController>(host)),
        });
        await server.StartAsync(TestContext.Current.CancellationToken);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync(
            "set_catalogue_version",
            new Dictionary<string, object?> { ["catalogueVersion"] = "2.0.0" },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        var json = JsonDocument.Parse(GetText(result)).RootElement;
        Assert.Equal("S-101", json.GetProperty("spec").GetString());
        Assert.Equal("2.0.0", json.GetProperty("catalogueVersion").GetString());
        Assert.Equal("latest", json.GetProperty("previous").GetString());
        Assert.Equal(["2.1.0", "2.0.0"], json.GetProperty("bundled").EnumerateArray().Select(v => v.GetString()));
        var chart = Assert.Single(json.GetProperty("datasets").EnumerateArray());
        Assert.Equal("chart", chart.GetProperty("id").GetString());
        Assert.Equal("2.0.0", chart.GetProperty("drawnWith").GetString());
        Assert.Equal("2.1.0", chart.GetProperty("declared").GetString());
        Assert.Equal("pinned", chart.GetProperty("reason").GetString());
        Assert.True(chart.GetProperty("olderThanChart").GetBoolean());
        Assert.Equal(0, chart.GetProperty("valuesNotInEdition").GetInt32());
        Assert.Equal("S-101 2.0.0 (made for 2.1.0)", chart.GetProperty("description").GetString());
    }

    [Fact]
    public async Task SetCatalogueVersion_ReportsTheValuesAConvertedChartLeavesOut()
    {
        var host = new FakeEditions(declared: new(2, 0, 0), valuesNotInEdition: 4);
        await using var server = new S100McpServer(McpTestHelpers.NewCatalog(), new S100McpServerOptions
        {
            BindAddress = IPAddress.Loopback,
            Port = 0,
            AdditionalTools = S100MutableTools.Create(
                catalogueEditions: new StaticCapabilityAccessor<ICatalogueEditionController>(host)),
        });
        await server.StartAsync(TestContext.Current.CancellationToken);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync(
            "set_catalogue_version",
            new Dictionary<string, object?> { ["catalogueVersion"] = "latest" },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        var chart = Assert.Single(JsonDocument.Parse(GetText(result)).RootElement.GetProperty("datasets").EnumerateArray());
        Assert.True(chart.GetProperty("converted").GetBoolean());
        Assert.Equal(4, chart.GetProperty("valuesNotInEdition").GetInt32());
    }

    [Fact]
    public async Task SetChartTheme_RoundTripsOverTheWire()
    {
        var host = new FakeChartTheme();
        await using var server = new S100McpServer(McpTestHelpers.NewCatalog(), new S100McpServerOptions
        {
            BindAddress = IPAddress.Loopback,
            Port = 0,
            AdditionalTools = S100MutableTools.Create(
                chartTheme: new StaticCapabilityAccessor<IChartThemeController>(host)),
        });
        await server.StartAsync(TestContext.Current.CancellationToken);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync(
            "set_chart_theme",
            new Dictionary<string, object?> { ["chartTheme"] = "paper" },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        var json = JsonDocument.Parse(GetText(result)).RootElement;
        Assert.Equal("paper", json.GetProperty("chartTheme").GetString());
        Assert.Equal("ecdis", json.GetProperty("previous").GetString());
        Assert.Equal(["chart-1", "enc-2"], json.GetProperty("datasets").EnumerateArray().Select(d => d.GetString()));
        Assert.Equal(ChartTheme.PaperChart, host.CurrentTheme);
    }

    private sealed class FakeChartTheme : IChartThemeController
    {
        public ChartTheme CurrentTheme { get; private set; } = ChartTheme.Ecdis;

        public Task<IReadOnlyList<string>> SetThemeAsync(ChartTheme theme, CancellationToken cancellationToken = default)
        {
            CurrentTheme = theme;
            return Task.FromResult<IReadOnlyList<string>>(["chart-1", "enc-2"]);
        }
    }

    private sealed class FakeEditions(EncDotNet.S100.Core.SpecVersion? declared = null, int valuesNotInEdition = 0) : ICatalogueEditionController
    {
        private static readonly EncDotNet.S100.Core.SpecVersion[] Bundled = [new(2, 0, 0), new(2, 1, 0)];
        private EncDotNet.S100.Core.CatalogueEditionPolicy _policy;

        public IReadOnlyList<string> VersionedProducts { get; } = ["S-101"];

        public IReadOnlyList<EncDotNet.S100.Core.SpecVersion> GetBundledVersions(string product) => Bundled;

        public EncDotNet.S100.Core.CatalogueEditionPolicy GetPolicy(string product) => _policy;

        public Task<IReadOnlyList<CatalogueEditionInUse>> SetPolicyAsync(
            string product, EncDotNet.S100.Core.CatalogueEditionPolicy policy, CancellationToken cancellationToken = default)
        {
            _policy = policy;
            var choice = EncDotNet.S100.Core.CatalogueEditionChoice.Resolve(policy, Bundled, declared ?? new(2, 1, 0));
            return Task.FromResult<IReadOnlyList<CatalogueEditionInUse>>([new CatalogueEditionInUse("chart", choice, choice.IsConverted ? valuesNotInEdition : 0)]);
        }
    }

    private static string GetText(ModelContextProtocol.Protocol.CallToolResult result)
    {
        var block = Assert.IsType<ModelContextProtocol.Protocol.TextContentBlock>(
            result.Content[0]);
        return block.Text;
    }

    private static ICapabilityAccessor<IPresentationController> PresentationAccessor(
        IPresentationController controller)
        => new StaticCapabilityAccessor<IPresentationController>(controller);

    private sealed class FakeController : IPresentationController
    {
        public MapPresentationState Current { get; private set; } = MapPresentationState.Default;

        public Task SetPresentationAsync(
            MapPresentationState presentation, CancellationToken cancellationToken = default)
        {
            Current = presentation;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeTime : ITimeController
    {
        public DateTime? Current => null;

        public IReadOnlyList<DateTime> AvailableSteps { get; } = Array.Empty<DateTime>();

        public Task SetTimeAsync(DateTime time, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class FakeViewport : IViewportController
    {
        public MapViewport? Current { get; private set; }

        public void Set(MapViewport viewport) => Current = viewport;

        public void SetToBounds(BoundingBox bounds)
            => Current = new MapViewport(
                (bounds.WestLongitude + bounds.EastLongitude) / 2.0,
                (bounds.SouthLatitude + bounds.NorthLatitude) / 2.0,
                1.0);
    }

    private sealed class FakeRenderer(byte[] png) : IImageRenderer
    {
        public Task<byte[]?> RenderToPngAsync(
            int widthPx, int heightPx, double pixelDensity, CancellationToken cancellationToken = default)
            => Task.FromResult<byte[]?>(png);
    }

    private sealed class FakeMutableCatalog : IMutableDatasetCatalog
    {
        public IReadOnlyList<EncDotNet.S100.Datasets.Pipelines.Catalog.LoadedDataset> Datasets { get; } = [];

        public event EventHandler<EncDotNet.S100.Datasets.Pipelines.Catalog.DatasetCatalogChangedEventArgs>? Changed
        {
            add { }
            remove { }
        }

        public Task<DatasetLoadOutcome> LoadAsync(
            string path, string? specHint = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new DatasetLoadOutcome(
                path, DatasetSourceKind.File, [], TimedOut: false));

        public IReadOnlyList<EncDotNet.S100.Datasets.Pipelines.Catalog.RemovedDataset> Remove(EncDotNet.S100.Datasets.Pipelines.Catalog.DatasetId id) => [];

        public IReadOnlyList<EncDotNet.S100.Datasets.Pipelines.Catalog.RemovedDataset> RemoveAll() => [];
    }
}
