using Avalonia;
using Avalonia.Media;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The right dock's surface while it lies over the map (split view, or shown
/// from a narrow fold) follows the chrome theme.
/// </summary>
public class RightDockOverlaySurfaceTests
{
    [AvaloniaTheory]
    [InlineData(ChromeTheme.Light)]
    [InlineData(ChromeTheme.Dark)]
    [InlineData(ChromeTheme.S100Night)]
    [InlineData(ChromeTheme.S100Dusk)]
    public void Overlay_surface_is_opaque_and_matches_the_theme(ChromeTheme theme)
    {
        var app = Application.Current;
        Assert.NotNull(app);
        var variant = ChromeThemes.ToVariant(theme);
        Assert.True(app.TryGetResource(MainWindow.RightDockOverlaySurfaceKey, variant, out var value));

        var brush = Assert.IsAssignableFrom<ISolidColorBrush>(MainWindow.RightDockOverlaySurface(value));

        Assert.Equal(byte.MaxValue, brush.Color.A);
        var luminance = (0.2126 * brush.Color.R) + (0.7152 * brush.Color.G) + (0.0722 * brush.Color.B);
        if (ChromeThemes.IsDark(theme))
            Assert.True(luminance < 64, $"{theme}: overlay surface {brush.Color} is not dark.");
        else
            Assert.True(luminance > 192, $"{theme}: overlay surface {brush.Color} is not light.");
    }
}
