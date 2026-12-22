using System.Globalization;
using System.Text.RegularExpressions;

namespace EncDotNet.S100.ExchangeSets.Validation;

/// <summary>Reads the XML Schema values an exchange catalogue holds.</summary>
internal static partial class ExchangeSetText
{
    /// <summary>An <c>xs:date</c>, ignoring a time zone, or <see langword="null"/>.</summary>
    public static DateOnly? Date(string? text)
        => text is not null && DatePattern().Match(text) is { Success: true } match
            && DateOnly.TryParseExact(match.Groups[1].ValueSpan, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : null;

    /// <summary>An <c>xs:time</c> in UTC (a time without a zone is taken as UTC), or <see langword="null"/>.</summary>
    public static TimeOnly? Time(string? text)
        => text is not null && TimePattern().IsMatch(text) && Instant("2000-01-02T" + text) is { } instant
            ? TimeOnly.FromDateTime(instant.UtcDateTime)
            : null;

    /// <summary>
    /// An <c>xs:dateTime</c>, or <see langword="null"/>. A time without a zone
    /// is taken as UTC, and <c>24:00:00</c> is midnight at the end of the day.
    /// </summary>
    public static DateTimeOffset? Instant(string? text)
    {
        if (text is null || !DateTimePattern().IsMatch(text)) return null;
        var endOfDay = text.Contains("T24:00:00", StringComparison.Ordinal);
        if (endOfDay) text = text.Replace("T24:00:00", "T00:00:00", StringComparison.Ordinal);
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var instant)
            ? endOfDay ? instant.AddDays(1) : instant
            : null;
    }

    [GeneratedRegex(@"^(\d{4}-\d{2}-\d{2})(Z|[+-]\d{2}:\d{2})?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"^\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})?\z", RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DateTimePattern();
}
