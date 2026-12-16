namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// A surface: an exterior ring and any interior rings, each a curve or
/// composite curve used in a direction (S-100 Part 3 §3-6.5; <c>RCNM</c> 130).
/// </summary>
public sealed class SpatialSurface : SpatialRecord
{
    /// <summary>The exterior ring, or <c>null</c> when the record names none.</summary>
    public SpatialAssociation? ExteriorRing { get; init; }

    /// <summary>The interior rings (holes), in order.</summary>
    public IReadOnlyList<SpatialAssociation> InteriorRings { get; init; } = [];
}
