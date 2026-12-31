using EncDotNet.S100.Viewer.Diagnostics;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Points the window's render-activity and settle monitors at the window's
/// maps (split map, #1732, #1735): the busy and motion probes ask every map, so the MCP
/// <c>await_render_idle</c> tool with no <c>map</c> waits for all of them; the
/// settle probe (<c>await_settled</c>) and its redraw follow the active map.
/// A tool given a <c>map</c> uses that map's own monitor and probes
/// (<see cref="MapView.RenderActivity"/>, <see cref="MapView.EvaluateSettle"/>).
/// </summary>
internal sealed class MapViewProbes : IDisposable
{
    private readonly MapViews _views;
    private readonly RenderActivityMonitor _activity;
    private readonly ViewSettleMonitor _settle;

    /// <summary>Starts following <paramref name="views"/>.</summary>
    /// <param name="views">The window's maps.</param>
    /// <param name="activity">The render-activity monitor.</param>
    /// <param name="settle">The settle monitor.</param>
    public MapViewProbes(MapViews views, RenderActivityMonitor activity, ViewSettleMonitor settle)
    {
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(settle);
        _views = views;
        _activity = activity;
        _settle = settle;
        _views.ActiveChanged += OnActiveChanged;
        OnActiveChanged(this, EventArgs.Empty);
    }

    /// <summary>Stops following the maps and clears the probes.</summary>
    public void Dispose()
    {
        _views.ActiveChanged -= OnActiveChanged;
        Clear();
    }

    private void OnActiveChanged(object? sender, EventArgs e)
    {
        if (_views.Active is not MapView active)
        {
            Clear();
            return;
        }

        _activity.BusyProbe = () => _views.All.OfType<MapView>().Any(view => view.IsBusy());
        _activity.MotionProbe = () => _views.All.OfType<MapView>().Any(view => view.IsMoving());
        _settle.TileProbe = active.EvaluateSettle;
        _settle.RequestRedraw = active.RefreshGraphics;
    }

    private void Clear()
    {
        // No map: a torn-down map mustn't be probed.
        _activity.BusyProbe = null;
        _activity.MotionProbe = null;
        _settle.TileProbe = null;
        _settle.RequestRedraw = null;
    }
}
