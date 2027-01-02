using EncDotNet.S100.Pipelines;
using SkiaSharp;

namespace EncDotNet.S100.Renderers.Skia.ChartSheet;

/// <summary>
/// Resolved colours for a <see cref="ChartSheetRenderer"/> pass, adapted to
/// <see cref="PaletteType.Day"/>, <see cref="PaletteType.Dusk"/>, or
/// <see cref="PaletteType.Night"/>.
/// </summary>
internal readonly record struct ChartSheetPalette(
    SKColor PaperBackground,
    SKColor InkPrimary,
    SKColor InkSecondary,
    SKColor GraticuleHairline,
    SKColor GraduatedLight,
    SKColor GraduatedDark,
    SKColor CompassMagenta,
    SKColor CompassHalo,
    SKColor CardFill,
    SKColor CardOuterBorder,
    SKColor CardInnerBorder,
    SKColor ScaleBarLight,
    SKColor ScaleBarDark)
{
    /// <summary>
    /// Returns the surround colour palette matching <paramref name="palette"/>.
    /// </summary>
    public static ChartSheetPalette For(PaletteType palette) => palette switch
    {
        PaletteType.Dusk => new ChartSheetPalette(
            PaperBackground: new SKColor(0x1E, 0x24, 0x2C),
            InkPrimary: new SKColor(0xD2, 0xDC, 0xE6),
            InkSecondary: new SKColor(0x9A, 0xA8, 0xB8),
            GraticuleHairline: new SKColor(0x9A, 0xA8, 0xB8, 0x48),
            GraduatedLight: new SKColor(0x28, 0x30, 0x3B),
            GraduatedDark: new SKColor(0x96, 0xA6, 0xB8),
            CompassMagenta: new SKColor(0xD9, 0x58, 0xB0),
            CompassHalo: new SKColor(0x1E, 0x24, 0x2C, 0xB0),
            CardFill: new SKColor(0x1B, 0x21, 0x29, 0xEB),
            CardOuterBorder: new SKColor(0xB8, 0xC4, 0xD2),
            CardInnerBorder: new SKColor(0x6C, 0x7A, 0x8A),
            ScaleBarLight: new SKColor(0x28, 0x30, 0x3B),
            ScaleBarDark: new SKColor(0xD2, 0xDC, 0xE6)),

        PaletteType.Night => new ChartSheetPalette(
            PaperBackground: new SKColor(0x0C, 0x0F, 0x14),
            InkPrimary: new SKColor(0x9B, 0xA5, 0xB2),
            InkSecondary: new SKColor(0x6F, 0x7A, 0x88),
            GraticuleHairline: new SKColor(0x6F, 0x7A, 0x88, 0x38),
            GraduatedLight: new SKColor(0x14, 0x19, 0x21),
            GraduatedDark: new SKColor(0x68, 0x73, 0x82),
            CompassMagenta: new SKColor(0xA6, 0x34, 0x82),
            CompassHalo: new SKColor(0x0C, 0x0F, 0x14, 0xC0),
            CardFill: new SKColor(0x10, 0x14, 0x1B, 0xEE),
            CardOuterBorder: new SKColor(0x6F, 0x7A, 0x88),
            CardInnerBorder: new SKColor(0x45, 0x4E, 0x5A),
            ScaleBarLight: new SKColor(0x16, 0x1B, 0x23),
            ScaleBarDark: new SKColor(0x9B, 0xA5, 0xB2)),

        // Day (traditional IHO S-4 / INT 1 archival chart paper + magenta rose #C4208E).
        _ => new ChartSheetPalette(
            PaperBackground: new SKColor(0xFA, 0xF8, 0xF2),
            InkPrimary: new SKColor(0x14, 0x18, 0x1F),
            InkSecondary: new SKColor(0x3C, 0x44, 0x50),
            GraticuleHairline: new SKColor(0x28, 0x34, 0x44, 0x38),
            GraduatedLight: new SKColor(0xFA, 0xF8, 0xF2),
            GraduatedDark: new SKColor(0x1C, 0x22, 0x2A),
            CompassMagenta: new SKColor(0xC4, 0x20, 0x8E),
            CompassHalo: new SKColor(0xFA, 0xF8, 0xF2, 0xB8),
            CardFill: new SKColor(0xFA, 0xF8, 0xF2, 0xEB),
            CardOuterBorder: new SKColor(0x14, 0x18, 0x1F),
            CardInnerBorder: new SKColor(0x6B, 0x74, 0x80),
            ScaleBarLight: new SKColor(0xFA, 0xF8, 0xF2),
            ScaleBarDark: new SKColor(0x14, 0x18, 0x1F)),
    };
}
