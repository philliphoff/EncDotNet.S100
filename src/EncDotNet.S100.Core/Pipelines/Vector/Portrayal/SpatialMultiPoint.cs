using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// A multi-point spatial object, such as a set of soundings (S-100 Part 3
/// §3-6.5; <c>RCNM</c> 115).
/// </summary>
public sealed class SpatialMultiPoint : SpatialRecord
{
    /// <summary>The positions, in encoded order.</summary>
    public required IReadOnlyList<GeoPosition> Positions { get; init; }

    /// <summary>
    /// The third coordinate of each position, such as a sounding depth, in the
    /// order of <see cref="Positions"/>; empty for 2-D points.
    /// </summary>
    public IReadOnlyList<double> Z { get; init; } = [];
}
