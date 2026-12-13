using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>
/// Which variable <see cref="NetCdfWaterLevelGrid"/> reads, and whether it
/// regrids a curvilinear grid or an unstructured mesh to a regular grid.
/// </summary>
public sealed class NetCdfWaterLevelGridOptions
{
    /// <summary>
    /// The water level variable to read, or <see langword="null"/> to find
    /// one by <see cref="NetCdfWaterLevelGrid.StandardNames"/>.
    /// </summary>
    public string? VariableName { get; init; }

    /// <summary>
    /// Regrid a curvilinear grid or a triangular mesh linearly to a regular
    /// latitude/longitude grid with this cell size, in degrees; or
    /// <see langword="null"/> (the default) to refuse them with
    /// <see cref="RegridRequiredException"/>. S-104 Edition 2.0.0 allows only
    /// a regular grid (Table 10-1), so this is the only way such model output
    /// becomes S-104, and it's opt-in because the values written are then
    /// interpolated, not the model's. A regular grid is never regridded: it
    /// refuses a cell size.
    /// </summary>
    /// <remarks>
    /// The grid's nodes are the whole multiples of the cell size inside the
    /// model's extent (<see cref="LinearRegridder.CreateGrid"/>), or inside
    /// <see cref="RegridBounds"/>; <see cref="LinearRegridder"/> says how the
    /// values are interpolated.
    /// </remarks>
    public double? RegridCellSize { get; init; }

    /// <summary>
    /// Limit the regular grid of <see cref="RegridCellSize"/> to this box
    /// (WGS 84), or <see langword="null"/> for the model's whole extent.
    /// Ignored without a cell size.
    /// </summary>
    public BoundingBox? RegridBounds { get; init; }
}
