using System.Globalization;
using Avalonia.Data.Converters;
using EncDotNet.S100.Rendering.Engine;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer;

/// <summary>
/// Converts a <see cref="PerformanceProfile"/> value to its localized display name
/// for the Settings performance-profile ComboBox and the detected tier below it (#2246).
/// </summary>
internal sealed class PerformanceProfileNameConverter : IValueConverter
{
    public static PerformanceProfileNameConverter Instance { get; } = new();

    /// <summary>The localized name of <paramref name="profile"/>.</summary>
    public static string Name(PerformanceProfile profile) => profile switch
    {
        PerformanceProfile.Auto => Strings.Settings_PerformanceProfile_Auto,
        PerformanceProfile.HighEnd => Strings.Settings_PerformanceProfile_High,
        PerformanceProfile.Balanced => Strings.Settings_PerformanceProfile_Balanced,
        PerformanceProfile.LowEnd => Strings.Settings_PerformanceProfile_Low,
        _ => profile.ToString(),
    };

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is PerformanceProfile profile ? Name(profile) : value?.ToString();

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
