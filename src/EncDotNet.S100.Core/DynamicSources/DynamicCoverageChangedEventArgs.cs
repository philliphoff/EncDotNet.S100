using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.DynamicSources;

/// <summary>
/// Event payload raised by <see cref="IDynamicCoverageSource.Changed"/> when
/// one or more tiles have been updated, evicted, or reset.
/// </summary>
public sealed class DynamicCoverageChangedEventArgs : EventArgs
{
    /// <summary>
    /// Creates change event arguments describing dirty and evicted tiles.
    /// </summary>
    /// <param name="kind">Nature of the coverage update.</param>
    /// <param name="dirtyTiles">Tiles whose cell values changed and should be repainted.</param>
    /// <param name="evictedTiles">Tiles evicted or removed from the active set.</param>
    /// <param name="geographicExtent">Optional WGS-84 bounding box covering the changed area.</param>
    public DynamicCoverageChangedEventArgs(
        DynamicSourceChangeKind kind,
        IReadOnlyList<DynamicCoverageTileKey>? dirtyTiles = null,
        IReadOnlyList<DynamicCoverageTileKey>? evictedTiles = null,
        BoundingBox? geographicExtent = null)
    {
        Kind = kind;
        DirtyTiles = dirtyTiles ?? [];
        EvictedTiles = evictedTiles ?? [];
        GeographicExtent = geographicExtent;
    }

    /// <summary>Nature of the change.</summary>
    public DynamicSourceChangeKind Kind { get; }

    /// <summary>Tiles whose contents changed and need incremental repainting.</summary>
    public IReadOnlyList<DynamicCoverageTileKey> DirtyTiles { get; }

    /// <summary>Tiles evicted from the rolling window or cleared on reset.</summary>
    public IReadOnlyList<DynamicCoverageTileKey> EvictedTiles { get; }

    /// <summary>Optional WGS-84 bounding box of the updated region.</summary>
    public BoundingBox? GeographicExtent { get; }
}
