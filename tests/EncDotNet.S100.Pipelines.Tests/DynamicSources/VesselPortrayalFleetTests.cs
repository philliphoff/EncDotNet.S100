using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Renderers.Skia.Scene;

namespace EncDotNet.S100.Pipelines.Tests.DynamicSources;

/// <summary>
/// <see cref="VesselPortrayal"/> fleet support: silent target glyphs,
/// traffic dimming via <see cref="VesselPortrayalOptions.Emphasize"/>, and
/// extra past tracks via <see cref="VesselPortrayalOptions.ExtraTrackFeatureIds"/>.
/// </summary>
public sealed class VesselPortrayalFleetTests
{
    private static readonly GeoPosition Position = new(47.61, -122.34);

    [Fact]
    public void A_silent_vessels_age_is_taken_at_the_given_clock()
    {
        var reported = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var feature = Vessel(
            attributes: new() { ["vesselName"] = "MV AURORA", ["lifecycleState"] = "Silent" },
            lastUpdated: reported);

        var portrayal = VesselPortrayal.Ais.With(new() { Time = new FixedTime(reported.AddHours(3)) });

        var label = Assert.Single(portrayal.Portray(feature).OfType<TextInstruction>());
        Assert.Equal("MV AURORA (3h)", label.Text);
    }

    [Theory]
    [InlineData(20, "MV AURORA (<1 mn)")]
    [InlineData(5 * 60, "MV AURORA (5 mn)")]
    [InlineData(3 * 3600, "MV AURORA (3 h)")]
    [InlineData(2 * 86400, "MV AURORA (2 j)")]
    public void A_silent_vessels_age_is_in_the_hosts_words(int seconds, string expected)
    {
        var reported = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var feature = Vessel(
            attributes: new() { ["vesselName"] = "MV AURORA", ["lifecycleState"] = "Silent" },
            lastUpdated: reported);

        var portrayal = VesselPortrayal.Ais.With(new()
        {
            Time = new FixedTime(reported.AddSeconds(seconds)),
            AlertText = new() { AgeUnderMinute = "<1 mn", AgeMinutesFormat = "{0} mn", AgeHoursFormat = "{0} h", AgeDaysFormat = "{0} j" },
        });

        Assert.Equal(expected, Assert.Single(portrayal.Portray(feature).OfType<TextInstruction>()).Text);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public void A_silent_vessel_draws_dashed_outline_and_disc_with_no_course_vector_and_muted_label()
    {
        var feature = Vessel(
            id: "ais:366100100",
            knots: 12,
            geometry: Hull(),
            attributes: new()
            {
                ["vesselName"] = "MV AURORA",
                ["lifecycleState"] = "Silent",
                ["predictedPath"] = new GeoPosition[] { Position, new(47.63, -122.34) },
            },
            lastUpdated: DateTimeOffset.UtcNow.AddHours(-2));

        var instructions = VesselPortrayal.Ais.Portray(feature);

        // No course vector or arrowhead should be emitted for a silent target.
        var lines = instructions.OfType<LineInstruction>().ToList();
        Assert.Equal(["VSLALERTH", "VSLSILENT"], lines.Select(l => l.LineColor)); // the halo, then the outline
        var outline = lines[^1];
        Assert.Equal("VSLSILENT", outline.LineColor);
        Assert.Equal(2, outline.DrawingPriority);
        Assert.NotNull(outline.Dashes);

        var points = instructions.OfType<PointInstruction>().Select(p => p.SymbolReference).ToList();
        Assert.Contains("VSLDISC_SILENT", points);
        Assert.Contains("VSLCCRP_SILENT", points);
        Assert.DoesNotContain(points, s => s is not null && s.StartsWith("VSLARRW_", StringComparison.Ordinal));
        Assert.Contains("stroke-dasharray", VesselPortrayal.Ais.SymbolProvider("VSLDISC_SILENT"));

        var label = Assert.Single(instructions.OfType<TextInstruction>());
        Assert.Equal("VSLSILENT", label.FontColor);
        Assert.StartsWith("MV AURORA (", label.Text, StringComparison.Ordinal);

        foreach (var palette in new[] { PaletteType.Day, PaletteType.Dusk, PaletteType.Night })
        {
            var colours = VesselPortrayal.VesselPalette.GetColorPalette(palette);
            Assert.True(colours.TryResolve("VSLSILENT", out _));
            Assert.True(colours.TryResolve("VSLSILENTF", out _));
            Assert.NotEmpty(HeadlessVectorRenderer.BuildScene(
                instructions,
                new DynamicFeatureGeometryProvider([feature]),
                colours,
                VesselPortrayal.Ais.SymbolProvider,
                lineStyleProvider: null,
                symbolScale: 1.0,
                textScale: 1.0).Ops);
        }
    }

    [Fact]
    public void Emphasize_dims_non_matching_vessels_and_suppresses_non_alert_labels_while_keeping_emphasized_and_alerting_normal()
    {
        var portrayal = VesselPortrayal.Ais.With(new()
        {
            Emphasize = f => f.Id == "ais:1",
            Marks = f => new VesselMark(VesselMarkColour.Blue, "FLT"),
        });

        var emphasized = Vessel(id: "ais:1", attributes: new() { ["vesselName"] = "FLEET ONE" });
        var background = Vessel(id: "ais:2", attributes: new() { ["vesselName"] = "OTHER SHIP" });
        var alerting = Vessel(
            id: "ais:3",
            attributes: new()
            {
                ["vesselName"] = "DANGER SHIP",
                ["isDangerous"] = true,
                ["isApproaching"] = true,
                ["tcpaSeconds"] = 300.0,
                ["cpaMetres"] = 0.2 * 1852.0,
                ["cpaReferencePosition"] = new GeoPosition(47.62, -122.34),
                ["cpaTargetPosition"] = new GeoPosition(47.62, -122.338),
            });

        var emphasizedInstructions = portrayal.Portray(emphasized);
        Assert.Contains(emphasizedInstructions.OfType<PointInstruction>(), p => p.SymbolReference == "VSLDISC_DEF");
        Assert.Contains(emphasizedInstructions.OfType<PointInstruction>(), p => p.SymbolReference == "VSLARRW_DEF");
        Assert.Contains(emphasizedInstructions.OfType<PointInstruction>(), p => p.SymbolReference == "VSLMARK_BLUE");
        Assert.Contains(emphasizedInstructions.OfType<TextInstruction>(), t => t.Text == "FLEET ONE  FLT");

        var backgroundInstructions = portrayal.Portray(background);
        Assert.Contains(backgroundInstructions.OfType<PointInstruction>(), p => p.SymbolReference == "VSLDISC_DIM");
        Assert.DoesNotContain(backgroundInstructions.OfType<PointInstruction>(), p => p.SymbolReference?.StartsWith("VSLARRW_", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(backgroundInstructions.OfType<PointInstruction>(), p => p.SymbolReference?.StartsWith("VSLMARK_", StringComparison.Ordinal) == true);
        Assert.Empty(backgroundInstructions.OfType<TextInstruction>());
        Assert.All(backgroundInstructions.OfType<LineInstruction>(), l => Assert.Equal("VSLDIM", l.LineColor));

        var alertingInstructions = portrayal.Portray(alerting);
        Assert.Contains(alertingInstructions.OfType<PointInstruction>(), p => p.SymbolReference == "VSLDISC_DEF");
        Assert.Contains(alertingInstructions.OfType<PointInstruction>(), p => p.SymbolReference == "VSLRING");
        Assert.Contains(alertingInstructions.OfType<TextInstruction>(), t => t.Text == "DANGER SHIP");

        // Own-ship is never dimmed even if Emphasize returns false.
        var ownShip = Vessel(id: "ownship", kind: "ownship");
        var ownShipInstructions = VesselPortrayal.OwnShip.With(new() { Emphasize = _ => false }).Portray(ownShip);
        Assert.Contains(ownShipInstructions.OfType<PointInstruction>(), p => p.SymbolReference == "VSLDISC_OWN");

        foreach (var palette in new[] { PaletteType.Day, PaletteType.Dusk, PaletteType.Night })
        {
            var colours = VesselPortrayal.VesselPalette.GetColorPalette(palette);
            Assert.True(colours.TryResolve("VSLDIM", out _));
            Assert.True(colours.TryResolve("VSLDIMF", out _));
            Assert.NotEmpty(HeadlessVectorRenderer.BuildScene(
                backgroundInstructions,
                new DynamicFeatureGeometryProvider([background]),
                colours,
                portrayal.SymbolProvider,
                lineStyleProvider: null,
                symbolScale: 1.0,
                textScale: 1.0).Ops);
        }
    }

    [Fact]
    public void Extra_track_feature_ids_draw_past_tracks_in_selected_and_alerts_mode()
    {
        var portrayal = VesselPortrayal.Ais.With(new()
        {
            PastTracks = VesselPastTracks.SelectedAndAlerts,
            SelectedFeatureId = "ais:2",
            ExtraTrackFeatureIds = new HashSet<string>(StringComparer.Ordinal) { "ais:10" },
        });

        Assert.True(HasTrack(portrayal, Vessel("ais:10", attributes: Track())));
        Assert.True(HasTrack(portrayal, Vessel("ais:2", attributes: Track())));
        Assert.False(HasTrack(portrayal, Vessel("ais:11", attributes: Track())));

        var none = portrayal.With(portrayal.Options with { PastTracks = VesselPastTracks.None });
        Assert.False(HasTrack(none, Vessel("ais:10", attributes: Track())));

        static bool HasTrack(VesselPortrayal p, DynamicFeature f) =>
            p.Portray(f).OfType<LineInstruction>().Any(l => l.DrawingPriority == 0);

        static Dictionary<string, object?> Track() =>
            new() { ["trackSegments"] = new IReadOnlyList<GeoPosition>[] { [new(47.60, -122.34), Position] } };
    }

    private static DynamicVesselGeometry Hull() => new()
    {
        LengthMetres = 120,
        BeamMetres = 22,
        BowOffsetMetres = 80,
        PortOffsetMetres = 11,
    };

    private static DynamicFeature Vessel(
        string id = "ais:1",
        string kind = "vessel.ais.cargo",
        double knots = 12,
        DynamicVesselGeometry? geometry = null,
        Dictionary<string, object?>? attributes = null,
        DateTimeOffset? lastUpdated = null) => new()
        {
            Id = id,
            Kind = kind,
            GeometryType = GeometryType.Point,
            Coordinates = [Position],
            Motion = new DynamicMotion
            {
                CourseOverGround = Angle.FromDegrees(0),
                Heading = Angle.FromDegrees(0),
                SpeedOverGround = Speed.FromKnots(knots),
            },
            VesselGeometry = geometry,
            Attributes = attributes ?? [],
            LastUpdated = lastUpdated ?? DateTimeOffset.UnixEpoch,
        };
}
