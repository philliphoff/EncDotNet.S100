using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Viewer.Services.McpCapabilities;

/// <summary>
/// The viewer's <see cref="IChartThemeController"/>, behind MCP
/// <c>set_chart_theme</c>: switches <see cref="ViewerSettingsService.SelectedChartTheme"/>
/// and <see cref="CatalogueRegistry.SetChartTheme"/> on the UI thread (the same
/// path as Settings and the Display popover), waits for open S-101 and S-57
/// charts to redraw, and returns their dataset ids.
/// </summary>
internal sealed class ViewerChartThemeController : IChartThemeController
{
    private readonly ViewerSettingsService _settings;
    private readonly CatalogueRegistry _registry;
    private readonly CatalogueRedrawCoordinator _redraw;
    private readonly Func<Func<Task>, Task> _onUiThread;

    /// <summary>Creates the controller.</summary>
    /// <param name="settings">Holds and saves the active chart theme setting.</param>
    /// <param name="registry">Applies the chart theme to S-101 portrayal catalogues.</param>
    /// <param name="redraw">Redraws open S-101 and S-57 datasets after a catalogue change.</param>
    /// <param name="onUiThread">Runs work on the UI thread; <see cref="UiThread.InvokeAsync(Func{Task})"/> in the app.</param>
    public ViewerChartThemeController(
        ViewerSettingsService settings,
        CatalogueRegistry registry,
        CatalogueRedrawCoordinator redraw,
        Func<Func<Task>, Task> onUiThread)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(redraw);
        ArgumentNullException.ThrowIfNull(onUiThread);
        _settings = settings;
        _registry = registry;
        _redraw = redraw;
        _onUiThread = onUiThread;
    }

    /// <inheritdoc />
    public ChartTheme CurrentTheme => _registry.ChartTheme;

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> SetThemeAsync(ChartTheme theme, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<string> datasets = [];
        await _onUiThread(async () =>
        {
            var previous = _registry.ChartTheme;
            // Same path as Settings / Display popover: updates and saves the setting,
            // and ensures the registry applies the theme even when ChartThemeChanged
            // isn't subscribed (e.g. isolated tests). Both calls are idempotent.
            _settings.SelectedChartTheme = theme;
            _registry.SetChartTheme(theme);
            if (_registry.ChartTheme != previous)
                await _redraw.LastRedraw.ConfigureAwait(true);
            datasets = [.. _redraw.AffectedBy("S-101").Select(e => e.Id.Value)];
        }).ConfigureAwait(false);
        return datasets;
    }
}
