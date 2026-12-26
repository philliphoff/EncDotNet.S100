using System.Globalization;

namespace EncDotNet.S100.DataModel;

/// <summary>
/// Evaluates S-100 temporal validity from <c>fixedDateRange</c> and
/// <c>periodicDateRange</c> attributes (including year-wrapping seasonal
/// truncated dates such as <c>--11-01</c> to <c>--02-28</c>).
/// </summary>
/// <remarks>
/// <para>
/// A feature with both fixed and periodic date ranges must satisfy both: at
/// least one fixed range (when any is present) must overlap the queried
/// window, and at least one periodic season (when any is present) must
/// include a day of the queried window.
/// </para>
/// <para>
/// Unparseable dates or seasons fail open (treated as unbounded / active) so
/// that regulated areas and warnings are never silently dropped because of
/// an encoding quirk.
/// </para>
/// </remarks>
public static class S100TemporalValidity
{
    /// <summary>
    /// Determines whether a feature with the given <paramref name="fixedDateRange"/>
    /// and <paramref name="periodicDateRanges"/> is in force at <paramref name="at"/>.
    /// </summary>
    /// <param name="fixedDateRange">The fixed date range, or <see langword="null"/> when unbounded.</param>
    /// <param name="periodicDateRanges">The seasonal periodic date ranges, or <see langword="null"/> / empty for all year.</param>
    /// <param name="at">The instant to test.</param>
    /// <returns><see langword="true"/> when in force at <paramref name="at"/>.</returns>
    public static bool InForceAt(
        S100DateRange? fixedDateRange,
        IReadOnlyList<S100DateRange>? periodicDateRanges,
        DateTimeOffset at) =>
        InForceOver(fixedDateRange, periodicDateRanges, at, at);

    /// <summary>
    /// Determines whether a feature with the given <paramref name="fixedDateRanges"/>
    /// and <paramref name="periodicDateRanges"/> is in force at <paramref name="at"/>.
    /// </summary>
    /// <param name="fixedDateRanges">The fixed date ranges (any matching range satisfies the fixed constraint), or <see langword="null"/> / empty when unbounded.</param>
    /// <param name="periodicDateRanges">The seasonal periodic date ranges, or <see langword="null"/> / empty for all year.</param>
    /// <param name="at">The instant to test.</param>
    /// <returns><see langword="true"/> when in force at <paramref name="at"/>.</returns>
    public static bool InForceAt(
        IReadOnlyList<S100DateRange>? fixedDateRanges,
        IReadOnlyList<S100DateRange>? periodicDateRanges,
        DateTimeOffset at) =>
        InForceOver(fixedDateRanges, periodicDateRanges, at, at);

    /// <summary>
    /// Determines whether a feature with the given <paramref name="fixedDateRange"/>
    /// and <paramref name="periodicDateRanges"/> is in force at some time during
    /// the span from <paramref name="from"/> to <paramref name="until"/>.
    /// </summary>
    /// <param name="fixedDateRange">The fixed date range, or <see langword="null"/> when unbounded.</param>
    /// <param name="periodicDateRanges">The seasonal periodic date ranges, or <see langword="null"/> / empty for all year.</param>
    /// <param name="from">Start of the queried span.</param>
    /// <param name="until">End of the queried span.</param>
    /// <returns><see langword="true"/> when in force at some time in the span.</returns>
    public static bool InForceOver(
        S100DateRange? fixedDateRange,
        IReadOnlyList<S100DateRange>? periodicDateRanges,
        DateTimeOffset from,
        DateTimeOffset until)
    {
        if (until < from)
        {
            (from, until) = (until, from);
        }

        if (fixedDateRange is not null && !FixedRangeOverlaps(fixedDateRange, from, until))
        {
            return false;
        }

        return PeriodicRangesOverlap(periodicDateRanges, from, until);
    }

    /// <summary>
    /// Determines whether a feature with the given <paramref name="fixedDateRanges"/>
    /// and <paramref name="periodicDateRanges"/> is in force at some time during
    /// the span from <paramref name="from"/> to <paramref name="until"/>.
    /// </summary>
    /// <param name="fixedDateRanges">The fixed date ranges (any matching range satisfies the fixed constraint), or <see langword="null"/> / empty when unbounded.</param>
    /// <param name="periodicDateRanges">The seasonal periodic date ranges, or <see langword="null"/> / empty for all year.</param>
    /// <param name="from">Start of the queried span.</param>
    /// <param name="until">End of the queried span.</param>
    /// <returns><see langword="true"/> when in force at some time in the span.</returns>
    public static bool InForceOver(
        IReadOnlyList<S100DateRange>? fixedDateRanges,
        IReadOnlyList<S100DateRange>? periodicDateRanges,
        DateTimeOffset from,
        DateTimeOffset until)
    {
        if (until < from)
        {
            (from, until) = (until, from);
        }

        if (fixedDateRanges is { Count: > 0 })
        {
            var matchedFixed = false;
            foreach (var range in fixedDateRanges)
            {
                if (range is not null && FixedRangeOverlaps(range, from, until))
                {
                    matchedFixed = true;
                    break;
                }
            }

            if (!matchedFixed)
            {
                return false;
            }
        }

        return PeriodicRangesOverlap(periodicDateRanges, from, until);
    }

    /// <summary>
    /// Parses the month and day from an <c>S100_TruncatedDate</c>, with or
    /// without its year: <c>--03-01</c>, <c>--0301</c>, <c>----0301</c>,
    /// <c>2026-03-01</c>, or <c>20260301</c>.
    /// </summary>
    /// <param name="text">The date text.</param>
    /// <returns>The month (1–12) and day (1–31), or <see langword="null"/> when it does not name a valid month and day.</returns>
    public static (int Month, int Day)? ParseDayOfYear(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var digits = text.Trim();
        if (digits.Length >= 10 && digits[4] == '-' && digits[7] == '-')
        {
            digits = digits[5..7] + digits[8..10];
        }
        else
        {
            digits = digits.Replace("-", string.Empty, StringComparison.Ordinal);
            if (digits.Length == 8)
            {
                digits = digits[4..];
            }
        }

        if (digits.Length != 4
            || !int.TryParse(digits[..2], NumberStyles.None, CultureInfo.InvariantCulture, out var month)
            || !int.TryParse(digits[2..], NumberStyles.None, CultureInfo.InvariantCulture, out var day)
            || month is < 1 or > 12
            || day < 1
            || day > DateTime.DaysInMonth(2000, month))
        {
            return null;
        }

        return (month, day);
    }

    /// <summary>
    /// The exclusive UTC end of a fixed date range: its date and time of day
    /// when <paramref name="timeOfDay"/> is given (or <paramref name="date"/>
    /// already carries a time component), or the start of the following day
    /// when <paramref name="date"/> is a date-only string.
    /// </summary>
    /// <param name="date">The end date, or a full date-time.</param>
    /// <param name="timeOfDay">The end time of day, or <see langword="null"/>.</param>
    /// <returns>The exclusive UTC end moment, or <see langword="null"/> when open or unparseable.</returns>
    public static DateTimeOffset? EndOf(string? date, string? timeOfDay)
    {
        if (!string.IsNullOrWhiteSpace(timeOfDay))
        {
            return S100DateTimes.Combine(date, timeOfDay);
        }

        var day = S100DateTimes.Combine(date, null);
        return day is { } d && date is not null && !date.Contains('T', StringComparison.Ordinal)
            ? d.AddDays(1)
            : day;
    }

    private static bool FixedRangeOverlaps(S100DateRange range, DateTimeOffset from, DateTimeOffset until)
    {
        var start = S100DateTimes.Combine(range.DateStart, range.TimeOfDayStart);
        var end = EndOf(range.DateEnd, range.TimeOfDayEnd);
        return !(start is { } s && s > until) && !(end is { } e && e <= from);
    }

    private static bool PeriodicRangesOverlap(
        IReadOnlyList<S100DateRange>? periodicDateRanges,
        DateTimeOffset from,
        DateTimeOffset until)
    {
        if (periodicDateRanges is not { Count: > 0 })
        {
            return true;
        }

        var first = DateOnly.FromDateTime(from.UtcDateTime);
        var last = DateOnly.FromDateTime(until.UtcDateTime);
        foreach (var season in periodicDateRanges)
        {
            if (season is null
                || ParseDayOfYear(season.DateStart) is not { } start
                || ParseDayOfYear(season.DateEnd) is not { } end)
            {
                // A season that can't be read doesn't rule the feature out.
                return true;
            }

            // A span of a year or more meets every season.
            if (last.DayNumber - first.DayNumber >= 366)
            {
                return true;
            }

            for (var day = first; day <= last; day = day.AddDays(1))
            {
                var d = (day.Month, day.Day);
                var inside = start.CompareTo(end) <= 0
                    ? d.CompareTo(start) >= 0 && d.CompareTo(end) <= 0
                    : d.CompareTo(start) >= 0 || d.CompareTo(end) <= 0;
                if (inside)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
