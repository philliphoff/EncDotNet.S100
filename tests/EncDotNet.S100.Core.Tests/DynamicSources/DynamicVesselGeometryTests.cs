using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.Core.Tests.DynamicSources;

public class DynamicVesselGeometryTests
{
    [Fact]
    public void Record_RequiresAllFourDimensions()
    {
        var g = new DynamicVesselGeometry
        {
            LengthMetres = 1,
            BeamMetres = 1,
            BowOffsetMetres = 0,
            PortOffsetMetres = 0,
        };
        Assert.Equal(1, g.LengthMetres);
        Assert.Equal(1, g.BeamMetres);
    }

    [Fact]
    public void Equality_IsValueBased()
    {
        var a = new DynamicVesselGeometry
        {
            LengthMetres = 50,
            BeamMetres = 10,
            BowOffsetMetres = 25,
            PortOffsetMetres = 5,
        };
        var b = new DynamicVesselGeometry
        {
            LengthMetres = 50,
            BeamMetres = 10,
            BowOffsetMetres = 25,
            PortOffsetMetres = 5,
        };
        Assert.Equal(a, b);
    }

    [Fact]
    public void DynamicFeature_CarriesOptionalVesselGeometrySidecar()
    {
        var g = new DynamicVesselGeometry
        {
            LengthMetres = 100,
            BeamMetres = 20,
            BowOffsetMetres = 50,
            PortOffsetMetres = 10,
        };
        var f = new DynamicFeature
        {
            Id = "ownship",
            GeometryType = GeometryType.Point,
            Coordinates = new[] { new GeoPosition(0.0, 0.0) },
            VesselGeometry = g,
            LastUpdated = DateTimeOffset.UtcNow,
        };

        Assert.Same(g, f.VesselGeometry);
    }

    [Fact]
    public void DynamicFeature_VesselGeometry_DefaultsToNull()
    {
        var f = new DynamicFeature
        {
            Id = "x",
            GeometryType = GeometryType.Point,
            Coordinates = new[] { new GeoPosition(0.0, 0.0) },
            LastUpdated = DateTimeOffset.UtcNow,
        };
        Assert.Null(f.VesselGeometry);
    }

    private static readonly DynamicVesselGeometry Ship = new()
    {
        LengthMetres = 100,
        BeamMetres = 20,
        BowOffsetMetres = 10, // antenna near the bow
        PortOffsetMetres = 10,
    };

    private static GeoPosition Metres(GeoPosition origin, double east, double north) => new(
        origin.Latitude + north / 111_320.0,
        origin.Longitude + east / (111_320.0 * Math.Cos(origin.Latitude * Math.PI / 180.0)));

    [Fact]
    public void Outline_is_a_closed_ring_with_the_bow_ahead_of_the_antenna()
    {
        var antenna = new GeoPosition(47.6, -122.4);

        var ring = Ship.Outline(antenna, headingDegrees: 90);

        Assert.Equal(6, ring.Count);
        Assert.Equal(ring[0], ring[^1]);
        // Heading east: the bow is 10 m east of the antenna, the stern 90 m west.
        Assert.Equal(Metres(antenna, 10, 0).Longitude, ring[0].Longitude, 9);
        Assert.Equal(Metres(antenna, -90, 0).Longitude, ring[2].Longitude, 9);
    }

    [Theory]
    [InlineData(0.0, -80.0, true)]   // near the stern, 80 m from the antenna
    [InlineData(5.0, -5.0, true)]    // just aft of the antenna
    [InlineData(0.0, -95.0, false)]  // astern of the hull
    [InlineData(15.0, -40.0, false)] // beside it
    public void Contains_tests_the_drawn_hull(double starboard, double ahead, bool inside)
    {
        var antenna = new GeoPosition(47.6, -122.4);
        // Heading west: ahead is west and starboard is north.
        var position = Metres(antenna, -ahead, starboard);

        Assert.Equal(inside, Ship.Contains(position, antenna, headingDegrees: 270));
    }

    [Fact]
    public void A_hull_without_length_has_no_outline()
    {
        var empty = Ship with { LengthMetres = 0 };

        Assert.Empty(empty.Outline(new GeoPosition(0, 0), 0));
        Assert.False(empty.Contains(new GeoPosition(0, 0), new GeoPosition(0, 0), 0));
    }
}
