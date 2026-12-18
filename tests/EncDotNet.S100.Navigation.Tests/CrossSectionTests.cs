using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation.Tests;

/// <summary>
/// The depth cross section (#2125) on a synthetic line along the equator,
/// about 222 m long from A at 0° to B at 0,002° E, so a point's distance from
/// A is its longitude times <see cref="MetresPerDegree"/>.
/// </summary>
public class CrossSectionTests
{
    private const double MetresPerDegree = 111_319.49;

    private static readonly GeoPosition A = new(0, 0);

    private static readonly GeoPosition B = new(0, 0.002);

    private static readonly DateTimeOffset Time = Fixture.Departure;

    private static double X(double longitude) => longitude * MetresPerDegree;

    private static GeoPosition At(double metres, double north = 0) => new(north / MetresPerDegree, metres / MetresPerDegree);

    private static CrossSection Build(
        Func<double, ChartedDepth?> depthAtMetres,
        IWaterLevelSource? water = null,
        IRouteChartSource? charts = null,
        double? gridSpacing = null,
        GeoPosition? b = null) =>
        CrossSection.Build(
            A,
            b ?? B,
            new RouteCheckSources
            {
                Depth = new FakeDepth((_, lon) => depthAtMetres(X(lon)), gridSpacing),
                WaterLevel = water ?? FakeWater.Constant(0),
                Charts = charts,
            },
            TestContext.Current.CancellationToken);

    private static Depth Metres(double value) => Depth.FromMetres(value);

    // A V-shaped channel: 12 m at its middle (111 m from A), shoaling 0,05 m per metre.
    private static ChartedDepth Channel(double x) => FakeDepth.Bathymetry(12 - (Math.Abs(x - 111) * 0.05));

    [Fact]
    public void A_samples_depth_and_water_level_equal_the_clearance_checks_for_the_same_point_and_time()
    {
        // Depth and water level both vary along the line, and the level with time.
        Func<double, double, ChartedDepth?> depth = (_, lon) => FakeDepth.Bathymetry(10 + (lon * 1000));
        var water = new FakeWater((_, lon) =>
        [
            new FakeSeries(
                Time.UtcDateTime.AddHours(-12),
                Time.UtcDateTime.AddHours(12),
                t => (lon * 100) + ((t - Time.UtcDateTime).TotalHours * 0.3)),
        ]);
        var leg = Fixture.Leg(draft: 5, speed: 6, required: 1);
        var clearance = Checks.Clearance(new FakeDepth(depth), water, Fixture.Plan(leg), Fixture.Settings()).Detail!.Clearance;

        foreach (var expected in new[] { clearance.Samples[3], clearance.Samples[^2] })
        {
            var section = CrossSection.Build(
                expected.Position,
                new GeoPosition(0.001, expected.Position.Longitude),
                new RouteCheckSources { Depth = new FakeDepth(depth), WaterLevel = water },
                TestContext.Current.CancellationToken);
            var point = section.Evaluate(expected.Time, Metres(5)).Points[0];

            Assert.Equal(expected.Depth, section.Samples[0].Depth);
            Assert.Equal(expected.WaterLevel.Status, point.WaterLevel.Status);
            Assert.Equal(expected.WaterLevel.HeightMeters!.Value, point.WaterLevelHeight!.Value.TotalMetres, 9);
            Assert.Equal(expected.Depth!.DepthMeters + expected.WaterLevel.HeightMeters!.Value, point.Depth!.Value.TotalMetres, 9);
        }
    }

    [Fact]
    public void Samples_run_evenly_from_A_to_B_at_the_default_spacing()
    {
        var section = Build(Channel);

        Assert.Equal(A, section.Samples[0].Position);
        Assert.Equal(B, section.Samples[^1].Position);
        Assert.Equal(section.Length.TotalMetres, section.Samples[^1].Distance.TotalMetres, 6);
        Assert.True(section.SampleSpacing <= CrossSection.DefaultSampleSpacing);
        Assert.True(section.SampleSpacing.TotalMetres > 4.5);
        Assert.False(section.IsSpacingLimited);
        Assert.Equal(90, section.Bearing.TotalDegrees, 6);
    }

    [Fact]
    public void Samples_follow_the_finest_S102_cell_size()
    {
        var section = Build(Channel, gridSpacing: 2);

        Assert.True(section.SampleSpacing.TotalMetres is <= 2 and > 1.9);
    }

    [Fact]
    public void A_long_line_is_limited_to_the_maximum_samples_and_says_so()
    {
        var section = Build(_ => FakeDepth.Bathymetry(20), b: new GeoPosition(0, 0.2));

        Assert.Equal(CrossSection.MaxSamples, section.Samples.Count);
        Assert.True(section.IsSpacingLimited);
        Assert.True(section.SampleSpacing > CrossSection.DefaultSampleSpacing);
    }

    [Fact]
    public void Evaluating_reads_no_dataset()
    {
        var depth = new FakeDepth((_, lon) => Channel(X(lon)));
        var water = FakeWater.Constant(0.5);
        var section = CrossSection.Build(A, B, new RouteCheckSources { Depth = depth, WaterLevel = water }, TestContext.Current.CancellationToken);
        var (depthCalls, waterCalls) = (depth.Calls, water.Calls);

        section.Evaluate(Time, Metres(10));
        section.EvaluateOver(Time, Time.AddHours(2), TimeSpan.FromMinutes(30), Metres(10), TestContext.Current.CancellationToken);

        Assert.Equal(depthCalls, depth.Calls);
        Assert.Equal(waterCalls, water.Calls);
    }

    [Fact]
    public void The_width_runs_from_the_first_deep_enough_sample_to_the_last_rounded_down()
    {
        var evaluation = Build(Channel).Evaluate(Time, Metres(10));

        // 12 − 0,05·|x − 111| ≥ 10 for |x − 111| ≤ 40, so at most 80 m.
        var stretch = Assert.Single(evaluation.Stretches);
        Assert.Equal(evaluation.NavigableWidth, stretch.Width);
        Assert.True(stretch.Width.TotalMetres is <= 80 and >= 70);
        Assert.Equal(Math.Floor(stretch.Width.TotalMetres), stretch.Width.TotalMetres);
        Assert.Equal(CrossSectionLimit.TooShallow, stretch.StartLimit);
        Assert.Equal(CrossSectionLimit.TooShallow, stretch.EndLimit);
        Assert.False(stretch.IsAtLeast);
        Assert.Equal(Metres(10), evaluation.NeededDepth);
        Assert.True(evaluation.HasSurface);
    }

    [Fact]
    public void A_water_level_below_chart_datum_narrows_the_width()
    {
        var atDatum = Build(Channel, FakeWater.Constant(0)).Evaluate(Time, Metres(10)).NavigableWidth!.Value;
        var low = Build(Channel, FakeWater.Constant(-1)).Evaluate(Time, Metres(10));

        // At −1 m the channel is deep enough for |x − 111| ≤ 20: at most 40 m.
        Assert.True(low.NavigableWidth!.Value.TotalMetres is <= 40 and >= 30);
        Assert.True(low.NavigableWidth < atDatum);
        Assert.All(low.Points, p => Assert.Equal(-1, p.WaterLevelHeight!.Value.TotalMetres, 9));
    }

    [Fact]
    public void A_refused_datum_leaves_the_needed_depth_and_measures_at_chart_datum()
    {
        var atDatum = Build(Channel, FakeWater.Constant(0)).Evaluate(Time, Metres(10));
        var refused = Build(Channel, FakeWater.Constant(2, datum: Fixture.Mllw)).Evaluate(Time, Metres(10));

        Assert.Equal(Metres(10), refused.NeededDepth);
        Assert.Equal(atDatum.NavigableWidth, refused.NavigableWidth);
        Assert.False(refused.HasSurface);
        Assert.Equal([WaterLevelStatus.DatumMismatch], refused.WaterLevelReasons);
        Assert.All(refused.Points, p => Assert.Null(p.WaterLevelHeight));
    }

    [Fact]
    public void No_water_level_leaves_the_needed_depth_and_measures_at_chart_datum()
    {
        var atDatum = Build(Channel, FakeWater.Constant(0)).Evaluate(Time, Metres(10));
        var none = Build(Channel, new FakeWater((_, _) => [])).Evaluate(Time, Metres(10));

        Assert.Equal(Metres(10), none.NeededDepth);
        Assert.Equal(atDatum.NavigableWidth, none.NavigableWidth);
        Assert.False(none.HasSurface);
        Assert.False(none.IsOutsideWaterLevelTime);
        Assert.Equal([WaterLevelStatus.NoCoverage], none.WaterLevelReasons);
    }

    [Fact]
    public void A_part_without_a_charted_depth_leaves_the_datum_confirmed()
    {
        var evaluation = Build(x => x is > 100 and < 130 ? null : FakeDepth.Bathymetry(15)).Evaluate(Time, Metres(10));

        Assert.NotEmpty(evaluation.Gaps);
        Assert.False(evaluation.IsDatumUnconfirmed);
    }

    [Fact]
    public void An_undeclared_datum_is_applied_and_flagged()
    {
        var evaluation = Build(Channel, FakeWater.Constant(1, datum: null)).Evaluate(Time, Metres(10));

        Assert.True(evaluation.HasSurface);
        Assert.True(evaluation.IsDatumUnconfirmed);
        Assert.Empty(evaluation.WaterLevelReasons);
    }

    [Fact]
    public void A_time_outside_the_series_gives_no_surface_and_no_width()
    {
        var section = Build(Channel, FakeWater.Constant(1));

        var evaluation = section.Evaluate(Time.AddDays(2), Metres(10));

        Assert.True(evaluation.IsOutsideWaterLevelTime);
        Assert.False(evaluation.HasSurface);
        Assert.Null(evaluation.NavigableWidth);
        Assert.Null(evaluation.NavigableWidthLessUncertainty);
        Assert.Empty(evaluation.Stretches);
        Assert.Equal(CrossSectionGapReason.OutsideWaterLevelTime, Assert.Single(evaluation.Gaps).Reason);
        Assert.Equal([WaterLevelStatus.AfterEnd], evaluation.WaterLevelReasons);
        Assert.Equal((Time.UtcDateTime.AddHours(-12), Time.UtcDateTime.AddHours(12)), section.WaterLevelTimeRange());
    }

    [Fact]
    public void Two_stretches_either_side_of_a_shallow_bar_are_not_added()
    {
        var evaluation = Build(x => FakeDepth.Bathymetry(x is > 100 and < 130 ? 5 : 15)).Evaluate(Time, Metres(10));

        Assert.Equal(2, evaluation.Stretches.Count);
        Assert.Equal(evaluation.Stretches.Max(s => s.Width), evaluation.NavigableWidth);
        Assert.True(evaluation.NavigableWidth < evaluation.Stretches[0].Width + evaluation.Stretches[1].Width);
        Assert.Equal(CrossSectionLimit.TooShallow, evaluation.Stretches[0].EndLimit);
        Assert.Equal(CrossSectionLimit.LineEnd, evaluation.Stretches[0].StartLimit);
        Assert.True(evaluation.Stretches[0].IsAtLeast);
    }

    [Fact]
    public void No_stretch_is_carried_across_a_gap_in_the_depths()
    {
        var evaluation = Build(x => x is > 100 and < 130 ? null : FakeDepth.Bathymetry(15)).Evaluate(Time, Metres(10));

        Assert.Equal(2, evaluation.Stretches.Count);
        Assert.Equal(CrossSectionLimit.Gap, evaluation.Stretches[0].EndLimit);
        Assert.Equal(CrossSectionLimit.Gap, evaluation.Stretches[1].StartLimit);
        Assert.All(evaluation.Stretches, s => Assert.True(s.IsAtLeast));
        var gap = Assert.Single(evaluation.Gaps);
        Assert.Equal(CrossSectionGapReason.NoChartedDepth, gap.Reason);
        Assert.True(gap.Start.TotalMetres is > 100 and < 106);
    }

    [Fact]
    public void A_nearby_sounding_is_a_gap()
    {
        var sounding = new ChartedDepth(20, ChartedDepthKind.Sounding, null, Fixture.Lat, "101TEST", "7", SoundingDistanceMeters: 120);
        var evaluation = Build(x => x is > 100 and < 130 ? sounding : FakeDepth.Bathymetry(15)).Evaluate(Time, Metres(10));

        Assert.Equal(2, evaluation.Stretches.Count);
        Assert.Equal(CrossSectionGapReason.SoundingOnly, Assert.Single(evaluation.Gaps).Reason);
    }

    [Fact]
    public void S101_depth_areas_are_steps_at_their_minimum_and_read_at_least()
    {
        var shallow = FakeDepth.DepthArea(8) with { DepthRangeMaximumMeters = 10 };
        var deep = FakeDepth.DepthArea(14) with { DepthRangeMaximumMeters = 20 };
        var section = Build(x => x < 111 ? shallow : deep);
        var evaluation = section.Evaluate(Time, Metres(10));

        // Every sample is one area's minimum: nothing in between.
        Assert.All(section.Samples, s => Assert.Contains(s.Depth!.DepthMeters, new[] { 8.0, 14.0 }));
        Assert.All(evaluation.Points, p => Assert.Contains(p.Depth!.Value.TotalMetres, new[] { 8.0, 14.0 }));
        var stretch = Assert.Single(evaluation.Stretches);
        Assert.True(stretch.FromDepthAreas);
        Assert.True(stretch.IsAtLeast);
        Assert.Equal(Metres(14), stretch.ShallowestDepth);
    }

    [Fact]
    public void A_shallow_danger_near_the_line_splits_the_stretch()
    {
        var evaluation = WithDanger(depth: 3, north: 20).Evaluate(Time, Metres(10));

        Assert.Equal(2, evaluation.Stretches.Count);
        Assert.Equal(CrossSectionLimit.Danger, evaluation.Stretches[0].EndLimit);
        Assert.Equal(CrossSectionDangerJudgement.TooShallow, Assert.Single(evaluation.Dangers).Judgement);
        var gap = Assert.Single(evaluation.Gaps);
        Assert.Equal(CrossSectionGapReason.Danger, gap.Reason);
        Assert.Equal(0, gap.DangerIndex);
    }

    [Fact]
    public void A_danger_of_unknown_depth_always_splits_the_stretch()
    {
        var section = WithDanger(depth: null, north: 10);
        var evaluation = section.Evaluate(Time, Metres(1));

        Assert.Equal(2, evaluation.Stretches.Count);
        Assert.Equal(CrossSectionDangerJudgement.UnknownDepth, evaluation.Dangers[0].Judgement);
        Assert.Null(section.Dangers[0].ChartedDepth);
    }

    [Fact]
    public void A_dangers_depth_includes_the_water_level()
    {
        // 9 m charted + 2 m water level clears a 10 m need.
        var evaluation = WithDanger(depth: 9, north: 0, water: FakeWater.Constant(2)).Evaluate(Time, Metres(10));

        Assert.Single(evaluation.Stretches);
        Assert.Equal(CrossSectionDangerJudgement.DeepEnough, evaluation.Dangers[0].Judgement);
        Assert.Equal(11, evaluation.Dangers[0].Depth!.Value.TotalMetres, 9);
    }

    [Fact]
    public void A_danger_beyond_the_reach_is_left_out()
    {
        var section = WithDanger(depth: 3, north: 70);

        Assert.Empty(section.Dangers);
        Assert.Single(section.Evaluate(Time, Metres(10)).Stretches);
    }

    [Fact]
    public void A_danger_on_a_coarser_cell_than_the_finest_covering_is_left_out()
    {
        var fine = new FakeCell("101FINE", 10_000);
        var coarse = new FakeCell("101COARSE", 50_000);
        var danger = Danger(coarse, depth: 3, At(111, 10));
        var section = Build(_ => FakeDepth.Bathymetry(15), charts: new FakeCharts([fine, coarse], [danger]));

        Assert.Empty(section.Dangers);
    }

    [Fact]
    public void A_danger_is_placed_at_its_foot_on_the_line()
    {
        var danger = WithDanger(depth: 3, north: 20).Dangers[0];

        Assert.Equal(111, danger.Distance.TotalMetres, 0);
        Assert.Equal(20, danger.Offset.TotalMetres, 0);
        Assert.Equal(Metres(3), danger.ChartedDepth);
    }

    [Fact]
    public void An_area_danger_the_line_crosses_blocks_the_samples_inside_it()
    {
        var cell = new FakeCell("101TEST", 10_000);
        var ring = FakeCharts.Ring(west: 140 / MetresPerDegree, east: 160 / MetresPerDegree, south: -0.0005, north: 0.0005);
        var obstruction = new RouteChartFeature(RouteChartFeatureKind.Danger, cell, "9", "Obstruction", [new SurfacePart(ring, [])], []) { DepthMeters = 2 };
        var section = Build(_ => FakeDepth.Bathymetry(15), charts: new FakeCharts([cell], [obstruction]));
        var evaluation = section.Evaluate(Time, Metres(10));

        var found = Assert.Single(section.Dangers);
        Assert.Equal(0, found.Offset.TotalMetres, 6);
        Assert.True(found.StartDistance.TotalMetres is > 135 and <= 141);
        Assert.True(found.EndDistance.TotalMetres is >= 159 and < 165);
        Assert.Equal(2, evaluation.Stretches.Count);
    }

    [Fact]
    public void A_sample_without_a_depth_on_charted_land_is_land()
    {
        var cell = new FakeCell("101TEST", 10_000);
        var ring = FakeCharts.Ring(west: -10 / MetresPerDegree, east: 50 / MetresPerDegree, south: -0.0005, north: 0.0005);
        var land = new RouteChartFeature(RouteChartFeatureKind.Land, cell, "5", "LandArea", [new SurfacePart(ring, [])], []);
        var section = Build(
            x => x is > 30 and < 180 ? FakeDepth.Bathymetry(15) : null,
            charts: new FakeCharts([cell], [land]));

        Assert.True(section.Samples[0].IsLand);
        // Land with a depth (a drying height) keeps its depth, and water without one isn't land.
        Assert.All(section.Samples, s => Assert.Equal(s.Distance.TotalMetres <= 30, s.IsLand));
        Assert.Null(section.Samples[^1].Depth);
        Assert.False(section.Samples[^1].IsLand);
    }

    [Fact]
    public void Land_on_a_coarser_cell_than_the_finest_covering_is_left_out()
    {
        var fine = new FakeCell("101FINE", 10_000);
        var coarse = new FakeCell("101COARSE", 50_000);
        var ring = FakeCharts.Ring(west: -10 / MetresPerDegree, east: 50 / MetresPerDegree, south: -0.0005, north: 0.0005);
        var land = new RouteChartFeature(RouteChartFeatureKind.Land, coarse, "5", "LandArea", [new SurfacePart(ring, [])], []);
        var section = Build(_ => null, charts: new FakeCharts([fine, coarse], [land]));

        Assert.DoesNotContain(section.Samples, s => s.IsLand);
    }

    [Fact]
    public void The_width_less_uncertainty_takes_off_the_S102_uncertainty()
    {
        // Bathymetry carries ±0,3 m, so the channel narrows by 2·0,3/0,05 = 12 m.
        var evaluation = Build(Channel).Evaluate(Time, Metres(10));

        Assert.True(evaluation.NavigableWidthLessUncertainty < evaluation.NavigableWidth);
        Assert.True(evaluation.NavigableWidthLessUncertainty!.Value.TotalMetres is <= 68 and >= 58);
    }

    [Fact]
    public void No_stretch_gives_a_zero_width_and_the_shortfall()
    {
        var evaluation = Build(Channel).Evaluate(Time, Metres(13));

        Assert.Equal(Length.Zero, evaluation.NavigableWidth);
        Assert.Empty(evaluation.Stretches);
        // The deepest sample is within half a spacing of the 12 m middle.
        Assert.InRange(evaluation.Shortfall!.Value.TotalMetres, 1, 1.13);
    }

    [Fact]
    public void A_predicted_water_level_is_flagged()
    {
        var prediction = new PredictedSeries(Time.UtcDateTime.AddHours(-12), Time.UtcDateTime.AddHours(12), 0.5);
        var evaluation = Build(Channel, new FakeWater((_, _) => [prediction])).Evaluate(Time, Metres(10));

        Assert.True(evaluation.IsPredicted);
        Assert.Equal(prediction.Source, Assert.Single(evaluation.WaterLevelSources));
    }

    [Fact]
    public void Evaluating_over_a_period_gives_one_evaluation_per_step()
    {
        var water = new FakeWater((_, _) =>
        [
            new FakeSeries(Time.UtcDateTime.AddHours(-12), Time.UtcDateTime.AddHours(12), t => (t - Time.UtcDateTime).TotalHours * -0.5),
        ]);
        var evaluations = Build(Channel, water).EvaluateOver(Time, Time.AddHours(2), TimeSpan.FromHours(1), Metres(10), TestContext.Current.CancellationToken);

        Assert.Equal(3, evaluations.Count);
        Assert.Equal(Time.AddHours(2), evaluations[2].Time);

        // The tide falls, so the width does too.
        Assert.True(evaluations[0].NavigableWidth > evaluations[1].NavigableWidth);
        Assert.True(evaluations[1].NavigableWidth > evaluations[2].NavigableWidth);
    }

    [Fact]
    public void The_same_point_twice_is_refused()
    {
        Assert.Throws<ArgumentException>(() => CrossSection.Build(A, A, RouteCheckSources.Empty, TestContext.Current.CancellationToken));
    }

    private static CrossSection WithDanger(double? depth, double north, IWaterLevelSource? water = null)
    {
        var cell = new FakeCell("101TEST", 10_000);
        return Build(_ => FakeDepth.Bathymetry(15), water, new FakeCharts([cell], [Danger(cell, depth, At(111, north))]));
    }

    private static RouteChartFeature Danger(RouteChartCell cell, double? depth, GeoPosition position) =>
        new(RouteChartFeatureKind.Danger, cell, "1", "Wreck", [], []) { Points = [position], DepthMeters = depth };

    private sealed class PredictedSeries(DateTime start, DateTime end, double height) : IWaterLevelSeries
    {
        public WaterLevelSourceInfo Source { get; } = new(WaterLevelSourceInfo.PredictionDatasetId, WaterLevelSourceKind.Prediction, Fixture.Lat, "9447130", 800);

        public DateTime Start => start;

        public DateTime End => end;

        public WaterLevelReading? ValueAt(DateTime utc) => new WaterLevelReading(height, utc);

        public IReadOnlyList<DateTime> StepsWithin(DateTime start, DateTime end) => [];
    }
}
