using EncDotNet.S100.Pipelines;
using SkiaSharp;

namespace EncDotNet.S100.Viewer.Tools;

/// <summary>
/// The watch-area outline colours in each chart palette (shore watch design
/// note P1, "Palettes"). Day colours are dark enough over the Day chart's
/// pale water; Dusk colours are light over black; Night colours are dimmed so
/// the outline doesn't dazzle, and still stand out from black. Each keeps
/// clear of the vessel tag colours (<c>VesselMarkColour</c>) and of alert red
/// and amber.
/// </summary>
internal static class WatchAreaColours
{
    private static readonly Dictionary<WatchAreaColour, (SKColor Day, SKColor Dusk, SKColor Night)> Colours = new()
    {
        [WatchAreaColour.Indigo] = (new SKColor(0x31, 0x2E, 0x81), new SKColor(0xC7, 0xD2, 0xFE), new SKColor(0x5A, 0x5C, 0x9E)),
        [WatchAreaColour.Magenta] = (new SKColor(0xA2, 0x1C, 0xAF), new SKColor(0xE8, 0x79, 0xF9), new SKColor(0xA6, 0x4D, 0xB3)),
        [WatchAreaColour.Brown] = (new SKColor(0x7C, 0x4A, 0x2D), new SKColor(0xC8, 0xA2, 0x7A), new SKColor(0x9A, 0x7A, 0x5A)),
        [WatchAreaColour.Rose] = (new SKColor(0xBE, 0x18, 0x5D), new SKColor(0xF4, 0x72, 0xB6), new SKColor(0xB0, 0x4A, 0x7E)),
    };

    /// <summary>A watch area's outline colour in a palette.</summary>
    /// <param name="colour">The area's colour.</param>
    /// <param name="palette">The chart palette.</param>
    public static SKColor Of(WatchAreaColour colour, PaletteType palette)
    {
        var set = Colours.TryGetValue(colour, out var found) ? found : Colours[WatchAreaColour.Indigo];
        return palette switch
        {
            PaletteType.Dusk => set.Dusk,
            PaletteType.Night => set.Night,
            _ => set.Day,
        };
    }

    /// <summary>The grey another operator's sectors are drawn in.</summary>
    /// <param name="palette">The chart palette.</param>
    public static SKColor Other(PaletteType palette) => palette switch
    {
        PaletteType.Dusk => new SKColor(0xA1, 0xA1, 0xAA),
        PaletteType.Night => new SKColor(0x6B, 0x6B, 0x73),
        _ => new SKColor(0x71, 0x71, 0x7A),
    };

    /// <summary>The amber of a reporting line with reports waiting.</summary>
    /// <param name="palette">The chart palette.</param>
    public static SKColor Due(PaletteType palette) => palette switch
    {
        PaletteType.Dusk => new SKColor(0xFB, 0xBF, 0x24),
        PaletteType.Night => new SKColor(0x9A, 0x73, 0x1C),
        _ => new SKColor(0xB4, 0x53, 0x09),
    };

    /// <summary>The red of a reporting line with a report overdue: the vessels' alert red.</summary>
    /// <param name="palette">The chart palette.</param>
    public static SKColor Overdue(PaletteType palette) => palette switch
    {
        PaletteType.Dusk => new SKColor(0xFF, 0x5A, 0x5F),
        PaletteType.Night => new SKColor(0xB2, 0x3A, 0x44),
        _ => new SKColor(0xC8, 0x10, 0x2E),
    };

    /// <summary>A colour for the panels: the Day colour on a light theme, the Dusk colour on a dark one.</summary>
    /// <param name="colour">The area's colour.</param>
    /// <param name="isDarkTheme">Whether the chrome is dark.</param>
    public static SKColor ForChrome(WatchAreaColour colour, bool isDarkTheme) =>
        Of(colour, isDarkTheme ? PaletteType.Dusk : PaletteType.Day);
}
