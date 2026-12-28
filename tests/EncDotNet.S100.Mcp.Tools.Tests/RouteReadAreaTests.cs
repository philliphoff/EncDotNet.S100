using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Mcp.Tools.Tests;

/// <summary>The boxes a route check has the host read charts in (<see cref="RouteReadArea"/>).</summary>
public class RouteReadAreaTests
{
    private static PassageLeg Leg(GeoPosition from, GeoPosition to, LegGeometry geometry = LegGeometry.Rhumb, double? limit = null) => new()
    {
        Points = [from, to],
        Geometry = geometry,
        PortLimit = limit is { } port ? Length.FromMetres(port) : null,
        StarboardLimit = limit is { } starboard ? Length.FromMetres(starboard) : null,
    };

    private static bool Contains(GeoBoundingBox box, double latitude, double longitude) =>
        latitude >= box.SouthLatitude && latitude <= box.NorthLatitude
        && (box.WestLongitude <= box.EastLongitude
            ? longitude >= box.WestLongitude && longitude <= box.EastLongitude
            : longitude >= box.WestLongitude || longitude <= box.EastLongitude);

    [Fact]
    public void A_diagonal_leg_takes_in_its_corridor_but_not_the_corners_beside_it()
    {
        var from = new GeoPosition(50, 0);
        var to = new GeoPosition(52, 3);

        var boxes = RouteReadArea.Of([Leg(from, to)]);

        for (var i = 0; i <= 100; i++)
        {
            var p = PassageGeodesy.RhumbInterpolate(from, to, i / 100.0);
            Assert.Contains(boxes, b => Contains(b, p.Latitude, p.Longitude));
        }

        Assert.DoesNotContain(boxes, b => Contains(b, 52, 0) || Contains(b, 50, 3) || Contains(b, 51, 0.5));
        Assert.True(Contains(boxes[0], 50, 0));
        Assert.True(Contains(boxes[^1], 52, 3));
    }

    [Fact]
    public void A_great_circle_leg_follows_its_arc()
    {
        var from = new GeoPosition(40, -70);
        var to = new GeoPosition(50, -5);
        var middle = PassageGeodesy.GreatCircleInterpolate(from, to, 0.5);

        var boxes = RouteReadArea.Of([Leg(from, to, LegGeometry.GreatCircle)]);

        // The rhumb line's middle is at 45° N.
        Assert.True(middle.Latitude > 49);
        Assert.Contains(boxes, b => Contains(b, middle.Latitude, middle.Longitude));
        // However long the route, the number of boxes stays bounded.
        Assert.InRange(boxes.Count, 2, 257);
    }

    [Fact]
    public void A_leg_over_the_antimeridian_stays_narrow()
    {
        var boxes = RouteReadArea.Of([Leg(new GeoPosition(0, 179.98), new GeoPosition(0, -179.98))]);

        var box = Assert.Single(boxes);
        Assert.True(box.WestLongitude > box.EastLongitude);
        Assert.True(Contains(box, 0, 180) && Contains(box, 0, -179.98) && Contains(box, 0, 179.98));
        Assert.False(Contains(box, 0, 0));
    }

    [Fact]
    public void Wider_limits_widen_the_area()
    {
        var from = new GeoPosition(0, 0);
        var to = new GeoPosition(0, 0.05);
        // About 2 km north of the track.
        const double north = 0.018;

        Assert.DoesNotContain(RouteReadArea.Of([Leg(from, to)]), b => Contains(b, north, 0.02));
        Assert.Contains(RouteReadArea.Of([Leg(from, to, limit: 2000)]), b => Contains(b, north, 0.02));
        Assert.Contains(RouteReadArea.Of([Leg(from, to)], corridorOverride: Length.FromMetres(2000)), b => Contains(b, north, 0.02));
        Assert.Contains(RouteReadArea.Of([Leg(from, to)], nearbyDistance: Length.FromMetres(2000)), b => Contains(b, north, 0.02));
    }
}
