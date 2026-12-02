namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>
/// Which variables and level <see cref="NetCdfCurrentGrid"/> reads, when the
/// file doesn't make it plain.
/// </summary>
public sealed class NetCdfCurrentGridOptions
{
    /// <summary>
    /// The eastward velocity variable (<c>u</c>), named together with
    /// <see cref="NorthwardVariable"/>; <see langword="null"/> to find the
    /// currents by CF <c>standard_name</c>. On a curvilinear grid it may be
    /// the grid's x component instead (ROMS <c>u</c>), which
    /// <see cref="NetCdfCurrentGrid"/> turns to east and north with the
    /// grid's <c>angle</c>.
    /// </summary>
    public string? EastwardVariable { get; init; }

    /// <summary>
    /// The northward velocity variable (<c>v</c>), named together with
    /// <see cref="EastwardVariable"/>; on a curvilinear grid it may be the
    /// grid's y component (ROMS <c>v</c>).
    /// </summary>
    public string? NorthwardVariable { get; init; }

    /// <summary>
    /// The speed variable, named together with <see cref="DirectionVariable"/>
    /// in place of eastward and northward velocity.
    /// </summary>
    public string? SpeedVariable { get; init; }

    /// <summary>
    /// The direction variable, named together with <see cref="SpeedVariable"/>.
    /// It needs a CF <c>standard_name</c> that says which way it points
    /// (<c>sea_water_velocity_to_direction</c>,
    /// <c>direction_of_sea_water_velocity</c> or
    /// <c>sea_water_velocity_from_direction</c>).
    /// </summary>
    public string? DirectionVariable { get; init; }

    /// <summary>
    /// The depth of the level to read, in metres below the sea surface, or
    /// <see langword="null"/> for the default. With several levels it picks
    /// the level at this depth (within 1 cm), where by default the shallowest
    /// is read. With one level it must match the depth the file gives, or
    /// states the depth when the file gives none.
    /// </summary>
    public double? Depth { get; init; }
}
