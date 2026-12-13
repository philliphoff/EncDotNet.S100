using EncDotNet.S100.Datasets.S104.Writing;

namespace EncDotNet.S100.Datasets.S104.Tests.Writing;

/// <summary>
/// Trends derived from heights (#1845): the rise over the trend interval
/// against the threshold, as <see cref="S104TidePredictions"/> classifies them.
/// </summary>
public sealed class S104WaterLevelTrendsTests
{
    private static readonly DateTime Start = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(0.25, S104WaterLevelTrends.Increasing)]
    [InlineData(-0.25, S104WaterLevelTrends.Decreasing)]
    [InlineData(0.19, S104WaterLevelTrends.Steady)]
    [InlineData(-0.19, S104WaterLevelTrends.Steady)]
    [InlineData(0.2, S104WaterLevelTrends.Increasing)]
    [InlineData(0, S104WaterLevelTrends.Steady)]
    [InlineData(double.NaN, S104WaterLevelTrends.Unknown)]
    public void Classify_compares_the_hourly_rise_with_the_threshold(double rate, byte expected)
    {
        Assert.Equal(expected, S104WaterLevelTrends.Classify(rate, 0.2));
    }

    [Fact]
    public void Classify_judges_the_rise_over_the_trend_interval()
    {
        // 0.3 m/h over 30 minutes is a 0.15 m rise: steady against 0.2.
        Assert.Equal(S104WaterLevelTrends.Steady, S104WaterLevelTrends.Classify(0.3, 0.2, trendIntervalMinutes: 30));
        Assert.Equal(S104WaterLevelTrends.Increasing, S104WaterLevelTrends.Classify(0.3, 0.2, trendIntervalMinutes: 60));
    }

    [Theory]
    [InlineData(-0.1, 60)]
    [InlineData(double.NaN, 60)]
    [InlineData(0.2, 0)]
    public void Classify_refuses_bad_settings(double threshold, int interval)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => S104WaterLevelTrends.Classify(0.1, threshold, interval));
    }

    [Fact]
    public void FromNeighbours_uses_the_central_difference_and_one_sided_ones_at_gaps()
    {
        float[] earlier = [1.0f, 1.0f, float.NaN, 1.0f, float.NaN, 1.0f];
        float[] heights = [1.2f, 1.0f, 1.0f, 0.9f, 1.0f, float.NaN];
        float[] later = [1.6f, 1.1f, 1.5f, float.NaN, float.NaN, 2.0f];

        var trends = S104WaterLevelTrends.FromNeighbours(heights, earlier, TimeSpan.FromHours(1), later, TimeSpan.FromHours(1), 0.2);

        Assert.Equal(
            [
                S104WaterLevelTrends.Increasing, // (1.6 − 1.0) / 2 h = 0.3 m/h
                S104WaterLevelTrends.Steady, // 0.05 m/h
                S104WaterLevelTrends.Increasing, // forward only: 0.5 m/h
                S104WaterLevelTrends.Steady, // backward only: −0.1 m/h
                S104WaterLevelTrends.Unknown, // no neighbour has a height
                S104WaterLevelTrends.Unknown, // no height
            ],
            trends);
    }

    [Fact]
    public void FromNeighbours_without_neighbours_is_unknown()
    {
        var trends = S104WaterLevelTrends.FromNeighbours([1f, 2f], [], TimeSpan.Zero, [], TimeSpan.Zero, 0.2);

        Assert.All(trends, trend => Assert.Equal(S104WaterLevelTrends.Unknown, trend));
    }

    [Fact]
    public void FromNeighbours_refuses_mismatched_steps()
    {
        Assert.Throws<ArgumentException>(() =>
            S104WaterLevelTrends.FromNeighbours([1f, 2f], [1f], TimeSpan.FromHours(1), [], TimeSpan.Zero, 0.2));
        Assert.Throws<ArgumentException>(() =>
            S104WaterLevelTrends.FromNeighbours([1f], [1f], TimeSpan.Zero, [], TimeSpan.Zero, 0.2));
    }

    [Fact]
    public void Derive_sets_trends_and_keeps_the_rest()
    {
        var coverages = new[] { 0.0f, 0.5f, 0.6f, 0.2f }
            .Select((height, step) => Coverage(Start.AddMinutes(30 * step), height))
            .ToArray();

        var derived = S104WaterLevelTrends.Derive(coverages, 0.2);

        Assert.Equal(
            [
                S104WaterLevelTrends.Increasing, // forward: 1.0 m/h
                S104WaterLevelTrends.Increasing, // central: 0.6 m/h
                S104WaterLevelTrends.Decreasing, // central: −0.3 m/h
                S104WaterLevelTrends.Decreasing, // backward: −0.8 m/h
            ],
            derived.Select(coverage => coverage.Values[0].Trend));
        Assert.Equal(coverages.Select(c => c.Values[0].Height), derived.Select(c => c.Values[0].Height));
        Assert.Equal(coverages.Select(c => c.TimePoint), derived.Select(c => c.TimePoint));
        Assert.Same(coverages[1].Uncertainties, derived[1].Uncertainties);
        Assert.Equal(S104WaterLevelTrends.Unknown, Assert.Single(S104WaterLevelTrends.Derive([coverages[0]], 0.2)).Values[0].Trend);
    }

    [Fact]
    public void Derive_refuses_steps_out_of_order()
    {
        var coverages = new[] { Coverage(Start.AddHours(1), 0), Coverage(Start, 0) };

        Assert.Throws<ArgumentException>(() => S104WaterLevelTrends.Derive(coverages, 0.2));
    }

    private static WaterLevelCoverage Coverage(DateTime time, float height) => new()
    {
        OriginLatitude = 50,
        OriginLongitude = -1.5,
        SpacingLatitudinal = 0.1,
        SpacingLongitudinal = 0.1,
        NumPointsLatitudinal = 1,
        NumPointsLongitudinal = 1,
        TimePoint = time,
        Values = [new WaterLevelValue(height, S104WaterLevelTrends.Unknown)],
        Uncertainties = [0.1f],
    };
}
