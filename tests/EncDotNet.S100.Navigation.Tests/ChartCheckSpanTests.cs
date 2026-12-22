using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation.Tests;

/// <summary>
/// Bridge spans judged at the water level at the ETA
/// (<c>docs/design/clearance-water-level-adjustment.md</c> §2.6): the
/// clearance compared with the air draft plus air gap is the charted one less
/// the water level above the clearance datum, when the two can be related.
/// </summary>
public sealed class ChartCheckSpanTests
{
    private static readonly double N = Wgs84Geodesy.MetresPerDegree(0).North;

    // S-100 vertical datum code for Mean High Water, 4 m above LAT here.
    private const int Mhw = 16;
    private const double MhwAboveLat = 4;

    private static readonly FakeCell Harbour = new("101HARBOUR", 22_000);

    // East along the equator for about 1.1 km at 6 kn: the span halfway
    // along is reached about three minutes after departure.
    private static PassageLeg Leg(double? speed = 6) =>
        Fixture.Leg([new GeoPosition(0, 0), new GeoPosition(0, 0.01)], speed: speed, name: "Leg 1 → 2");

    // Air draft 18 m + gap 2 m: Safety Height 20 m.
    private static PassagePlan Plan(double? speed = 6, DateTimeOffset? departure = null, double? airDraft = 18) =>
        new([Leg(speed)], departure ?? Fixture.Departure)
        {
            AirDraft = airDraft is { } a ? Length.FromMetres(a) : null,
            RequiredAirGap = Length.FromMetres(2),
        };

    private static RouteCheckSettings Settings => new() { At = Fixture.Departure };

    // A span halfway along the leg, on the track. A span the portrayal
    // judged at or below the Safety Height raised NavHazard.
    private static RouteChartFeature Span(double? clearance, bool alerted, ClearanceDatum? datum = null, double northMeters = 0) =>
        new(RouteChartFeatureKind.Alerted, Harbour, "1", "SpanFixed", [], [])
        {
            Points = [new GeoPosition(northMeters / N, 0.005)],
            Alerts = alerted ? [new RouteChartAlert(RouteFindingAlert.NavHazard)] : [],
            VerticalClearanceMeters = clearance,
            ClearanceDatum = datum ?? new ClearanceDatum(Mhw, MhwAboveLat, ClearanceDatumOrigin.DatumDifferenceInformation),
            SoundingDatum = Fixture.Lat,
        };

    private static IReadOnlyList<RouteFinding> Check(RouteChartFeature span, IWaterLevelSource? water, PassagePlan? plan = null) =>
        Checks.Run(new ChartCheck(), plan ?? Plan(), Settings, new RouteCheckSources { Charts = new FakeCharts([Harbour], [span]), WaterLevel = water }).Findings;

    // A water level on LAT, so related to MHW through the separation.
    private static FakeWater Water(double heightAboveLat) => FakeWater.Constant(heightAboveLat, Fixture.Lat);

    [Fact]
    public void A_span_charted_above_the_safety_height_that_is_below_it_at_the_eta_must_be_reviewed()
    {
        // 5.5 m above LAT is 1.5 m above MHW: 21.0 m charted is 19.5 m.
        var finding = Assert.Single(Check(Span(21, alerted: false), Water(5.5)));

        Assert.Equal(RouteFindingCodes.OverheadOnRoute, finding.Code);
        Assert.Equal(RouteFindingGroup.MustReview, finding.Group);
        var details = (HazardDetails)finding.Details!;
        Assert.Equal(19.5, details.VerticalClearance?.TotalMetres);
        Assert.Equal(21, details.ChartedVerticalClearance?.TotalMetres);
        Assert.Equal(1.5, details.WaterLevelAboveClearanceDatum?.TotalMetres);
        Assert.Equal(5.5, details.WaterLevel?.HeightMeters);
        Assert.Equal(ClearanceAdjustmentStatus.Adjusted, details.ClearanceAdjustment);
        Assert.InRange(details.WaterLevelTime ?? default, Fixture.Departure.AddMinutes(2), Fixture.Departure.AddMinutes(4));
        Assert.Equal("Leg 1 → 2 · SpanFixed · on the track · clearance 19.5 m at 2024-06-01 06:03 UTC (charted 21.0 m), below air draft + gap 20.0 m", finding.Meta);
    }

    [Fact]
    public void A_span_that_clears_only_with_the_water_level_is_listed_to_check()
    {
        // 2 m above LAT is 2 m below MHW: 19.0 m charted is 21.0 m.
        var finding = Assert.Single(Check(Span(19, alerted: true), Water(2)));

        Assert.Equal(RouteFindingGroup.Check, finding.Group);
        Assert.Equal(21, ((HazardDetails)finding.Details!).VerticalClearance?.TotalMetres);
        Assert.EndsWith("clearance 21.0 m at 2024-06-01 06:03 UTC (charted 19.0 m), clears air draft + gap 20.0 m only with this water level", finding.Meta);
    }

    [Fact]
    public void A_span_above_the_safety_height_both_charted_and_at_the_eta_is_no_finding() =>
        Assert.Empty(Check(Span(25, alerted: false), Water(2)));

    [Fact]
    public void A_span_alerted_by_a_catalogue_without_safety_height_stays_to_check()
    {
        // An S-101 2.0.0 portrayal raises NavHazard on every span.
        var finding = Assert.Single(Check(Span(25, alerted: true), Water(2)));

        Assert.Equal(RouteFindingGroup.Check, finding.Group);
        Assert.EndsWith("clearance 27.0 m at 2024-06-01 06:03 UTC (charted 25.0 m)", finding.Meta);
    }

    [Fact]
    public void A_water_level_that_cant_be_related_leaves_the_charted_clearance_with_the_reason()
    {
        var datum = new ClearanceDatum(Mhw, null, ClearanceDatumOrigin.FeatureVerticalDatum);
        var finding = Assert.Single(Check(Span(19, alerted: true, datum), Water(5.5)));

        Assert.Equal(RouteFindingGroup.MustReview, finding.Group);
        var details = (HazardDetails)finding.Details!;
        Assert.Equal(ClearanceAdjustmentStatus.SeparationNotGiven, details.ClearanceAdjustment);
        Assert.Equal(19, details.VerticalClearance?.TotalMetres);
        Assert.Equal(
            "Leg 1 → 2 · SpanFixed · on the track · clearance 19.0 m · water level not applied: the chart doesn't give the clearance datum's height above the sounding datum",
            finding.Meta);
    }

    [Fact]
    public void Without_a_water_level_the_finding_is_as_before()
    {
        var finding = Assert.Single(Check(Span(19, alerted: true), water: null));

        Assert.Equal(RouteFindingGroup.MustReview, finding.Group);
        Assert.Null(((HazardDetails)finding.Details!).ClearanceAdjustment);
        Assert.Equal("Leg 1 → 2 · SpanFixed · on the track · clearance 19.0 m", finding.Meta);
    }

    [Fact]
    public void Without_an_eta_the_charted_clearance_is_used()
    {
        var finding = Assert.Single(Check(Span(19, alerted: true), Water(2), Plan(speed: null)));

        Assert.Equal(RouteFindingGroup.MustReview, finding.Group);
        var details = (HazardDetails)finding.Details!;
        Assert.Equal(ClearanceAdjustmentStatus.NoEta, details.ClearanceAdjustment);
        Assert.Null(details.WaterLevel);
        Assert.EndsWith("water level not applied: the leg has no speed, so there is no ETA at the span", finding.Meta);
    }

    [Fact]
    public void A_span_without_a_charted_clearance_stays_to_check()
    {
        var finding = Assert.Single(Check(Span(null, alerted: true), Water(2)));

        Assert.Equal(RouteFindingGroup.Check, finding.Group);
        Assert.Null(((HazardDetails)finding.Details!).ClearanceAdjustment);
        Assert.EndsWith("no charted clearance", finding.Meta);
    }

    [Fact]
    public void A_span_near_the_route_is_information()
    {
        var finding = Assert.Single(Check(Span(21, alerted: false, northMeters: 120), Water(5.5)));

        Assert.Equal(RouteFindingGroup.Info, finding.Group);
    }

    [Fact]
    public void Without_an_air_draft_spans_are_listed_to_check_with_the_clearance_at_the_eta()
    {
        var finding = Assert.Single(Check(Span(19, alerted: true), Water(2), Plan(airDraft: null)));

        Assert.Equal(RouteFindingGroup.Check, finding.Group);
        Assert.EndsWith("clearance 21.0 m at 2024-06-01 06:03 UTC (charted 19.0 m)", finding.Meta);
    }

    [Fact]
    public void A_new_departure_judges_the_spans_again_without_sweeping_the_charts()
    {
        // High water (5.5 m above LAT) until 08:00, then low (2 m).
        var start = Fixture.Departure.UtcDateTime.AddHours(-12);
        var water = new FakeWater((_, _) => [new FakeSeries(start, start.AddDays(1), t => t.Hour < 8 ? 5.5 : 2)]);
        var charts = new CountingCharts(new FakeCharts([Harbour], [Span(21, alerted: false)]));
        var check = new ChartCheck();
        var sources = new RouteCheckSources { Charts = charts, WaterLevel = water };
        IReadOnlyList<RouteFinding> Run(DateTimeOffset departure) =>
            check.Run(new RouteCheckContext(Plan(departure: departure), Settings, sources), TestContext.Current.CancellationToken).Findings;

        Assert.Equal(RouteFindingGroup.MustReview, Assert.Single(Run(Fixture.Departure)).Group);
        var again = Run(Fixture.Departure);
        Assert.Same(again, Run(Fixture.Departure));
        Assert.Empty(Run(Fixture.Departure.AddHours(3)));
        Assert.Equal(1, charts.Calls);
    }

    [Fact]
    public void The_route_checker_reports_the_same_span_finding()
    {
        var report = new RouteChecker(new RouteCheckSources { Charts = new FakeCharts([Harbour], [Span(21, alerted: false)]), WaterLevel = Water(5.5) })
            .Check(Plan(), Settings, TestContext.Current.CancellationToken);

        var finding = Assert.Single(report.Findings, f => f.Code == RouteFindingCodes.OverheadOnRoute);
        Assert.Equal(RouteFindingGroup.MustReview, finding.Group);
    }
}
