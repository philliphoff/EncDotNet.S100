using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Datasets.Pipelines.Reference;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Renderers.Skia;
using SkiaSharp;

namespace EncDotNet.S100.Pipelines.Tests.Reference;

/// <summary>
/// Chart reference draws a feature type led by an area fill pattern as an
/// inset, edged area patch, the same shape as a colour fill's patch (#1682),
/// while the Legend's fill rows still fill their box. Against the bundled
/// S-101 catalogues.
/// </summary>
public sealed class PatternFillPatchTests
{
    // A Chart reference tile: 40 px with 14 % padding, as the viewer and the
    // HTML export draw it.
    private const int Tile = 40;
    private const float Padding = Tile * 0.14f;
    private const float Scale = 2f;

    // S-101's feature types led by an area fill pattern (see
    // LeadGlyphAuditTests), and an area fill's own Reference tab entry.
    [Theory]
    [InlineData("SeabedArea")]
    [InlineData("QualityOfBathymetricData")]
    [InlineData("DRGARE01")]
    public async Task A_pattern_fill_feature_type_leads_with_an_inset_patch(string code)
    {
        var ct = TestContext.Current.CancellationToken;
        var index = await ChartReferenceFixture.GetAsync("S-101");
        var (_, portrayal) = await ChartReferenceFixture.OpenAsync("S-101", ct);
        using var _ = portrayal;
        var artwork = new ChartReferenceArtwork(portrayal);

        var lead = index.Items.FirstOrDefault(i => i.Key.Kind == ReferenceKind.AreaFill && i.Key.Code == code) is { } item
            ? LeadGlyph.For(item)
            : LeadGlyph.For(Feature(index, code), index, simplifiedSymbols: false);
        Assert.Equal(LeadGlyphKind.AreaFill, lead.Kind);
        var row = Assert.IsType<FillLegendEntry>(await artwork.BuildAsync(lead, PaletteType.Day, ct));
        Assert.NotNull(row.Edge);

        // Depth Area's colour patch is the shape to match.
        var depthArea = LeadGlyph.For(Feature(index, "DepthArea"), index, simplifiedSymbols: false);
        Assert.Equal(LeadGlyphKind.Area, depthArea.Kind);
        var patch = Assert.IsType<SymbolLegendEntry>(await artwork.BuildAsync(depthArea, PaletteType.Day, ct));

        using var fillGlyph = LegendGlyphRenderer.RenderFitted(row, Tile, Tile, Scale, Padding);
        using var patchGlyph = LegendGlyphRenderer.RenderFitted(patch, Tile, Tile, Scale, Padding);
        var fillBounds = InkBounds(fillGlyph);
        var patchBounds = InkBounds(patchGlyph);

        // Inset by the padding, as the colour patch is, not filling the tile.
        int inset = (int)(Padding * Scale);
        Assert.True(fillBounds.Left >= inset && fillBounds.Top >= inset, $"{fillBounds}");
        Assert.True(fillBounds.Right <= fillGlyph.Width - inset && fillBounds.Bottom <= fillGlyph.Height - inset, $"{fillBounds}");
        // The same square as the colour patch, to a pixel.
        Assert.True(
            Math.Abs(patchBounds.Left - fillBounds.Left) <= 1 && Math.Abs(patchBounds.Top - fillBounds.Top) <= 1
            && Math.Abs(patchBounds.Right - fillBounds.Right) <= 1 && Math.Abs(patchBounds.Bottom - fillBounds.Bottom) <= 1,
            $"{fillBounds} vs {patchBounds}");

        // Edged in the colour patch's edge colour: the middle of the patch's
        // left side is the edge.
        var edge = SKColor.Parse(row.Edge);
        var side = fillGlyph.GetPixel(fillBounds.Left + 1, (fillBounds.Top + fillBounds.Bottom) / 2);
        Assert.Equal((edge.Red, edge.Green, edge.Blue), (side.Red, side.Green, side.Blue));
        Assert.Equal(side, patchGlyph.GetPixel(patchBounds.Left + 1, (patchBounds.Top + patchBounds.Bottom) / 2));

        // The pattern shows inside the edge.
        int band = (int)Math.Ceiling(fillBounds.Width * 0.08);
        Assert.Contains(
            Inked(fillGlyph),
            p => p.X > fillBounds.Left + band && p.X < fillBounds.Right - band && p.Y > fillBounds.Top + band && p.Y < fillBounds.Bottom - band);
    }

    [Fact]
    public async Task A_legend_fill_row_has_no_edge_and_fills_its_box()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, portrayal) = await ChartReferenceFixture.OpenAsync("S-101", ct);
        using var _ = portrayal;
        var artwork = new ChartReferenceArtwork(portrayal);
        var index = await ChartReferenceFixture.GetAsync("S-101");
        var lead = LeadGlyph.For(Feature(index, "SeabedArea"), index, simplifiedSymbols: false);
        var reference = Assert.IsType<FillLegendEntry>(await artwork.BuildAsync(lead, PaletteType.Day, ct));

        // The Legend's row is the same fill without an edge.
        var legend = reference with { Edge = null };

        using (var glyph = LegendGlyphRenderer.Render(legend, 4f))
        {
            var bounds = InkBounds(glyph);
            Assert.True(bounds.Width >= glyph.Width * 0.75 && bounds.Height >= glyph.Height * 0.6, $"{bounds} in {glyph.Width}×{glyph.Height}");
        }

        // Fitted with padding, an edgeless fill still fills the box, so the
        // padding changes nothing.
        using var padded = LegendGlyphRenderer.RenderFitted(legend, Tile, Tile, Scale, Padding);
        using var unpadded = LegendGlyphRenderer.RenderFitted(legend, Tile, Tile, Scale);
        Assert.Equal(unpadded.Bytes, padded.Bytes);
        var tile = InkBounds(padded);
        Assert.True(tile.Left < 8 && tile.Top < 8 && tile.Right > padded.Width - 8 && tile.Bottom > padded.Height - 8, $"{tile}");

        // And the edge is what makes the patch: the same row with one draws differently.
        using var edged = LegendGlyphRenderer.RenderFitted(reference, Tile, Tile, Scale, Padding);
        Assert.NotEqual(padded.Bytes, edged.Bytes);
    }

    private static FeatureTypeEntry Feature(ChartReferenceIndex index, string code) =>
        index.FeatureTypes.Single(f => f.Code == code);

    private static SKRectI InkBounds(SKBitmap bitmap)
    {
        var inked = Inked(bitmap);
        Assert.NotEmpty(inked);
        return new SKRectI(inked.Min(p => p.X), inked.Min(p => p.Y), inked.Max(p => p.X) + 1, inked.Max(p => p.Y) + 1);
    }

    private static List<(int X, int Y)> Inked(SKBitmap bitmap)
    {
        var inked = new List<(int X, int Y)>();
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y).Alpha > 64)
                    inked.Add((x, y));
            }
        }

        return inked;
    }
}
