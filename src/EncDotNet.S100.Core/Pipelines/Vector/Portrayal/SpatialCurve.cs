using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// A curve spatial object: a start point, an end point and the control points
/// between them (S-100 Part 3 §3-6.5; <c>RCNM</c> 120; Part 13 §13-8.2.1
/// <c>CreateCurve</c>).
/// </summary>
/// <remarks>
/// The start and end points are spatial objects of their own, so two curves
/// that meet share them in ISO 8211 data. A GML view gives each curve its own
/// start and end points, built from the curve's first and last positions.
/// </remarks>
public sealed class SpatialCurve : SpatialRecord
{
    /// <summary>The start point, or <c>null</c> when the record names none.</summary>
    public SpatialId? StartPoint { get; init; }

    /// <summary>The end point, or <c>null</c> when the record names none.</summary>
    public SpatialId? EndPoint { get; init; }

    /// <summary>
    /// The positions between the start and the end point, in order; empty for
    /// a curve that is a straight segment.
    /// </summary>
    public required IReadOnlyList<GeoPosition> ControlPoints { get; init; }
}
