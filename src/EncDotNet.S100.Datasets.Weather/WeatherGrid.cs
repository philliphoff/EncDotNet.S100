using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.Weather;

/// <summary>
/// A normalised regular latitude/longitude grid (EPSG:4326) in the order
/// <see cref="GridMetadata"/> expects: the origin is the south-west point,
/// rows run north and columns run east, and every longitude is in −180 to 180.
/// Point <c>(row, col)</c> is at
/// <c>(OriginLatitude + row × SpacingLatitudinal, OriginLongitude + col × SpacingLongitudinal)</c>.
/// </summary>
/// <param name="Rows">Number of rows.</param>
/// <param name="Columns">Number of columns.</param>
/// <param name="OriginLatitude">Latitude of the south-west point, in degrees.</param>
/// <param name="OriginLongitude">Longitude of the south-west point, in degrees.</param>
/// <param name="SpacingLatitudinal">Degrees between rows; positive.</param>
/// <param name="SpacingLongitudinal">Degrees between columns; positive.</param>
public sealed record WeatherGrid(
    int Rows,
    int Columns,
    double OriginLatitude,
    double OriginLongitude,
    double SpacingLatitudinal,
    double SpacingLongitudinal)
{
    /// <summary>The number of points, <see cref="Rows"/> × <see cref="Columns"/>.</summary>
    public int CellCount => Rows * Columns;

    /// <summary>
    /// The area the grid's points represent, as
    /// <see cref="CoverageMetadata.NativeExtent"/> reports it: half a spacing
    /// outside the outer points on each axis
    /// (<see cref="GridMetadata.CellExtent"/>), with the latitudes clamped
    /// to −90 to 90.
    /// </summary>
    /// <remarks>
    /// GRIB2 and CF-NetCDF values are at the grid points: GRIB2 grid template
    /// 3.0 gives the first and last grid points (WMO FM 92), and a CF
    /// coordinate variable gives the position of each value. Without
    /// <c>bounds</c>, CF §7.1 lets an application assume the points are at
    /// the centres of the cells. The fills draw each cell centred on its
    /// point and a pick finds the nearest point, so the extent reaches half a
    /// cell past the outer points; a global grid's polar rows stop at the
    /// poles.
    /// </remarks>
    public BoundingBox Extent
    {
        get
        {
            var cells = ToGridMetadata().CellExtent;
            return new BoundingBox(
                Math.Max(-90, cells.SouthLatitude),
                cells.WestLongitude,
                Math.Min(90, cells.NorthLatitude),
                cells.EastLongitude);
        }
    }

    /// <summary>Returns the grid as coverage pipeline <see cref="GridMetadata"/>.</summary>
    public GridMetadata ToGridMetadata() => new()
    {
        NumRows = Rows,
        NumColumns = Columns,
        OriginLatitude = OriginLatitude,
        OriginLongitude = OriginLongitude,
        SpacingLatitudinal = SpacingLatitudinal,
        SpacingLongitudinal = SpacingLongitudinal,
    };
}
