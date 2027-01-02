using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.VisualRegression.Tests;

/// <summary>
/// Visual regression tests for <see cref="ChartTheme.PaperChart"/> across S-57
/// and native S-101 fixtures, covering INT 1 typography (hydrographic italics,
/// subscript fractional soundings, magenta regulatory annotations, upright land
/// names), depth-contour line knockouts, translucent TSS styling, wavy
/// submarine cables, beaded submarine pipelines, light flares and sector arcs,
/// and Day/Night palettes.
/// </summary>
public sealed class PaperChartRenderingTests
{
    [Fact]
    public Task S57_DayPalette_DetailWithSoundingsAndContours()
    {
        var path = Path.Combine(TestHelpers.DatasetsRoot, "S57", "US5MA1BO", "US5MA1BO.000");
        Assert.SkipUnless(File.Exists(path), $"S-57 test dataset not present: {path}");

        using var harness = new RenderHarness(ChartTheme.PaperChart);
        var bitmap = harness.Render(path, new HarnessOptions
        {
            Width = 800,
            Height = 600,
            Palette = PaletteType.Day,
            DisplayCategory = null,
            Viewport = new GeographicBounds(West: -70.3325, South: 41.2775, East: -70.2925, North: 41.2975),
        });

        // Match S57RenderingTests' platform tolerance for bimodal non-macOS Skia SIMD rastering (#294).
        var maxDifferentPixelFraction = OperatingSystem.IsMacOS() ? 0.05 : 0.10;
        return TestHelpers.VerifyBitmap(bitmap, maxDifferentPixelFraction);
    }

    [Fact]
    public Task S57_NightPalette_Overview()
    {
        var path = Path.Combine(TestHelpers.DatasetsRoot, "S57", "US5MA1BO", "US5MA1BO.000");
        Assert.SkipUnless(File.Exists(path), $"S-57 test dataset not present: {path}");

        using var harness = new RenderHarness(ChartTheme.PaperChart);
        var bitmap = harness.Render(path, new HarnessOptions
        {
            Width = 800,
            Height = 600,
            Palette = PaletteType.Night,
            DisplayCategory = null,
            BackgroundColor = 0xFF0A141Cu,
        });

        var maxDifferentPixelFraction = OperatingSystem.IsMacOS() ? 0.05 : 0.10;
        return TestHelpers.VerifyBitmap(bitmap, maxDifferentPixelFraction);
    }

    [Fact]
    public Task S101_TrafficSeparationScheme_DayPalette()
    {
        var path = Path.Combine(TestHelpers.DatasetsRoot, "S101", "S-101", "DATASET_FILES", "101AA00DS0015.000");
        Assert.SkipUnless(File.Exists(path), $"S-101 test dataset not present: {path}");

        using var harness = new RenderHarness(ChartTheme.PaperChart);
        var bitmap = harness.Render(path, new HarnessOptions
        {
            Width = 800,
            Height = 600,
            Palette = PaletteType.Day,
            DisplayCategory = null,
            Viewport = new GeographicBounds(West: 62.510, South: -32.460, East: 62.590, North: -32.400),
        });

        return TestHelpers.VerifyBitmap(bitmap);
    }

    [Fact]
    public Task S101_SubmarineCables_DayPalette()
    {
        var path = Path.Combine(TestHelpers.DatasetsRoot, "S101", "S-101", "DATASET_FILES", "101AA00DS0014.000");
        Assert.SkipUnless(File.Exists(path), $"S-101 test dataset not present: {path}");

        using var harness = new RenderHarness(ChartTheme.PaperChart);
        var bitmap = harness.Render(path, new HarnessOptions
        {
            Width = 800,
            Height = 600,
            Palette = PaletteType.Day,
            DisplayCategory = null,
            Viewport = new GeographicBounds(West: 62.335, South: -32.365, East: 62.395, North: -32.320),
        });

        return TestHelpers.VerifyBitmap(bitmap);
    }

    [Fact]
    public Task S101_LightsAndFlares_DayPalette()
    {
        var path = Path.Combine(TestHelpers.DatasetsRoot, "S101", "S-101", "DATASET_FILES", "101AA00DS0019.000");
        Assert.SkipUnless(File.Exists(path), $"S-101 test dataset not present: {path}");

        using var harness = new RenderHarness(ChartTheme.PaperChart);
        var bitmap = harness.Render(path, new HarnessOptions
        {
            Width = 800,
            Height = 600,
            Palette = PaletteType.Day,
            DisplayCategory = null,
            Viewport = new GeographicBounds(West: 62.835, South: -32.220, East: 62.915, North: -32.160),
        });

        return TestHelpers.VerifyBitmap(bitmap);
    }

    [Fact]
    public Task S101_SubmarinePipelines_DayPalette()
    {
        var path = Path.Combine(TestHelpers.DatasetsRoot, "S101", "S-101", "DATASET_FILES", "101AA00DS0014.000");
        Assert.SkipUnless(File.Exists(path), $"S-101 test dataset not present: {path}");

        using var harness = new RenderHarness(ChartTheme.PaperChart);
        var bitmap = harness.Render(path, new HarnessOptions
        {
            Width = 800,
            Height = 600,
            Palette = PaletteType.Day,
            DisplayCategory = null,
            Viewport = new GeographicBounds(West: 62.335, South: -32.415, East: 62.410, North: -32.365),
        });

        return TestHelpers.VerifyBitmap(bitmap);
    }
}
