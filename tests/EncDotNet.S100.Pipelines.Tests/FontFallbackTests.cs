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
