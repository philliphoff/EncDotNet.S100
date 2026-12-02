using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.S102;

/// <summary>
/// Represents a single bathymetric coverage grid within an S-102 dataset.
/// </summary>
public sealed class BathymetryCoverage
{
    /// <summary>
    /// Grid origin y coordinate in the dataset's horizontal CRS: latitude in decimal
    /// degrees when geographic, northing in metres when projected (e.g. UTM).
    /// </summary>
    public required double OriginLatitude { get; init; }

    /// <summary>
    /// Grid origin x coordinate in the dataset's horizontal CRS: longitude in decimal
    /// degrees when geographic, easting in metres when projected (e.g. UTM).
    /// </summary>
    public required double OriginLongitude { get; init; }

    /// <summary>
    /// Grid spacing along y in the dataset's horizontal CRS units (decimal degrees
    /// when geographic, metres when projected).
    /// </summary>
    public required double SpacingLatitudinal { get; init; }

    /// <summary>
    /// Grid spacing along x in the dataset's horizontal CRS units (decimal degrees
    /// when geographic, metres when projected).
    /// </summary>
    public required double SpacingLongitudinal { get; init; }

    /// <summary>Number of grid points in the latitudinal direction (rows).</summary>
    public required int NumPointsLatitudinal { get; init; }

    /// <summary>Number of grid points in the longitudinal direction (columns).</summary>
    public required int NumPointsLongitudinal { get; init; }

    /// <summary>Start sequence describing the origin corner of the grid (e.g. "0,0").</summary>
    public string? StartSequence { get; init; }

    /// <summary>
    /// The HDF5 group path this coverage was read from, e.g.
    /// <c>"/BathymetryCoverage/BathymetryCoverage.01"</c>. Populated by
    /// <see cref="S102DatasetReader"/>; nullable so synthetic test
    /// fixtures may omit it. Validation rules surface this on
    /// per-coverage findings via <c>RelatedFeatureId</c> so consumers
    /// can disambiguate findings across tiles in a multi-tile dataset
    /// (S-102 Edition 3.0.0 §3 tiling).
    /// </summary>
    public string? GroupPath { get; init; }

    /// <summary>
    /// The area the grid's cells cover, in the dataset's horizontal CRS:
    /// half a spacing outside the outer grid points on each axis.
    /// </summary>
    /// <remarks>
    /// <para>
    /// S-102 grid points are cell centres (<c>dataOffsetCode</c> 5,
    /// S-102 Ed 3.0.0 Table 10-4), and the grid origin is the south-western
    /// grid point (§4.4.1, Figure 4-5), so the cells run from
    /// <c>origin − spacing / 2</c> to
    /// <c>origin + (numPoints − 1) × spacing + spacing / 2</c>. That is the
    /// grid envelope of §4.2.1.1.6 and the box the instance bounding box
    /// attributes (Table 10-6, 1a–1d) describe.
    /// </para>
    /// <para>
    /// As with <c>CoverageMetadata.NativeExtent</c>, the
    /// <see cref="BoundingBox"/> is a plain rectangle in native units:
    /// northing and easting in metres for a projected (UTM or UPS) grid.
    /// A negative spacing still gives south below north and west below east.
    /// </para>
    /// </remarks>
    public BoundingBox CellExtent => GetCellExtent(
        OriginLatitude, OriginLongitude,
        SpacingLatitudinal, SpacingLongitudinal,
        NumPointsLatitudinal, NumPointsLongitudinal);

    /// <summary>
    /// The area a grid's cells cover (see <see cref="CellExtent"/>), from its
    /// georeferencing attributes alone.
    /// </summary>
    internal static BoundingBox GetCellExtent(
        double originLatitude, double originLongitude,
        double spacingLatitudinal, double spacingLongitudinal,
        int numPointsLatitudinal, int numPointsLongitudinal)
    {
        var (south, north) = CellRange(originLatitude, spacingLatitudinal, numPointsLatitudinal);
        var (west, east) = CellRange(originLongitude, spacingLongitudinal, numPointsLongitudinal);
        return new BoundingBox(south, west, north, east);
    }

    // The outer cell edges on one axis: half a spacing outside the first and
    // last grid points, whichever way the spacing runs.
    private static (double Min, double Max) CellRange(double origin, double spacing, int count)
    {
        double half = Math.Abs(spacing) / 2;
        double last = origin + (spacing * Math.Max(count - 1, 0));
        return (Math.Min(origin, last) - half, Math.Max(origin, last) + half);
    }

    /// <summary>
    /// Flat array of bathymetry values, ordered row-major.
    /// Index a cell at (row, col) as <c>Values[row * NumPointsLongitudinal + col]</c>.
    /// </summary>
    public required BathymetryValue[] Values { get; init; }
}
