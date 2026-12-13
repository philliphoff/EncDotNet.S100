using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>
/// Thrown when water level is on a curvilinear grid or an unstructured mesh
/// and no regrid cell size was given
/// (<see cref="NetCdfWaterLevelGridOptions.RegridCellSize"/>): S-104
/// Edition 2.0.0 allows only a regular grid (Table 10-1), so the model's own
/// points can't be written, but they can be regridded on request. The
/// message ends by suggesting the cell size; a host that names its own option
/// for it uses <see cref="Reason"/> instead.
/// </summary>
public sealed class RegridRequiredException : UnsupportedGridException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="reason">Why the grid isn't read as it is.</param>
    /// <param name="suggestion">What to do instead, appended to <paramref name="reason"/> in the message.</param>
    /// <param name="geometry">The geometry of the file's points.</param>
    public RegridRequiredException(string reason, string suggestion, NetCdfGridGeometry geometry)
        : base(reason + suggestion)
    {
        Reason = reason;
        Geometry = geometry;
    }

    /// <summary>Why the grid isn't read as it is, without the suggestion to regrid it.</summary>
    public string Reason { get; }

    /// <summary>The geometry of the file's points: <see cref="NetCdfGridGeometry.Curvilinear"/> or <see cref="NetCdfGridGeometry.Unstructured"/>.</summary>
    public NetCdfGridGeometry Geometry { get; }
}
