using EncDotNet.S100.Core;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Portrayals.Themes;

/// <summary>
/// Applies a <see cref="ChartTheme"/> to a portrayal-catalogue
/// <see cref="IAssetSource"/>.
/// </summary>
public static class ChartThemeOverlay
{
    /// <summary>
    /// Whether <paramref name="productSpec"/> supports chart themes (currently
    /// <c>S-101</c>, which also portrays translated S-57 ENCs).
    /// </summary>
    /// <param name="productSpec">Product specification identifier (e.g. <c>"S-101"</c> or <c>"S101"</c>).</param>
    public static bool SupportsTheme(string productSpec)
    {
        if (string.IsNullOrWhiteSpace(productSpec))
            return false;
        return SpecName.TryNormalize(productSpec, out var normalized)
            && string.Equals(normalized, "S-101", StringComparison.Ordinal);
    }

    /// <summary>
    /// Returns <paramref name="upstream"/> wrapped with the overlay for
    /// <paramref name="theme"/>, or <paramref name="upstream"/> unchanged when
    /// <paramref name="theme"/> is <see cref="ChartTheme.Ecdis"/>.
    /// </summary>
    /// <param name="upstream">The upstream portrayal-catalogue source.</param>
    /// <param name="theme">The requested chart theme.</param>
    /// <param name="ownsUpstream">
    /// Whether disposing a created wrapper also disposes <paramref name="upstream"/>.
    /// </param>
    public static IAssetSource Apply(IAssetSource upstream, ChartTheme theme, bool ownsUpstream = true)
    {
        ArgumentNullException.ThrowIfNull(upstream);
        return theme switch
        {
            ChartTheme.Ecdis => upstream,
            ChartTheme.PaperChart => PaperChartPortrayalOverlay.Create(upstream, ownsUpstream),
            _ => throw new ArgumentOutOfRangeException(nameof(theme), theme, "Unknown chart theme."),
        };
    }

    /// <summary>
    /// Parses a chart-theme token (<c>ecdis</c>, <c>paper</c>,
    /// <c>paper-chart</c>, or <c>paperchart</c>, case-insensitive).
    /// </summary>
    public static bool TryParse(string? text, out ChartTheme theme)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            theme = default;
            return false;
        }

        switch (text.Trim().ToLowerInvariant())
        {
            case "ecdis":
                theme = ChartTheme.Ecdis;
                return true;
            case "paper":
            case "paper-chart":
            case "paperchart":
                theme = ChartTheme.PaperChart;
                return true;
            default:
                theme = default;
                return false;
        }
    }
}
