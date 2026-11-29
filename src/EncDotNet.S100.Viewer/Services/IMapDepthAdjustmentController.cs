using EncDotNet.S100.Datasets.Pipelines;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// The viewer's map presentation controller, which also applies a water level
/// adjustment to one map of a split (split map step 3 §2.5, D26): each map
/// draws its depths at its own time.
/// </summary>
/// <remarks>
/// The maps' adjustments are the controller's own state: the
/// <see cref="MapPresentationState.DepthAdjustment"/> of a presentation given
/// to <see cref="IMapPresentationController.SetPresentationAsync"/> is replaced
/// by each map's, and
/// <see cref="IMapPresentationController.SetDepthAdjustmentAsync"/> sets every
/// map's.
/// </remarks>
internal interface IMapDepthAdjustmentController : IMapPresentationController
{
    /// <summary>
    /// Sets <paramref name="map"/>'s water level adjustment to
    /// <paramref name="presentation"/>'s <see cref="MapPresentationState.DepthAdjustment"/>
    /// and re-draws only that map's depth-adjusted datasets.
    /// </summary>
    /// <param name="map">The map; <see langword="null"/> for every map.</param>
    /// <param name="presentation">The presentation carrying the map's new adjustment.</param>
    /// <param name="cancellationToken">Cancels the refresh.</param>
    /// <returns>
    /// <see langword="true"/> when the map now shows this adjustment (or will
    /// once its session joins), or <see langword="false"/> when a newer one
    /// superseded it.
    /// </returns>
    Task<bool> SetDepthAdjustmentAsync(
        MapViewId? map,
        MapPresentationState presentation,
        CancellationToken cancellationToken = default);
}
