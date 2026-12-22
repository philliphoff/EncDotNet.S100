namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// The kind of a spatial object in an <see cref="IPortrayalDataView"/>
/// (S-100 Part 3 §3-6.5 spatial types; Part 13 §13-8.2.1 spatial access).
/// </summary>
/// <remarks>
/// The values are the ISO 8211 record name (<c>RCNM</c>) codes of the
/// matching spatial records (S-100 Part 10a §10a-5.1), so an S-101 view maps
/// its records without a lookup and every view formats a
/// <see cref="SpatialId"/> the way the Part 13 host functions already expect
/// (<c>"RCNM:RCID"</c>).
/// </remarks>
public enum SpatialType : byte
{
    /// <summary>No or an unknown spatial type.</summary>
    None = 0,

    /// <summary>A point (<c>RCNM</c> 110).</summary>
    Point = 110,

    /// <summary>A multi-point, such as a set of soundings (<c>RCNM</c> 115).</summary>
    MultiPoint = 115,

    /// <summary>A curve with a start and an end point (<c>RCNM</c> 120).</summary>
    Curve = 120,

    /// <summary>An ordered sequence of curves (<c>RCNM</c> 125).</summary>
    CompositeCurve = 125,

    /// <summary>A surface bounded by rings (<c>RCNM</c> 130).</summary>
    Surface = 130,
}
