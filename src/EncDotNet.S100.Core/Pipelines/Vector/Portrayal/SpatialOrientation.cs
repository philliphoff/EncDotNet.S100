namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// The direction in which a spatial object is used (S-100 Part 3 §3-6.5;
/// the ISO 8211 <c>ORNT</c> subfield, S-100 Part 10a).
/// </summary>
public enum SpatialOrientation : byte
{
    /// <summary>Used in its stored direction (<c>ORNT</c> 1).</summary>
    Forward = 1,

    /// <summary>Used against its stored direction (<c>ORNT</c> 2).</summary>
    Reverse = 2,
}
