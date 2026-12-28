using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Datasets.Pipelines.Navigation;

/// <summary>
/// The area a route check reads charts in: boxes along the route that hold its
/// corridor, for <see cref="CatalogAreaReader"/>.
/// </summary>
/// <remarks>
/// A leg gets a box per piece rather than one for the whole leg, so a long
/// diagonal leg doesn't take in the charts of everything between its ends.
/// S-104 and S-111 stations are used up to 10 km from the route, outside these
/// boxes: <see cref="CatalogAreaReader.ReadWithStationsAsync"/> reads them too.
/// </remarks>
public static class RouteReadArea
{
    private const double PieceMeters = 5 * PassageGeodesy.MetersPerNauticalMile;

    private const int MaxPieces = 256;

    // A leg without limits is judged at RouteCheckOptions.DefaultLimit, and a
    // danger near it within ChartCheckOptions.DangerNearbyMeters.
    private static readonly double DefaultLimitMeters = RouteCheckOptions.Default.DefaultLimit.TotalMetres;
    private static readonly double DefaultNearbyMeters = RouteCheckOptions.Default.Chart.DangerNearbyMeters;

    /// <summary>The boxes along <paramref name="legs"/>, in route order.</summary>
    /// <param name="legs">The legs, with their cross-track limits.</param>
    /// <param name="corridorOverride">The half-width that replaces every leg's limits (<see cref="RouteCheckSettings.CorridorOverride"/>), or <see langword="null"/>.</param>
    /// <param name="nearbyDistance">How far beyond the limits a danger is near (<see cref="RouteCheckSettings.NearbyDistance"/>), or <see langword="null"/> for the default.</param>
    /// <returns>The boxes; one that crosses ±180° has its west edge greater than its east.</returns>
    public static IReadOnlyList<GeoBoundingBox> Of(IReadOnlyList<PassageLeg> legs, Length? corridorOverride = null, Length? nearbyDistance = null)
    {
        ArgumentNullException.ThrowIfNull(legs);

        var stretches = new List<(GeoPosition From, GeoPosition To, PassageLeg Leg, double Meters)>();
        foreach (var leg in legs)
        {
            for (var i = 1; i < leg.Points.Count; i++)
            {
                stretches.Add((leg.Points[i - 1], leg.Points[i], leg,
                    PassageGeodesy.DistanceMeters(leg.Points[i - 1], leg.Points[i], leg.Geometry)));
            }
        }

        var piece = Math.Max(PieceMeters, stretches.Sum(s => s.Meters) / MaxPieces);
        var boxes = new List<GeoBoundingBox>();
        foreach (var (from, to, leg, meters) in stretches)
        {
            var limit = corridorOverride?.TotalMetres
                ?? Math.Max(leg.PortLimit?.TotalMetres ?? DefaultLimitMeters, leg.StarboardLimit?.TotalMetres ?? DefaultLimitMeters);
            var margin = Math.Max(0, limit) + Math.Max(0, nearbyDistance?.TotalMetres ?? DefaultNearbyMeters) + CatalogAreaReader.MarginMeters;
            var count = Math.Max(1, (int)Math.Ceiling(meters / piece));
            var start = from;
            for (var k = 1; k <= count; k++)
            {
                var end = k == count ? to : PassageGeodesy.Interpolate(from, to, (double)k / count, leg.Geometry);
                boxes.Add(Box(start, end, margin));
                start = end;
            }
        }

        return boxes;
    }

    /// <summary>The boxes along the straight (geodesic) line between two positions, in order, for a cross section.</summary>
    /// <param name="from">One end.</param>
    /// <param name="to">The other end.</param>
    /// <returns>The boxes, as <see cref="Of"/> gives them.</returns>
    public static IReadOnlyList<GeoBoundingBox> Along(GeoPosition from, GeoPosition to) =>
        Of([new PassageLeg { Points = [from, to], Geometry = LegGeometry.GreatCircle }]);

    private static GeoBoundingBox Box(GeoPosition a, GeoPosition b, double marginMeters)
    {
        var south = Math.Max(-90, Math.Min(a.Latitude, b.Latitude) - (marginMeters / PassageGeodesy.MetersPerDegreeLatitude));
        var north = Math.Min(90, Math.Max(a.Latitude, b.Latitude) + (marginMeters / PassageGeodesy.MetersPerDegreeLatitude));
        var widest = Math.Max(Math.Abs(south), Math.Abs(north)) * Math.PI / 180;
        var marginLongitude = marginMeters / (PassageGeodesy.MetersPerDegreeLatitude * Math.Max(0.01, Math.Cos(widest)));

        // The short way round: a piece is far less than half the globe long.
        var fromLongitude = a.Longitude;
        var delta = Math.IEEERemainder(b.Longitude - a.Longitude, 360);
        var west = Math.Min(fromLongitude, fromLongitude + delta) - marginLongitude;
        var east = Math.Max(fromLongitude, fromLongitude + delta) + marginLongitude;
        return east - west >= 360
            ? new GeoBoundingBox(south, -180, north, 180)
            : new GeoBoundingBox(south, Wrap(west), north, Wrap(east));
    }

    private static double Wrap(double longitude) =>
        longitude is >= -180 and <= 180 ? longitude : Math.IEEERemainder(longitude, 360);
}
