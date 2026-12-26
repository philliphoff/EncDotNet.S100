using System.Globalization;
using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Core.Tests;

public sealed class S100TemporalValidityTests
{
    [Theory]
    [InlineData("--03-01", 3, 1)]
    [InlineData("--0301", 3, 1)]
    [InlineData("----0301", 3, 1)]
    [InlineData("2026-03-01", 3, 1)]
    [InlineData("20260301", 3, 1)]
    [InlineData("--02-29", 2, 29)]
    public void ParseDayOfYear_reads_truncated_and_full_dates(string text, int month, int day)
    {
        Assert.Equal((month, day), S100TemporalValidity.ParseDayOfYear(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("--13-01")]
    [InlineData("--02-30")]
    [InlineData("---01")]
    [InlineData("not-a-date")]
    public void ParseDayOfYear_returns_null_for_invalid_text(string? text)
    {
        Assert.Null(S100TemporalValidity.ParseDayOfYear(text));
    }

    [Theory]
    [InlineData("2026-03-01", "2026-03-01", null, "2026-03-01T23:59Z", true)]
    [InlineData("2026-03-01", "2026-03-01", null, "2026-03-02T00:00Z", false)]
    [InlineData("20260301", "20260301", "120000", "2026-03-01T11:59Z", true)]
    [InlineData("20260301", "20260301", "120000", "2026-03-01T12:00Z", false)]
    [InlineData(null, "2026-03-01", null, "2026-02-01T00:00Z", true)]
    [InlineData("2026-03-02", null, null, "2026-03-01T00:00Z", false)]
    [InlineData("2026-03-01T06:00:00Z", "2026-03-01T18:00:00Z", null, "2026-03-01T12:00:00Z", true)]
    [InlineData("2026-03-01T06:00:00Z", "2026-03-01T18:00:00Z", null, "2026-03-01T18:00:00Z", false)]
    public void InForceAt_evaluates_fixed_date_ranges(string? start, string? end, string? endTime, string at, bool expected)
    {
        var range = new S100DateRange(start, end, TimeOfDayEnd: endTime);
        var time = DateTimeOffset.Parse(at, CultureInfo.InvariantCulture);

        Assert.Equal(expected, S100TemporalValidity.InForceAt(range, null, time));
    }

    [Theory]
    [InlineData("--03-01", "--05-31", "2026-03-01T06:00Z", true)]
    [InlineData("--03-01", "--05-31", "2026-02-28T23:59Z", false)]
    [InlineData("----0301", "----0531", "2026-05-31T23:00Z", true)]
    [InlineData("--11-01", "--02-28", "2026-01-15T12:00Z", true)]
    [InlineData("--11-01", "--02-28", "2026-12-25T12:00Z", true)]
    [InlineData("--11-01", "--02-28", "2026-07-15T12:00Z", false)]
    [InlineData("2020-06-01", "2020-08-31", "2026-07-01T00:00Z", true)]
    [InlineData("??", "--08-31", "2026-01-01T00:00Z", true)]
    public void InForceAt_evaluates_periodic_and_year_wrapping_seasons(string start, string end, string at, bool expected)
    {
        var time = DateTimeOffset.Parse(at, CultureInfo.InvariantCulture);
        IReadOnlyList<S100DateRange> seasons = [new S100DateRange(start, end)];

        Assert.Equal(expected, S100TemporalValidity.InForceAt((S100DateRange?)null, seasons, time));
    }

    [Fact]
    public void InForceAt_requires_both_fixed_and_periodic_ranges_when_both_are_present()
    {
        var fixedRange = new S100DateRange("2026-01-01", "2026-12-31");
        IReadOnlyList<S100DateRange> seasons = [new S100DateRange("--06-01", "--08-31")];

        Assert.True(S100TemporalValidity.InForceAt(fixedRange, seasons, new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero)));
        Assert.False(S100TemporalValidity.InForceAt(fixedRange, seasons, new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero)));
        Assert.False(S100TemporalValidity.InForceAt(fixedRange, seasons, new DateTimeOffset(2027, 7, 1, 0, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void InForceOver_handles_reversed_span_and_multiple_fixed_ranges()
    {
        IReadOnlyList<S100DateRange> fixedRanges =
        [
            new S100DateRange("2026-03-01", "2026-03-05"),
            new S100DateRange("2026-04-01", "2026-04-05"),
        ];
        var from = new DateTimeOffset(2026, 4, 10, 0, 0, 0, TimeSpan.Zero);
        var until = new DateTimeOffset(2026, 4, 4, 0, 0, 0, TimeSpan.Zero);

        Assert.True(S100TemporalValidity.InForceOver(fixedRanges, null, from, until));
        Assert.False(S100TemporalValidity.InForceOver(
            fixedRanges,
            null,
            new DateTimeOffset(2026, 3, 10, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 3, 20, 0, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void S100DateRange_exposes_start_and_exclusive_end()
    {
        var range = new S100DateRange("2026-03-01", "2026-03-02");

        Assert.Equal(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), range.Start);
        Assert.Equal(new DateTimeOffset(2026, 3, 3, 0, 0, 0, TimeSpan.Zero), range.End);

        var seasonal = new S100DateRange("--03-01", "--05-31");
        Assert.Null(seasonal.Start);
        Assert.Null(seasonal.End);
    }
}
