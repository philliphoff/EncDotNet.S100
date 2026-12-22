using EncDotNet.S100.DynamicSources;

namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// Configuration for a streaming, tiled <see cref="LiveBathymetryGrid"/>.
/// </summary>
public sealed record LiveBathymetryGridOptions
{
    /// <summary>
    /// Width and height of one square cell in native CRS units (metres for
    /// EPSG:3857 or UTM). Defaults to <c>1.0</c>.
    /// </summary>
    public double CellSize { get; init; } = 1.0;

    /// <summary>
    /// Number of cells along each edge of a spatial tile. Defaults to
    /// <c>128</c> (128×128 cells per tile).
    /// </summary>
    public int TileSize { get; init; } = 128;

    /// <summary>
    /// Maximum number of resident tiles kept in memory before least-recently-updated
    /// tiles are evicted. Defaults to <c>256</c>.
    /// </summary>
    public int MaxTiles { get; init; } = 256;

    /// <summary>
    /// Cell aggregation statistic. Defaults to
    /// <see cref="LiveBathymetryUpdateMode.Shoalest"/>.
    /// </summary>
    public LiveBathymetryUpdateMode UpdateMode { get; init; } = LiveBathymetryUpdateMode.Shoalest;

    /// <summary>
    /// Minimum number of observations that must land in a cell before its depth
    /// is committed and exposed in snapshots or samples. Setting this above
    /// <c>1</c> filters single-ping water-column noise (fish, kelp, wake
    /// bubbles). Defaults to <c>1</c>.
    /// </summary>
    public int MinPersistenceHits { get; init; } = 1;

    /// <summary>
    /// How many separate pings (distinct observation times) must have
    /// measured a cell at or above a depth for that depth to be reported as
    /// <see cref="DynamicCoverageCellSample.ConfirmedDepth"/>. Several beams of
    /// one ping count once. <c>0</c> turns confirmation off and saves 8 bytes
    /// per cell for each ping. Defaults to <c>3</c>; at most <c>16</c>.
    /// </summary>
    public int ConfirmationPings { get; init; } = 3;

    /// <summary>
    /// Minimum observation confidence in <c>[0, 1]</c> required for a sounding
    /// to be accepted. Observations below this threshold are ignored.
    /// Defaults to <c>0</c>.
    /// </summary>
    public float MinConfidence { get; init; }

    /// <summary>
    /// Native horizontal CRS identifier of the grid. Defaults to
    /// <c>"EPSG:3857"</c>.
    /// </summary>
    public string HorizontalCrs { get; init; } = "EPSG:3857";

    /// <summary>
    /// Default vertical reference surface for observations ingested without an
    /// explicit override. Defaults to
    /// <see cref="DynamicCoverageVerticalReferenceKind.InstantaneousWaterline"/>.
    /// </summary>
    public DynamicCoverageVerticalReferenceKind VerticalReference { get; init; } =
        DynamicCoverageVerticalReferenceKind.InstantaneousWaterline;

    /// <summary>
    /// Default S-100 vertical datum code when <see cref="VerticalReference"/>
    /// is <see cref="DynamicCoverageVerticalReferenceKind.VerticalDatum"/>.
    /// </summary>
    public int? VerticalDatumCode { get; init; }
}
