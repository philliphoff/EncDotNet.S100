namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>How the points of a NetCDF model variable are laid out.</summary>
public enum NetCdfGridGeometry
{
    /// <summary>
    /// A regular latitude/longitude grid: 1-D, evenly spaced latitude and
    /// longitude coordinates along their own dimensions (CF §4.1, §4.2).
    /// </summary>
    Regular,

    /// <summary>
    /// A curvilinear grid: 2-D latitude and longitude auxiliary coordinates
    /// on the variable's two horizontal dimensions (CF §5.2, §5.6), as ROMS
    /// writes.
    /// </summary>
    Curvilinear,

    /// <summary>
    /// An unstructured mesh: latitude and longitude along one node or element
    /// dimension, as FVCOM and ADCIRC write, or a UGRID <c>mesh_topology</c>
    /// with <c>node_coordinates</c> or <c>face_coordinates</c>.
    /// </summary>
    Unstructured,
}
