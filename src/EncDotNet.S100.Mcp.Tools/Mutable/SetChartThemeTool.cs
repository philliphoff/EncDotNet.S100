using System.ComponentModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Portrayals.Themes;

namespace EncDotNet.S100.Mcp.Tools.Mutable;

/// <summary>Request payload for <see cref="SetChartThemeTool"/>.</summary>
public sealed record SetChartThemeRequest(
    [property: Description("Visual portrayal theme for S-101 and S-57 charts: 'ecdis' (default IHO S-101 / S-52) or 'paper' ('paper-chart', IHO S-4 / INT 1 overlay).")] string ChartTheme);

/// <summary>Result payload for <see cref="SetChartThemeTool"/>.</summary>
public sealed record SetChartThemeResult(
    [property: Description("The chart theme now applied ('ecdis' or 'paper').")] string ChartTheme,
    [property: Description("The chart theme applied before this call; equal to ChartTheme when the call was a no-op.")] string Previous,
    [property: Description("The open S-101 and S-57 dataset ids drawn with the theme.")] IReadOnlyList<string> Datasets);

/// <summary>
/// Mutating tool that switches the visual portrayal theme for S-101 and S-57
/// charts between standard ECDIS (<see cref="ChartTheme.Ecdis"/>) and the
/// non-invasive IHO S-4 / INT 1 paper-chart overlay
/// (<see cref="ChartTheme.PaperChart"/>). Matches <c>s100 --chart-theme</c> and
/// SoundCharts' Chart Style selector.
/// </summary>
public sealed class SetChartThemeTool
{
    /// <summary>The MCP tool name as exposed to clients.</summary>
    public const string Name = "set_chart_theme";

    private readonly ICapabilityAccessor<IChartThemeController> _themes;

    /// <summary>Creates the tool bound to a chart-theme controller accessor.</summary>
    /// <param name="themes">The host's chart-theme controller.</param>
    public SetChartThemeTool(ICapabilityAccessor<IChartThemeController> themes)
    {
        ArgumentNullException.ThrowIfNull(themes);
        _themes = themes;
    }

    /// <summary>
    /// Applies the requested chart theme and redraws open S-101 / S-57 charts.
    /// Idempotent.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="ct">Cancels the redraw.</param>
    /// <returns>The result, or an error naming the accepted values.</returns>
    public async Task<ToolResult<SetChartThemeResult>> InvokeAsync(
        SetChartThemeRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var controller = _themes.Current;
        if (controller is null)
        {
            return ToolResult<SetChartThemeResult>.Err(
                new HostNotReady("the chart theme controller is not attached yet"));
        }

        if (!ChartThemeOverlay.TryParse(request.ChartTheme, out var theme))
        {
            return ToolResult<SetChartThemeResult>.Err(new InvalidArgument(
                "chartTheme", $"unknown chart theme '{request.ChartTheme}'; use 'ecdis' or 'paper'"));
        }

        var previous = controller.CurrentTheme;
        var datasets = await controller.SetThemeAsync(theme, ct).ConfigureAwait(false);
        return ToolResult<SetChartThemeResult>.Ok(new SetChartThemeResult(
            Format(theme), Format(previous), datasets));
    }

    private static string Format(ChartTheme theme) => theme switch
    {
        ChartTheme.PaperChart => "paper",
        _ => "ecdis",
    };
}
