using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.Pipelines.Geometry;

/// <summary>
/// A geographic bounding rectangle in WGS-84, expressed as decimal
/// degrees with inclusive edges.
/// </summary>
/// <param name="SouthLatitude">Minimum latitude; must be in <c>[-90, 90]</c>.</param>
/// <param name="WestLongitude">Minimum longitude; must be in <c>[-180, 180]</c>.</param>
/// <param name="NorthLatitude">Maximum latitude; must be in <c>[-90, 90]</c> and <c>&gt;= SouthLatitude</c>.</param>
/// <param name="EastLongitude">Maximum longitude; must be in <c>[-180, 180]</c>. May be less than <c>WestLongitude</c> for a box that crosses ±180°.</param>
/// <remarks>
/// Mirrors <see cref="EncDotNet.S100.Pipelines.BoundingBox"/> but ships
/// as an MCP-tool-facing value type. Conversion helpers live on
/// <see cref="GeoQuery"/>.
/// </remarks>
public sealed record GeoBoundingBox(
    double SouthLatitude,
    double WestLongitude,
    double NorthLatitude,
    double EastLongitude)
{
    /// <summary>The box this far round a position.</summary>
    /// <param name="position">The position.</param>
    /// <param name="meters">How far, in metres.</param>
    /// <returns>The box; one that crosses ±180° has its west edge greater than its east.</returns>
    public static GeoBoundingBox Around(GeoPoint position, double meters)
    {
        ArgumentNullException.ThrowIfNull(position);
        return new GeoBoundingBox(position.Latitude, position.Longitude, position.Latitude, position.Longitude).Expand(meters);
    }

    /// <summary>This box with every edge moved out.</summary>
    /// <param name="meters">How far, in metres; zero or more.</param>
    /// <returns>The box; one that crosses ±180° has its west edge greater than its east.</returns>
    public GeoBoundingBox Expand(double meters)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(meters);
        // A little less than a degree of latitude anywhere, so the box is never short.
        const double metersPerDegree = 110_500;
        var south = Math.Max(-90, SouthLatitude - (meters / metersPerDegree));
        var north = Math.Min(90, NorthLatitude + (meters / metersPerDegree));
        var widest = Math.Max(Math.Abs(south), Math.Abs(north)) * Math.PI / 180;
        var margin = meters / (metersPerDegree * Math.Max(0.01, Math.Cos(widest)));
        return Width(WestLongitude, EastLongitude) + (2 * margin) >= 360
            ? new GeoBoundingBox(south, -180, north, 180)
            : new GeoBoundingBox(south, Wrap(WestLongitude - margin), north, Wrap(EastLongitude + margin));
    }

    /// <summary>Whether a rectangle meets this box; either may cross ±180°.</summary>
    /// <param name="bounds">The rectangle, such as a dataset's extent.</param>
    /// <returns><c>true</c> when they share a point.</returns>
    public bool Meets(BoundingBox bounds)
    {
        ArgumentNullException.ThrowIfNull(bounds);
        return SouthLatitude <= bounds.NorthLatitude && NorthLatitude >= bounds.SouthLatitude
            && (Offset(WestLongitude, bounds.WestLongitude) <= Width(WestLongitude, EastLongitude)
                || Offset(bounds.WestLongitude, WestLongitude) <= Width(bounds.WestLongitude, bounds.EastLongitude));
    }

    // How far east of one meridian another lies, in [0, 360).
    private static double Offset(double from, double to) => (((to - from) % 360) + 360) % 360;

    private static double Width(double west, double east) => east < west ? east - west + 360 : east - west;

    private static double Wrap(double longitude) =>
        longitude is >= -180 and <= 180 ? longitude : Math.IEEERemainder(longitude, 360);
}
