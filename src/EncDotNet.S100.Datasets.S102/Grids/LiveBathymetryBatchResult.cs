using EncDotNet.S100.DynamicSources;

namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// Outcome of ingesting a batch of observations into a
/// <see cref="LiveBathymetryGrid"/>.
/// </summary>
public sealed class LiveBathymetryBatchResult
{
    /// <summary>Empty result for batches that produced no grid changes.</summary>
    public static LiveBathymetryBatchResult Empty { get; } = new([], [], 0, 0);

    /// <summary>
    /// Creates a batch ingestion result.
    /// </summary>
    /// <param name="dirtyTiles">Tiles whose committed cell values changed.</param>
    /// <param name="evictedTiles">Tiles evicted to stay within the LRU cap.</param>
    /// <param name="acceptedObservations">Number of valid observations accepted into the grid.</param>
    /// <param name="committedCells">Number of committed cell updates produced by the batch.</param>
    public LiveBathymetryBatchResult(
        IReadOnlyList<DynamicCoverageTileKey> dirtyTiles,
        IReadOnlyList<DynamicCoverageTileKey> evictedTiles,
        int acceptedObservations,
        int committedCells)
    {
        DirtyTiles = dirtyTiles;
        EvictedTiles = evictedTiles;
        AcceptedObservations = acceptedObservations;
        CommittedCells = committedCells;
    }

    /// <summary>Tiles whose committed cell values changed and need repainting.</summary>
    public IReadOnlyList<DynamicCoverageTileKey> DirtyTiles { get; }

    /// <summary>Tiles evicted from the rolling LRU window during this batch.</summary>
    public IReadOnlyList<DynamicCoverageTileKey> EvictedTiles { get; }

    /// <summary>Count of observations that passed validation and confidence gating.</summary>
    public int AcceptedObservations { get; }

    /// <summary>Count of committed cell updates written during this batch.</summary>
    public int CommittedCells { get; }
}
