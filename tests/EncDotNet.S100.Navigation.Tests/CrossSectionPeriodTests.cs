using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation.Tests;

/// <summary>
/// The cross section over a day (#2127): its water level, high and low water,
/// navigable width, and when it's as wide as needed. The line runs across a
/// V-shaped channel, 12 m deep in its middle and shoaling 0.05 m per metre,
/// so each metre of water adds 40 m of width.
/// </summary>
public class CrossSectionPeriodTests
{
    private static readonly DateTimeOffset Day = new(2024, 6, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(10);
    private static readonly Depth Needed = Depth.FromMetres(12);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Twice-daily tide: 2 m high water at 03:00 and 15:00, 0 m low water at 09:00 and 21:00.</summary>
    private static double Tide(DateTime t) => 1 + Math.Cos((t - Day.UtcDateTime.AddHours(3)).TotalHours / 12 * 2 * Math.PI);

    private static CrossSection Build(params IWaterLevelSeries[] series) => CrossSection.Build(
        new GeoPosition(0, 0),
        new GeoPosition(0, 0.002),
        new RouteCheckSources
        {
            Depth = new FakeDepth((_, lon) => FakeDepth.Bathymetry(12 - (Math.Abs((lon * 111_319.49) - 111) * 0.05)), 2),
            WaterLevel = new FakeWater((_, _) => series),
        },
        Token);

    private static FakeSeries Series(Func<DateTime, double?> level, double fromHours = -48, double toHours = 72, string id = "104TEST") =>
        new(Day.UtcDateTime.AddHours(fromHours), Day.UtcDateTime.AddHours(toHours), level, id: id);

    private static CrossSectionPeriod OverDay(CrossSection section) => section.EvaluatePeriod(Day, Day.AddDays(1), Step, Needed, Token);

    [Fact]
    public void Each_step_is_the_evaluation_at_that_time()
    {
        var section = Build(Series(t => Tide(t)));
        var period = OverDay(section);

        Assert.Equal(145, period.Steps.Count);
        Assert.Equal(Day, period.Steps[0].Time);
        Assert.Equal(Day.AddDays(1), period.Steps[^1].Time);
        Assert.All(period.Steps, s =>
        {
            var evaluation = section.Evaluate(s.Time, Needed);
            Assert.Equal(evaluation.NavigableWidth, s.NavigableWidth);
            Assert.Equal(Tide(s.Time.UtcDateTime), s.WaterLevel!.Value.TotalMetres, 9);
        });
        Assert.Equal(12, section.DeepestSample!.Depth!.DepthMeters, 1);
    }

    [Fact]
    public void A_station_every_sample_has_its_own_series_for_is_read_once_a_step()
    {
        // As CatalogWaterLevelSource gives them: one object per sample, each with its own distance.
        var reads = 0;
        var section = CrossSection.Build(
            new GeoPosition(0, 0),
            new GeoPosition(0, 0.002),
            new RouteCheckSources
            {
                Depth = new FakeDepth((_, _) => FakeDepth.Bathymetry(12), 2),
                WaterLevel = new FakeWater((_, _) => [Series(t =>
                {
                    reads++;
                    return Tide(t);
                })]),
            },
            Token);
        Assert.True(section.Samples.Count > 100);

        var period = OverDay(section);

        // Once a step, and the longer curve the turns are found on.
        Assert.True(reads < 4 * period.Steps.Count, $"{reads} reads for {period.Steps.Count} steps");
        Assert.All(period.Steps, s => Assert.Equal(section.Evaluate(s.Time, Needed).NavigableWidth, s.NavigableWidth));
    }

    [Fact]
    public void High_and_low_water_are_the_turns_of_the_level()
    {
        var tides = OverDay(Build(Series(t => Tide(t)))).Tides;

        Assert.Equal(
            [(CrossSectionTideKind.High, 3), (CrossSectionTideKind.Low, 9), (CrossSectionTideKind.High, 15), (CrossSectionTideKind.Low, 21)],
            tides.Select(t => (t.Kind, (int)(t.Time - Day).TotalHours)));
        Assert.Equal(2, tides[0].WaterLevel.TotalMetres, 6);
    }

    [Fact]
    public void A_turn_just_inside_the_day_is_marked_and_one_just_outside_isnt()
    {
        var period = Build(Series(t => Tide(t))).EvaluatePeriod(Day.AddHours(2.9), Day.AddHours(8.9), Step, Needed, Token);

        var tide = Assert.Single(period.Tides);
        Assert.Equal(CrossSectionTideKind.High, tide.Kind);
    }

    [Fact]
    public void Ripples_arent_tides_and_neither_is_where_the_data_starts()
    {
        Assert.Empty(OverDay(Build(Series(t => 1 + (0.04 * Math.Sin(t.TimeOfDay.TotalHours * 6))))).Tides);

        // Falling from the first value: that isn't known to be high water.
        var tides = OverDay(Build(Series(t => Tide(t), fromHours: 4, toHours: 14))).Tides;
        Assert.Equal(CrossSectionTideKind.Low, Assert.Single(tides).Kind);
    }

    [Fact]
    public void The_level_and_width_arent_held_past_the_data()
    {
        var period = OverDay(Build(Series(t => Tide(t), fromHours: 6, toHours: 18)));

        Assert.All(period.Steps.Where(s => s.Time < Day.AddHours(6) || s.Time > Day.AddHours(18)), s =>
        {
            Assert.Null(s.WaterLevel);
            Assert.Null(s.NavigableWidth);
        });
        Assert.All(period.Steps.Where(s => s.Time >= Day.AddHours(6) && s.Time <= Day.AddHours(18)), s => Assert.NotNull(s.WaterLevel));
        var span = Assert.Single(period.TimesAtLeast(Length.FromMetres(40)));
        Assert.True(span.Start >= Day.AddHours(6) && span.End <= Day.AddHours(18));
    }

    [Fact]
    public void A_gap_between_two_datasets_shorter_than_a_step_breaks_a_span()
    {
        var first = Series(_ => 2, toHours: 10.02, id: "104A");
        var second = Series(_ => 2, fromHours: 10.1, id: "104B");

        Assert.Equal(2, OverDay(Build(first, second)).TimesAtLeast(Length.FromMetres(40)).Count);
    }

    [Fact]
    public void A_missing_value_or_another_datum_has_no_width()
    {
        var missing = OverDay(Build(Series(t => t.Hour == 12 ? null : 2)));
        Assert.Null(missing.Steps.Single(s => s.Time == Day.AddHours(12)).NavigableWidth);
        Assert.Equal(2, missing.TimesAtLeast(Length.FromMetres(40)).Count);

        var other = OverDay(Build(new FakeSeries(Day.UtcDateTime, Day.UtcDateTime.AddDays(1), _ => 2, datum: 12)));
        Assert.All(other.Steps, s => Assert.Null(s.WaterLevel));
        Assert.Empty(other.TimesAtLeast(Length.FromMetres(1)));
        Assert.Empty(other.Tides);
    }

    [Fact]
    public void The_spans_hold_only_times_that_are_wide_enough()
    {
        var period = OverDay(Build(Series(t => Tide(t))));
        var spans = period.TimesAtLeast(Length.FromMetres(40));

        // 1 m of tide or more: 00:00–06:00 and 12:00–18:00, less the sampling. The day ends on a rising tide at 1 m.
        Assert.InRange(spans[0].Start, Day, Day.AddMinutes(10));
        Assert.InRange(spans[0].End, Day.AddHours(5), Day.AddHours(6));
        Assert.InRange(spans[1].Start, Day.AddHours(12), Day.AddHours(13));
        Assert.InRange(spans[1].End, Day.AddHours(17), Day.AddHours(18));
        Assert.All(period.Steps, s => Assert.Equal(
            s.NavigableWidth!.Value.TotalMetres >= 40,
            spans.Any(span => span.Start <= s.Time && s.Time <= span.End)));
    }

    [Fact]
    public void A_low_water_between_two_steps_ends_the_span()
    {
        // The data dips for one of its own steps, at 12:05.
        var dip = Day.UtcDateTime.AddHours(12).AddMinutes(5);
        var series = new FakeSeries(Day.UtcDateTime, Day.UtcDateTime.AddDays(1), t => t == dip ? 0 : 2) { Steps = [dip] };
        var period = OverDay(Build(series));

        Assert.Equal(2, period.TimesAtLeast(Length.FromMetres(40)).Count);
    }

    [Fact]
    public void A_day_that_is_never_wide_enough_has_no_times()
    {
        var section = Build(Series(t => Tide(t)));
        var period = OverDay(section);
        var width = Length.FromMetres(500);

        Assert.Empty(period.TimesAtLeast(width));
        Assert.Null(period.NextAtLeast(Day, width));
        Assert.Null(section.FindNextAtLeast(Day, Day.AddDays(10), Step, Needed, width, Token));
    }

    [Fact]
    public void The_next_time_is_the_next_span_then_a_later_day()
    {
        // Springs two days on: neaps never give 60 m, springs do.
        double Springs(DateTime t) => Tide(t) * (t >= Day.UtcDateTime.AddDays(2) ? 1.5 : 1);
        var section = Build(Series(t => Springs(t), toHours: 240));
        var period = OverDay(section);

        Assert.Equal(period.TimesAtLeast(Length.FromMetres(40))[1].Start, period.NextAtLeast(Day.AddHours(8), Length.FromMetres(40)));

        var width = Length.FromMetres(95);
        Assert.Empty(period.TimesAtLeast(width));
        var next = section.FindNextAtLeast(period.End, period.End.AddDays(7), Step, Needed, width, Token);
        Assert.NotNull(next);
        Assert.InRange(next.Value, Day.AddDays(2), Day.AddDays(2).AddHours(3));
        Assert.True(section.Evaluate(next.Value, Needed).NavigableWidth >= width);
        Assert.Null(section.FindNextAtLeast(period.End, Day.AddDays(2), Step, Needed, width, Token));
    }

    [Fact]
    public void Predicted_levels_say_so()
    {
        Assert.All(OverDay(Build(Series(t => Tide(t)))).Steps, s => Assert.False(s.IsPredicted));
        Assert.All(OverDay(Build(new Predicted())).Steps, s => Assert.True(s.IsPredicted));
    }

    [Fact]
    public void Arguments_that_make_no_sense_are_refused()
    {
        var section = Build(Series(t => Tide(t)));
        Assert.Throws<ArgumentOutOfRangeException>(() => section.EvaluatePeriod(Day, Day.AddDays(1), TimeSpan.Zero, Needed, Token));
        Assert.Throws<ArgumentOutOfRangeException>(() => section.EvaluatePeriod(Day, Day.AddDays(-1), Step, Needed, Token));
        Assert.Throws<ArgumentOutOfRangeException>(() => OverDay(section).TimesAtLeast(Length.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => section.FindNextAtLeast(Day, Day.AddDays(1), Step, Needed, Length.Zero, Token));
    }

    private sealed class Predicted : IWaterLevelSeries
    {
        public WaterLevelSourceInfo Source { get; } = new(WaterLevelSourceInfo.PredictionDatasetId, WaterLevelSourceKind.Prediction, Fixture.Lat, "1");

        public DateTime Start => DateTime.MinValue;

        public DateTime End => DateTime.MaxValue;

        public WaterLevelReading? ValueAt(DateTime utc) => new WaterLevelReading(Tide(utc), utc);

        public IReadOnlyList<DateTime> StepsWithin(DateTime start, DateTime end) => [];
    }
}
