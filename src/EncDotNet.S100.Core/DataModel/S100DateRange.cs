namespace EncDotNet.S100.DataModel;

/// <summary>
/// An S-100 date range (<c>fixedDateRange</c> or <c>periodicDateRange</c>)
/// stored as its source text: <c>S100_TruncatedDate</c> dates
/// (<c>2026-03-01</c>, <c>20260301</c>, or without a year, <c>--03-01</c>,
/// <c>----0301</c>) and optional UTC times of day.
/// </summary>
/// <remarks>
/// Source text is preserved because periodic ranges usually omit the year
/// and therefore do not represent a single point in time. Use
/// <see cref="S100TemporalValidity"/> to test whether a fixed or periodic
/// range is in force at a given instant or over a time span.
/// </remarks>
/// <param name="DateStart">The <c>dateStart</c> text, or <see langword="null"/> when open.</param>
/// <param name="DateEnd">The <c>dateEnd</c> text, or <see langword="null"/> when open.</param>
/// <param name="TimeOfDayStart">The <c>timeOfDayStart</c> text, or <see langword="null"/>.</param>
/// <param name="TimeOfDayEnd">The <c>timeOfDayEnd</c> text, or <see langword="null"/>.</param>
public sealed record S100DateRange(
    string? DateStart,
    string? DateEnd,
    string? TimeOfDayStart = null,
    string? TimeOfDayEnd = null)
{
    /// <summary>
    /// The inclusive UTC start moment when <see cref="DateStart"/> names a
    /// full date (with optional <see cref="TimeOfDayStart"/>), or
    /// <see langword="null"/> when open or truncated without a year.
    /// </summary>
    public DateTimeOffset? Start => S100DateTimes.Combine(DateStart, TimeOfDayStart);

    /// <summary>
    /// The exclusive UTC end moment for a fixed range: <see cref="DateEnd"/>
    /// combined with <see cref="TimeOfDayEnd"/> when given, or the start of
    /// the following day when <see cref="DateEnd"/> is a date without a time
    /// of day; <see langword="null"/> when open or truncated without a year.
    /// </summary>
    public DateTimeOffset? End => S100TemporalValidity.EndOf(DateEnd, TimeOfDayEnd);
}
