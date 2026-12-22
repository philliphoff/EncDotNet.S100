using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Styling;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Portrayals.Application;

namespace EncDotNet.S100.Viewer;

/// <summary>
/// Maps a tag's <see cref="VesselMarkColour"/> to a brush for its chip, in
/// the colours the map rings the vessel in
/// (<see cref="VesselPortrayal.MarkColourToken"/>): the Day tone on a light
/// theme, the lighter Dusk tone on a dark one. The parameter <c>fill</c> gives the chip's faint background,
/// <c>border</c> its outline, anything else its text.
/// </summary>
internal sealed class VesselMarkColourBrushConverter : IValueConverter
{
    /// <summary>The converter.</summary>
    public static VesselMarkColourBrushConverter Instance { get; } = new();

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not VesselMarkColour colour)
            return null;
        var isDark = Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
        var ink = VesselPortrayal.VesselPalette.Resolve(
            VesselPortrayal.MarkColourToken(colour),
            isDark ? PaletteType.Dusk : PaletteType.Day);
        var alpha = (parameter as string) switch
        {
            "fill" => (byte)0x1F,
            "border" => (byte)0x66,
            _ => (byte)0xFF,
        };
        return new SolidColorBrush(Color.FromArgb(alpha, ink.R, ink.G, ink.B));
    }

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
