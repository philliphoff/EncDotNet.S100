namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// A debounced <see cref="IMapViewportNotifier"/> whose
/// <see cref="IMapViewportNotifier.ViewportChanged"/> event fires only once
/// pan/zoom motion settles, allowing multiple non-HUD services to share a
/// single settle timer instead of each maintaining its own debounce state.
/// </summary>
/// <remarks>
/// <see cref="IMapViewportNotifier.Current"/> always reflects the underlying
/// live viewport so on-demand queries (such as dataset load or view-time
/// changes) read the true current view.
/// </remarks>
internal interface ISettledMapViewportNotifier : IMapViewportNotifier
{
    /// <summary>
    /// Whether a viewport change is currently waiting for the settle window or
    /// being delivered.
    /// </summary>
    bool HasPending { get; }
}
