using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Renderers.Skia;
using EncDotNet.S100.Renderers.Skia.Scene;
using EncDotNet.S100.Rendering.Scene;
using SkiaSharp;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Finding a font for characters the label font lacks. Linux needs its own
/// search, because the Skia build shipped there can't look a character up (#2283).
/// </summary>
public sealed class FontFallbackTests
{
    [Theory]
    [InlineData("测试港", HanStyle.SimplifiedChinese)]
    [InlineData("東京みなと", HanStyle.Japanese)]
    [InlineData("コンテナ埠頭", HanStyle.Japanese)]
    [InlineData("부산港", HanStyle.Korean)]
    [InlineData("威廉・港", HanStyle.SimplifiedChinese)]
    [InlineData("Harbour", HanStyle.SimplifiedChinese)]
    [InlineData("", HanStyle.SimplifiedChinese)]
    public void StyleOf_goes_by_kana_and_hangul(string text, HanStyle expected) =>
        Assert.Equal(expected, FontFallback.StyleOf(text));

    [Fact]
    public void Families_for_the_region_come_first_and_other_regions_last()
    {
        string[] installed =
        [
            "Noto Serif CJK SC", "Noto Sans CJK JP", "DejaVu Sans Mono", "Noto Sans Mono CJK SC", ".Hidden", "",
            "Noto Sans CJK SC", "DejaVu Serif", "DejaVu Sans", "Noto Sans CJK TC", "Noto Sans CJK SC",
        ];

        Assert.Equal(
            [
                "Noto Sans CJK SC", "Noto Serif CJK SC", "Noto Sans Mono CJK SC",
                "DejaVu Sans", "DejaVu Serif", "DejaVu Sans Mono",
                "Noto Sans CJK JP", "Noto Sans CJK TC",
            ],
            FontFallback.OrderFamilies(installed, HanStyle.SimplifiedChinese));
        Assert.Equal("Noto Sans CJK JP", FontFallback.OrderFamilies(installed, HanStyle.Japanese)[0]);
        Assert.Equal("Noto Sans CJK TC", FontFallback.OrderFamilies(installed, HanStyle.TraditionalChinese)[0]);
    }

    [Fact]
    public void Search_skips_families_that_do_not_open_or_lack_the_character()
    {
        using var openSans = RendererFonts.LoadEmbeddedFallback();
        Assert.NotNull(openSans);
        SKTypeface? Open(string family) => family == "Open Sans" ? openSans : null;

        Assert.Same(openSans, FontFallback.Search(["Missing", "Open Sans"], Open, 'A'));
        Assert.Null(FontFallback.Search(["Missing", "Open Sans"], Open, '测'));
    }

    [Fact]
    public void Match_finds_an_installed_font_that_has_the_character()
    {
        // Holds on every platform: whatever can be opened by name can be found.
        bool installed = FontFallback.FamiliesFor(HanStyle.SimplifiedChinese).Any(family =>
        {
            using var face = SKFontManager.Default.MatchFamily(family);
            return face?.ContainsGlyph('测') == true;
        });
        Assert.SkipUnless(installed, "No installed font has Chinese characters.");

        Assert.True(FontFallback.Match('测')?.ContainsGlyph('测'));
    }

    [Fact]
    public void Text_that_does_not_settle_the_language_takes_the_one_given()
    {
        Assert.Equal(HanStyle.Japanese, FontFallback.StyleOf("海図", HanStyle.Japanese));
        Assert.Equal(HanStyle.Korean, FontFallback.StyleOf("해도", HanStyle.Japanese));
    }

    /// <summary>macOS gives the kanji a Chinese font when asked for one character at a time.</summary>
    [Fact]
    public void Japanese_text_is_drawn_in_one_font()
    {
        Assert.SkipUnless(FontFallback.PreferredFamiliesFor(HanStyle.Japanese).Count > 0, "The platform's Japanese fonts aren't installed.");

        var kanji = FontFallback.Match('海', HanStyle.Japanese);

        Assert.NotNull(kanji);
        Assert.Same(kanji, FontFallback.Match('あ', HanStyle.Japanese));
    }

    [Theory]
    [InlineData('海', true)]
    [InlineData('あ', true)]
    [InlineData('해', true)]
    [InlineData('（', true)]
    [InlineData('→', false)]
    [InlineData('°', false)]
    [InlineData('Ω', false)]
    public void Only_East_Asian_characters_go_to_the_fonts_for_the_language(char c, bool expected) =>
        Assert.Equal(expected, FontFallback.IsEastAsian(c));

    [Theory]
    [InlineData("Depth 12.5 m")]
    [InlineData("海図 Chart 12.5")]
    public void Text_is_drawn_where_it_was_measured(string text)
    {
        Assert.SkipUnless(FontFallback.Match('海') is not null, "No installed font has Chinese characters.");
        using var font = new SKFont(RendererFonts.Default, 30);
        using var paint = new SKPaint { Color = SKColors.Black };
        var width = FallbackText.Measure(text, font);

        foreach (var (align, x) in new[] { (SKTextAlign.Left, 100f), (SKTextAlign.Center, 100 + (width / 2)), (SKTextAlign.Right, 100 + width) })
        {
            using var bitmap = new SKBitmap(600, 60);
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.White);
                FallbackText.Draw(canvas, text, x, 45, align, font, paint);
            }

            var inked = Enumerable.Range(0, bitmap.Width)
                .Where(px => Enumerable.Range(0, bitmap.Height).Any(py => bitmap.GetPixel(px, py).Red < 128))
                .ToList();
            Assert.InRange(inked[0], 98, 106);
            Assert.InRange(inked[^1], 100 + width - 8, 100 + width + 2);
        }
    }

    [Fact]
    public void A_legend_sheet_draws_Chinese_rows()
    {
        Assert.SkipUnless(FontFallback.Match('海') is not null, "No installed font has Chinese characters.");

        // Different characters look different; as empty boxes they'd be the same.
        Assert.NotEqual(Sheet("海图"), Sheet("水深"));

        static byte[] Sheet(string row)
        {
            var legends = ProductLegends.Build(
                [new SubLayerLegend("S-102", "k", "S-102: a.h5", [new SwatchLegendEntry("#FF0000", row)], Caption: null, Title: null)]);
            using var bitmap = LegendSheetRenderer.Render(legends, new LegendSheetStyle());
            return bitmap.Bytes;
        }
    }

    [Theory]
    [InlineData("测试港")]
    [InlineData("Port 测试港")]
    public void A_label_is_measured_with_the_fonts_that_draw_it(string text)
    {
        Assert.SkipUnless(FontFallback.Match('测') is not null, "No installed font has Chinese characters.");
        Assert.SkipWhen(RendererFonts.Default.ContainsGlyph('测'), "The label font has Chinese characters itself.");

        var op = new TextPaintOp
        {
            FeatureReference = "label",
            World = (0, 0),
            Text = text,
            FontSizePx = 40,
            ForeColor = new RgbaColor(0, 0, 0, 255),
        };
        var viewport = new Viewport
        {
            MinLatitude = -0.01,
            MaxLatitude = 0.01,
            MinLongitude = -0.02,
            MaxLongitude = 0.02,
            WidthPixels = 400,
            HeightPixels = 200,
            ScaleDenominator = 10_000,
        };
        using var bitmap = new SKBitmap(400, 200);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            new SkiaDisplayListRenderer().RenderOnto(canvas, new VectorScene([op]), viewport);
        }

        using var scratch = new SkiaDisplayListRenderer.TextDrawScratch();
        var box = SkiaDisplayListRenderer.LayoutText(op, 200, 100, scratch).Background;
        var ink = InkBounds(bitmap);

        Assert.True(box.Contains(ink), $"box {box}, ink {ink}");
        Assert.InRange(ink.Width, box.Width - 8, box.Width);
        Assert.InRange(ink.Height, box.Height - 8, box.Height);
    }

    [Fact]
    public void FallbackText_Draw_SlantsFallbackGlyphs_WhenPrimaryIsItalic()
    {
        Assert.SkipUnless(FontFallback.Match('测') is not null, "No installed font has Chinese characters.");
        Assert.SkipWhen(RendererFonts.Default.ContainsGlyph('测'), "The label font has Chinese characters itself.");

        using var uprightFont = new SKFont(RendererFonts.Default, 60);
        var italicFace = RendererFonts.For(TextFontWeight.Medium, TextFontProportion.Proportional, TextFontSlant.Italics);
        using var italicFont = new SKFont(italicFace, 60)
        {
            SkewX = RendererFonts.IsSlanted(italicFace) ? 0f : SkiaDisplayListRenderer.TextDrawScratch.ItalicSkewX,
        };
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };

        using var uprightBitmap = RenderLine("测", uprightFont, paint);
        using var italicBitmap = RenderLine("测", italicFont, paint);

        double shift = SlantOffset(italicBitmap) - SlantOffset(uprightBitmap);
        Assert.True(shift > 2.0, $"Expected FallbackText italic glyph to lean right relative to upright (shift={shift:F2}px).");

        static SKBitmap RenderLine(string text, SKFont font, SKPaint p)
        {
            var bitmap = new SKBitmap(200, 120);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.White);
            FallbackText.Draw(canvas, text, 100f, 85f, SKTextAlign.Center, font, p);
            return bitmap;
        }

        static double SlantOffset(SKBitmap bitmap)
        {
            var bounds = InkBounds(bitmap);
            float topCutoff = bounds.Top + bounds.Height / 3f;
            float bottomCutoff = bounds.Bottom - bounds.Height / 3f;
            double topSum = 0, bottomSum = 0;
            int topCount = 0, bottomCount = 0;
            for (int y = (int)bounds.Top; y < (int)bounds.Bottom; y++)
            {
                for (int x = (int)bounds.Left; x < (int)bounds.Right; x++)
                {
                    if (bitmap.GetPixel(x, y).Red > 128)
                        continue;
                    if (y <= topCutoff)
                    {
                        topSum += x;
                        topCount++;
                    }
                    else if (y >= bottomCutoff)
                    {
                        bottomSum += x;
                        bottomCount++;
                    }
                }
            }

            return (topSum / topCount) - (bottomSum / bottomCount);
        }
    }

    private static SKRect InkBounds(SKBitmap bitmap)
    {
        int left = bitmap.Width, top = bitmap.Height, right = 0, bottom = 0;
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y).Red > 128)
                    continue;
                (left, right) = (Math.Min(left, x), Math.Max(right, x + 1));
                (top, bottom) = (Math.Min(top, y), Math.Max(bottom, y + 1));
            }
        }

        return new SKRect(left, top, right, bottom);
    }
}
