using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Core.Tests;

public class GeoGeometryTests
{
    // A square from (south, west) to (north, east), anticlockwise.
    private static GeoPosition[] Square(double south, double west, double north, double east) =>
    [
        new(south, west),
        new(south, east),
        new(north, east),
        new(north, west),
    ];

    [Theory]
    [InlineData(0.5, 0.5, true)]
    [InlineData(1.5, 0.5, false)]
    [InlineData(0.5, -0.5, false)]
    [InlineData(-0.5, 0.5, false)]
    public void RingContains_TellsInsideFromOutside(double latitude, double longitude, bool expected)
    {
        Assert.Equal(expected, GeoGeometry.RingContains(Square(0, 0, 1, 1), new GeoPosition(latitude, longitude)));
    }

    [Fact]
    public void RingContains_IgnoresARepeatedClosingVertex()
    {
        var open = Square(0, 0, 1, 1);
        GeoPosition[] closed = [.. open, open[0]];
        foreach (var point in new GeoPosition[] { new(0.5, 0.5), new(2, 2), new(0, 0.5), new(1, 0.5) })
        {
            Assert.Equal(GeoGeometry.RingContains(open, point), GeoGeometry.RingContains(closed, point));
        }
    }

    [Fact]
    public void RingContains_IsFalseForADegenerateRing()
    {
        Assert.False(GeoGeometry.RingContains([new(0, 0), new(1, 1)], new GeoPosition(0.5, 0.5)));
    }

    [Fact]
    public void RingContains_PutsSouthAndWestEdgesInsideAndNorthAndEastEdgesOutside()
    {
        var ring = Square(0, 0, 1, 1);
        Assert.True(GeoGeometry.RingContains(ring, new GeoPosition(0, 0.5)));
        Assert.True(GeoGeometry.RingContains(ring, new GeoPosition(0.5, 0)));
        Assert.False(GeoGeometry.RingContains(ring, new GeoPosition(1, 0.5)));
        Assert.False(GeoGeometry.RingContains(ring, new GeoPosition(0.5, 1)));
    }

    [Fact]
    public void RingContains_GivesAPointOnASharedEdgeToExactlyOneRing()
    {
        var west = Square(0, 0, 1, 1);

        // The eastern square runs the other way round, so the shared edge is reversed.
        var east = Square(0, 1, 1, 2).Reverse().ToArray();
        foreach (var latitude in new[] { 0.0, 0.25, 0.5, 0.999 })
        {
            var point = new GeoPosition(latitude, 1);
            Assert.True(GeoGeometry.RingContains(west, point) ^ GeoGeometry.RingContains(east, point), $"latitude {latitude}");
        }
    }

    [Fact]
    public void RingContains_GivesAVertexSharedByFourRingsToExactlyOne()
    {
        GeoPosition[][] tiles =
        [
            Square(0, 0, 1, 1),
            Square(0, 1, 1, 2),
            Square(1, 0, 2, 1),
            Square(1, 1, 2, 2),
        ];
        var vertex = new GeoPosition(1, 1);
        Assert.Equal(1, tiles.Count(t => GeoGeometry.RingContains(t, vertex)));
    }

    [Fact]
    public void RingContains_GivesASlantedSharedEdgeToExactlyOneRing()
    {
        // Two triangles split a quadrilateral along its diagonal.
        GeoPosition a = new(0.1, 0.3), b = new(1.7, 0.9), c = new(0.2, 1.9), d = new(1.3, -0.4);
        GeoPosition[] left = [a, b, c];
        GeoPosition[] right = [b, a, d];
        for (var i = 1; i < 10; i++)
        {
            var fraction = i / 10.0;
            var point = new GeoPosition(a.Latitude + fraction * (b.Latitude - a.Latitude), a.Longitude + fraction * (b.Longitude - a.Longitude));
            Assert.True(GeoGeometry.RingContains(left, point) ^ GeoGeometry.RingContains(right, point), $"fraction {fraction}");
        }
    }

    [Theory]
    [InlineData(0.5, 180, true)]
    [InlineData(0.5, -180, true)]
    [InlineData(0.5, 175, true)]
    [InlineData(0.5, -175, true)]
    [InlineData(0.5, 185, true)]
    [InlineData(0.5, 0, false)]
    [InlineData(0.5, 165, false)]
    [InlineData(0.5, -165, false)]
    public void RingContains_HandlesARingAcrossTheAntimeridian(double latitude, double longitude, bool expected)
    {
        GeoPosition[] ring = [new(0, 170), new(0, -170), new(1, -170), new(1, 170)];
        var point = new GeoPosition(latitude, longitude);
        Assert.Equal(expected, GeoGeometry.RingContains(ring, point));

        // The same ring written in 0..360.
        GeoPosition[] ring360 = [new(0, 170), new(0, 190), new(1, 190), new(1, 170)];
        Assert.Equal(expected, GeoGeometry.RingContains(ring360, point));
    }

    [Fact]
    public void Contains_ExcludesHoles()
    {
        var exterior = Square(0, 0, 4, 4);
        IReadOnlyList<GeoPosition>[] holes = [Square(1, 1, 2, 2)];
        Assert.True(GeoGeometry.Contains(exterior, holes, new GeoPosition(3, 3)));
        Assert.False(GeoGeometry.Contains(exterior, holes, new GeoPosition(1.5, 1.5)));
        Assert.False(GeoGeometry.Contains(exterior, holes, new GeoPosition(5, 5)));
    }

    [Fact]
    public void Contains_DecidesAPointOnAHoleEdgeByTheHole()
    {
        var exterior = Square(0, 0, 4, 4);
        IReadOnlyList<GeoPosition>[] holes = [Square(1, 1, 2, 2)];

        // The hole's south edge is in the hole; its north edge is not.
        Assert.False(GeoGeometry.Contains(exterior, holes, new GeoPosition(1, 1.5)));
        Assert.True(GeoGeometry.Contains(exterior, holes, new GeoPosition(2, 1.5)));
    }

    [Fact]
    public void Contains_TestsEverySurface()
    {
        SurfacePart[] surfaces =
        [
            new(Square(0, 0, 1, 1), []),
            new(Square(0, 5, 1, 6), [Square(0.25, 5.25, 0.75, 5.75)]),
        ];
        Assert.True(GeoGeometry.Contains(surfaces, new GeoPosition(0.5, 0.5)));
        Assert.True(GeoGeometry.Contains(surfaces, new GeoPosition(0.1, 5.1)));
        Assert.False(GeoGeometry.Contains(surfaces, new GeoPosition(0.5, 5.5)));
        Assert.False(GeoGeometry.Contains(surfaces, new GeoPosition(0.5, 3)));
        Assert.True(GeoGeometry.Contains(surfaces[0], new GeoPosition(0.5, 0.5)));
        Assert.False(GeoGeometry.Contains(surfaces[1], new GeoPosition(0.5, 0.5)));
    }

    [Fact]
    public void Contains_HandlesAHoleAcrossTheAntimeridian()
    {
        var exterior = new GeoPosition[] { new(-2, 175), new(-2, -175), new(2, -175), new(2, 175) };
        IReadOnlyList<GeoPosition>[] holes = [new GeoPosition[] { new(-1, 179), new(-1, -179), new(1, -179), new(1, 179) }];
        Assert.False(GeoGeometry.Contains(exterior, holes, new GeoPosition(0, 180)));
        Assert.False(GeoGeometry.Contains(exterior, holes, new GeoPosition(0, -179.5)));
        Assert.True(GeoGeometry.Contains(exterior, holes, new GeoPosition(0, 177)));
        Assert.True(GeoGeometry.Contains(exterior, holes, new GeoPosition(0, -177)));
    }

    [Fact]
    public void Crossing_FindsWhereSegmentsCrossAndFromWhichSide()
    {
        // A line running north along longitude 1; a track heading east across it.
        GeoPosition lineStart = new(0, 1), lineEnd = new(2, 1);
        var east = GeoGeometry.Crossing(new GeoPosition(0.5, 0), new GeoPosition(0.5, 4), lineStart, lineEnd);
        Assert.NotNull(east);
        Assert.Equal(0.25, east.Value.Fraction, 12);
        Assert.Equal(0.25, east.Value.LineFraction, 12);

        // Looking north, west is on the left.
        Assert.Equal(LineSide.Left, east.Value.From);

        var west = GeoGeometry.Crossing(new GeoPosition(0.5, 4), new GeoPosition(0.5, 0), lineStart, lineEnd);
        Assert.NotNull(west);
        Assert.Equal(0.75, west.Value.Fraction, 12);
        Assert.Equal(LineSide.Right, west.Value.From);
    }

    [Fact]
    public void Crossing_IsNullForParallelOrMissingSegments()
    {
        GeoPosition lineStart = new(0, 1), lineEnd = new(2, 1);
        Assert.Null(GeoGeometry.Crossing(new GeoPosition(0, 0), new GeoPosition(2, 0), lineStart, lineEnd));
        Assert.Null(GeoGeometry.Crossing(new GeoPosition(0, 1), new GeoPosition(2, 1), lineStart, lineEnd));
        Assert.Null(GeoGeometry.Crossing(new GeoPosition(0.5, 0), new GeoPosition(0.5, 0.9), lineStart, lineEnd));
        Assert.Null(GeoGeometry.Crossing(new GeoPosition(3, 0), new GeoPosition(3, 2), lineStart, lineEnd));
    }

    [Fact]
    public void Crossing_CountsATouchAtAnEnd()
    {
        GeoPosition lineStart = new(0, 1), lineEnd = new(2, 1);

        // The track ends on the line.
        var ending = GeoGeometry.Crossing(new GeoPosition(1, 0), new GeoPosition(1, 1), lineStart, lineEnd);
        Assert.NotNull(ending);
        Assert.Equal(1, ending.Value.Fraction);
        Assert.Equal(LineSide.Left, ending.Value.From);

        // The track starts on the line and leaves eastward: it came from the west (left).
        var starting = GeoGeometry.Crossing(new GeoPosition(1, 1), new GeoPosition(1, 2), lineStart, lineEnd);
        Assert.NotNull(starting);
        Assert.Equal(0, starting.Value.Fraction);
        Assert.Equal(LineSide.Left, starting.Value.From);

        // The track passes through the line's end.
        var throughEnd = GeoGeometry.Crossing(new GeoPosition(2, 0), new GeoPosition(2, 2), lineStart, lineEnd);
        Assert.NotNull(throughEnd);
        Assert.Equal(1, throughEnd.Value.LineFraction);
    }

    [Fact]
    public void Crossing_HandlesTheAntimeridian()
    {
        // A track from 179°E to 179°W crosses a line along 180°.
        var crossing = GeoGeometry.Crossing(new GeoPosition(0, 179), new GeoPosition(0, -179), new GeoPosition(-1, 180), new GeoPosition(1, -180));
        Assert.NotNull(crossing);
        Assert.Equal(0.5, crossing.Value.Fraction, 12);
        Assert.Equal(0.5, crossing.Value.LineFraction, 12);
        Assert.Equal(LineSide.Left, crossing.Value.From);

        // A track that stays east of the line doesn't cross it.
        Assert.Null(GeoGeometry.Crossing(new GeoPosition(0, 178), new GeoPosition(0, 179.5), new GeoPosition(-1, 180), new GeoPosition(1, 180)));
    }

    [Fact]
    public void Bounds_SpansThePositions()
    {
        var box = GeoGeometry.Bounds([new(1, 2), new(-3, 5), new(4, -1)]);
        Assert.Equal(-3, box.SouthLatitude);
        Assert.Equal(4, box.NorthLatitude);
        Assert.Equal(-1, box.WestLongitude);
        Assert.Equal(5, box.EastLongitude);
    }

    [Fact]
    public void Bounds_CrossesTheAntimeridianWithWestEastOfEast()
    {
        var box = GeoGeometry.Bounds([new(0, 170), new(0, -170), new(1, -170), new(1, 170)]);
        Assert.Equal(170, box.WestLongitude);
        Assert.Equal(-170, box.EastLongitude);

        var box360 = GeoGeometry.Bounds([new(0, 170), new(0, 190), new(1, 190)]);
        Assert.Equal(170, box360.WestLongitude);
        Assert.Equal(-170, box360.EastLongitude);
    }

    [Fact]
    public void Bounds_NormalisesLongitudesAndKeepsTheEdges()
    {
        var box = GeoGeometry.Bounds([new(0, 350), new(1, 355)]);
        Assert.Equal(-10, box.WestLongitude);
        Assert.Equal(-5, box.EastLongitude);

        var edge = GeoGeometry.Bounds([new(0, 170), new(1, 180)]);
        Assert.Equal(170, edge.WestLongitude);
        Assert.Equal(180, edge.EastLongitude);

        var surface = GeoGeometry.Bounds(new SurfacePart(Square(0, 0, 1, 1), []));
        Assert.Equal(new BoundingBox(0, 0, 1, 1), surface);
    }

    [Fact]
    public void Bounds_RejectsNoPositions()
    {
        Assert.Throws<ArgumentException>(() => GeoGeometry.Bounds(Array.Empty<GeoPosition>()));
    }

    [Fact]
    public void CoverageArea_Contains_HandlesTheAntimeridian()
    {
        var area = new CoverageArea { ExteriorRing = [new(0, 170), new(0, -170), new(1, -170), new(1, 170)] };
        Assert.True(area.Contains(0.5, 179));
        Assert.True(area.Contains(0.5, -179));
        Assert.False(area.Contains(0.5, 0));
    }

    private static readonly SurfacePart[] Area = [new(Square(0, 0, 1, 1), [])];

    [Fact]
    public void Intersects_FindsAPointInside()
    {
        Assert.True(GeoGeometry.Intersects(Area, new S100FeatureGeometry { Primitive = S100GeometryType.Point, Points = [new(0.5, 0.5)] }));
        Assert.False(GeoGeometry.Intersects(Area, new S100FeatureGeometry { Primitive = S100GeometryType.Point, Points = [new(2, 2)] }));
    }

    [Fact]
    public void Intersects_FindsALineThatOnlyCrossesTheArea()
    {
        // Both ends are outside; the line runs straight through.
        var through = new S100FeatureGeometry { Primitive = S100GeometryType.Curve, Curves = [[new(0.5, -1), new(0.5, 2)]] };
        var past = new S100FeatureGeometry { Primitive = S100GeometryType.Curve, Curves = [[new(2, -1), new(2, 2)]] };

        Assert.True(GeoGeometry.Intersects(Area, through));
        Assert.False(GeoGeometry.Intersects(Area, past));
    }

    [Fact]
    public void Intersects_FindsAnAreaInsideAWarningPolygon()
    {
        var around = new S100FeatureGeometry { Primitive = S100GeometryType.Surface, ExteriorRing = Square(-1, -1, 2, 2) };
        var withHole = around with { InteriorRings = [Square(-0.5, -0.5, 1.5, 1.5)] };

        Assert.True(GeoGeometry.Intersects(Area, around));
        Assert.False(GeoGeometry.Intersects(Area, withHole));
    }

    [Fact]
    public void Intersects_FindsPolygonsThatOverlapAcrossTheirClosingEdges()
    {
        // No vertex of either square is inside the other: only edges cross.
        GeoPosition[] cross = [new(-1, 0.4), new(2, 0.4), new(2, 0.6), new(-1, 0.6)];
        Assert.True(GeoGeometry.Intersects(Area, new S100FeatureGeometry { Primitive = S100GeometryType.Surface, ExteriorRing = cross }));
    }

    [Fact]
    public void Intersects_IgnoresAShapeWithNoCoordinates()
    {
        Assert.False(GeoGeometry.Intersects(Area, new S100FeatureGeometry { Primitive = S100GeometryType.None }));
    }

    [Fact]
    public void Intersects_FollowsTheAntimeridian()
    {
        SurfacePart[] area = [new([new(0, 179), new(0, -179), new(1, -179), new(1, 179)], [])];
        var line = new S100FeatureGeometry { Primitive = S100GeometryType.Curve, Curves = [[new(0.5, 178), new(0.5, -178)]] };

        Assert.True(GeoGeometry.Intersects(area, line));
    }
}
