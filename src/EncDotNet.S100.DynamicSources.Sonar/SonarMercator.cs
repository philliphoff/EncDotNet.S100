using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;

namespace EncDotNet.S100.DynamicSources.Sonar;

/// <summary>
/// Spherical Web-Mercator (EPSG:3857) projection matching
/// <c>EncDotNet.S100.Rendering.Scene.WebMercator</c> and Mapsui's
/// <c>SphericalMercator</c> (<c>R = 6378137 m</c>).
/// </summary>
internal static class SonarMercator
{
    public const double EarthRadius = 6_378_137.0;
    public const double MaxLatitude = 85.05112878;
    private const double DegToRad = Math.PI / 180.0;
    private const double RadToDeg = 180.0 / Math.PI;

    public static (double X, double Y) FromGeoPosition(GeoPosition position)
    {
        var clampedLat = Math.Clamp(position.Latitude, -MaxLatitude, MaxLatitude);
        var x = EarthRadius * position.Longitude * DegToRad;
        var y = EarthRadius * Math.Log(Math.Tan(Math.PI / 4.0 + clampedLat * DegToRad / 2.0));
        return (x, y);
    }

    public static GeoPosition ToGeoPosition(double x, double y)
    {
        var lon = x / EarthRadius * RadToDeg;
        var lat = (2.0 * Math.Atan(Math.Exp(y / EarthRadius)) - Math.PI / 2.0) * RadToDeg;
        lat = Math.Clamp(lat, -MaxLatitude, MaxLatitude);
        return new GeoPosition(lat, lon);
    }

    /// <summary>
    /// Ellipsoid-accurate local ground-metres to EPSG:3857 metres scale factors
    /// (<c>ScaleX</c> eastward, <c>ScaleY</c> northward) at
    /// <paramref name="latitudeDegrees"/>, matching
    /// <see cref="Wgs84Geodesy.GeodesicDestination"/> to sub-millimetre
    /// accuracy over sonar-swath ranges.
    /// </summary>
    public static (double ScaleX, double ScaleY) MetresToMercatorScale(double latitudeDegrees)
    {
        var clampedLat = Math.Clamp(latitudeDegrees, -MaxLatitude, MaxLatitude);
        var (metresPerDegNorth, metresPerDegEast) = Wgs84Geodesy.MetresPerDegree(clampedLat);
        var mercXPerDeg = EarthRadius * DegToRad;
        var mercYPerDeg = mercXPerDeg / Math.Cos(clampedLat * DegToRad);
        return (mercXPerDeg / metresPerDegEast, mercYPerDeg / metresPerDegNorth);
    }
}
