using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Tests;

/// <summary>
/// End-to-end facade tests for <see cref="ChartTheme.PaperChart"/> rendering on
/// S-57 / S-101 datasets.
/// </summary>
public sealed class PaperChartThemeFacadeTests
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static string? FindS57Fixture()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "tests", "datasets", "S57", "US5MA1BO", "US5MA1BO.000");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return null;
    }

    [Fact]
    public async Task RenderAsync_WithPaperChartTheme_ProducesDistinctPngFromEcdis()
    {
        var ct = TestContext.Current.CancellationToken;
        var fixture = FindS57Fixture();
        Assert.SkipUnless(fixture is not null, "S-57 fixture US5MA1BO.000 not present.");

        using var dataset = S100Dataset.Open(fixture);
        using var renderer = new PngS100DatasetRenderer();

        var ecdisPng = await renderer.RenderAsync(
            dataset,
            new S100RendererOptions { Width = 320, Height = 240, ChartTheme = ChartTheme.Ecdis },
            ct);
        var paperDayPng = await renderer.RenderAsync(
            dataset,
            new S100RendererOptions { Width = 320, Height = 240, Palette = PaletteType.Day, ChartTheme = ChartTheme.PaperChart },
            ct);
        var paperNightPng = await renderer.RenderAsync(
            dataset,
            new S100RendererOptions { Width = 320, Height = 240, Palette = PaletteType.Night, ChartTheme = ChartTheme.PaperChart },
            ct);

        Assert.Equal(PngSignature, ecdisPng[..8]);
        Assert.Equal(PngSignature, paperDayPng[..8]);
        Assert.Equal(PngSignature, paperNightPng[..8]);
        Assert.False(ecdisPng.AsSpan().SequenceEqual(paperDayPng));
        Assert.False(paperDayPng.AsSpan().SequenceEqual(paperNightPng));
    }

    [Fact]
    public void S100PortrayalCatalogue_PaperChart_CreatesCustomOverlaySource()
    {
        var pc = S100PortrayalCatalogue.PaperChart();
        Assert.NotNull(pc);
        Assert.Throws<NotSupportedException>(() => S100PortrayalCatalogue.PaperChart("S-124"));
    }
}
