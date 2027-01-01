using EncDotNet.S100.Cli.Commands;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// <c>s100 mcp serve</c>'s <c>set_chart_theme</c> host and CLI
/// <c>--chart-theme</c> validation on <c>mcp serve</c> and
/// <c>reference export</c>.
/// </summary>
public sealed class HeadlessChartThemeControllerTests
{
    private static string Cell => Path.Combine(AppContext.BaseDirectory, "TestData", "S101", "101AA00DS0022.000");

    [Fact]
    public async Task Switching_theme_reopens_s101_chart_and_changes_rendered_png()
    {
        Assert.SkipUnless(File.Exists(Cell), $"Fixture not found: {Cell}");
        var ct = TestContext.Current.CancellationToken;
        using var factory = BundledDatasetProcessorFactory.Create();
        using var catalog = new HeadlessMutableCatalog(transforms: null, factory);
        var outcome = await catalog.LoadAsync(Cell, cancellationToken: ct);
        var id = Assert.Single(outcome.Added);
        var before = Assert.Single(catalog.RenderProcessors);

        using var session = new HeadlessS100Session(catalog);
        var ecdisPng = await ((IImageRenderer)session).RenderToPngAsync(128, 128, pixelDensity: 1.0, cancellationToken: ct);
        Assert.NotNull(ecdisPng);

        var controller = new HeadlessChartThemeController(factory, catalog);
        Assert.Equal(ChartTheme.Ecdis, controller.CurrentTheme);

        var datasets = await controller.SetThemeAsync(ChartTheme.PaperChart, ct);

        Assert.Equal([id.Value], datasets);
        Assert.Equal(ChartTheme.PaperChart, controller.CurrentTheme);
        Assert.Equal(id, Assert.Single(catalog.Datasets).Id);
        var after = Assert.IsType<S101DatasetProcessor>(Assert.Single(catalog.RenderProcessors));
        Assert.NotSame(before, after);

        var paperPng = await ((IImageRenderer)session).RenderToPngAsync(128, 128, pixelDensity: 1.0, cancellationToken: ct);
        Assert.NotNull(paperPng);
        Assert.False(ecdisPng.AsSpan().SequenceEqual(paperPng), "Expected PaperChart PNG to differ from ECDIS PNG.");
    }

    [Fact]
    public async Task Setting_the_active_theme_reopens_nothing()
    {
        Assert.SkipUnless(File.Exists(Cell), $"Fixture not found: {Cell}");
        var ct = TestContext.Current.CancellationToken;
        using var factory = BundledDatasetProcessorFactory.Create();
        using var catalog = new HeadlessMutableCatalog(transforms: null, factory);
        var outcome = await catalog.LoadAsync(Cell, cancellationToken: ct);
        var id = Assert.Single(outcome.Added);
        var before = Assert.Single(catalog.RenderProcessors);
        var controller = new HeadlessChartThemeController(factory, catalog);

        var datasets = await controller.SetThemeAsync(ChartTheme.Ecdis, ct);

        Assert.Same(before, Assert.Single(catalog.RenderProcessors));
        Assert.Equal([id.Value], datasets);
        Assert.Equal(ChartTheme.Ecdis, controller.CurrentTheme);
    }

    [Fact]
    public void Mcp_serve_validates_chart_theme_option()
    {
        Assert.Equal("ecdis", new McpServeCommand.Settings().ChartTheme);
        Assert.True(new McpServeCommand.Settings { ChartTheme = "paper" }.Validate().Successful);
        Assert.True(new McpServeCommand.Settings { ChartTheme = "paper-chart" }.Validate().Successful);
        Assert.False(new McpServeCommand.Settings { ChartTheme = "sepia" }.Validate().Successful);
    }

    [Fact]
    public void Reference_export_validates_chart_theme_option()
    {
        Assert.Equal("ecdis", new ReferenceExportCommand.Settings().ChartTheme);
        Assert.True(new ReferenceExportCommand.Settings { Out = "/tmp/out", ChartTheme = "paper" }.Validate().Successful);
        Assert.False(new ReferenceExportCommand.Settings { Out = "/tmp/out", ChartTheme = "sepia" }.Validate().Successful);
    }
}
