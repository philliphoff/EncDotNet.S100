namespace EncDotNet.S100.Pipelines.Coverage;

/// <summary>
/// Encapsulates the grid-to-world coordinate transform for a sampled coverage.
/// Converts grid cell (row, col) positions to geographic coordinates in the
/// grid's native CRS.
/// </summary>
public sealed class GridGeoreferencer
{
    private readonly GridMetadata _metadata;

    /// <summary>Creates a georeferencer for a grid.</summary>
    /// <param name="metadata">The grid geometry (origin and spacing in the native CRS).</param>
    /// <param name="crs">Identifier of the grid's native CRS (e.g. <c>"EPSG:4326"</c>, <c>"EPSG:32608"</c>).</param>
    public GridGeoreferencer(GridMetadata metadata, string crs)
    {
        _metadata = metadata;
        CRS = crs;
    }

    /// <summary>The EPSG code or identifier of the grid's native CRS (e.g. "EPSG:4326", "EPSG:32608").</summary>
    public string CRS { get; }

    /// <summary>The underlying grid metadata.</summary>
    public GridMetadata Metadata => _metadata;

    /// <summary>
    /// Converts a grid cell position to coordinates in the grid's native CRS.
    /// For geographic CRS, returns (longitude, latitude).
    /// For projected CRS (e.g. UTM), returns (easting, northing).
    /// </summary>
    public (double X, double Y) ToNative(int row, int col) =>
        (
            _metadata.OriginLongitude + col * _metadata.SpacingLongitudinal,
            _metadata.OriginLatitude + row * _metadata.SpacingLatitudinal
        );

    /// <summary>
    /// Inverse: converts native CRS coordinates to the grid cell containing
    /// them. Grid positions are cell centres (<see cref="ToNative"/>), so a
    /// cell runs half a spacing either side of its position; the result can
    /// lie outside the grid.
    /// </summary>
    public (int Row, int Col) ToGrid(double x, double y) =>
        (
            (int)Math.Floor(((y - _metadata.OriginLatitude) / _metadata.SpacingLatitudinal) + 0.5),
            (int)Math.Floor(((x - _metadata.OriginLongitude) / _metadata.SpacingLongitudinal) + 0.5)
        );
}
