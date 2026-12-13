namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// A debounced <see cref="IMapViewportSet"/> whose
/// <see cref="IMapViewportSet.ViewportsChanged"/> event fires only once
/// pan/zoom motion across the registered maps settles, allowing multi-map
/// consumers (hosted data sources, lazy loading) to share a single settle timer.
/// </summary>
/// <remarks>
/// <see cref="IMapViewportSet.Current"/> always reflects the underlying live
/// viewports so on-demand queries read the true current views.
/// </remarks>
internal interface ISettledMapViewportSet : IMapViewportSet
{
    /// <summary>
    /// Whether a viewport change across any map is currently waiting for the
    /// settle window or being delivered.
    /// </summary>
    bool HasPending { get; }
}
