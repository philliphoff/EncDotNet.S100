namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>How a NetCDF file gives its surface currents (<see cref="NetCdfCurrentGrid.Components"/>).</summary>
public enum NetCdfCurrentComponents
{
    /// <summary>
    /// Eastward and northward velocity (<c>u</c> and <c>v</c>, CF
    /// <c>eastward_sea_water_velocity</c> and <c>northward_sea_water_velocity</c>).
    /// </summary>
    Velocity,

    /// <summary>
    /// Speed and direction (CF <c>sea_water_speed</c> and
    /// <c>sea_water_velocity_to_direction</c>).
    /// </summary>
    SpeedAndDirection,
}
