using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using Mapsui;
using Mapsui.Projections;

namespace EncDotNet.S100.Renderers.Mapsui.DynamicSources;

/// <summary>
/// Pure, stateless hit-tester for dynamic features.
/// </summary>
/// <remarks>
/// <para>
/// Inputs: a click <see cref="MPoint"/> in Spherical Mercator world
/// units, the current viewport <c>resolution</c> (map units per
/// device pixel), and the candidate sources to walk.
/// </para>
/// <para>
/// Tolerance is fixed at <see cref="ToleranceDevicePixels"/> device
/// pixels (12, matching the AIS pictogram outer-disc radius). The
/// effective hit radius in map units is
/// <c>ToleranceDevicePixels * resolution</c>.
/// </para>
/// <para>
/// v1 treats every dynamic feature as a point regardless of its
/// declared geometry type — only point features ship today. Line /
/// polygon dynamic features will get their own paths when a producer
/// needs them.
/// </para>
/// </remarks>
internal static class DynamicSourceHitTester
{
    /// <summary>
    /// Hit-test radius in device pixels. Matches the AIS pictogram's
    /// outer disc so a click "on" the symbol picks reliably.
    /// </summary>
    public const double ToleranceDevicePixels = 12.0;

    /// <summary>
    /// Returns hits ordered by ascending distance from
    /// <paramref name="mapPoint"/>. Sources with no candidate features
    /// (or zero matches) are silently skipped.
    /// </summary>
    /// <param name="mapPoint">Click position in Spherical Mercator world units.</param>
    /// <param name="resolution">Map units per device pixel at the current zoom.</param>
    /// <param name="sources">
    /// Sources to walk. Callers are expected to filter to currently
    /// visible sources; the tester does not consult the registry
    /// itself.
    /// </param>
    public static IReadOnlyList<DynamicSourceHit> HitTest(
        MPoint mapPoint,
        double resolution,
        IEnumerable<IDynamicFeatureSource> sources)
    {
        ArgumentNullException.ThrowIfNull(mapPoint);
        ArgumentNullException.ThrowIfNull(sources);

        if (resolution <= 0 || double.IsNaN(resolution) || double.IsInfinity(resolution))
        {
            return Array.Empty<DynamicSourceHit>();
        }

        var toleranceMapUnits = ToleranceDevicePixels * resolution;
        var toleranceSquared = toleranceMapUnits * toleranceMapUnits;

        var hits = new List<DynamicSourceHit>();
        foreach (var source in sources)
        {
            if (source is null) continue;
            foreach (var feature in source.CurrentFeatures)
            {
                if (feature.Coordinates is null || feature.Coordinates.Count == 0)
                    continue;

                // v1: point-only. Take the first coordinate as the
                // representative point regardless of GeometryType.
                var (lat, lon) = feature.Coordinates[0];
                if (double.IsNaN(lat) || double.IsNaN(lon)) continue;
                if (lat < -90.0 || lat > 90.0) continue;

                var (x, y) = SphericalMercator.FromLonLat(lon, lat);
                var dx = x - mapPoint.X;
                var dy = y - mapPoint.Y;
                var distSq = dx * dx + dy * dy;
                var distance = Math.Sqrt(distSq);

                // Try the vessel-hull polygon first when present —
                // matches the rendered shape so a click anywhere
                // inside the drawn hull picks the vessel even when
                // the antenna is far from the click. Distance reports
                // 0 inside the polygon so closer-to-antenna hits
                // still order ahead of edge hits.
                var insideHull = feature.VesselGeometry is { } geom
                    && IsInsideVesselHull(mapPoint, lat, lon, geom, HeadingDegrees(feature));

                if (insideHull)
                {
                    hits.Add(new DynamicSourceHit(source, feature, 0.0));
                    continue;
                }

                if (distSq <= toleranceSquared)
                {
                    hits.Add(new DynamicSourceHit(source, feature, distance));
                }
            }
        }

        hits.Sort(static (a, b) => a.DistanceMapUnits.CompareTo(b.DistanceMapUnits));
        return hits;
    }

    // The heading the vessel portrayal turns the outline to: the heading,
    // else the course over ground.
    private static double HeadingDegrees(DynamicFeature feature) =>
        (feature.Motion?.Heading ?? feature.Motion?.CourseOverGround)?.TotalDegrees ?? 0.0;

    // Whether the click (Spherical Mercator) is inside the drawn hull outline.
    private static bool IsInsideVesselHull(
        MPoint mapPoint, double lat, double lon, DynamicVesselGeometry geometry, double headingDeg)
    {
        var (clickLon, clickLat) = SphericalMercator.ToLonLat(mapPoint.X, mapPoint.Y);
        return geometry.Contains(new GeoPosition(clickLat, clickLon), new GeoPosition(lat, lon), headingDeg);
    }
}
