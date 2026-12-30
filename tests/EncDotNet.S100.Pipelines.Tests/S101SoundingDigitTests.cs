using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.Testing.Scenarios.Writers;
using EncDotNet.S100.TestSupport;
using SkiaSharp;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// S-101 soundings drawn by the bundled rules: one symbol per digit, which the
/// 2.1.0 catalogue (SNDFRM04, SOUNDG03) moves together with a single
/// <c>LocalOffset</c>. Moving only the first digit draws it over the second,
/// so 10.3 m reads as 8.3 m.
/// </summary>
public sealed class S101SoundingDigitTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "encdotnet-s101-sounding-tests", Path.GetRandomFileName());

    public S101SoundingDigitTests() => Directory.CreateDirectory(_root);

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

    public static TheoryData<double, int> Depths => new()
    {
        { 8.4, 2 },
        { 10.3, 3 },
        { 23.5, 3 },
        { 45, 2 },
        { 123, 3 },
        { 223, 3 },
    };

    [Theory]
    [MemberData(nameof(Depths))]
    public async Task Every_digit_of_a_sounding_has_the_same_offset(double depth, int digits)
    {
        using var features = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
        var processor = OpenCell(features, depth);

        var portrayal = await processor.BuildVectorPortrayalAsync(new RenderContext(), TestContext.Current.CancellationToken);

        var symbols = portrayal.SubLayers.SelectMany(l => l.Instructions).OfType<PointInstruction>()
            .Where(p => p.SymbolReference?.StartsWith("SOUND", StringComparison.Ordinal) == true)
            .ToList();
        Assert.Equal(digits, symbols.Count);
        Assert.Single(symbols.Select(p => (p.LocalOffsetX, p.LocalOffsetY)).Distinct());
    }

    [Theory]
    [MemberData(nameof(Depths))]
    public async Task The_digits_of_a_sounding_are_drawn_side_by_side(double depth, int digits)
    {
        using var features = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
        var processor = OpenCell(features, depth);

        // Large enough to leave blank columns between two digits. The offset
        // doesn't grow with the symbols, so at a much larger scale a digit
        // that moved alone would no longer reach the next one.
        var context = new RenderContext
        {
            SymbolScale = 2,
            Viewport = new Viewport
            {
                MinLatitude = 49.999,
                MaxLatitude = 50.001,
                MinLongitude = -0.0015,
                MaxLongitude = 0.0015,
                WidthPixels = 300,
                HeightPixels = 300,
                ScaleDenominator = 2000,
            },
        };
        using var bitmap = await processor.RenderHeadlessAsync(
            300, 300, context, RgbaColor.FromHex("#FFFFFF"), TestContext.Current.CancellationToken);

        Assert.Equal(digits, InkRuns(bitmap));
    }

    /// <summary>The number of groups of adjacent pixel columns with ink in them.</summary>
    private static int InkRuns(SKBitmap bitmap)
    {
        var runs = 0;
        var inRun = false;
        for (var x = 0; x < bitmap.Width; x++)
        {
            var ink = Enumerable.Range(0, bitmap.Height).Any(y => bitmap.GetPixel(x, y) != SKColors.White);
            if (ink && !inRun)
                runs++;
            inRun = ink;
        }

        return runs;
    }

    private S101DatasetProcessor OpenCell(FeatureCatalogueManager features, double depth)
    {
        var builder = new S101DocumentBuilder(agency: 550, subdivision: 1);
        builder.AddSoundings([(new GeoPosition(50.0, 0.0), depth)]);
        var document = builder.Build(new S101DatasetIdentification
        {
            RecordName = 10,
            RecordId = 1,
            EncodingSpecification = "S-100 Part 10a",
            EncodingSpecificationEdition = "5.2",
            ProductSpecification = "INT.IHO.S-101.2.0",
            ProductSpecificationEdition = "2.0.0",
            ApplicationProfile = "1",
            DatasetName = "101AA00SOUND.000",
            DatasetTitle = "Synthetic sounding cell, " + depth.ToString(CultureInfo.InvariantCulture) + " m",
            DatasetReferenceDate = "20260101",
            DatasetLanguage = "eng",
            DatasetAbstract = "SYNTHETIC test data. Not for navigation.",
            DatasetEdition = "1",
        });
        var path = Path.Combine(_root, "101AA00SOUND.000");
        S101DocumentWriter.WriteToFile(path, document);

        var catalogues = new PortrayalCatalogueManager();
        catalogues.SetSource("S-101", Specification.CreatePortrayalCatalogueSource("S-101"));
        return new S101DatasetProcessor(path, catalogues, TestLuaEngine.Create(), features);
    }
}
