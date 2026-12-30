using System.Globalization;
using EncDotNet.S100.Renderers.Skia;
using SkiaSharp;

namespace EncDotNet.S100.Viewer.Tools;

/// <summary>
/// <see cref="FallbackText"/> for text drawn over the map, with Han characters
/// in the forms of the UI's language.
/// </summary>
internal static class OverlayText
{
    private static HanStyle Style => ViewerCommand.HanStyleFor(CultureInfo.CurrentUICulture);

    /// <inheritdoc cref="FallbackText.Measure"/>
    public static float Measure(string text, SKFont font) => FallbackText.Measure(text, font, Style);

    /// <inheritdoc cref="FallbackText.Draw"/>
    public static void Draw(SKCanvas canvas, string text, float x, float baseline, SKTextAlign align, SKFont font, SKPaint paint) =>
        FallbackText.Draw(canvas, text, x, baseline, align, font, paint, Style);
}
