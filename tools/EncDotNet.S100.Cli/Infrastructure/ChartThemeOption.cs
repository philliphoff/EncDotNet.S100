using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Portrayals.Themes;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// The <c>--chart-theme</c> option shared by <c>render</c>, <c>tiles</c>,
/// <c>mcp serve</c>, and <c>reference export</c>: selects standard ECDIS
/// portrayal or the IHO S-4 / INT 1 paper-chart overlay for S-101 and S-57
/// charts.
/// </summary>
internal static class ChartThemeOption
{
    /// <summary>The option's template.</summary>
    public const string Template = "--chart-theme <THEME>";

    /// <summary>The option's help text.</summary>
    public const string Description =
        "Visual portrayal theme for S-101 and S-57 charts: ecdis (default) or paper (IHO S-4 / INT 1 paper-chart overlay over the active S-101 portrayal catalogue).";

    /// <summary>The option's default.</summary>
    public const string Default = "ecdis";

    /// <summary>Checks an option value.</summary>
    /// <param name="value">The value given.</param>
    public static ValidationResult Validate(string? value)
    {
        if (value is null)
            return ValidationResult.Success();

        return ChartThemeOverlay.TryParse(value, out _)
            ? ValidationResult.Success()
            : ValidationResult.Error($"Invalid --chart-theme value '{value}'. Use ecdis or paper.");
    }

    /// <summary>Resolves an option value that <see cref="Validate"/> accepted.</summary>
    /// <param name="value">The value given.</param>
    /// <returns>The theme; <see cref="ChartTheme.Ecdis"/> when none was given.</returns>
    public static ChartTheme Resolve(string? value) =>
        ChartThemeOverlay.TryParse(value, out var theme) ? theme : ChartTheme.Ecdis;
}
