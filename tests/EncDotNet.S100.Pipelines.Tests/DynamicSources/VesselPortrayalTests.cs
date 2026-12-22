using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Renderers.Skia.Scene;

namespace EncDotNet.S100.Pipelines.Tests.DynamicSources;

/// <summary>
/// <see cref="VesselPortrayal"/>: own-ship and AIS targets as S-100 Part 9
/// drawing instructions, which render headless as well as on the map.
/// </summary>
public class VesselPortrayalTests
{
    private static DynamicFeature Vessel(
        string kind = "ownship",
        double? headingDegrees = 90.0,
        double knots = 10.0,
        DynamicVesselGeometry? geometry = null) => new()
        {
            Id = "v1",
            Kind = kind,
            GeometryType = GeometryType.Point,
            Coordinates = [new GeoPosition(50.8, -1.3)],
            Motion = new DynamicMotion
            {
                Heading = headingDegrees is { } h ? Angle.FromDegrees(h) : null,
                SpeedOverGround = Speed.FromKnots(knots),
            },
            VesselGeometry = geometry,
            LastUpdated = DateTimeOffset.UtcNow,
        };

    private static DynamicVesselGeometry Hull() => new()
    {
        LengthMetres = 50,
        BeamMetres = 10,
        BowOffsetMetres = 25,
        PortOffsetMetres = 5,
    };

    [Fact]
    public void Ais_portrays_only_ais_targets()
    {
        Assert.True(VesselPortrayal.Ais.CanPortray(Vessel("vessel.ais.tanker")));
        Assert.False(VesselPortrayal.Ais.CanPortray(Vessel("ownship")));
        Assert.True(VesselPortrayal.OwnShip.CanPortray(Vessel("ownship")));
    }

    [Theory]
    [InlineData("vessel.ais.tanker", "TNK")]
    [InlineData("vessel.ais.passenger", "PAS")]
    [InlineData("vessel.ais.highspeedcraft", "HSC")]
    [InlineData("vessel.ais.cargo", "DEF")]
    [InlineData("vessel.ais.something", "UNK")]
    public void Ais_targets_are_coloured_by_class(string kind, string cls)
    {
        Assert.Equal(cls, VesselPortrayal.AisClassOf(Vessel(kind)));
        var disc = VesselPortrayal.Ais.Portray(Vessel(kind, knots: 0)).OfType<PointInstruction>().Single();
        Assert.Equal("VSLDISC_" + cls, disc.SymbolReference);
        Assert.NotNull(VesselPortrayal.Ais.SymbolProvider(disc.SymbolReference!));
    }

    [Fact]
    public void A_moving_vessel_has_a_six_minute_course_vector_with_an_arrowhead_at_its_end()
    {
        var instructions = VesselPortrayal.OwnShip.Portray(Vessel(headingDegrees: 90, knots: 10));

        var vector = instructions.OfType<LineInstruction>().Single();
        Assert.Equal("v1", vector.FeatureReference);
        var (start, end) = (vector.CoordinatesOverride![0], vector.CoordinatesOverride![1]);
        Assert.Equal(start.Latitude, end.Latitude, 3);
        // Ten knots for six minutes is one nautical mile, due east.
        var eastMetres = (end.Longitude - start.Longitude) * 111_320 * Math.Cos(start.Latitude * Math.PI / 180);
        // (The flat-earth check here is good to a few metres.)
        Assert.InRange(eastMetres, 1842, 1862);

        var arrow = instructions.OfType<PointInstruction>().Single(p => p.SymbolReference == "VSLARRW_OWN");
        Assert.Equal(end, arrow.CoordinateOverride);
        Assert.Equal(90, arrow.Rotation);
        Assert.Equal(SymbolRotationCrs.Geographic, arrow.RotationCrs);
    }

    [Fact]
    public void A_stationary_vessel_has_no_course_vector()
    {
        var instructions = VesselPortrayal.OwnShip.Portray(Vessel(knots: 0));

        Assert.Empty(instructions.OfType<LineInstruction>());
        Assert.Equal("VSLDISC_OWN", Assert.Single(instructions.OfType<PointInstruction>()).SymbolReference);
    }

    [Fact]
    public void With_geometry_the_outline_and_disc_switch_where_the_hull_is_22_pixels_long()
    {
        var instructions = VesselPortrayal.OwnShip.Portray(Vessel(knots: 0, geometry: Hull()));

        // 50 m over 22 px of 0.28 mm.
        var switchScale = 50 / 22.0 / 0.00028;
        var outline = instructions.OfType<LineInstruction>().Single(l => l.LineColor == "VSLOWN");
        Assert.Equal(6, outline.CoordinatesOverride!.Count);
        Assert.Equal(outline.CoordinatesOverride[0], outline.CoordinatesOverride[^1]);
        Assert.Equal(switchScale, outline.ScaleMinimum!.Value, 6);
        var ccrp = instructions.OfType<PointInstruction>().Single(p => p.SymbolReference == "VSLCCRP_OWN");
        Assert.Equal(switchScale, ccrp.ScaleMinimum!.Value, 6);
        var disc = instructions.OfType<PointInstruction>().Single(p => p.SymbolReference == "VSLDISC_OWN");
        Assert.Equal(switchScale, disc.ScaleMaximum!.Value, 6);
        Assert.Null(disc.ScaleMinimum);
    }

    [Fact]
    public void The_outline_is_turned_to_the_heading()
    {
        var north = VesselPortrayal.OwnShip.Portray(Vessel(headingDegrees: 0, knots: 0, geometry: Hull()))
            .OfType<LineInstruction>().Single(l => l.LineColor == "VSLOWN").CoordinatesOverride!;
        var east = VesselPortrayal.OwnShip.Portray(Vessel(headingDegrees: 90, knots: 0, geometry: Hull()))
            .OfType<LineInstruction>().Single(l => l.LineColor == "VSLOWN").CoordinatesOverride!;

        // The bow (first vertex) is north of the antenna heading north, east of it heading east.
        Assert.True(north[0].Latitude > 50.8);
        Assert.True(east[0].Longitude > -1.3);
        Assert.Equal(50.8, east[0].Latitude, 4);
    }

    [Fact]
    public void The_portrayal_builds_a_headless_scene()
    {
        var feature = Vessel("vessel.ais.passenger", geometry: Hull());
        var portrayal = VesselPortrayal.Ais;

        var scene = HeadlessVectorRenderer.BuildScene(
            portrayal.Portray(feature),
            new DynamicFeatureGeometryProvider([feature]),
            portrayal.Palette.GetColorPalette(PaletteType.Night),
            portrayal.SymbolProvider,
            lineStyleProvider: null,
            symbolScale: 1.0,
            textScale: 1.0);

        Assert.NotEmpty(scene.Ops);
    }

    [Fact]
    public void Past_track_segments_and_predicted_path_emit_expected_lines()
    {
        var p0 = new GeoPosition(47.60, -122.40);
        var p1 = new GeoPosition(47.61, -122.40);
        var p2 = new GeoPosition(47.62, -122.39);
        var feature = new DynamicFeature
        {
            Id = "ais:366111111",
            Kind = "vessel.ais.cargo",
            GeometryType = GeometryType.Point,
            Coordinates = [p1],
            Motion = new DynamicMotion { CourseOverGround = Angle.FromDegrees(0), SpeedOverGround = Speed.FromKnots(12) },
            Attributes = new Dictionary<string, object?>
            {
                ["trackSegments"] = new IReadOnlyList<GeoPosition>[] { [p0, p1] },
                ["predictedPath"] = new GeoPosition[] { p1, new GeoPosition(47.615, -122.398), p2 },
            },
            LastUpdated = DateTimeOffset.UtcNow,
        };

        var instructions = VesselPortrayal.Ais.Portray(feature);
        var lines = instructions.OfType<LineInstruction>().ToList();
        Assert.Equal(2, lines.Count);
        Assert.Contains(lines, l => l.DrawingPriority == 0 && l.Dashes is not null); // past track trail
        Assert.Contains(lines, l => l.DrawingPriority == 1 && l.CoordinatesOverride!.Count == 3); // curved predicted path

        var arrow = instructions.OfType<PointInstruction>().Single(p => p.SymbolReference == "VSLARRW_DEF");
        Assert.Equal(p2, arrow.CoordinateOverride);
    }

    [Fact]
    public void A_coasting_target_with_an_alert_keeps_its_colour_and_has_a_dashed_vector()
    {
        var pos = new GeoPosition(47.60, -122.40);
        var feature = new DynamicFeature
        {
            Id = "ais:366222222",
            Kind = "vessel.ais.cargo",
            GeometryType = GeometryType.Point,
            Coordinates = [pos],
            Motion = new DynamicMotion { CourseOverGround = Angle.FromDegrees(0), SpeedOverGround = Speed.FromKnots(12) },
            Attributes = new Dictionary<string, object?>
            {
                ["isDangerous"] = true,
                ["lifecycleState"] = "Coasting",
                ["cpaReferencePosition"] = new GeoPosition(47.61, -122.40),
                ["cpaTargetPosition"] = new GeoPosition(47.61, -122.395),
            },
            LastUpdated = DateTimeOffset.UtcNow,
        };

        var instructions = VesselPortrayal.Ais.Portray(feature);
        Assert.Contains(instructions.OfType<PointInstruction>(), p => p.SymbolReference == "VSLDISC_DEF");
        var lines = instructions.OfType<LineInstruction>().ToList();
        Assert.Equal(["VSLDEF", "VSLALERT"], lines.Select(l => l.LineColor)); // the vector, then the link
        Assert.All(lines, l => Assert.NotNull(l.Dashes));
    }

    [Theory]
    [InlineData("Active", false, false)]
    [InlineData("Sleeping", false, false)]
    [InlineData("Coasting", false, true)]
    [InlineData("Lost", false, true)]
    [InlineData("Active", true, true)] // a map set ahead of now
    public void Only_an_estimated_vessel_has_a_dashed_vector_and_outline(string state, bool isPrediction, bool dashed)
    {
        var vessel = Vessel("vessel.ais.cargo", knots: 10, geometry: Hull()) with
        {
            Attributes = new Dictionary<string, object?> { ["lifecycleState"] = state, ["isPrediction"] = isPrediction },
        };

        var lines = VesselPortrayal.Ais.Portray(vessel).OfType<LineInstruction>().ToList();

        Assert.Equal(["VSLDEF", "VSLALERTH", "VSLDEF"], lines.Select(l => l.LineColor)); // the vector, the outline's halo, the outline
        Assert.All(lines, l => Assert.Equal(dashed, l.Dashes is not null));
    }

    [Fact]
    public void A_course_vector_has_a_tick_every_minute_by_default()
    {
        var feature = Vessel("vessel.ais.cargo", headingDegrees: 0, knots: 10);

        var instructions = VesselPortrayal.Ais.Portray(feature);

        // A 6-minute vector: ticks at 1 to 5 minutes, the arrowhead at 6.
        var ticks = instructions.OfType<PointInstruction>().Where(p => p.SymbolReference == "VSLTICK_DEF").ToList();
        Assert.Equal(5, ticks.Count);
        var start = feature.Coordinates[0].Latitude;
        var end = instructions.OfType<LineInstruction>().Single().CoordinatesOverride![^1].Latitude;
        for (var k = 0; k < ticks.Count; k++)
        {
            Assert.Equal(start + (end - start) * (k + 1) / 6.0, ticks[k].CoordinateOverride!.Value.Latitude, 9);
            Assert.Equal(0.0, ticks[k].Rotation!.Value, 6);
        }
        Assert.Contains("VSLTICK_DEF", VesselPortrayal.Ais.SymbolProvider("VSLTICK_DEF"));
    }

    [Fact]
    public void Ticks_show_only_where_they_are_at_least_8_pixels_apart()
    {
        // 10 kn is about 309 m a minute: 8 px of 0.28 mm at 1:137 800.
        var tick = VesselPortrayal.Ais.Portray(Vessel("vessel.ais.cargo", headingDegrees: 0, knots: 10))
            .OfType<PointInstruction>()
            .First(p => p.SymbolReference == "VSLTICK_DEF");

        Assert.Equal(10 * 1852.0 / 60.0 / 8.0 / 0.00028, tick.ScaleMinimum!.Value, 0.01 * tick.ScaleMinimum.Value);
    }

    [Theory]
    [InlineData(30, null, 5)]   // auto: every 5 minutes
    [InlineData(12, null, 5)]   // auto: every 2 minutes
    [InlineData(6, 2, 2)]       // asked: every 2 minutes
    [InlineData(6, 0, 0)]       // none
    public void The_tick_interval_keeps_the_vector_readable(int vectorMinutes, int? tickMinutes, int expected)
    {
        var portrayal = VesselPortrayal.Ais.With(new VesselPortrayalOptions
        {
            CourseVectorLength = TimeSpan.FromMinutes(vectorMinutes),
            CourseVectorTickInterval = tickMinutes is { } m ? TimeSpan.FromMinutes(m) : null,
        });

        var ticks = portrayal.Portray(Vessel("vessel.ais.cargo", headingDegrees: 0, knots: 10))
            .OfType<PointInstruction>()
            .Count(p => p.SymbolReference == "VSLTICK_DEF");

        Assert.Equal(expected, ticks);
    }

    [Fact]
    public void An_outline_is_drawn_bolder_on_a_halo()
    {
        var lines = VesselPortrayal.Ais.Portray(Vessel("vessel.ais.cargo", knots: 0, geometry: Hull()))
            .OfType<LineInstruction>()
            .ToList();

        Assert.Equal(["VSLALERTH", "VSLDEF"], lines.Select(l => l.LineColor));
        Assert.True(lines[0].LineWidth > lines[1].LineWidth);
        Assert.True(lines[1].LineWidth >= 2.0 * 0.32 - 1e-9);
    }

    [Theory]
    [InlineData(PaletteType.Day, "#E38039", "#FFFFFF")]
    [InlineData(PaletteType.Dusk, "#E38039", "#101418")]
    [InlineData(PaletteType.Night, "#7C461F", "#000000")]
    public void Own_ship_is_orange_on_a_halo_in_each_palette(PaletteType palette, string ink, string halo)
    {
        var colours = VesselPortrayal.VesselPalette.GetColorPalette(palette);

        Assert.True(colours.TryResolve("VSLOWN", out var stroke));
        Assert.True(colours.TryResolve("VSLOWNH", out var haloColour));
        Assert.Equal(ink, stroke);
        Assert.Equal(halo, haloColour);
        Assert.True(Contrast(stroke, haloColour) >= 2.5, $"{palette}: {Contrast(stroke, haloColour):0.0}");
    }

    [Fact]
    public void Own_ship_draws_its_outline_and_disc_on_a_halo()
    {
        var instructions = VesselPortrayal.OwnShip.Portray(Vessel(knots: 10, geometry: Hull()));

        // The halo goes under the outline: wider, the same ring, the same scales.
        var lines = instructions.OfType<LineInstruction>().ToList();
        var halo = lines.Single(l => l.LineColor == "VSLOWNH");
        var outline = lines.Single(l => l.LineColor == "VSLOWN" && l.ScaleMinimum is not null);
        Assert.True(lines.IndexOf(halo) < lines.IndexOf(outline));
        Assert.True(halo.LineWidth > outline.LineWidth);
        Assert.Equal(outline.CoordinatesOverride, halo.CoordinatesOverride);
        Assert.Equal(outline.ScaleMinimum, halo.ScaleMinimum);

        // The disc carries its own halo ring; the arrowhead and CCRP cross don't.
        Assert.Contains("sVSLOWNH", VesselPortrayal.OwnShip.SymbolProvider("VSLDISC_OWN"));
        Assert.DoesNotContain("VSLOWNH", VesselPortrayal.OwnShip.SymbolProvider("VSLARRW_OWN"));
        Assert.DoesNotContain("VSLOWNH", VesselPortrayal.OwnShip.SymbolProvider("VSLCCRP_OWN"));

        var feature = Vessel(knots: 10, geometry: Hull());
        foreach (var palette in new[] { PaletteType.Day, PaletteType.Dusk, PaletteType.Night })
        {
            Assert.NotEmpty(HeadlessVectorRenderer.BuildScene(
                VesselPortrayal.OwnShip.Portray(feature),
                new DynamicFeatureGeometryProvider([feature]),
                VesselPortrayal.VesselPalette.GetColorPalette(palette),
                VesselPortrayal.OwnShip.SymbolProvider,
                lineStyleProvider: null,
                symbolScale: 1.0,
                textScale: 1.0).Ops);
        }
    }

    [Fact]
    public void Ais_targets_have_no_own_ship_halo()
    {
        var instructions = VesselPortrayal.Ais.Portray(Vessel("vessel.ais.cargo", knots: 10, geometry: Hull()));

        Assert.DoesNotContain(instructions.OfType<LineInstruction>(), l => l.LineColor == "VSLOWNH");
        Assert.DoesNotContain("VSLOWNH", VesselPortrayal.Ais.SymbolProvider("VSLDISC_DEF"));
        Assert.True(VesselPortrayal.VesselPalette.GetColorPalette(PaletteType.Day).TryResolve("VSLDEF", out var green));
        Assert.Equal("#00A040", green);
    }

    [Fact]
    public void Own_ship_with_horizontal_accuracy_emits_a_scale_gated_accuracy_ring()
    {
        var feature = Vessel(knots: 0) with
        {
            Attributes = new Dictionary<string, object?> { ["horizontalAccuracyMetres"] = 45.0 },
        };

        var instructions = VesselPortrayal.OwnShip.Portray(feature);
        var ring = Assert.Single(instructions.OfType<LineInstruction>(), l => l.LineColor == "VSLOWNACC");
        Assert.Equal(0, ring.DrawingPriority);
        Assert.Null(ring.Dashes);
        Assert.Equal(49, ring.CoordinatesOverride!.Count);
        Assert.Equal(ring.CoordinatesOverride[0], ring.CoordinatesOverride[^1]);
        Assert.Equal(45.0 / VesselPortrayal.MinAccuracyRingPixels / 0.00028, ring.ScaleMinimum!.Value, 6);

        foreach (var palette in new[] { PaletteType.Day, PaletteType.Dusk, PaletteType.Night })
        {
            Assert.NotEmpty(HeadlessVectorRenderer.BuildScene(
                instructions,
                new DynamicFeatureGeometryProvider([feature]),
                VesselPortrayal.VesselPalette.GetColorPalette(palette),
                VesselPortrayal.OwnShip.SymbolProvider,
                lineStyleProvider: null,
                symbolScale: 1.0,
                textScale: 1.0).Ops);
        }
    }

    [Fact]
    public void Stale_own_ship_uses_dimmed_dashed_outline_vector_ring_and_disc()
    {
        var feature = Vessel(knots: 8, geometry: Hull()) with
        {
            Attributes = new Dictionary<string, object?>
            {
                ["isStale"] = true,
                ["horizontalAccuracyMetres"] = 25.0,
            },
        };

        var instructions = VesselPortrayal.OwnShip.Portray(feature);
        var lines = instructions.OfType<LineInstruction>().ToList();
        Assert.All(lines, l => Assert.NotNull(l.Dashes));
        Assert.Contains(lines, l => l.LineColor == "VSLOWNST" && l.DrawingPriority == 0); // stale accuracy ring
        Assert.Contains(lines, l => l.LineColor == "VSLOWNST" && l.DrawingPriority == 1); // stale vector
        Assert.Contains(lines, l => l.LineColor == "VSLOWNST" && l.DrawingPriority == 2); // stale hull outline

        var points = instructions.OfType<PointInstruction>().Select(p => p.SymbolReference).ToList();
        Assert.Contains("VSLDISC_OWN_STALE", points);
        Assert.Contains("VSLARRW_OWN_STALE", points);
        Assert.Contains("VSLCCRP_OWN_STALE", points);
        Assert.Contains("stroke-dasharray", VesselPortrayal.OwnShip.SymbolProvider("VSLDISC_OWN_STALE"));

        foreach (var palette in new[] { PaletteType.Day, PaletteType.Dusk, PaletteType.Night })
        {
            Assert.NotEmpty(HeadlessVectorRenderer.BuildScene(
                instructions,
                new DynamicFeatureGeometryProvider([feature]),
                VesselPortrayal.VesselPalette.GetColorPalette(palette),
                VesselPortrayal.OwnShip.SymbolProvider,
                lineStyleProvider: null,
                symbolScale: 1.0,
                textScale: 1.0).Ops);
        }
    }

    // WCAG 2 contrast ratio of two #RRGGBB colours.
    private static double Contrast(string a, string b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);

        static double Luminance(string hex) => (0.2126 * Linear(hex, 1)) + (0.7152 * Linear(hex, 3)) + (0.0722 * Linear(hex, 5));

        static double Linear(string hex, int at)
        {
            var v = int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
    }
}
