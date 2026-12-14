using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Tracking.Watch;

// The surfaces of a watch area or sector: checked once, with their bounds.
internal static class WatchShape
{
    public static IReadOnlyList<SurfacePart> Check(IReadOnlyList<SurfacePart> surfaces, string parameter)
    {
        ArgumentNullException.ThrowIfNull(surfaces, parameter);
        if (surfaces.Count == 0)
        {
            throw new ArgumentException("At least one surface is needed.", parameter);
        }

        foreach (var surface in surfaces)
        {
            ArgumentNullException.ThrowIfNull(surface, parameter);
            if (surface.ExteriorRing is null || surface.ExteriorRing.Count < 3)
            {
                throw new ArgumentException("Every exterior ring needs at least three vertices.", parameter);
            }
        }

        return surfaces.ToArray();
    }

    public static IReadOnlyList<SurfacePart> Polygon(IReadOnlyList<GeoPosition> exteriorRing, IReadOnlyList<IReadOnlyList<GeoPosition>>? holes)
    {
        ArgumentNullException.ThrowIfNull(exteriorRing);
        return [new SurfacePart(exteriorRing.ToArray(), holes?.Select(h => (IReadOnlyList<GeoPosition>)h.ToArray()).ToArray() ?? [])];
    }

    // One box round every exterior ring, each step taken the short way round.
    public static BoundingBox Bounds(IReadOnlyList<SurfacePart> surfaces) =>
        surfaces.Count == 1
            ? GeoGeometry.Bounds(surfaces[0])
            : GeoGeometry.Bounds(surfaces.SelectMany(s => s.ExteriorRing).ToArray());

    public static bool InBounds(BoundingBox box, GeoPosition point)
    {
        if (point.Latitude < box.SouthLatitude || point.Latitude > box.NorthLatitude)
        {
            return false;
        }

        // Compare in −180..180, allowing for a box across the antimeridian.
        var lon = point.Longitude - 360 * Math.Floor((point.Longitude + 180) / 360);
        return box.WestLongitude <= box.EastLongitude
            ? lon >= box.WestLongitude && lon <= box.EastLongitude
            : lon >= box.WestLongitude || lon <= box.EastLongitude;
    }
}
