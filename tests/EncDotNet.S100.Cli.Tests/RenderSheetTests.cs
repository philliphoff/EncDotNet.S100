using System.Text;
using EncDotNet.S100.Cli.Infrastructure;
using SkiaSharp;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// Covers <c>s100 render --sheet</c>, paper-chart surround options, and
/// <c>--format pdf</c> / <c>.pdf</c> export.
/// </summary>
public sealed class RenderSheetTests
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static string FixturePath(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "TestData", fileName);

    [Theory]
    [InlineData("--dpi", "0")]
    [InlineData("--dpi", "-72")]
    [InlineData("--dpi", "5000")]
    [InlineData("--magnetic-variation", "200")]
    [InlineData("--magnetic-variation", "-181")]
    public void Render_rejects_invalid_sheet_option_values(string flag, string value)
    {
        var dataset = FixturePath("marine_curve.gml");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        var output = Path.Combine(Path.GetTempPath(), $"s100-sheet-val-{Guid.NewGuid():N}.png");
        int exit = CliApp.Build().Run(
            ["render", dataset, output, "--sheet", flag, value],
            TestContext.Current.CancellationToken);

        Assert.NotEqual(0, exit);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Render_rejects_sheet_combined_with_format_json()
    {
        var dataset = FixturePath(Path.Combine("S124", "navwarn_surface.gml"));
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        var output = Path.Combine(Path.GetTempPath(), $"s100-sheet-json-{Guid.NewGuid():N}.json");
        int exit = CliApp.Build().Run(
            ["render", dataset, output, "--sheet", "--format", "json"],
            TestContext.Current.CancellationToken);

        Assert.NotEqual(0, exit);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Render_rejects_format_pdf_conflicting_with_png_extension()
    {
        var dataset = FixturePath("marine_curve.gml");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        var output = Path.Combine(Path.GetTempPath(), $"s100-pdf-conflict-{Guid.NewGuid():N}.png");
        int exit = CliApp.Build().Run(
            ["render", dataset, output, "--format", "pdf"],
            TestContext.Current.CancellationToken);

        Assert.NotEqual(0, exit);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Render_rejects_format_png_conflicting_with_pdf_extension()
    {
        var dataset = FixturePath("marine_curve.gml");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        var output = Path.Combine(Path.GetTempPath(), $"s100-png-conflict-{Guid.NewGuid():N}.pdf");
        int exit = CliApp.Build().Run(
            ["render", dataset, output, "--format", "png"],
            TestContext.Current.CancellationToken);

        Assert.NotEqual(0, exit);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Render_writes_standalone_pdf_from_extension_without_sheet()
    {
        var dataset = FixturePath("marine_curve.gml");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        var output = Path.Combine(Path.GetTempPath(), $"s100-standalone-{Guid.NewGuid():N}.pdf");
        try
        {
            int exit = CliApp.Build().Run(
                ["render", dataset, output, "--width", "640", "--height", "480", "--dpi", "150"],
                TestContext.Current.CancellationToken);

            Assert.Equal(0, exit);
            Assert.True(File.Exists(output));

            var bytes = File.ReadAllBytes(output);
            Assert.True(bytes.Length > 512);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
        }
        finally
        {
            if (File.Exists(output))
                File.Delete(output);
        }
    }

    [Fact]
    public void Render_honours_explicit_format_pdf_without_extension()
    {
        var dataset = FixturePath("marine_curve.gml");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        var output = Path.Combine(Path.GetTempPath(), $"s100-explicit-pdf-{Guid.NewGuid():N}");
        try
        {
            int exit = CliApp.Build().Run(
                ["render", dataset, output, "--format", "pdf", "--width", "480", "--height", "360"],
                TestContext.Current.CancellationToken);

            Assert.Equal(0, exit);
            Assert.True(File.Exists(output));

            var bytes = File.ReadAllBytes(output);
            Assert.True(bytes.Length > 512);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
        }
        finally
        {
            if (File.Exists(output))
                File.Delete(output);
        }
    }

    [Fact]
    public void Render_s101_with_paper_theme_and_sheet_writes_png_and_pdf()
    {
        var dataset = FixturePath(Path.Combine("S101", "101AA00DS0008.000"));
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        var pngOut = Path.Combine(Path.GetTempPath(), $"s100-paper-sheet-{Guid.NewGuid():N}.png");
        var pdfOut = Path.Combine(Path.GetTempPath(), $"s100-paper-sheet-{Guid.NewGuid():N}.pdf");
        try
        {
            int pngExit = CliApp.Build().Run(
                [
                    "render", dataset, pngOut,
                    "--chart-theme", "paper",
                    "--sheet",
                    "--title", "Sample Paper Chart",
                    "--magnetic-variation", "14.5",
                    "--dpi", "150",
                    "--width", "1024",
                    "--height", "768",
                ],
                TestContext.Current.CancellationToken);

            Assert.Equal(0, pngExit);
            Assert.True(File.Exists(pngOut));

            var pngBytes = File.ReadAllBytes(pngOut);
            Assert.Equal(PngSignature, pngBytes[..PngSignature.Length]);

            using var bitmap = SKBitmap.Decode(pngBytes);
            Assert.NotNull(bitmap);
            Assert.Equal(1024, bitmap.Width);
            Assert.Equal(768, bitmap.Height);

            int pdfExit = CliApp.Build().Run(
                [
                    "render", dataset, pdfOut,
                    "--chart-theme", "paper",
                    "--sheet",
                    "--title", "Sample Paper Chart",
                    "--magnetic-variation", "-8.25",
                    "--dpi", "300",
                    "--width", "1024",
                    "--height", "768",
                ],
                TestContext.Current.CancellationToken);

            Assert.Equal(0, pdfExit);
            Assert.True(File.Exists(pdfOut));

            var pdfBytes = File.ReadAllBytes(pdfOut);
            Assert.True(pdfBytes.Length > 1024);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdfBytes, 0, 5));
        }
        finally
        {
            if (File.Exists(pngOut))
                File.Delete(pngOut);
            if (File.Exists(pdfOut))
                File.Delete(pdfOut);
        }
    }

    [Fact]
    public void Render_sheet_honours_toggle_flags_and_night_palette()
    {
        var dataset = FixturePath("US5MA1BO.000");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        var output = Path.Combine(Path.GetTempPath(), $"s100-sheet-toggles-{Guid.NewGuid():N}.png");
        try
        {
            int exit = CliApp.Build().Run(
                [
                    "render", dataset, output,
                    "--chart-theme", "paper",
                    "--sheet",
                    "--palette", "night",
                    "--no-compass-rose",
                    "--no-scale-bar",
                    "--no-title-block",
                    "--width", "800",
                    "--height", "600",
                ],
                TestContext.Current.CancellationToken);

            Assert.Equal(0, exit);
            Assert.True(File.Exists(output));

            using var bitmap = SKBitmap.Decode(output);
            Assert.NotNull(bitmap);
            Assert.Equal(800, bitmap.Width);
            Assert.Equal(600, bitmap.Height);

            // Night paper margin should be dark.
            var corner = bitmap.GetPixel(4, 4);
            Assert.True(corner.Red < 40 && corner.Green < 40 && corner.Blue < 40,
                $"Expected dark night sheet margin, got {corner}.");
        }
        finally
        {
            if (File.Exists(output))
                File.Delete(output);
        }
    }
}
