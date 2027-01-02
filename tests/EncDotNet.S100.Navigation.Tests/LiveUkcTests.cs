using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation.Tests;

public sealed class LiveUkcTests
{
    private static readonly double EastMetersPerDeg = Wgs84Geodesy.MetresPerDegree(0).East;
    private static readonly double NorthMetersPerDeg = Wgs84Geodesy.MetresPerDegree(0).North;

    private static readonly DateTimeOffset T0 = Fixture.Departure;
    private static readonly GeoPosition Origin = new(0, 0);
    private static readonly FakeCell Harbour = new("101HARBOUR", 22_000);
    private static readonly FakeCell Overview = new("101OVERVIEW", 180_000);

    private static LiveUkcVessel Vessel(
        string id = "ownship",
        GeoPosition? position = null,
        DateTimeOffset? reportedAt = null,
        double? draft = 10.0,
        double? heading = 90.0,
        double? cog = null,
        double? sogKnots = null,
        double turnRateDegPerMin = 0,
        double bowOffset = 0,
        double beam = 20,
        double length = 150,
        double squat = 0,
        SquatEstimate? squatEstimate = null,
        double? requiredUkc = null,
        double? safetyContour = null) => new()
        {
            Id = id,
            Position = position ?? Origin,
            ReportedAt = reportedAt ?? T0,
            Draft = draft is { } d ? Depth.FromMetres(d) : null,
            Heading = heading is { } h ? Angle.FromDegrees(h) : null,
            CourseOverGround = cog is { } c ? Angle.FromDegrees(c) : null,
            SpeedOverGround = sogKnots is { } s ? Speed.FromKnots(s) : null,
            TurnRateDegreesPerMinute = turnRateDegPerMin,
            BowOffset = Length.FromMetres(bowOffset),
            Beam = Length.FromMetres(beam),
            Length = Length.FromMetres(length),
            Squat = Depth.FromMetres(squat),
            SquatEstimate = squatEstimate,
            RequiredUkc = requiredUkc is { } r ? Depth.FromMetres(r) : null,
            SafetyContour = safetyContour is { } sc ? Depth.FromMetres(sc) : null,
        };

    // ── Missing draught & no chart data ──────────────────────────────

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    [InlineData(-2.0)]
    public void Missing_or_non_positive_draft_is_skipped(double? draft)
    {
        var evaluator = new ChartLookAheadEvaluator(new FakeDepth((_, _) => FakeDepth.Bathymetry(12)));

        var assessment = evaluator.Evaluate(Vessel(draft: draft), T0, TestContext.Current.CancellationToken);

        Assert.Null(assessment);
    }

    [Fact]
    public void Missing_chart_depth_reports_no_chart_data_without_false_findings()
    {
        var evaluator = new ChartLookAheadEvaluator(new FakeDepth((_, _) => null));

        var assessment = evaluator.Evaluate(Vessel(draft: 10), T0, TestContext.Current.CancellationToken);

        Assert.NotNull(assessment);
        Assert.Equal(LiveUkcBasis.NoChartData, assessment.UnderHull.Basis);
        Assert.Null(assessment.UnderHull.WaterDepth);
        Assert.Null(assessment.UnderHull.Clearance);
        Assert.Null(assessment.UnderHull.Band);
        Assert.Empty(assessment.Findings);
        Assert.Null(assessment.WorstSeverity);
    }

    // ── S-102/S-101 priority & S-104 vertical datum honesty ──────────

    [Fact]
    public void Matching_water_level_datum_adjusts_depth_and_marks_adjusted()
    {
        var depth = new FakeDepth((_, _) => FakeDepth.Bathymetry(10.5, Fixture.Lat));
        var water = FakeWater.Constant(1.5, Fixture.Lat);
        var evaluator = new ChartLookAheadEvaluator(depth, water);

        var assessment = evaluator.Evaluate(Vessel(draft: 10.0), T0, TestContext.Current.CancellationToken);

        Assert.NotNull(assessment);
        Assert.Equal(LiveUkcBasis.Adjusted, assessment.UnderHull.Basis);
        Assert.Equal(DatumAgreement.Same, assessment.UnderHull.DatumAgreement);
        Assert.Equal(12.0, assessment.UnderHull.WaterDepth!.Value.TotalMetres, 6);
        Assert.Equal(2.0, assessment.UnderHull.Clearance!.Value.TotalMetres, 6);
        Assert.Equal(ClearanceBand.Meets, assessment.UnderHull.Band);
        Assert.Empty(assessment.Findings);
    }

    [Fact]
    public void Negative_water_level_reduces_clearance_and_triggers_breach()
    {
        var depth = new FakeDepth((_, _) => FakeDepth.Bathymetry(12.0, Fixture.Lat));
        var water = FakeWater.Constant(-1.5, Fixture.Lat);
        var evaluator = new ChartLookAheadEvaluator(depth, water);

        var assessment = evaluator.Evaluate(Vessel(draft: 10.0), T0, TestContext.Current.CancellationToken);

        Assert.NotNull(assessment);
        Assert.Equal(LiveUkcBasis.Adjusted, assessment.UnderHull.Basis);
        Assert.Equal(10.5, assessment.UnderHull.WaterDepth!.Value.TotalMetres, 6);
        Assert.Equal(0.5, assessment.UnderHull.Clearance!.Value.TotalMetres, 6);
        Assert.Equal(ClearanceBand.Below, assessment.UnderHull.Band);
        var finding = Assert.Single(assessment.Findings);
        Assert.Equal(LiveUkcFindingKind.UnderHullUkcBreach, finding.Kind);
        Assert.Equal(LiveUkcSeverity.Critical, finding.Severity);
    }

    [Fact]
    public void Mismatched_water_level_datum_is_not_applied_and_never_hides_a_shoal()
    {
        // Charted 10.5 m on LAT with +3.0 m water level on MLLW: must NOT add the +3.0 m!
        var depth = new FakeDepth((_, _) => FakeDepth.Bathymetry(10.5, Fixture.Lat));
        var water = FakeWater.Constant(3.0, Fixture.Mllw);
        var evaluator = new ChartLookAheadEvaluator(depth, water, options: new LiveUkcOptions
        {
            ApplyUndeclaredWaterLevelDatum = true,
        });

        var assessment = evaluator.Evaluate(Vessel(draft: 10.0), T0, TestContext.Current.CancellationToken);

        Assert.NotNull(assessment);
        Assert.Equal(LiveUkcBasis.DatumUnverified, assessment.UnderHull.Basis);
        Assert.Equal(DatumAgreement.Different, assessment.UnderHull.DatumAgreement);
        Assert.Equal(10.5, assessment.UnderHull.WaterDepth!.Value.TotalMetres, 6);
        Assert.Equal(0.5, assessment.UnderHull.Clearance!.Value.TotalMetres, 6);
        Assert.Equal(ClearanceBand.Below, assessment.UnderHull.Band);
        var finding = Assert.Single(assessment.Findings);
        Assert.Equal(LiveUkcFindingKind.UnderHullUkcBreach, finding.Kind);
        Assert.Equal(LiveUkcBasis.DatumUnverified, finding.Basis);
    }

    [Fact]
    public void Undeclared_water_level_datum_requires_explicit_opt_in()
    {
        var depth = new FakeDepth((_, _) => FakeDepth.DepthArea(10.5, datum: null));
        var water = FakeWater.Constant(2.0, Fixture.Lat);

        var strict = new ChartLookAheadEvaluator(depth, water).Evaluate(Vessel(draft: 10.0), T0, TestContext.Current.CancellationToken);
        var optedIn = new ChartLookAheadEvaluator(depth, water, options: new LiveUkcOptions
        {
            ApplyUndeclaredWaterLevelDatum = true,
        }).Evaluate(Vessel(draft: 10.0), T0, TestContext.Current.CancellationToken);

        Assert.NotNull(strict);
        Assert.Equal(LiveUkcBasis.DatumUnverified, strict.UnderHull.Basis);
        Assert.Equal(DatumAgreement.Unknown, strict.UnderHull.DatumAgreement);
        Assert.Equal(10.5, strict.UnderHull.WaterDepth!.Value.TotalMetres, 6);
        Assert.Single(strict.Findings, f => f.Kind == LiveUkcFindingKind.UnderHullUkcBreach);

        Assert.NotNull(optedIn);
        Assert.Equal(LiveUkcBasis.Adjusted, optedIn.UnderHull.Basis);
        Assert.Equal(12.5, optedIn.UnderHull.WaterDepth!.Value.TotalMetres, 6);
        Assert.Empty(optedIn.Findings);
    }

    [Fact]
    public void Absent_water_level_evaluates_on_charted_depth_only()
    {
        var depth = new FakeDepth((_, _) => FakeDepth.DepthArea(11.2, Fixture.Lat));
        var evaluator = new ChartLookAheadEvaluator(depth, waterLevel: null);

        var assessment = evaluator.Evaluate(Vessel(draft: 10.0), T0, TestContext.Current.CancellationToken);

        Assert.NotNull(assessment);
        Assert.Equal(LiveUkcBasis.ChartedOnly, assessment.UnderHull.Basis);
        Assert.Equal(11.2, assessment.UnderHull.WaterDepth!.Value.TotalMetres, 6);
        Assert.Equal(1.2, assessment.UnderHull.Clearance!.Value.TotalMetres, 6);
        Assert.Equal(ClearanceBand.Tight, assessment.UnderHull.Band);
        var finding = Assert.Single(assessment.Findings);
        Assert.Equal(LiveUkcFindingKind.UnderHullUkcTight, finding.Kind);
        Assert.Equal(LiveUkcSeverity.Warning, finding.Severity);
    }

    // ── Required UKC & Squat rules ───────────────────────────────────

    [Fact]
    public void Effective_required_ukc_uses_max_of_fixed_and_draft_percent_unless_overridden()
    {
        var depth = new FakeDepth((_, _) => FakeDepth.Bathymetry(25.0));
        var evaluator = new ChartLookAheadEvaluator(depth, options: new LiveUkcOptions
        {
            RequiredUkc = Depth.FromMetres(1.0),
            RequiredUkcDraftPercent = 0.10,
        });

        // 6 m draft -> 10% is 0.6 m, floor 1.0 m wins.
        var shallowVessel = evaluator.Evaluate(Vessel(draft: 6.0), T0, TestContext.Current.CancellationToken)!;
        Assert.Equal(1.0, shallowVessel.EffectiveRequiredUkc.TotalMetres, 6);

        // 15 m draft -> 10% is 1.5 m > 1.0 m, percentage wins.
        var deepVessel = evaluator.Evaluate(Vessel(draft: 15.0), T0, TestContext.Current.CancellationToken)!;
        Assert.Equal(1.5, deepVessel.EffectiveRequiredUkc.TotalMetres, 6);

        // Explicit vessel override takes precedence even when below default.
        var overridden = evaluator.Evaluate(Vessel(draft: 15.0, requiredUkc: 0.75), T0, TestContext.Current.CancellationToken)!;
        Assert.Equal(0.75, overridden.EffectiveRequiredUkc.TotalMetres, 6);
    }

    [Fact]
    public void Squat_precedence_prefers_vessel_estimate_then_fixed_squat_then_default_estimate()
    {
        var depth = new FakeDepth((_, _) => FakeDepth.Bathymetry(15.0));
        var defaultEst = new SquatEstimate(0.7, SquatWaterway.OpenWater); // at 10 kn -> 0.70 m
        var vesselEst = new SquatEstimate(0.8, SquatWaterway.Confined);   // at 10 kn -> 1.60 m
        var evaluator = new ChartLookAheadEvaluator(depth, options: new LiveUkcOptions
        {
            DefaultSquatEstimate = defaultEst,
        });

        // 1. Per-vessel SquatEstimate wins over both fixed squat and default estimate.
        var withVesselEst = evaluator.Evaluate(Vessel(draft: 10.0, sogKnots: 10.0, squat: 0.3, squatEstimate: vesselEst), T0, TestContext.Current.CancellationToken)!;
        Assert.Equal(SquatSource.Estimated, withVesselEst.AppliedSquat.Source);
        Assert.Equal(1.6, withVesselEst.AppliedSquat.Value.TotalMetres, 6);
        Assert.Equal(3.4, withVesselEst.UnderHull.Clearance!.Value.TotalMetres, 6);

        // 2. Positive per-vessel fixed squat wins over DefaultSquatEstimate.
        var withFixed = evaluator.Evaluate(Vessel(draft: 10.0, sogKnots: 10.0, squat: 0.4), T0, TestContext.Current.CancellationToken)!;
        Assert.Equal(SquatSource.Fixed, withFixed.AppliedSquat.Source);
        Assert.Equal(0.4, withFixed.AppliedSquat.Value.TotalMetres, 6);

        // 3. DefaultSquatEstimate applies when vessel has neither fixed squat nor own estimate.
        var withDefault = evaluator.Evaluate(Vessel(draft: 10.0, sogKnots: 10.0), T0, TestContext.Current.CancellationToken)!;
        Assert.Equal(SquatSource.Estimated, withDefault.AppliedSquat.Source);
        Assert.Equal(0.7, withDefault.AppliedSquat.Value.TotalMetres, 6);
    }

    // ── Stationary vs moving corridor & turning arc ──────────────────

    [Fact]
    public void Stationary_vessel_has_no_corridor_and_skips_look_ahead()
    {
        var depth = new FakeDepth((_, lon) => lon > 0.0005 ? FakeDepth.Bathymetry(5.0) : FakeDepth.Bathymetry(20.0));
        var evaluator = new ChartLookAheadEvaluator(depth);

        var assessment = evaluator.Evaluate(Vessel(draft: 10.0, sogKnots: 0.2, heading: 90), T0, TestContext.Current.CancellationToken)!;

        Assert.Null(assessment.Corridor);
        Assert.Null(assessment.MinimumCorridorClearance);
        Assert.Null(assessment.WorstCorridorSample);
        Assert.Empty(assessment.Findings);
    }

    [Fact]
    public void Look_ahead_depth_breach_distinguishes_critical_within_two_minutes_from_warning_beyond()
    {
        // Speed = 5 m/s (~9.72 kn): 5 min look-ahead = 1500 m.
        // Shoal at 1000 m -> TTR = 200 s (> 120 s -> Warning).
        // Shoal at 300 m -> TTR = 60 s (<= 120 s -> Critical).
        var speedKnots = Speed.FromMetresPerSecond(5.0).TotalKnots;

        var farShoal = new FakeDepth((_, lon) => lon * EastMetersPerDeg >= 980 ? FakeDepth.Bathymetry(10.5) : FakeDepth.Bathymetry(20.0));
        var nearShoal = new FakeDepth((_, lon) => lon * EastMetersPerDeg >= 280 ? FakeDepth.Bathymetry(10.5) : FakeDepth.Bathymetry(20.0));

        var evaluatorFar = new ChartLookAheadEvaluator(farShoal);
        var assessmentFar = evaluatorFar.Evaluate(Vessel(draft: 10.0, sogKnots: speedKnots, cog: 90), T0, TestContext.Current.CancellationToken)!;

        Assert.NotNull(assessmentFar.Corridor);
        Assert.NotEmpty(assessmentFar.Findings);
        var farFinding = assessmentFar.Findings[0];
        Assert.Equal(LiveUkcFindingKind.LookAheadUkcBreach, farFinding.Kind);
        Assert.Equal(LiveUkcSeverity.Warning, farFinding.Severity);
        Assert.True(farFinding.TimeToReach > TimeSpan.FromMinutes(2));

        var evaluatorNear = new ChartLookAheadEvaluator(nearShoal);
        var assessmentNear = evaluatorNear.Evaluate(Vessel(draft: 10.0, sogKnots: speedKnots, cog: 90), T0, TestContext.Current.CancellationToken)!;

        Assert.NotEmpty(assessmentNear.Findings);
        var nearFinding = assessmentNear.Findings[0];
        Assert.Equal(LiveUkcFindingKind.LookAheadUkcBreach, nearFinding.Kind);
        Assert.Equal(LiveUkcSeverity.Critical, nearFinding.Severity);
        Assert.True(nearFinding.TimeToReach <= TimeSpan.FromMinutes(2));
        Assert.NotNull(assessmentNear.MinimumCorridorClearance);
        Assert.Equal(0.5, assessmentNear.MinimumCorridorClearance!.Value.TotalMetres, 6);
    }

    [Fact]
    public void Look_ahead_tight_clearance_raises_caution()
    {
        var depth = new FakeDepth((_, lon) => lon * EastMetersPerDeg >= 100 ? FakeDepth.Bathymetry(11.2) : FakeDepth.Bathymetry(20.0));
        var evaluator = new ChartLookAheadEvaluator(depth);

        var assessment = evaluator.Evaluate(Vessel(draft: 10.0, sogKnots: 6.0, cog: 90), T0, TestContext.Current.CancellationToken)!;

        Assert.NotEmpty(assessment.Findings);
        Assert.All(assessment.Findings, f =>
        {
            Assert.Equal(LiveUkcFindingKind.LookAheadUkcTight, f.Kind);
            Assert.Equal(LiveUkcSeverity.Caution, f.Severity);
        });
        Assert.Equal(LiveUkcSeverity.Caution, assessment.WorstSeverity);
    }

    [Fact]
    public void Turning_corridor_detects_hazard_on_curved_arc_and_ignores_straight_ahead()
    {
        // Heading North (0°), turning to starboard at 30°/min at 10 m/s (~19.4 kn):
        // omega = 0.5 deg/s = pi/360 rad/s, R = v / omega ≈ 1146 m.
        // At 90° turn (s ≈ 1800 m): position is ~1146 m North, ~1146 m East.
        // At 45° turn (s ≈ 900 m): forward ≈ 810 m North, starboard ≈ 336 m East.
        var speedKnots = Speed.FromMetresPerSecond(10.0).TotalKnots;
        var straightAheadWreck = new RouteChartFeature(
            RouteChartFeatureKind.Danger, Harbour, "w-straight", "Wreck", [], [])
        {
            Points = [new GeoPosition(900 / NorthMetersPerDeg, 0)],
            DepthMeters = 5.0,
        };
        var onArcWreck = new RouteChartFeature(
            RouteChartFeatureKind.Danger, Harbour, "w-arc", "Wreck", [], [])
        {
            Points = [new GeoPosition(810 / NorthMetersPerDeg, 336 / EastMetersPerDeg)],
            DepthMeters = 5.0,
        };

        var evaluator = new ChartLookAheadEvaluator(
            depth: null,
            charts: new FakeCharts([Harbour], [straightAheadWreck, onArcWreck]));

        var assessment = evaluator.Evaluate(
            Vessel(draft: 10.0, heading: 0, cog: 0, sogKnots: speedKnots, turnRateDegPerMin: 30.0),
            T0,
            TestContext.Current.CancellationToken)!;

        Assert.NotNull(assessment.Corridor?.TurnRadius);
        var finding = Assert.Single(assessment.Findings);
        Assert.Equal(LiveUkcFindingKind.LookAheadHazard, finding.Kind);
        Assert.Equal(LiveUkcSeverity.Critical, finding.Severity);
        Assert.Equal("w-arc", finding.FeatureId);
    }

    // ── Wording (#2253) ──────────────────────────────────────────────

    [Theory]
    [InlineData("breach under", "Under-hull UKC breach: 0.5 m (req 1.0 m)")]
    [InlineData("tight under", "Under-hull UKC tight: 1.2 m (req 1.0 m)")]
    [InlineData("breach ahead", "Look-ahead UKC 0.5 m (req 1.0 m) at ")]
    [InlineData("tight ahead", "Tight look-ahead UKC 1.2 m (req 1.0 m) at ")]
    [InlineData("breach over", "Look-ahead UKC -2.5 m (req 1.0 m) over ")]
    [InlineData("contour", "Safety contour (12.0 m) ahead: 7.5 m at ")]
    [InlineData("land", "Land ahead at 2")]
    [InlineData("coastline", "Coastline ahead at 2")]
    [InlineData("drying", "Drying ground ahead at 2")]
    [InlineData("hazard", "Wreck (8.0 m) ahead at ")]
    [InlineData("awash", "Wreck (drying/awash) ahead at ")]
    [InlineData("unknown", "Wreck (unknown depth) ahead at ")]
    public void A_finding_s_summary_is_the_same_English_in_every_language(string name, string expected)
    {
        FakeDepth Shoal(double metres, double from) =>
            new((_, lon) => FakeDepth.Bathymetry(lon * EastMetersPerDeg >= from ? metres : 20));
        RouteChartFeature Area(RouteChartFeatureKind kind, double? depth = null) =>
            FakeCharts.Area(kind, Harbour, "a", 200 / EastMetersPerDeg, 350 / EastMetersPerDeg) with { DepthMeters = depth };
        var coast = new RouteChartFeature(RouteChartFeatureKind.Coastline, Harbour, "c", "Coastline", [],
            [[new GeoPosition(-0.001, 250 / EastMetersPerDeg), new GeoPosition(0.001, 250 / EastMetersPerDeg)]]);
        RouteChartFeature Wreck(double? depth, int? effect) => new(RouteChartFeatureKind.Danger, Harbour, "w", "Wreck", [], [])
        {
            Points = [new GeoPosition(0, 200 / EastMetersPerDeg)],
            DepthMeters = depth,
            WaterLevelEffect = effect,
        };
        ChartLookAheadEvaluator Chart(RouteChartFeature feature) => new(depth: null, charts: new FakeCharts([Harbour], [feature]));
        var evaluator = name switch
        {
            "breach under" => new ChartLookAheadEvaluator(Shoal(10.5, -1000)),
            "tight under" => new ChartLookAheadEvaluator(Shoal(11.2, -1000)),
            "breach ahead" => new ChartLookAheadEvaluator(Shoal(10.5, 100)),
            "tight ahead" => new ChartLookAheadEvaluator(Shoal(11.2, 100)),
            "breach over" or "contour" => Chart(Area(RouteChartFeatureKind.DepthArea, 7.5)),
            "land" => Chart(Area(RouteChartFeatureKind.Land)),
            "coastline" => Chart(coast),
            "drying" => Chart(Area(RouteChartFeatureKind.DryingArea)),
            "hazard" => Chart(Wreck(8, null)),
            "awash" => Chart(Wreck(null, 5)),
            _ => Chart(Wreck(null, 3)),
        };
        var (culture, language) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            var findings = evaluator.Evaluate(
                Vessel(draft: 10, sogKnots: 6, cog: 90, requiredUkc: 1, safetyContour: 12), T0, TestContext.Current.CancellationToken)!.Findings;

            Assert.Contains(findings, f => f.Summary!.StartsWith(expected, StringComparison.Ordinal));
            Assert.All(findings, f => Assert.Equal(f.Summary, f.LocalizableSummary?.ToString()));
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, language);
        }
    }

    // ── Chart feature detection & scale ranking ──────────────────────

    [Theory]
    [InlineData(RouteChartFeatureKind.Land, "LandArea")]
    [InlineData(RouteChartFeatureKind.DryingArea, "DepthArea")]
    public void Land_and_drying_areas_in_corridor_raise_critical_look_ahead_land(RouteChartFeatureKind kind, string featureType)
    {
        var area = new RouteChartFeature(
            kind,
            Harbour,
            "f1",
            featureType,
            [new SurfacePart(FakeCharts.Ring(200 / EastMetersPerDeg, 300 / EastMetersPerDeg, -0.001, 0.001), [])],
            []);
        var evaluator = new ChartLookAheadEvaluator(depth: null, charts: new FakeCharts([Harbour], [area]));

        var assessment = evaluator.Evaluate(Vessel(draft: 8.0, sogKnots: 6.0, cog: 90), T0, TestContext.Current.CancellationToken)!;

        var finding = Assert.Single(assessment.Findings);
        Assert.Equal(LiveUkcFindingKind.LookAheadLand, finding.Kind);
        Assert.Equal(LiveUkcSeverity.Critical, finding.Severity);
        Assert.InRange(finding.DistanceAlong!.Value.TotalMetres, 195, 205);
    }

    [Fact]
    public void Coastline_curve_crossing_corridor_raises_critical_look_ahead_land()
    {
        var coast = new RouteChartFeature(
            RouteChartFeatureKind.Coastline,
            Harbour,
            "c1",
            "Coastline",
            [],
            [[new GeoPosition(-0.001, 250 / EastMetersPerDeg), new GeoPosition(0.001, 250 / EastMetersPerDeg)]]);
        var evaluator = new ChartLookAheadEvaluator(depth: null, charts: new FakeCharts([Harbour], [coast]));

        var assessment = evaluator.Evaluate(Vessel(draft: 8.0, sogKnots: 6.0, cog: 90), T0, TestContext.Current.CancellationToken)!;

        var finding = Assert.Single(assessment.Findings);
        Assert.Equal(LiveUkcFindingKind.LookAheadLand, finding.Kind);
        Assert.Equal(LiveUkcSeverity.Critical, finding.Severity);
        Assert.InRange(finding.DistanceAlong!.Value.TotalMetres, 245, 255);
    }

    [Fact]
    public void Depth_area_triggers_safety_contour_and_ukc_breach_when_appropriate()
    {
        // Draft 8 m, required UKC 1.0 m -> keel+UKC = 9.0 m; safety contour = 12.0 m.
        // DepthArea at 10.5 m: below safety contour (Warning), above keel+UKC (no breach).
        var bandArea = FakeCharts.Area(RouteChartFeatureKind.DepthArea, Harbour, "d1", 200 / EastMetersPerDeg, 350 / EastMetersPerDeg) with
        {
            DepthMeters = 10.5,
        };
        var evaluator = new ChartLookAheadEvaluator(depth: null, charts: new FakeCharts([Harbour], [bandArea]));

        var assessment = evaluator.Evaluate(Vessel(draft: 8.0, sogKnots: 6.0, cog: 90, safetyContour: 12.0), T0, TestContext.Current.CancellationToken)!;

        var finding = Assert.Single(assessment.Findings);
        Assert.Equal(LiveUkcFindingKind.LookAheadSafetyContour, finding.Kind);
        Assert.Equal(LiveUkcSeverity.Warning, finding.Severity);

        // Now shallower than keel+UKC (7.5 m): fires both UKC breach (Critical, ~65 s) and SafetyContour (Warning).
        var shoalArea = bandArea with { DepthMeters = 7.5 };
        var evaluatorShoal = new ChartLookAheadEvaluator(depth: null, charts: new FakeCharts([Harbour], [shoalArea]));
        var shoalAssessment = evaluatorShoal.Evaluate(Vessel(draft: 8.0, sogKnots: 6.0, cog: 90, safetyContour: 12.0), T0, TestContext.Current.CancellationToken)!;

        Assert.Contains(shoalAssessment.Findings, f => f.Kind == LiveUkcFindingKind.LookAheadUkcBreach && f.Severity == LiveUkcSeverity.Critical);
        Assert.Contains(shoalAssessment.Findings, f => f.Kind == LiveUkcFindingKind.LookAheadSafetyContour && f.Severity == LiveUkcSeverity.Warning);
        Assert.Equal(LiveUkcSeverity.Critical, shoalAssessment.WorstSeverity);
    }

    [Fact]
    public void S102_bathymetry_supersedes_coarse_S101_depth_area_for_look_ahead_ukc()
    {
        // S-102 says 18 m everywhere, S-101 DepthArea says 6 m. No UKC breach should fire.
        var shoalArea = FakeCharts.Area(RouteChartFeatureKind.DepthArea, Harbour, "d1", 150 / EastMetersPerDeg, 350 / EastMetersPerDeg) with
        {
            DepthMeters = 6.0,
        };
        var s102 = new FakeDepth((_, _) => FakeDepth.Bathymetry(18.0));
        var evaluator = new ChartLookAheadEvaluator(s102, charts: new FakeCharts([Harbour], [shoalArea]));

        var assessment = evaluator.Evaluate(Vessel(draft: 10.0, sogKnots: 6.0, cog: 90), T0, TestContext.Current.CancellationToken)!;

        Assert.DoesNotContain(assessment.Findings, f => f.Kind == LiveUkcFindingKind.LookAheadUkcBreach);
    }

    [Theory]
    [InlineData("Wreck", 8.0, null, LiveUkcSeverity.Critical)]            // shallower than draft (10 m) -> Critical
    [InlineData("UnderwaterAwashRock", null, 5, LiveUkcSeverity.Critical)] // awash -> Critical
    [InlineData("Obstruction", 10.5, 3, LiveUkcSeverity.Warning)]         // within required UKC (11 m) -> Warning
    [InlineData("Wreck", null, 3, LiveUkcSeverity.Warning)]               // unknown depth -> Warning
    [InlineData("Obstruction", 15.0, 3, null)]                            // deep enough -> ignored
    public void Charted_dangers_are_classified_by_depth_and_water_level_effect(
        string featureType,
        double? depthMeters,
        int? waterLevelEffect,
        LiveUkcSeverity? expectedSeverity)
    {
        var danger = new RouteChartFeature(
            RouteChartFeatureKind.Danger, Harbour, "haz1", featureType, [], [])
        {
            Points = [new GeoPosition(0, 200 / EastMetersPerDeg)],
            DepthMeters = depthMeters,
            WaterLevelEffect = waterLevelEffect,
        };
        var evaluator = new ChartLookAheadEvaluator(depth: null, charts: new FakeCharts([Harbour], [danger]));

        var assessment = evaluator.Evaluate(Vessel(draft: 10.0, sogKnots: 6.0, cog: 90), T0, TestContext.Current.CancellationToken)!;

        if (expectedSeverity is null)
        {
            Assert.Empty(assessment.Findings);
        }
        else
        {
            var finding = Assert.Single(assessment.Findings);
            Assert.Equal(LiveUkcFindingKind.LookAheadHazard, finding.Kind);
            Assert.Equal(expectedSeverity.Value, finding.Severity);
            Assert.Equal(featureType, finding.FeatureType);
        }
    }

    [Fact]
    public void Coarse_cell_land_is_suppressed_where_finer_cell_covers_water()
    {
        var coarseLand = FakeCharts.Area(RouteChartFeatureKind.Land, Overview, "coarse-land", 150 / EastMetersPerDeg, 350 / EastMetersPerDeg);
        var evaluator = new ChartLookAheadEvaluator(depth: null, charts: new FakeCharts([Overview, Harbour], [coarseLand]));

        var assessment = evaluator.Evaluate(Vessel(draft: 8.0, sogKnots: 6.0, cog: 90), T0, TestContext.Current.CancellationToken)!;

        Assert.Empty(assessment.Findings);
    }

    [Fact]
    public void Nearby_findings_of_same_kind_merge_and_findings_sort_worst_first()
    {
        // Two wrecks 20 m apart (< 50 m MergeDistance) plus one further wreck 200 m away.
        var w1 = new RouteChartFeature(RouteChartFeatureKind.Danger, Harbour, "w1", "Wreck", [], [])
        {
            Points = [new GeoPosition(0, 200 / EastMetersPerDeg)],
            DepthMeters = 5.0,
        };
        var w2 = new RouteChartFeature(RouteChartFeatureKind.Danger, Harbour, "w2", "Wreck", [], [])
        {
            Points = [new GeoPosition(0, 220 / EastMetersPerDeg)],
            DepthMeters = 6.0,
        };
        var w3 = new RouteChartFeature(RouteChartFeatureKind.Danger, Harbour, "w3", "Wreck", [], [])
        {
            Points = [new GeoPosition(0, 400 / EastMetersPerDeg)],
            DepthMeters = 10.5, // Warning
        };

        var evaluator = new ChartLookAheadEvaluator(depth: null, charts: new FakeCharts([Harbour], [w3, w2, w1]));
        var assessment = evaluator.Evaluate(Vessel(draft: 10.0, sogKnots: 6.0, cog: 90), T0, TestContext.Current.CancellationToken)!;

        Assert.Equal(2, assessment.Findings.Count);
        Assert.Equal("w1", assessment.Findings[0].FeatureId);
        Assert.Equal(LiveUkcSeverity.Critical, assessment.Findings[0].Severity);
        Assert.Equal("w3", assessment.Findings[1].FeatureId);
        Assert.Equal(LiveUkcSeverity.Warning, assessment.Findings[1].Severity);
    }

    // ── LiveUkcMonitor: caching, hysteresis, gap reset, pruning ──────

    [Fact]
    public void Monitor_caches_evaluations_until_movement_course_speed_refresh_or_source_changes()
    {
        var depth = new FakeDepth((_, _) => FakeDepth.Bathymetry(20.0));
        var options = new LiveUkcOptions
        {
            MovementThreshold = Length.FromMetres(25),
            CourseChangeThreshold = Angle.FromDegrees(5),
            SpeedChangeThreshold = Speed.FromKnots(0.5),
            WaterLevelRefreshInterval = TimeSpan.FromSeconds(60),
        };
        var monitor = new LiveUkcMonitor(depth, options: options);

        // Initial evaluation samples depth.
        monitor.Update(T0, [Vessel(position: Origin, reportedAt: T0, sogKnots: 6.0, cog: 90)], TestContext.Current.CancellationToken);
        var callsAfterFirst = depth.Calls;
        Assert.True(callsAfterFirst > 0);

        // Small move (10 m <= 25 m), small course/speed delta, within 60 s -> cache hit (0 new calls!).
        var smallMove = new GeoPosition(0, 10 / EastMetersPerDeg);
        monitor.Update(
            T0.AddSeconds(10),
            [Vessel(position: smallMove, reportedAt: T0.AddSeconds(10), sogKnots: 6.2, cog: 92)],
            TestContext.Current.CancellationToken);
        Assert.Equal(callsAfterFirst, depth.Calls);

        // Move > 25 m -> cache miss!
        var bigMove = new GeoPosition(0, 40 / EastMetersPerDeg);
        monitor.Update(
            T0.AddSeconds(20),
            [Vessel(position: bigMove, reportedAt: T0.AddSeconds(20), sogKnots: 6.2, cog: 92)],
            TestContext.Current.CancellationToken);
        var callsAfterMove = depth.Calls;
        Assert.True(callsAfterMove > callsAfterFirst);

        // Course change > 5° -> cache miss!
        monitor.Update(
            T0.AddSeconds(25),
            [Vessel(position: bigMove, reportedAt: T0.AddSeconds(25), sogKnots: 6.2, cog: 100)],
            TestContext.Current.CancellationToken);
        var callsAfterCourse = depth.Calls;
        Assert.True(callsAfterCourse > callsAfterMove);

        // Speed change > 0.5 kn -> cache miss!
        monitor.Update(
            T0.AddSeconds(30),
            [Vessel(position: bigMove, reportedAt: T0.AddSeconds(30), sogKnots: 7.0, cog: 100)],
            TestContext.Current.CancellationToken);
        var callsAfterSpeed = depth.Calls;
        Assert.True(callsAfterSpeed > callsAfterCourse);

        // WaterLevelRefreshInterval elapsed (60 s since last cache at +30 s -> +90 s) -> cache miss!
        monitor.Update(
            T0.AddSeconds(90),
            [Vessel(position: bigMove, reportedAt: T0.AddSeconds(90), sogKnots: 7.0, cog: 100)],
            TestContext.Current.CancellationToken);
        var callsAfterRefresh = depth.Calls;
        Assert.True(callsAfterRefresh > callsAfterSpeed);

        // Replacing Sources invalidates cache immediately!
        monitor.Sources = new RouteCheckSources { Depth = depth };
        monitor.Update(
            T0.AddSeconds(95),
            [Vessel(position: bigMove, reportedAt: T0.AddSeconds(95), sogKnots: 7.0, cog: 100)],
            TestContext.Current.CancellationToken);
        Assert.True(depth.Calls > callsAfterRefresh);
    }

    [Fact]
    public void Monitor_applies_dwell_to_raise_and_dwell_to_clear_while_exposing_live_assessments()
    {
        var shallow = true;
        var depth = new FakeDepth((_, _) => FakeDepth.Bathymetry(shallow ? 10.2 : 20.0));
        var options = new LiveUkcOptions
        {
            DwellToRaise = TimeSpan.FromSeconds(15),
            DwellToClear = TimeSpan.FromSeconds(15),
            MaximumGap = TimeSpan.FromSeconds(60),
            WaterLevelRefreshInterval = TimeSpan.Zero,
        };
        var monitor = new LiveUkcMonitor(depth, options: options);
        var changedCount = 0;
        monitor.Changed += (_, _) =>
        {
            // Verify Changed fires outside lock (re-entrant read does not deadlock).
            _ = monitor.CurrentAlerts.Count;
            changedCount++;
        };

        // t=0s: live assessment immediately shows breach, but CurrentAlerts is empty (dwell not elapsed).
        var a0 = monitor.Update(T0, [Vessel(reportedAt: T0, draft: 10.0)], TestContext.Current.CancellationToken);
        Assert.Single(Assert.Single(a0).Findings, f => f.Kind == LiveUkcFindingKind.UnderHullUkcBreach);
        Assert.Empty(monitor.CurrentAlerts);
        Assert.Equal(0, changedCount);

        // t=10s: still below 15 s DwellToRaise.
        monitor.Update(T0.AddSeconds(10), [Vessel(reportedAt: T0.AddSeconds(10), draft: 10.0)], TestContext.Current.CancellationToken);
        Assert.Empty(monitor.CurrentAlerts);

        // t=15s: DwellToRaise met -> alert raised!
        monitor.Update(T0.AddSeconds(15), [Vessel(reportedAt: T0.AddSeconds(15), draft: 10.0)], TestContext.Current.CancellationToken);
        var alert = Assert.Single(monitor.CurrentAlerts);
        Assert.Equal(new LiveUkcAlertKey("ownship", LiveUkcFindingKind.UnderHullUkcBreach), alert.AlertKey);
        Assert.Equal(LiveUkcSeverity.Critical, alert.Severity);
        Assert.Equal(T0, alert.EnteredAt);
        Assert.Equal(T0.AddSeconds(15), alert.RaisedAt);
        Assert.Equal(1, changedCount);

        // Brief clear at t=20s (only 0 s clear) -> stays active.
        shallow = false;
        monitor.Update(T0.AddSeconds(20), [Vessel(reportedAt: T0.AddSeconds(20), draft: 10.0)], TestContext.Current.CancellationToken);
        Assert.Single(monitor.CurrentAlerts);

        // Still clear at t=30s (10 s < 15 s DwellToClear) -> stays active.
        monitor.Update(T0.AddSeconds(30), [Vessel(reportedAt: T0.AddSeconds(30), draft: 10.0)], TestContext.Current.CancellationToken);
        Assert.Single(monitor.CurrentAlerts);

        // Clear at t=35s (15 s >= DwellToClear) -> clears!
        monitor.Update(T0.AddSeconds(35), [Vessel(reportedAt: T0.AddSeconds(35), draft: 10.0)], TestContext.Current.CancellationToken);
        Assert.Empty(monitor.CurrentAlerts);
        Assert.Equal(2, changedCount);
    }

    [Fact]
    public void Monitor_advances_dwell_even_when_spatial_evaluation_is_cached()
    {
        var depth = new FakeDepth((_, _) => FakeDepth.Bathymetry(10.2));
        var options = new LiveUkcOptions
        {
            DwellToRaise = TimeSpan.FromSeconds(15),
            WaterLevelRefreshInterval = TimeSpan.FromSeconds(60),
        };
        var monitor = new LiveUkcMonitor(depth, options: options);

        monitor.Update(T0, [Vessel(reportedAt: T0, draft: 10.0)], TestContext.Current.CancellationToken);
        var callsAfterFirst = depth.Calls;
        Assert.Empty(monitor.CurrentAlerts);

        // Stationary vessel reports again 15 s later: cache hits (0 new depth calls), yet dwell raises alert!
        monitor.Update(T0.AddSeconds(15), [Vessel(reportedAt: T0.AddSeconds(15), draft: 10.0)], TestContext.Current.CancellationToken);
        Assert.Equal(callsAfterFirst, depth.Calls);
        Assert.Single(monitor.CurrentAlerts, a => a.Kind == LiveUkcFindingKind.UnderHullUkcBreach);
    }

    [Fact]
    public void Monitor_resets_pending_dwell_across_maximum_gap()
    {
        var depth = new FakeDepth((_, _) => FakeDepth.Bathymetry(10.2));
        var options = new LiveUkcOptions
        {
            DwellToRaise = TimeSpan.FromSeconds(15),
            MaximumGap = TimeSpan.FromSeconds(60),
        };
        var monitor = new LiveUkcMonitor(depth, options: options);

        monitor.Update(T0, [Vessel(reportedAt: T0, draft: 10.0)], TestContext.Current.CancellationToken);
        Assert.Empty(monitor.CurrentAlerts);

        // Gap of 90 s (> 60 s MaximumGap) must reset pending dwell instead of immediately raising.
        var afterGap = T0.AddSeconds(90);
        monitor.Update(afterGap, [Vessel(reportedAt: afterGap, draft: 10.0)], TestContext.Current.CancellationToken);
        Assert.Empty(monitor.CurrentAlerts);

        // 15 s after the post-gap report -> now raises.
        monitor.Update(afterGap.AddSeconds(15), [Vessel(reportedAt: afterGap.AddSeconds(15), draft: 10.0)], TestContext.Current.CancellationToken);
        var alert = Assert.Single(monitor.CurrentAlerts);
        Assert.Equal(afterGap, alert.EnteredAt);
    }

    [Fact]
    public void Monitor_prunes_silent_vessels_after_remember_for_and_supports_acknowledge_and_clear()
    {
        var depth = new FakeDepth((_, _) => FakeDepth.Bathymetry(10.2));
        var options = new LiveUkcOptions
        {
            DwellToRaise = TimeSpan.Zero,
            RememberFor = TimeSpan.FromMinutes(2),
        };
        var monitor = new LiveUkcMonitor(depth, options: options);

        monitor.Update(T0, [Vessel("v1", reportedAt: T0, draft: 10.0), Vessel("v2", reportedAt: T0, draft: 10.0)], TestContext.Current.CancellationToken);
        Assert.Equal(2, monitor.CurrentAlerts.Count);
        Assert.Equal(2, monitor.Assessments.Count);

        // Acknowledge v1.
        Assert.True(monitor.Acknowledge("v1", LiveUkcFindingKind.UnderHullUkcBreach, T0.AddSeconds(5)));
        Assert.False(monitor.Acknowledge("v1", LiveUkcFindingKind.UnderHullUkcBreach, T0.AddSeconds(6)));
        Assert.True(monitor.CurrentAlerts.Single(a => a.VesselId == "v1").IsAcknowledged);

        // At +3 min (> 2 min RememberFor), update with only v1 -> v2 is pruned.
        monitor.Update(T0.AddMinutes(3), [Vessel("v1", reportedAt: T0.AddMinutes(3), draft: 10.0)], TestContext.Current.CancellationToken);
        Assert.Single(monitor.CurrentAlerts, a => a.VesselId == "v1");
        Assert.Single(monitor.Assessments, a => a.VesselId == "v1");
        Assert.Null(monitor.GetAssessment("v2"));

        // Clear removes everything.
        monitor.Clear();
        Assert.Empty(monitor.CurrentAlerts);
        Assert.Empty(monitor.Assessments);
    }
}
