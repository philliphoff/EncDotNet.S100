using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Core.Tests.Portrayal;

/// <summary>
/// Tests for <see cref="PortrayalSpatialRelate"/>, the host side of the S-100
/// Part 13 <c>HostSpatialRelate</c> function (§13-8.2.3.1), over a data view.
/// The S-401 <c>MARSYS01</c> rule uses <c>T*****FF*</c> to find the
/// <c>NavigationalSystemOfMarks</c> around a buoy; without the host function
/// every lateral buoy in a European inland cell fell back to Default
/// (question mark) symbology.
/// </summary>
public sealed class PortrayalSpatialRelateTests
{
    private const string Covers = "T*****FF*";

    // Surface 20: the square 0..10 with the hole 4..6, in degrees.
    private const string Area = "130:20";

    [Theory]
    [InlineData("110:1", true)]   // inside
    [InlineData("110:2", false)]  // on the exterior ring: the interiors don't meet
    [InlineData("110:3", false)]  // outside
    [InlineData("110:4", false)]  // inside the hole
    public void Covers_Point(string point, bool expected)
    {
        Assert.Equal(expected, Relate(Area, point, Covers));
    }

    [Theory]
    [InlineData("120:30", true)]  // inside
    [InlineData("120:31", false)] // leaves through the exterior ring
    [InlineData("120:32", false)] // runs through the hole
    [InlineData("125:40", true)]  // a composite of an inside curve
    public void Covers_Curve(string curve, bool expected)
    {
        Assert.Equal(expected, Relate(Area, curve, Covers));
    }

    [Theory]
    [InlineData("130:21", true)]  // a small square inside
    [InlineData("130:22", false)] // a square around the hole
    [InlineData("130:20", true)]  // itself
    public void Covers_Surface(string surface, bool expected)
    {
        Assert.Equal(expected, Relate(Area, surface, Covers));
    }

    [Fact]
    public void Pattern_IsCaseInsensitive()
    {
        Assert.Equal(true, Relate(Area, "110:1", "t*****ff*"));
    }

    [Fact]
    public void UnsupportedPattern_ReturnsError()
    {
        var error = Assert.IsType<string>(Relate(Area, "110:1", "T*F**F***"));
        Assert.Contains("T*F**F***", error);
        Assert.Contains("not supported", error);
    }

    [Fact]
    public void NonSurfaceFirstSpatial_ReturnsError()
    {
        var error = Assert.IsType<string>(Relate("110:1", Area, Covers));
        Assert.Contains("surface", error);
    }

    [Theory]
    [InlineData("110:999")]
    [InlineData("not-an-id")]
    public void UnknownSpatial_ReturnsError(string spatial)
    {
        var error = Assert.IsType<string>(Relate(Area, spatial, Covers));
        Assert.Contains(spatial, error);
    }

    private static object Relate(string a, string b, string pattern) =>
        new PortrayalSpatialRelate(BuildView()).Relate(a, b, pattern);

    private static InMemoryPortrayalDataView BuildView()
    {
        var view = new InMemoryPortrayalDataView();
        uint nextPoint = 1000;

        void AddPoint(uint id, double x, double y) =>
            view.AddRecord(new SpatialPoint { Id = new SpatialId(SpatialType.Point, id), Position = new GeoPosition(y, x) });

        void AddCurve(uint id, params (double X, double Y)[] coords)
        {
            uint begin = nextPoint++, end = nextPoint++;
            AddPoint(begin, coords[0].X, coords[0].Y);
            AddPoint(end, coords[^1].X, coords[^1].Y);
            view.AddRecord(new SpatialCurve
            {
                Id = new SpatialId(SpatialType.Curve, id),
                StartPoint = new SpatialId(SpatialType.Point, begin),
                EndPoint = new SpatialId(SpatialType.Point, end),
                ControlPoints = [.. coords[1..^1].Select(c => new GeoPosition(c.Y, c.X))],
            });
        }

        void AddSquare(uint curveId, double min, double max) =>
            AddCurve(curveId, (min, min), (max, min), (max, max), (min, max), (min, min));

        static SpatialAssociation Ring(uint curve) =>
            new(new SpatialId(SpatialType.Curve, curve), SpatialOrientation.Forward);

        void AddSurface(uint id, uint exterior, uint? interior = null) =>
            view.AddRecord(new SpatialSurface
            {
                Id = new SpatialId(SpatialType.Surface, id),
                ExteriorRing = Ring(exterior),
                InteriorRings = interior is { } hole ? [Ring(hole)] : [],
            });

        AddPoint(1, 1, 1);
        AddPoint(2, 0, 5);
        AddPoint(3, 15, 5);
        AddPoint(4, 5, 5);

        AddCurve(30, (1, 1), (3, 3));
        AddCurve(31, (1, 1), (15, 1));
        AddCurve(32, (1, 5), (9, 5));
        view.AddRecord(new SpatialCompositeCurve
        {
            Id = new SpatialId(SpatialType.CompositeCurve, 40),
            Components = [Ring(30)],
        });

        AddSquare(10, 0, 10);
        AddSquare(11, 4, 6);
        AddSurface(20, exterior: 10, interior: 11);

        AddSquare(12, 0.5, 3);
        AddSurface(21, exterior: 12);

        AddSquare(13, 3, 7);
        AddSurface(22, exterior: 13);

        return view;
    }
}
