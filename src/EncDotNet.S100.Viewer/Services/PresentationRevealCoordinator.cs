using EncDotNet.S100.Viewer.Services.Notifications;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Drives the map session's lazy "reveal" re-portrayal: when the viewport
/// changes, cells that a prior viewport-gated presentation change deferred as
/// off-view are re-portrayed once they scroll back into view.
/// </summary>
/// <remarks>
/// <para>
/// The application service provider owns this singleton for the Viewer
/// lifetime. It owns only the viewport subscription; the map session and its
/// layers remain owned by the injected <see cref="DatasetLoaderService"/>.
/// </para>
/// <para>
/// It listens to every map's viewport (<see cref="IMapViewportSet"/>), so
/// panning a map of a split that isn't the active one reveals its cells too
/// (#1732); each map's session reveals against its own viewport.
/// </para>
/// <para>
/// Viewport changes are debounced (trailing edge) so a single pan/zoom gesture
/// coalesces into one reveal pass, and the pass is marshalled to the UI thread
/// because it composes the map layer stack.
/// </para>
/// </remarks>
internal sealed class PresentationRevealCoordinator : IDisposable
{
    private readonly ISettledMapViewportSet _viewports;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly DatasetLoaderService _loader;
    private bool _disposed;

    public PresentationRevealCoordinator(
        ISettledMapViewportSet viewports,
        IUiDispatcher uiDispatcher,
        DatasetLoaderService loader)
    {
        ArgumentNullException.ThrowIfNull(viewports);
        ArgumentNullException.ThrowIfNull(uiDispatcher);
        ArgumentNullException.ThrowIfNull(loader);

        _viewports = viewports;
        _uiDispatcher = uiDispatcher;
        _loader = loader;
        _viewports.ViewportsChanged += OnViewportsChanged;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _viewports.ViewportsChanged -= OnViewportsChanged;
    }

    private void OnViewportsChanged(object? sender, IReadOnlyList<MapViewViewport> viewports)
    {
        if (_disposed || viewports.Count == 0)
            return;

        // Each session reveals against its own map's viewport; the first is
        // the fallback for a map not laid out yet.
        var snapshot = viewports[0].Snapshot;

        // The reveal pass composes the map layer stack, so run it on the UI
        // thread regardless of which thread published the settled viewport.
        if (_uiDispatcher.IsOnUiThread)
        {
            _ = RevealOnUiThreadAsync(snapshot);
        }
        else
        {
            _uiDispatcher.Post(() => _ = RevealOnUiThreadAsync(snapshot));
        }
    }

    private async Task RevealOnUiThreadAsync(MapViewportSnapshot snapshot)
    {
        if (_disposed)
            return;

        try
        {
            await _loader.RefreshRevealedAsync(snapshot).ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Reveal refresh failed:\n{exception}");
        }
    }
}
