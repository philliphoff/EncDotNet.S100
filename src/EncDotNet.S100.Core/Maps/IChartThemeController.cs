using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Maps;

/// <summary>
/// The host seam behind <c>set_chart_theme</c>: reads and sets the active
/// S-101 / S-57 visual portrayal theme (<see cref="ChartTheme.Ecdis"/> or
/// <see cref="ChartTheme.PaperChart"/>) and redraws open charts with it.
/// </summary>
public interface IChartThemeController
{
    /// <summary>The chart theme currently applied.</summary>
    ChartTheme CurrentTheme { get; }

    /// <summary>
    /// Applies <paramref name="theme"/> and redraws open S-101 and S-57 charts.
    /// Setting the already-active theme redraws nothing.
    /// </summary>
    /// <param name="theme">The theme to apply.</param>
    /// <param name="cancellationToken">Cancels the redraw.</param>
    /// <returns>The ids of the open charts drawn with the theme.</returns>
    Task<IReadOnlyList<string>> SetThemeAsync(ChartTheme theme, CancellationToken cancellationToken = default);
}
