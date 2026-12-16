namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// Why part of a feature's geometry is masked: the ISO 8211 mask indicator
/// (<c>MIND</c>, S-100 Part 10a) or the GML <c>maskReference</c>
/// <c>xlink:role</c> (S-100 Part 10b §10b-10.1.7).
/// </summary>
public enum SpatialMaskKind : byte
{
    /// <summary>No or an unknown indicator.</summary>
    None = 0,

    /// <summary>The curve is truncated by the dataset limit (<c>MIND</c> 1; GML <c>"truncated"</c>).</summary>
    TruncatedByDatasetLimit = 1,

    /// <summary>The curve's portrayal is suppressed (<c>MIND</c> 2; GML <c>"suppressed"</c>).</summary>
    SuppressPortrayal = 2,
}
