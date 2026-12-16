namespace EncDotNet.S100.VisualRegression.Tests;

/// <summary>
/// Visual regression tests for S-122 marine protected areas rendering through
/// the bundled S-122 2.0.0 Lua portrayal catalogue. The official sample
/// (<c>122TESTDATASET.gml</c>) has <c>MarineProtectedArea</c>,
/// <c>RestrictedArea</c> and <c>VesselTrafficServiceArea</c>; the synthetic
/// <c>synthetic_ed2_lua.gml</c> adds <c>InformationArea</c>, a curve
/// <c>MarineProtectedArea</c>, a feature name and a fixed date range.
/// </summary>
public sealed class S122RenderingTests
{
    [Theory]
    // Ink ~1 450 px. Line work only: macOS/Linux drift measured at 2 px.
    [InlineData("122TESTDATASET.gml", 700, 0.25)]
    [InlineData("synthetic_ed2_lua.gml", 700, 0.25)]
    public Task MarineProtectedArea(string fileName, int minimumInkPixels, double maxDifferentInkFraction)
    {
        var path = Path.Combine(TestHelpers.DatasetsRoot, "S122", fileName);
        Assert.SkipUnless(File.Exists(path), $"S-122 test dataset not present: {path}");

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
