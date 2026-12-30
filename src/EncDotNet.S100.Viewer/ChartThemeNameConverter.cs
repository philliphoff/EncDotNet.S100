using System.Globalization;
using Avalonia.Data.Converters;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer;

/// <summary>
/// Converts a <see cref="ChartTheme"/> value to its localized display name.
/// </summary>
internal sealed class ChartThemeNameConverter : IValueConverter
{
    public static ChartThemeNameConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is ChartTheme theme
            ? theme switch
            {
                ChartTheme.Ecdis => Strings.ChartTheme_Ecdis,
                ChartTheme.PaperChart => Strings.ChartTheme_PaperChart,
                _ => theme.ToString(),
            }
            : value?.ToString();

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
