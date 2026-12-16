namespace EncDotNet.S100.VisualRegression.Tests;

/// <summary>
/// Visual regression tests for S-127 marine resources & services rendering.
/// One test per geometry kind (point / curve / surface), a mixed dataset and
/// a dataset with information types and associations.
/// </summary>
public sealed class S127RenderingTests
{
    [Theory]
    // Unlabelled line work and symbols: no macOS/Linux drift measured.
    [InlineData("marine_point.gml", 180, 0.25)]     // ink ~370 px
    [InlineData("marine_curve.gml", 750, 0.25)]     // ink ~1 540 px
    [InlineData("marine_surface.gml", 3_000, 0.25)] // ink ~6 100 px
    [InlineData("marine_mixed.gml", 1_500, 0.25)]   // ink ~3 150 px
    // Two names placed by the Lua rules (the text path asks the host for the
    // TextAssociation feature association): labelled, so a wider budget for
    // glyph drift between platforms.
    [InlineData("marine_relationships.gml", 1_500, 0.5)]
    public Task MarineService(string fileName, int minimumInkPixels, double maxDifferentInkFraction)
    {
        var path = Path.Combine(TestHelpers.DatasetsRoot, "S127", fileName);
        Assert.SkipUnless(File.Exists(path), $"S-127 test dataset not present: {path}");

        using var harness = new RenderHarness();
        var bitmap = harness.Render(path, new HarnessOptions
        {
            Width = 600,
            Height = 600,
        });

        // Sparse render: hold it to a share of its own ink rather than the
        // default 5 % of the image, which exceeds all the ink present.
        return TestHelpers.VerifySparseBitmap(bitmap, minimumInkPixels, maxDifferentInkFraction)
            .UseParameters(Path.GetFileNameWithoutExtension(fileName));
    }
}
