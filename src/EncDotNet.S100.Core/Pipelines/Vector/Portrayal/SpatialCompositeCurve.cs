namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// A composite curve: an ordered sequence of curves, each used in a direction
/// (S-100 Part 3 §3-6.5; <c>RCNM</c> 125).
/// </summary>
public sealed class SpatialCompositeCurve : SpatialRecord
{
    /// <summary>The component curves and composite curves, in order.</summary>
    public required IReadOnlyList<SpatialAssociation> Components { get; init; }
}
