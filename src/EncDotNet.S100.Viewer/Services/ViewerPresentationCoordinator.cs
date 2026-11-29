using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Services.Depth;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Translates Viewer setting changes into explicit map presentation
/// applications.
/// </summary>
/// <remarks>
/// The application service provider owns this singleton for the Viewer
/// lifetime. It owns only the input subscriptions; dataset processors and
/// rendered layers remain owned by the injected
/// <see cref="IMapPresentationController"/>.
/// </remarks>
internal sealed class ViewerPresentationCoordinator : IDisposable
{
    private readonly ViewerSettingsService _settings;
    private readonly EcdisDisplayState _ecdisDisplay;
    private readonly IMarinerSettingsProvider _marinerSettings;
    private readonly MapPresentationStateProjection _projection;
    private readonly IMapDepthAdjustmentController _controller;
    private readonly IDepthAdjustmentRequests _depthAdjustment;
    private readonly IAmlClbPresence _amlClb;

    public ViewerPresentationCoordinator(
        ViewerSettingsService settings,
        EcdisDisplayState ecdisDisplay,
        IMarinerSettingsProvider marinerSettings,
        MapPresentationStateProjection projection,
        IMapDepthAdjustmentController controller,
        IDepthAdjustmentRequests depthAdjustment,
        IAmlClbPresence amlClb)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(ecdisDisplay);
        ArgumentNullException.ThrowIfNull(marinerSettings);
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(depthAdjustment);
        ArgumentNullException.ThrowIfNull(amlClb);

        _settings = settings;
        _ecdisDisplay = ecdisDisplay;
        _marinerSettings = marinerSettings;
        _projection = projection;
        _controller = controller;
        _depthAdjustment = depthAdjustment;
        _amlClb = amlClb;

        _settings.PaletteChanged += OnPaletteChanged;
        _settings.DisplayScaleChanged += OnPresentationChanged;
        _settings.TimeFormatChanged += OnTimeFormatChanged;
        _ecdisDisplay.Changed += OnPresentationChanged;
        _marinerSettings.Changed += OnMarinerChanged;
        _depthAdjustment.RequestChanged += OnDepthAdjustmentRequested;
        _amlClb.Changed += OnAmlClbChanged;
    }

    public void Dispose()
    {
        _settings.PaletteChanged -= OnPaletteChanged;
        _settings.DisplayScaleChanged -= OnPresentationChanged;
        _settings.TimeFormatChanged -= OnTimeFormatChanged;
        _ecdisDisplay.Changed -= OnPresentationChanged;
        _marinerSettings.Changed -= OnMarinerChanged;
        _depthAdjustment.RequestChanged -= OnDepthAdjustmentRequested;
        _amlClb.Changed -= OnAmlClbChanged;
    }

    private void OnPaletteChanged(PaletteType _) => ApplyCurrent();

    private void OnMarinerChanged(MarinerSettings _) => ApplyCurrent();

    // Times drawn on the chart (a cyclone's forecast times) follow the
    // Local/UTC preference.
    private void OnTimeFormatChanged(TimeFormat _) => ApplyCurrent();

    private void OnPresentationChanged() => ApplyCurrent();

    private void ApplyCurrent()
    {
        // What each map is asked to draw now: the full refresh draws it, so
        // it's applied once that lands, unless a newer request superseded it.
        var requested = Requests();
        _ = ApplyCurrentAsync(_projection.CreateSnapshot(), requested);
    }

    // Each open map's requested water level, or "the map"'s while none is open.
    private (MapViewId? Map, IDepthAdjustment? Adjustment)[] Requests()
    {
        var maps = _depthAdjustment.Maps;
        return maps.Count == 0
            ? [(null, _depthAdjustment.Requested(null))]
            : [.. maps.Select(map => ((MapViewId?)map, _depthAdjustment.Requested(map)))];
    }

    // AML CLB drawn or not: only the depth layers (S-101, S-57, S-102) draw
    // the safety contour, so they re-draw as for a water level change, each
    // map with its own, and no "settings applied" toast shows for loading a
    // cell.
    private void OnAmlClbChanged()
    {
        foreach (var (map, adjustment) in Requests())
            _ = ApplyDepthAdjustmentAsync(map, adjustment);
    }

    private async Task ApplyCurrentAsync(
        MapPresentationState presentation,
        (MapViewId? Map, IDepthAdjustment? Adjustment)[] requested)
    {
        try
        {
            await _controller.SetPresentationAsync(presentation).ConfigureAwait(true);
            foreach (var (map, adjustment) in requested)
                _depthAdjustment.MarkApplied(map, adjustment);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to apply map presentation:\n{ex}");
        }
    }

    // Chart-wide water level adjustment (#1132), at each map's own time (split
    // map step 3 §2.5): only that map's depth layers re-draw, and its applied
    // state moves to the new time once they have.
    private void OnDepthAdjustmentRequested(object? sender, MapViewId? map) =>
        _ = ApplyDepthAdjustmentAsync(map, _depthAdjustment.Requested(map));

    private async Task ApplyDepthAdjustmentAsync(MapViewId? map, IDepthAdjustment? adjustment)
    {
        try
        {
            // The current settings (with the safety contour's halo while AML
            // CLB is drawn) and the map's water level.
            var presentation = _projection.CreateSnapshot().WithDepthAdjustment(adjustment);
            if (await _controller.SetDepthAdjustmentAsync(map, presentation).ConfigureAwait(true))
                _depthAdjustment.MarkApplied(map, adjustment);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to apply water level adjustment:\n{ex}");
        }
    }
}
