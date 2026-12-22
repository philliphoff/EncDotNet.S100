using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Features;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation.Tests;

/// <summary>
/// Unit tests for <see cref="PassagePlan.SliceFrom"/>,
/// <see cref="PassageVesselOverrides"/>, <see cref="VoyageRiskEvaluator"/> and
/// <see cref="VoyageRiskDelta"/>.
/// </summary>
public class VoyageRiskEvaluatorTests
{
    private static readonly FakeCell Harbour = new("101HARBOUR", 22_000);

    private static readonly GeoPosition A = new(0, 0);

    private static readonly GeoPosition B = new(0, 0.05);

    private static readonly GeoPosition C = new(0, 0.10);

    private static readonly GeoPosition D = new(0, 0.15);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PassagePlan TwoLegs(DateTimeOffset? departure = null) =>
        new(
        [
            Fixture.Leg([A, B], draft: 10, speed: 6, squat: 0.5, required: 2, port: 40, starboard: 60, name: "Leg 1 → 2"),
            Fixture.Leg([B, C], draft: 10, speed: 8, required: 2, port: 50, starboard: 50, name: "Leg 2 → 3"),
        ],
        departure ?? Fixture.Departure);

    private static NavigationalWarningInfo WarningInfo(int number, DateTimeOffset? from = null, DateTimeOffset? to = null) => new()
    {
        Series = "TEST",
        Number = $"{number:000}/24",
        Reference = new NavigationalWarningReference("TEST", number, 2024),
        Validity = from is null && to is null ? [] : [new NavigationalWarningValidity(from, to)],
    };

    private static S100FeatureGeometry Box(double south, double west, double north, double east) => new()
    {
        Primitive = S100GeometryType.Surface,
        ExteriorRing = [new(south, west), new(south, east), new(north, east), new(north, west), new(south, west)],
    };

    private static RouteWarning Warning(int number, double west, double east, double south = -0.001, double north = 0.001) =>
        new(WarningInfo(number), [Box(south, west, north, east)], new RouteFindingFeature("124TEST", $"part.{number}"));

    private static IReadOnlyList<GeoPosition> Ring(double south, double west, double north, double east) =>
        [new(south, west), new(north, west), new(north, east), new(south, east), new(south, west)];

    private static RouteArea Area(RouteAreaKind kind, int areaKind, string featureId, double west, double east, double south, double north) =>
        new(RouteAreaProduct.S101, kind, kind.ToString(), [new SurfacePart(Ring(south, west, north, east), [])], new RouteFindingFeature("101TEST", featureId))
        {
            AreaKind = areaKind,
        };

    [Fact]
    public void Vessel_overrides_has_any_reflects_effective_values()
    {
        Assert.False(new PassageVesselOverrides().HasAny);
        Assert.False(new PassageVesselOverrides { WeatherLimits = WeatherLimits.None }.HasAny);
        Assert.True(new PassageVesselOverrides { Draft = Depth.FromMetres(8) }.HasAny);
        Assert.True(new PassageVesselOverrides { Squat = Depth.FromMetres(0.5) }.HasAny);
        Assert.True(new PassageVesselOverrides { RequiredUkc = Depth.FromMetres(1.5) }.HasAny);
        Assert.True(new PassageVesselOverrides { AirDraft = Length.FromMetres(25) }.HasAny);
        Assert.True(new PassageVesselOverrides { RequiredAirGap = Length.FromMetres(2) }.HasAny);
        Assert.True(new PassageVesselOverrides { WeatherLimits = new WeatherLimits { MaxWind = Speed.FromKnots(25) } }.HasAny);
    }

    [Fact]
    public void Slice_from_mid_leg_on_two_point_leg_slices_first_leg_preserves_remaining_and_shifts_etas()
    {
        var full = TwoLegs();
        var now = Fixture.Departure.AddMinutes(30);
        var mid = new GeoPosition(0, 0.025);

        var sliced = full.SliceFrom(0, mid, now);

        Assert.Equal(now, sliced.Departure);
        Assert.Equal(2, sliced.Legs.Count);
        Assert.Equal([mid, B], sliced.Legs[0].Points);
        Assert.Equal([B, C], sliced.Legs[1].Points);
        Assert.Equal("Leg 1 → 2", sliced.Legs[0].Name);
        Assert.Equal(Length.FromMetres(40), sliced.Legs[0].PortLimit);
        Assert.Equal(Length.FromMetres(60), sliced.Legs[0].StarboardLimit);
        Assert.Equal("Leg 2 → 3", sliced.Legs[1].Name);

        var fullSchedule = PassageSchedule.Compute(full, Fixture.Settings());
        var slicedSchedule = PassageSchedule.Compute(sliced, Fixture.Settings(now));
        Assert.Equal(now, slicedSchedule.Departure);
        Assert.Equal(fullSchedule.TotalDistanceMeters * 0.75, slicedSchedule.TotalDistanceMeters, 1.0);
        Assert.NotNull(slicedSchedule.Legs[0].Duration);
        Assert.Equal(now + slicedSchedule.Legs[0].Duration, slicedSchedule.Legs[1].Start);
    }

    [Fact]
    public void Slice_from_keeps_the_full_routes_leg_index()
    {
        var plan = new PassagePlan(
            [Fixture.Leg([A, B], speed: 6), Fixture.Leg([B, C], speed: 6), Fixture.Leg([C, D], speed: 6)],
            Fixture.Departure);

        var onSecond = plan.SliceFrom(1, new GeoPosition(0, 0.07), Fixture.Departure);
        Assert.Equal(1, onSecond.FirstLegIndex);
        Assert.Equal(1, onSecond.WithDeparture(null).FirstLegIndex);
        Assert.Equal(2, onSecond.SliceFrom(1, new GeoPosition(0, 0.12), Fixture.Departure).FirstLegIndex);

        // At the end of the second leg there's nothing left of it.
        Assert.Equal(2, plan.SliceFrom(1, C, Fixture.Departure).FirstLegIndex);
        Assert.Equal(2, plan.SliceFrom(2, D, Fixture.Departure).FirstLegIndex);
        Assert.Equal(0, plan.FirstLegIndex);
    }

    [Fact]
    public void A_finding_of_the_remaining_passage_can_name_the_full_routes_legs()
    {
        var finding = new RouteFinding("clearance.below_setting.1", RouteFindingCodes.BelowSetting)
        {
            LegIndex = 0,
            Distance = Length.FromMetres(300),
            Details = new ClearanceDetails { FirstLegIndex = 0, LastLegIndex = 1, MinutesBelow = 12 },
        };

        var moved = finding.WithLegOffset(5);

        Assert.Equal(5, moved.LegIndex);
        Assert.Equal(finding.Distance, moved.Distance);
        var details = Assert.IsType<ClearanceDetails>(moved.Details);
        Assert.Equal((5, 6, 12.0), (details.FirstLegIndex, details.LastLegIndex, details.MinutesBelow));
        Assert.StartsWith("Leg 6 → 7", RouteFindingFormatter.Default.Render(moved).Meta, StringComparison.Ordinal);

        // The original is untouched, and a finding on no leg stays on none.
        Assert.Equal(0, Assert.IsType<ClearanceDetails>(finding.Details).FirstLegIndex);
        Assert.Null(new RouteFinding("a", RouteFindingCodes.BelowSetting).WithLegOffset(5).LegIndex);
        Assert.Same(finding, finding.WithLegOffset(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => finding.WithLegOffset(-1));
    }

    [Fact]
    public void Slice_from_multi_point_leg_finds_nearest_segment_and_drops_passed_vertices()
    {
        var leg = Fixture.Leg([A, B, C, D], speed: 10, name: "Multi-point");
        var plan = new PassagePlan([leg], Fixture.Departure);
        var now = Fixture.Departure.AddMinutes(20);
        var pos = new GeoPosition(0.001, 0.075);

        var sliced = plan.SliceFrom(0, pos, now);

        Assert.Single(sliced.Legs);
        Assert.Equal([pos, C, D], sliced.Legs[0].Points);

        // Position right on an intermediate vertex omits the duplicate adjacent vertex.
        var atVertex = plan.SliceFrom(0, B, now);
        Assert.Equal([B, C, D], atVertex.Legs[0].Points);
    }

    [Fact]
    public void Slice_from_handles_actual_sog_and_planned_leg_speeds()
    {
        var plan = new PassagePlan(
        [
            Fixture.Leg([A, B], speed: 6),
            Fixture.Leg([B, C], speed: 8),
            Fixture.Leg([C, D], speed: null),
        ],
        Fixture.Departure);
        var mid = new GeoPosition(0, 0.025);
        var now = Fixture.Departure.AddMinutes(15);

        var withPositiveSog = plan.SliceFrom(0, mid, now, actualSog: Speed.FromKnots(10));
        Assert.Equal(Speed.FromKnots(10), withPositiveSog.Legs[0].Speed);
        Assert.Equal(Speed.FromKnots(8), withPositiveSog.Legs[1].Speed);
        Assert.Equal(Speed.FromKnots(10), withPositiveSog.Legs[2].Speed);

        var withZeroSog = plan.SliceFrom(0, mid, now, actualSog: Speed.Zero);
        Assert.Equal(Speed.FromKnots(6), withZeroSog.Legs[0].Speed);
        Assert.Equal(Speed.FromKnots(8), withZeroSog.Legs[1].Speed);
        Assert.Null(withZeroSog.Legs[2].Speed);

        var withNullSog = plan.SliceFrom(0, mid, now, actualSog: null);
        Assert.Equal(Speed.FromKnots(6), withNullSog.Legs[0].Speed);
        Assert.Equal(Speed.FromKnots(8), withNullSog.Legs[1].Speed);
        Assert.Null(withNullSog.Legs[2].Speed);
    }

    [Fact]
    public void Slice_from_applies_vessel_overrides_according_to_replace_existing()
    {
        var plan = new PassagePlan(
        [
            Fixture.Leg([A, B], draft: 10, speed: 6, squat: 0.5, required: null),
            Fixture.Leg([B, C], draft: null, speed: 6, squat: 0, required: 2),
        ],
        Fixture.Departure)
        {
            AirDraft = Length.FromMetres(20),
            RequiredAirGap = null,
            VesselLimits = new WeatherLimits { MaxWind = Speed.FromKnots(20) },
        };
        var mid = new GeoPosition(0, 0.025);
        var now = Fixture.Departure.AddMinutes(15);

        var fillOnly = plan.SliceFrom(
            0,
            mid,
            now,
            vesselOverrides: new PassageVesselOverrides
            {
                Draft = Depth.FromMetres(12),
                Squat = Depth.FromMetres(1.0),
                RequiredUkc = Depth.FromMetres(1.5),
                AirDraft = Length.FromMetres(25),
                RequiredAirGap = Length.FromMetres(3),
                WeatherLimits = new WeatherLimits
                {
                    MaxWind = Speed.FromKnots(30),
                    MaxWaveHeight = Length.FromMetres(4),
                },
                ReplaceExisting = false,
            });

        Assert.Equal(Depth.FromMetres(10), fillOnly.Legs[0].Draft);
        Assert.Equal(Depth.FromMetres(0.5), fillOnly.Legs[0].Squat);
        Assert.Equal(Depth.FromMetres(1.5), fillOnly.Legs[0].RequiredUkc);
        Assert.Equal(Depth.FromMetres(12), fillOnly.Legs[1].Draft);
        Assert.Equal(Depth.FromMetres(1.0), fillOnly.Legs[1].Squat);
        Assert.Equal(Depth.FromMetres(2), fillOnly.Legs[1].RequiredUkc);
        Assert.Equal(Length.FromMetres(20), fillOnly.AirDraft);
        Assert.Equal(Length.FromMetres(3), fillOnly.RequiredAirGap);
        Assert.NotNull(fillOnly.VesselLimits);
        Assert.Equal(Speed.FromKnots(20), fillOnly.VesselLimits.MaxWind);
        Assert.Equal(Length.FromMetres(4), fillOnly.VesselLimits.MaxWaveHeight);

        var replace = plan.SliceFrom(
            0,
            mid,
            now,
            vesselOverrides: new PassageVesselOverrides
            {
                Draft = Depth.FromMetres(12),
                Squat = Depth.FromMetres(1.0),
                RequiredUkc = null,
                AirDraft = Length.FromMetres(25),
                RequiredAirGap = Length.FromMetres(3),
                WeatherLimits = new WeatherLimits
                {
                    MaxWind = Speed.FromKnots(30),
                    MaxWaveHeight = null,
                },
                ReplaceExisting = true,
            });

        Assert.Equal(Depth.FromMetres(12), replace.Legs[0].Draft);
        Assert.Equal(Depth.FromMetres(1.0), replace.Legs[0].Squat);
        Assert.Null(replace.Legs[0].RequiredUkc);
        Assert.Equal(Depth.FromMetres(12), replace.Legs[1].Draft);
        Assert.Equal(Depth.FromMetres(1.0), replace.Legs[1].Squat);
        Assert.Equal(Depth.FromMetres(2), replace.Legs[1].RequiredUkc);
        Assert.Equal(Length.FromMetres(25), replace.AirDraft);
        Assert.Equal(Length.FromMetres(3), replace.RequiredAirGap);
        Assert.NotNull(replace.VesselLimits);
        Assert.Equal(Speed.FromKnots(30), replace.VesselLimits.MaxWind);
        Assert.Null(replace.VesselLimits.MaxWaveHeight);
    }

    [Fact]
    public void Slice_from_at_end_of_non_final_leg_skips_degenerate_remainder()
    {
        var plan = TwoLegs();
        var now = Fixture.Departure.AddMinutes(30);

        var sliced = plan.SliceFrom(0, B, now, actualSog: Speed.FromKnots(9));

        var onlyLeg = Assert.Single(sliced.Legs);
        Assert.Equal([B, C], onlyLeg.Points);
        Assert.Equal("Leg 2 → 3", onlyLeg.Name);
        Assert.Equal(Speed.FromKnots(9), onlyLeg.Speed);
    }

    [Fact]
    public void Slice_from_at_end_of_final_leg_keeps_two_point_leg()
    {
        var plan = TwoLegs();
        var now = Fixture.Departure.AddHours(1);

        var sliced = plan.SliceFrom(1, C, now);

        var onlyLeg = Assert.Single(sliced.Legs);
        Assert.Equal([C, C], onlyLeg.Points);
    }

    [Fact]
    public void Slice_from_validates_arguments()
    {
        var plan = TwoLegs();
        var empty = new PassagePlan([], Fixture.Departure);
        var now = Fixture.Departure;

        Assert.Throws<ArgumentOutOfRangeException>(() => plan.SliceFrom(-1, A, now));
        Assert.Throws<ArgumentOutOfRangeException>(() => plan.SliceFrom(2, A, now));
        Assert.Throws<ArgumentOutOfRangeException>(() => empty.SliceFrom(0, A, now));
        Assert.Throws<ArgumentOutOfRangeException>(() => plan.SliceFrom(0, new GeoPosition(double.NaN, 0), now));
        Assert.Throws<ArgumentOutOfRangeException>(() => plan.SliceFrom(0, new GeoPosition(95, 0), now));
        Assert.Throws<ArgumentOutOfRangeException>(() => plan.SliceFrom(0, new GeoPosition(0, double.PositiveInfinity), now));
        Assert.Throws<ArgumentOutOfRangeException>(() => plan.SliceFrom(0, A, now, actualSog: Speed.FromKnots(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => plan.SliceFrom(0, A, now, actualSog: Speed.FromMetresPerSecond(double.NaN)));
    }

    [Fact]
    public void Dynamic_check_kinds_skips_chart_check_while_running_dynamic_checks()
    {
        var land = FakeCharts.Area(RouteChartFeatureKind.Land, Harbour, "land.1", 0.02, 0.03);
        var charts = new CountingCharts(new FakeCharts([Harbour], [land]));
        var sources = new RouteCheckSources
        {
            Charts = charts,
            Areas = new FakeAreas([]),
            Warnings = new FakeWarnings([]),
            Depth = new FakeDepth((_, _) => FakeDepth.Bathymetry(20)),
            WaterLevel = FakeWater.Constant(0),
            Weather = FakeWeather.Uniform(10, 1, Fixture.Departure.AddHours(-1), 6),
        };
        var settings = new RouteCheckSettings
        {
            At = Fixture.Departure,
            WeatherLimits = new WeatherLimits { MaxWind = Speed.FromKnots(25) },
        };

        var dynamicEvaluator = new VoyageRiskEvaluator(sources);
        Assert.Equal(VoyageRiskCheckKinds.Dynamic, dynamicEvaluator.CheckKinds);

        var dynamicDelta = dynamicEvaluator.Evaluate(TwoLegs(), settings, cancellationToken: Token);

        Assert.Equal(0, charts.Calls);
        Assert.Null(dynamicDelta.CurrentReport.Chart);
        Assert.Equal(["areas", "warnings", "clearance", "weather"], dynamicDelta.CurrentReport.Checks.Select(c => c.Name));
        Assert.All(dynamicDelta.CurrentReport.Checks, c => Assert.Equal(RouteCheckState.Ran, c.State));

        var allEvaluator = new VoyageRiskEvaluator(sources, VoyageRiskCheckKinds.All);
        var allDelta = allEvaluator.Evaluate(TwoLegs(), settings, cancellationToken: Token);

        Assert.True(charts.Calls > 0);
        Assert.NotNull(allDelta.CurrentReport.Chart);
        Assert.Equal(["chart", "areas", "warnings", "clearance", "weather"], allDelta.CurrentReport.Checks.Select(c => c.Name));
        Assert.Contains(allDelta.Added, f => f.Code == RouteFindingCodes.CrossesLand);
    }

    [Fact]
    public void New_s124_warning_and_weather_hazard_appear_in_added_and_worsen_verdict()
    {
        var plan = TwoLegs();
        var settings = new RouteCheckSettings
        {
            At = Fixture.Departure,
            WeatherLimits = new WeatherLimits { MaxWind = Speed.FromKnots(25) },
        };
        var calmSources = new RouteCheckSources
        {
            Warnings = new FakeWarnings([]),
            Weather = FakeWeather.Uniform(12, 1, Fixture.Departure.AddHours(-1), 6),
        };

        var initial = new VoyageRiskEvaluator(calmSources)
            .EvaluateFromPosition(plan, 0, A, Fixture.Departure, settings, cancellationToken: Token);

        Assert.Null(initial.PreviousReport);
        Assert.Null(initial.PreviousVerdict);
        Assert.Equal(RouteCheckVerdictKind.Clear, initial.CurrentVerdict.Kind);
        Assert.False(initial.HasNewOrWorsenedRisks);
        Assert.False(initial.VerdictWorsened);

        var stormSources = new RouteCheckSources
        {
            Warnings = new FakeWarnings([Warning(1, 0.06, 0.08)]),
            Weather = FakeWeather.Uniform(32, 1, Fixture.Departure.AddHours(-1), 6),
        };

        var updated = new VoyageRiskEvaluator(stormSources)
            .EvaluateFromPosition(
                plan,
                0,
                new GeoPosition(0, 0.02),
                Fixture.Departure.AddMinutes(10),
                settings,
                previousReport: initial.CurrentReport,
                cancellationToken: Token);

        Assert.Same(initial.CurrentReport, updated.PreviousReport);
        Assert.NotNull(updated.PreviousVerdict);
        Assert.Equal(RouteCheckVerdictKind.Clear, updated.PreviousVerdict.Kind);
        Assert.Equal(RouteCheckVerdictKind.MustReview, updated.CurrentVerdict.Kind);
        Assert.True(updated.HasNewOrWorsenedRisks);
        Assert.True(updated.VerdictWorsened);
        Assert.Empty(updated.Resolved);
        Assert.Empty(updated.Worsened);
        Assert.Contains(updated.Added, f => f.Code == RouteFindingCodes.WarningOnRoute);
        Assert.Contains(updated.Added, f => f.Code == RouteFindingCodes.WindAboveLimit);
    }

    [Fact]
    public void Passed_and_withdrawn_warnings_resolve_while_unchanged_downstream_warning_is_stable_across_reslices()
    {
        var plan = TwoLegs();
        var settings = Fixture.Settings();
        var warning1 = Warning(1, 0.02, 0.03);
        var warning2 = Warning(2, 0.07, 0.08);
        var evaluator = new VoyageRiskEvaluator(new RouteCheckSources
        {
            Warnings = new FakeWarnings([warning1, warning2]),
        });

        // Initial run from start of leg 0: both warnings are ahead.
        var run1 = evaluator.EvaluateFromPosition(plan, 0, A, Fixture.Departure, settings, cancellationToken: Token);
        Assert.Equal(2, run1.Added.Count);
        Assert.Empty(run1.Resolved);
        Assert.False(run1.VerdictWorsened);

        // Advance past warning 1 on leg 0: warning 1 resolves, warning 2 stays matched despite shifted distance and ETA.
        var run2 = evaluator.EvaluateFromPosition(
            plan,
            0,
            new GeoPosition(0, 0.04),
            Fixture.Departure.AddMinutes(24),
            settings,
            previousReport: run1.CurrentReport,
            cancellationToken: Token);

        Assert.Empty(run2.Added);
        Assert.Empty(run2.Worsened);
        Assert.False(run2.HasNewOrWorsenedRisks);
        var resolved1 = Assert.Single(run2.Resolved);
        Assert.Equal(new RouteFindingFeature("124TEST", "part.1"), resolved1.Feature);
        var remaining = Assert.Single(run2.CurrentReport.Findings);
        Assert.Equal(new RouteFindingFeature("124TEST", "part.2"), remaining.Feature);
        Assert.Equal(1, remaining.LegIndex);

        // Advance onto leg 1 (warning 2's LegIndex shifts from 1 to 0): still matched cleanly without false churn.
        var run3 = evaluator.EvaluateFromPosition(
            plan,
            1,
            new GeoPosition(0, 0.06),
            Fixture.Departure.AddMinutes(36),
            settings,
            previousReport: run2.CurrentReport,
            cancellationToken: Token);

        Assert.Empty(run3.Added);
        Assert.Empty(run3.Worsened);
        Assert.Empty(run3.Resolved);
        Assert.False(run3.HasNewOrWorsenedRisks);
        Assert.Equal(0, Assert.Single(run3.CurrentReport.Findings).LegIndex);

        // Warning 2 disappears from the source: appears in Resolved.
        var clearedEvaluator = new VoyageRiskEvaluator(new RouteCheckSources { Warnings = new FakeWarnings([]) });
        var run4 = clearedEvaluator.EvaluateFromPosition(
            plan,
            1,
            new GeoPosition(0, 0.06),
            Fixture.Departure.AddMinutes(40),
            settings,
            previousReport: run3.CurrentReport,
            cancellationToken: Token);

        Assert.Empty(run4.Added);
        Assert.Empty(run4.Worsened);
        Assert.False(run4.HasNewOrWorsenedRisks);
        Assert.False(run4.VerdictWorsened);
        var resolved2 = Assert.Single(run4.Resolved);
        Assert.Equal(new RouteFindingFeature("124TEST", "part.2"), resolved2.Feature);
    }

    [Fact]
    public void Escalating_area_findings_appear_in_worsened_for_info_to_check_and_check_to_must_review()
    {
        var leg = Fixture.Leg([new GeoPosition(0, 0), new GeoPosition(0, 0.01)], speed: 6);
        var plan = new PassagePlan([leg], Fixture.Departure);
        var settings = Fixture.Settings();

        // Both areas lie 22 m north of the planned track (inside the default 50 m corridor):
        // CautionArea is Info in corridor -> Check when entered;
        // SeparationZone (TrafficSeparationZone) is Check in corridor -> MustReview when entered.
        var caution = Area(RouteAreaKind.CautionArea, RouteAreaKinds.CautionArea, "caution.1", 0.004, 0.006, 0.0002, 0.001);
        var separation = Area(RouteAreaKind.SeparationZone, RouteAreaKinds.TrafficSeparationZone, "sep.1", 0.004, 0.006, 0.0002, 0.001);
        var evaluator = new VoyageRiskEvaluator(new RouteCheckSources { Areas = new FakeAreas([caution, separation]) });

        var onTrack = evaluator.EvaluateFromPosition(plan, 0, new GeoPosition(0, 0), Fixture.Departure, settings, cancellationToken: Token);
        Assert.Equal(RouteCheckVerdictKind.Check, onTrack.CurrentVerdict.Kind);

        // Vessel drifts north so the remaining track cuts through both areas.
        var drifted = evaluator.EvaluateFromPosition(
            plan,
            0,
            new GeoPosition(0.0005, 0.003),
            Fixture.Departure.AddMinutes(3),
            settings,
            previousReport: onTrack.CurrentReport,
            cancellationToken: Token);

        Assert.Empty(drifted.Added);
        Assert.Empty(drifted.Resolved);
        Assert.True(drifted.HasNewOrWorsenedRisks);
        Assert.True(drifted.VerdictWorsened);
        Assert.NotNull(drifted.PreviousVerdict);
        Assert.Equal(RouteCheckVerdictKind.Check, drifted.PreviousVerdict.Kind);
        Assert.Equal(RouteCheckVerdictKind.MustReview, drifted.CurrentVerdict.Kind);
        Assert.Equal(2, drifted.Worsened.Count);

        var separationChange = Assert.Single(drifted.Worsened, c => c.Current.Code == RouteFindingCodes.TrafficArea);
        Assert.Equal(RouteFindingGroup.Check, separationChange.PreviousGroup);
        Assert.Equal(RouteFindingGroup.MustReview, separationChange.CurrentGroup);

        var cautionChange = Assert.Single(drifted.Worsened, c => c.Current.Code == RouteFindingCodes.CautionArea);
        Assert.Equal(RouteFindingGroup.Info, cautionChange.PreviousGroup);
        Assert.Equal(RouteFindingGroup.Check, cautionChange.CurrentGroup);
    }

    [Fact]
    public void Diff_matches_by_id_and_by_case_insensitive_title_when_feature_is_absent()
    {
        var plan = TwoLegs();
        var settings = Fixture.Settings();

        var run1Check = new FixedCheck(
            "custom",
            RouteCheckOutcome.Ran(
            [
                new RouteFinding("id.stable", RouteFindingCodes.WindAboveLimit, RouteFindingGroup.Info) { Title = "First title" },
                new RouteFinding("id.old", RouteFindingCodes.WavesAboveLimit, RouteFindingGroup.Check) { Title = "High Swell Ahead" },
            ]));

        var run2Check = new FixedCheck(
            "custom",
            RouteCheckOutcome.Ran(
            [
                new RouteFinding("id.stable", RouteFindingCodes.WindAboveLimit, RouteFindingGroup.Check) { Title = "Updated title" },
                new RouteFinding("id.new", RouteFindingCodes.WavesAboveLimit, RouteFindingGroup.MustReview) { Title = "high swell ahead" },
            ]));

        var report1 = new VoyageRiskEvaluator(RouteCheckSources.Empty, VoyageRiskCheckKinds.None, additionalChecks: [run1Check])
            .Evaluate(plan, settings, cancellationToken: Token)
            .CurrentReport;

        var delta = new VoyageRiskEvaluator(RouteCheckSources.Empty, VoyageRiskCheckKinds.None, additionalChecks: [run2Check])
            .Evaluate(plan, settings, previousReport: report1, cancellationToken: Token);

        Assert.Empty(delta.Added);
        Assert.Empty(delta.Resolved);
        Assert.True(delta.HasNewOrWorsenedRisks);
        Assert.True(delta.VerdictWorsened);
        Assert.Equal(2, delta.Worsened.Count);

        var idMatched = Assert.Single(delta.Worsened, w => w.Current.Id == "id.stable");
        Assert.Equal(RouteFindingGroup.Info, idMatched.PreviousGroup);
        Assert.Equal(RouteFindingGroup.Check, idMatched.CurrentGroup);

        var titleMatched = Assert.Single(delta.Worsened, w => w.Current.Id == "id.new");
        Assert.Equal("id.old", titleMatched.Previous.Id);
        Assert.Equal(RouteFindingGroup.Check, titleMatched.PreviousGroup);
        Assert.Equal(RouteFindingGroup.MustReview, titleMatched.CurrentGroup);
    }

    private sealed class FixedCheck(string name, RouteCheckOutcome outcome) : IRouteCheck
    {
        public string Name => name;

        public RouteCheckOutcome Run(RouteCheckContext context, CancellationToken cancellationToken) => outcome;
    }
}
