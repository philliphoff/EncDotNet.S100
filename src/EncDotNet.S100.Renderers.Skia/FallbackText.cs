using EncDotNet.S100.Renderers.Skia.Scene;
using SkiaSharp;

namespace EncDotNet.S100.Renderers.Skia;

/// <summary>
/// Measures and draws one line of text, with an installed font for the
/// characters the given one lacks (<see cref="FontFallback"/>).
/// <see cref="SKCanvas"/> draws those as empty boxes.
/// </summary>
public static class FallbackText
{
    /// <summary>The width <see cref="Draw"/> gives <paramref name="text"/>.</summary>
    /// <param name="text">The text to measure.</param>
    /// <param name="font">The font for the characters it has.</param>
    /// <param name="style">The language to prefer for Han characters when the text doesn't settle it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="font"/> is null.</exception>
    public static float Measure(string text, SKFont font, HanStyle style = HanStyle.SimplifiedChinese)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(font);

        if (font.ContainsGlyphs(text))
            return font.MeasureText(text);

        float width = 0;
        ForEachRun(text, font, style, (run, runFont) => width += runFont.MeasureText(run));
        return width;
    }

    /// <summary>Draws <paramref name="text"/> on one line.</summary>
    /// <param name="canvas">The canvas to draw on.</param>
    /// <param name="text">The text to draw.</param>
    /// <param name="x">Where the text starts, is centred or ends, by <paramref name="align"/>.</param>
    /// <param name="baseline">The baseline.</param>
    /// <param name="align">How the text lies about <paramref name="x"/>.</param>
    /// <param name="font">The font for the characters it has. Others are drawn at its size, and in bold or italic when it is.</param>
    /// <param name="paint">The paint.</param>
    /// <param name="style">The language to prefer for Han characters when the text doesn't settle it.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static void Draw(
        SKCanvas canvas, string text, float x, float baseline, SKTextAlign align, SKFont font, SKPaint paint, HanStyle style = HanStyle.SimplifiedChinese)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(paint);

        if (font.ContainsGlyphs(text))
        {
            canvas.DrawText(text, x, baseline, align, font, paint);
            return;
        }

        var pen = align switch
        {
            SKTextAlign.Center => x - (Measure(text, font, style) / 2),
            SKTextAlign.Right => x - Measure(text, font, style),
            _ => x,
        };
        ForEachRun(text, font, style, (run, runFont) =>
        {
            canvas.DrawText(run, pen, baseline, SKTextAlign.Left, runFont, paint);
            pen += runFont.MeasureText(run);
        });
    }

    private static void ForEachRun(string text, SKFont font, HanStyle otherwise, Action<string, SKFont> action)
    {
        var style = FontFallback.StyleOf(text, otherwise);
        var runs = SkiaDisplayListRenderer.SegmentRuns(text, cp => font.ContainsGlyph(cp) ? null : FontFallback.Match(cp, style));
        foreach (var (start, length, face) in runs)
        {
            var run = text.Substring(start, length);
            if (face is not SKTypeface typeface)
            {
                action(run, font);
                continue;
            }

            // Fallback faces are regular; bold and italic are synthesised from them.
            using var fallback = new SKFont(typeface, font.Size)
            {
                Embolden = font.Embolden || font.Typeface is { IsBold: true },
                Subpixel = font.Subpixel,
                Edging = font.Edging,
                SkewX = SkiaDisplayListRenderer.TextDrawScratch.FallbackSkewX(typeface, font),
            };
            action(run, fallback);
        }
    }
}
