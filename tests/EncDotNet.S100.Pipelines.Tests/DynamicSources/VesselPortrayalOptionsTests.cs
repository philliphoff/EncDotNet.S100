using System.Globalization;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.DynamicSources;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Renderers.Skia.Scene;

namespace EncDotNet.S100.Pipelines.Tests.DynamicSources;

/// <summary><see cref="VesselPortrayalOptions"/>: course vectors, past tracks and close approach alerts.</summary>
public class VesselPortrayalOptionsTests
{
    private static readonly GeoPosition Position = new(47.60, -122.40);
    private static readonly GeoPosition Reference = new(47.64, -122.40);
    private static readonly GeoPosition Target = new(47.64, -122.395);

    [Theory]
    [InlineData(6)]
    [InlineData(12)]
    [InlineData(30)]
    public void A_vector_reaches_where_the_vessel_will_be_after_the_chosen_time(int minutes)
    {
        // 40 kn for 30 minutes is 20 NM.
        var portrayal = VesselPortrayal.Ais.With(new() { CourseVectorLength = TimeSpan.FromMinutes(minutes) });

        var vector = Lines(portrayal, Vessel(knots: 40)).Single().CoordinatesOverride;

        Assert.NotNull(vector);
        var miles = Wgs84Geodesy.GeodesicDistanceMetres(vector[0], vector[^1]) / 1852;
        Assert.InRange(miles / (40 * minutes / 60.0), 0.99, 1.01);
    }

    [Fact]
    public void With_vectors_off_there_is_none_for_own_ship_or_a_target_with_or_without_a_predicted_path()
    {
        var off = new VesselPortrayalOptions { CourseVectorLength = TimeSpan.Zero };
        var predicted = Vessel(attributes: new() { ["predictedPath"] = new[] { Position, Target } });

        Assert.Empty(Lines(VesselPortrayal.OwnShip.With(off), Vessel()));
        Assert.Empty(Lines(VesselPortrayal.Ais.With(off), Vessel()));
        Assert.Empty(Lines(VesselPortrayal.Ais.With(off), predicted));
        Assert.Single(Lines(VesselPortrayal.Ais, predicted));
    }

    [Fact]
    public void A_stationary_target_has_no_vector()
    {
        Assert.Empty(Lines(VesselPortrayal.Ais, Vessel(knots: 0.4, attributes: new() { ["isStationary"] = true })));
    }

    [Fact]
    public void A_vector_follows_the_course_not_the_heading()
    {
        var crabbing = Vessel(heading: 45);

        var vector = Lines(VesselPortrayal.Ais, crabbing).Single().CoordinatesOverride;

        Assert.NotNull(vector);
        Assert.Equal(Position.Longitude, vector[^1].Longitude, 6);
        Assert.True(vector[^1].Latitude > Position.Latitude);
    }

    [Theory]
    [InlineData(VesselPastTracks.All, true, true, true)]
    [InlineData(VesselPastTracks.SelectedAndAlerts, false, true, true)]
    [InlineData(VesselPastTracks.None, false, false, false)]
    public void Past_tracks_follow_the_option(VesselPastTracks tracks, bool other, bool selected, bool alerting)
    {
        var portrayal = VesselPortrayal.Ais.With(new() { PastTracks = tracks, SelectedFeatureId = "ais:2" });

        Assert.Equal(other, HasTrack(Vessel("ais:1", attributes: Track())));
        Assert.Equal(selected, HasTrack(Vessel("ais:2", attributes: Track())));
        Assert.Equal(alerting, HasTrack(Vessel("ais:3", attributes: new(Track()) { ["isDangerous"] = true })));

        bool HasTrack(DynamicFeature vessel) => Lines(portrayal, vessel).Any(l => l.DrawingPriority == 0);

        static Dictionary<string, object?> Track() =>
            new() { ["trackSegments"] = new IReadOnlyList<GeoPosition>[] { [new(47.59, -122.40), Position] } };
    }

    [Fact]
    public void An_alerting_vessel_keeps_its_colour_and_gets_a_ring_and_a_label()
    {
        var instructions = VesselPortrayal.Ais.Portray(Alerting());

        Assert.Contains(instructions.OfType<PointInstruction>(), p => p.SymbolReference == "VSLDISC_DEF");
        Assert.Contains(instructions.OfType<PointInstruction>(), p => p.SymbolReference == "VSLRING" && p.CoordinateOverride is null);
        Assert.Equal(["NORDIC HALO", "0.20 NM in 8 min"], Labels(instructions));
        Assert.DoesNotContain(
            VesselPortrayal.Ais.Portray(Vessel()).OfType<PointInstruction>(), p => p.SymbolReference == "VSLRING");
    }

    [Fact]
    public void The_line_between_the_predicted_positions_has_a_distance_label()
    {
        var instructions = VesselPortrayal.Ais.Portray(Alerting());

        var link = Assert.Single(instructions.OfType<LineInstruction>(), l => l.LineColor == "VSLALERT");
        Assert.Equal([Reference, Target], link.CoordinatesOverride);
        Assert.NotNull(link.Dashes);
        Assert.Equal(
            [Reference, Target],
            instructions.OfType<PointInstruction>().Where(p => p.SymbolReference == "VSLPRED").Select(p => p.CoordinateOverride ?? default));
        var label = Assert.Single(instructions.OfType<TextInstruction>(), t => t.CoordinateOverride is not null);
        Assert.Equal("Predicted 0.20 NM", label.Text);
        Assert.Equal(-122.3975, label.CoordinateOverride?.Longitude ?? 0, 6);
    }

    [Fact]
    public void The_link_label_is_in_the_middle_across_the_antimeridian()
    {
        var label = VesselPortrayal.Ais
            .Portray(Alerting(reference: new(10, 179.99), target: new(10, -179.97)))
            .OfType<TextInstruction>().Single(t => t.CoordinateOverride is not null);

        Assert.Equal(180.01, label.CoordinateOverride?.Longitude ?? 0, 6);
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(12, false)] // The vector itself reaches past the approach in 8 minutes.
    [InlineData(0, false)]
    public void A_dotted_line_leads_on_from_a_vector_shorter_than_the_approach(int minutes, bool dotted)
    {
        var portrayal = VesselPortrayal.Ais.With(new() { CourseVectorLength = TimeSpan.FromMinutes(minutes) });

        var lines = Lines(portrayal, Alerting()).Where(l => l.LineColor == "VSLDEF" && l.CoordinatesOverride?[^1] == Target);

        Assert.Equal(dotted, lines.Any());
    }

    [Theory]
    [InlineData(45.0, true, "0.20 NM in under 1 min")]
    [InlineData(119.0, true, "0.20 NM in 1 min")]
    [InlineData(0.0, false, null)]
    public void The_label_says_how_soon(double seconds, bool approaching, string? expected)
    {
        var labels = Labels(VesselPortrayal.Ais.Portray(Alerting(seconds: seconds, approaching: approaching)));

        Assert.Equal(expected, labels.Skip(1).SingleOrDefault());
    }

    [Fact]
    public void A_vessel_without_a_name_is_labelled_with_its_mmsi()
    {
        Assert.Equal("MMSI 002345678", Labels(VesselPortrayal.Ais.Portray(Alerting(name: " ")))[0]);
    }

    [Fact]
    public void The_labels_take_the_hosts_text_and_culture()
    {
        var portrayal = VesselPortrayal.Ais.With(new()
        {
            AlertText = new VesselAlertText
            {
                ApproachFormat = "{0:0.00} M dans {1:0} min",
                FormatProvider = CultureInfo.GetCultureInfo("fr-FR"),
            },
        });

        Assert.Equal("0,20 M dans 8 min", Labels(portrayal.Portray(Alerting()))[1]);
    }

    [Fact]
    public void The_sooner_approachs_labels_win_over_the_laters_and_over_link_labels()
    {
        var soon = LabelPriority(Alerting(seconds: 120));
        var later = LabelPriority(Alerting(seconds: 900));
        var link = VesselPortrayal.Ais.Portray(Alerting(seconds: 9000))
            .OfType<TextInstruction>().Single(t => t.CoordinateOverride is not null).DrawingPriority;

        Assert.True(soon > later);
        Assert.True(later > link);
        Assert.True(LabelPriority(Alerting(seconds: 9000)) > link);

        static int LabelPriority(DynamicFeature vessel) => VesselPortrayal.Ais.Portray(vessel)
            .OfType<TextInstruction>().Where(t => t.CoordinateOverride is null).Select(t => t.DrawingPriority).Distinct().Single();
    }

    [Theory]
    [InlineData(PaletteType.Day)]
    [InlineData(PaletteType.Dusk)]
    [InlineData(PaletteType.Night)]
    public void An_alert_stands_out_from_its_halo_in_each_palette(PaletteType palette)
    {
        var portrayal = VesselPortrayal.Ais;
        var alerting = Alerting();
        var colours = VesselPortrayal.VesselPalette.GetColorPalette(palette);

        Assert.True(colours.TryResolve("VSLALERT", out var ink));
        Assert.True(colours.TryResolve("VSLALERTH", out var halo));
        Assert.True(Contrast(ink, halo) >= 3.0, $"{palette}: {Contrast(ink, halo):0.0}");
        Assert.NotEmpty(HeadlessVectorRenderer.BuildScene(
            portrayal.Portray(alerting),
            new DynamicFeatureGeometryProvider([alerting]),
            colours,
            portrayal.SymbolProvider,
            lineStyleProvider: null,
            symbolScale: 1.0,
            textScale: 1.0).Ops);
    }

    [Fact]
    public void Setting_a_processors_portrayal_redraws_it()
    {
        using var processor = new DynamicSourceProcessor(
            new OneVessel(Vessel()), VesselPortrayal.Ais, new SpecRef(SpecName.Ais, default));
        var changes = 0;
        processor.Changed += (_, e) => changes += e.FeatureRefs is null ? 1 : 100;

        var off = VesselPortrayal.Ais.With(new() { CourseVectorLength = TimeSpan.Zero });
        processor.Portrayal = off;
        processor.Portrayal = off;

        Assert.Equal(1, changes);
        Assert.Same(off, processor.Portrayal);
    }

    [Fact]
    public void A_marked_vessel_gets_a_ring_and_its_label_after_its_name()
    {
        var portrayal = VesselPortrayal.Ais.With(new()
        {
            Marks = f => f.Id == "ais:2" ? new VesselMark(VesselMarkColour.Teal, "DG") : null,
        });
        var named = new Dictionary<string, object?> { ["vesselName"] = "NORDIC STAR" };

        var marked = portrayal.Portray(Vessel("ais:2", attributes: named));
        var plain = portrayal.Portray(Vessel("ais:1", attributes: named));

        var ring = Assert.Single(marked.OfType<PointInstruction>(), p => p.SymbolReference == "VSLMARK_TEAL");
        Assert.Contains("sVSLMKTEAL", portrayal.SymbolProvider(ring.SymbolReference!));
        var label = Assert.Single(marked.OfType<TextInstruction>());
        Assert.Equal("NORDIC STAR  DG", label.Text);
        Assert.Equal("VSLMKTEAL", label.FontColor);
        Assert.DoesNotContain(plain.OfType<PointInstruction>(), p => p.SymbolReference?.StartsWith("VSLMARK_", StringComparison.Ordinal) == true);
        Assert.Empty(plain.OfType<TextInstruction>());
    }

    [Fact]
    public void An_alerting_marked_vessel_keeps_its_alert_labels_and_puts_the_mark_on_the_other_side()
    {
        var portrayal = VesselPortrayal.Ais.With(new() { Marks = _ => new VesselMark(VesselMarkColour.Violet, "Watch") });

        var instructions = portrayal.Portray(Alerting());

        Assert.Contains("NORDIC HALO", Labels(instructions));
        var mark = Assert.Single(instructions.OfType<TextInstruction>(), t => t.Text == "Watch");
        Assert.Equal(TextHorizontalAlignment.End, mark.HorizontalAlignment);
    }

    [Theory]
    [InlineData(false, "VSLALERT", "VSLRING")]
    [InlineData(true, "VSLOTHER", "VSLRING_OTHER")]
    public void A_pair_rings_the_vessel_and_one_of_them_draws_the_labelled_line(bool subdued, string token, string ring)
    {
        var portrayal = WithApproach(new(Reference, Target) { LinkLabel = "0.12 NM · 14:37", IsSubdued = subdued });
        var vessel = Vessel(attributes: new() { ["vesselName"] = "NORDIC STAR" });

        var instructions = portrayal.Portray(vessel);

        Assert.Single(instructions.OfType<PointInstruction>(), p => p.SymbolReference == ring);
        Assert.Contains("s" + token, portrayal.SymbolProvider(ring), StringComparison.Ordinal);
        var link = Assert.Single(instructions.OfType<LineInstruction>(), l => l.LineColor == token);
        Assert.Equal([Reference, Target], link.CoordinatesOverride);
        Assert.Equal(["NORDIC STAR"], Labels(instructions));
        Assert.Single(instructions.OfType<TextInstruction>(), t => t.Text == "0.12 NM · 14:37" && t.CoordinateOverride is not null);
        Assert.All(instructions.OfType<TextInstruction>(), t => Assert.Equal(token, t.FontColor));

        // The other vessel of the pair has the ring and its name only.
        var other = WithApproach(new(Target, Reference) { IsSubdued = subdued }).Portray(vessel);
        Assert.DoesNotContain(other.OfType<LineInstruction>(), l => l.LineColor == token);
        Assert.Equal(["NORDIC STAR"], Labels(other));
    }

    [Fact]
    public void A_selected_pairs_vector_ends_at_the_closest_approach_even_with_vectors_off()
    {
        var portrayal = WithApproach(new(Reference, Target) { IsSelected = true }, TimeSpan.Zero);

        Assert.Equal([Position, Reference], Assert.Single(Lines(portrayal, Vessel())).CoordinatesOverride);
    }

    [Fact]
    public void A_vessel_close_to_own_ship_too_has_one_ring_and_one_name()
    {
        var instructions = WithApproach(new(Reference, Target) { LinkLabel = "pair" }).Portray(Alerting());

        Assert.Single(instructions.OfType<PointInstruction>(), p => p.SymbolReference == "VSLRING");
        Assert.Single(Labels(instructions), "NORDIC HALO");
    }

    private static VesselPortrayal WithApproach(VesselApproach approach, TimeSpan? vector = null) => VesselPortrayal.Ais.With(new()
    {
        Approaches = _ => [approach],
        CourseVectorLength = vector ?? TimeSpan.FromMinutes(6),
    });

    [Theory]
    [InlineData(PaletteType.Day)]
    [InlineData(PaletteType.Dusk)]
    [InlineData(PaletteType.Night)]
    public void Every_mark_colour_resolves_and_is_not_the_alert_red(PaletteType palette)
    {
        var colours = VesselPortrayal.VesselPalette.GetColorPalette(palette);
        Assert.True(colours.TryResolve("VSLALERT", out var alert));
        foreach (var colour in Enum.GetValues<VesselMarkColour>())
        {
            var name = colour.ToString().ToUpperInvariant();
            Assert.True(colours.TryResolve("VSLMK" + name, out var ink), name);
            Assert.NotEqual(alert, ink);
            Assert.NotNull(VesselPortrayal.Ais.SymbolProvider("VSLMARK_" + name));
        }
    }

    private static List<LineInstruction> Lines(VesselPortrayal portrayal, DynamicFeature vessel) =>
        [.. portrayal.Portray(vessel).OfType<LineInstruction>()];

    private static List<string> Labels(IReadOnlyList<DrawingInstruction> instructions) =>
        [.. instructions.OfType<TextInstruction>().Where(t => t.CoordinateOverride is null).Select(t => t.Text)];

    private static DynamicFeature Alerting(
        double seconds = 500,
        bool approaching = true,
        string name = "NORDIC HALO",
        GeoPosition? reference = null,
        GeoPosition? target = null) => Vessel(attributes: new()
        {
            ["mmsi"] = 2345678u,
            ["vesselName"] = name,
            ["isDangerous"] = true,
            ["isApproaching"] = approaching,
            ["tcpaSeconds"] = seconds,
            ["cpaMetres"] = 0.2 * 1852,
            ["cpaReferencePosition"] = reference ?? Reference,
            ["cpaTargetPosition"] = target ?? Target,
        });

    private static DynamicFeature Vessel(
        string id = "ais:1", double knots = 12, double? heading = null, Dictionary<string, object?>? attributes = null) => new()
        {
            Id = id,
            Kind = "vessel.ais.cargo",
            GeometryType = GeometryType.Point,
            Coordinates = [Position],
            Motion = new DynamicMotion
            {
                CourseOverGround = Angle.FromDegrees(0),
                Heading = heading is { } h ? Angle.FromDegrees(h) : null,
                SpeedOverGround = Speed.FromKnots(knots),
            },
            Attributes = attributes ?? [],
            LastUpdated = DateTimeOffset.UnixEpoch,
        };

    // WCAG 2 contrast ratio.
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

    private sealed class OneVessel(DynamicFeature vessel) : IDynamicFeatureSource
    {
        public string Id => "one";

        public DynamicSourceMetadata Metadata { get; } = new() { DisplayName = "One" };

        public IReadOnlyList<DynamicFeature> CurrentFeatures { get; } = [vessel];

        public event EventHandler<DynamicFeaturesChanged>? Changed
        {
            add { }
            remove { }
        }
    }
}
