using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>A point spatial object (S-100 Part 3 §3-6.5; <c>RCNM</c> 110).</summary>
public sealed class SpatialPoint : SpatialRecord
{
    /// <summary>The position.</summary>
    public required GeoPosition Position { get; init; }

    /// <summary>The third coordinate (a depth or height), or <c>null</c> for a 2-D point.</summary>
    public double? Z { get; init; }
}
