using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.DynamicSources;

/// <summary>
/// A push-driven publisher of live, incrementally updated gridded coverage
/// data (such as a forward-looking sonar bathymetry swath). Sources are
/// graphics-agnostic and depend only on <c>EncDotNet.S100.Core</c>.
/// </summary>
/// <remarks>
/// <para>
/// Unlike <see cref="IDynamicFeatureSource"/> (which publishes discrete vector
/// snapshots), <see cref="IDynamicCoverageSource"/> exposes a spatially tiled
/// grid so high-rate sensor feeds (1–10+ Hz) can publish incremental
/// dirty-tile updates without rebuilding or reprojecting the full viewport.
/// </para>
/// <para>
/// <b>Threading.</b> <see cref="Changed"/> may be raised on any thread.
/// <see cref="Metadata"/>, <see cref="ActiveTileKeys"/>,
/// <see cref="GeographicExtent"/>, <see cref="GetTileSnapshot"/>, and
/// <see cref="Sample"/> must all be safe to invoke concurrently from any
/// thread (such as UI rendering, depth probes, and navigation checks).
/// </para>
/// </remarks>
public interface IDynamicCoverageSource
{
    /// <summary>
    /// Instance-unique identifier distinguishing this coverage source from
    /// others registered in the same host. Stable for the lifetime of the source.
    /// </summary>
    string Id { get; }

    /// <summary>
    /// Current grid, display-plane, and vertical-reference metadata.
    /// </summary>
    DynamicCoverageMetadata Metadata { get; }

    /// <summary>
    /// Snapshot of tile keys currently resident in the source's rolling grid.
    /// </summary>
    IReadOnlyList<DynamicCoverageTileKey> ActiveTileKeys { get; }

    /// <summary>
    /// Approximate WGS-84 bounding box covering all currently resident tiles,
    /// or <see langword="null"/> when no data has been accumulated.
    /// </summary>
    BoundingBox? GeographicExtent { get; }

    /// <summary>
    /// Returns an immutable snapshot of the tile identified by
    /// <paramref name="key"/>, or <see langword="null"/> if the tile is not
    /// currently resident.
    /// </summary>
    /// <param name="key">The tile key to fetch.</param>
    /// <returns>The tile snapshot, or <see langword="null"/>.</returns>
    DynamicCoverageTileSnapshot? GetTileSnapshot(DynamicCoverageTileKey key);

    /// <summary>
    /// Samples the live coverage at a WGS-84 geographic position, returning
    /// <see langword="null"/> when the cell is unobserved or outside active tiles.
    /// </summary>
    /// <param name="position">The WGS-84 position to sample.</param>
    /// <returns>The cell sample, or <see langword="null"/>.</returns>
    DynamicCoverageCellSample? Sample(GeoPosition position);

    /// <summary>
    /// Raised when one or more tiles have been updated, evicted, or reset.
    /// May be raised on any thread.
    /// </summary>
    event EventHandler<DynamicCoverageChangedEventArgs>? Changed;
}
