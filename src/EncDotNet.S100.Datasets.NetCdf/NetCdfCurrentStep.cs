namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>
/// The surface currents at one time of a <see cref="NetCdfCurrentGrid"/>:
/// speeds and directions row-major on <see cref="NetCdfCurrentGrid.Grid"/>
/// (<c>row × NumColumns + column</c>, the south row first) for a regular
/// grid, or one per point of <see cref="NetCdfCurrentGrid.Points"/>, in
/// that order, for a curvilinear grid or a mesh.
/// </summary>
public sealed class NetCdfCurrentStep
{
    internal NetCdfCurrentStep(float[] speeds, float[] directions)
    {
        Speeds = speeds;
        Directions = directions;
    }

    /// <summary>
    /// The speeds, in knots; <see cref="float.NaN"/> where the current is
    /// missing (land or a fill value).
    /// </summary>
    public IReadOnlyList<float> Speeds { get; }

    /// <summary>
    /// The directions toward which the current flows, in degrees clockwise
    /// from true north, from 0 up to 360 (the oceanographic "going to"
    /// convention S-111 uses); <see cref="float.NaN"/> where the current is
    /// missing. A calm current (zero speed) has direction 0.
    /// </summary>
    public IReadOnlyList<float> Directions { get; }
}
