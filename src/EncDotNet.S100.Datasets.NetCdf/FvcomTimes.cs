namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>
/// Exact times from the time variables FVCOM writes beside its float
/// <c>time</c>: <c>Itime</c> (whole days since the epoch in its units) with
/// <c>Itime2</c> (milliseconds into the day), else the <c>Times</c> date
/// strings.
/// </summary>
/// <remarks>
/// <para>
/// FVCOM (<c>src/mod_nctools.F</c>, <c>ITIME_OBJECT</c>,
/// <c>ITIME2_OBJECT</c>, <c>FLOAT_TIME_OBJECT</c>, <c>DATETIME_OBJECT</c>;
/// <c>src/mod_time.F</c>, <c>TIME2NCITIME</c>) writes, with real-world time:
/// <c>float time(time)</c> in <c>"days since 1858-11-17 00:00:00"</c>
/// (modified Julian days, or <c>"days since &lt;DATE_REFERENCE&gt;"</c>),
/// <c>int Itime(time)</c> in the same units, <c>int Itime2(time)</c> in
/// <c>"msec since 00:00:00"</c>, all with <c>time_zone = "UTC"</c>, and
/// <c>char Times(time, DateStrLen)</c> such as
/// <c>"2026-10-25T00:00:00.000000"</c>. A float32 day count near MJD 60000
/// resolves only 2⁻⁸ day (337.5 s), so hourly output read from <c>time</c>
/// lands up to about three minutes off the hour; <c>Itime</c> and
/// <c>Itime2</c> are exact.
/// </para>
/// <para>
/// Idealised runs write <c>"days since 0.0"</c> and <c>time_zone = "none"</c>
/// and no <c>Times</c>; those units aren't CF time, so nothing here reads
/// them and the CF <c>time</c> rules apply (and refuse them).
/// </para>
/// </remarks>
internal static class FvcomTimes
{
    private const double MillisecondsPerDay = 86_400_000;

    /// <summary>
    /// Whether the file carries FVCOM's integer time variables
    /// (<c>Itime</c> or <c>Itime2</c>), well formed or not.
    /// </summary>
    internal static bool HasIntegerTimes(NetCdfFile file) =>
        file.FindVariable("Itime") is not null || file.FindVariable("Itime2") is not null;

    /// <summary>
    /// The times from <c>Itime</c> and <c>Itime2</c> along one of
    /// <paramref name="variable"/>'s dimensions, and that dimension's index, or
    /// <see langword="null"/> when they're absent or malformed: not both
    /// 1-D whole numbers along the same dimension of the variable,
    /// <c>Itime</c> not in days since a date, <c>Itime2</c> not in
    /// milliseconds, a value a fill value or outside the day.
    /// </summary>
    internal static (IReadOnlyList<DateTime> Times, int TimeIndex)? ReadIntegerTimes(NetCdfFile file, NetCdfVariable variable)
    {
        if (file.FindVariable("Itime") is not { IsNumeric: true, Dimensions.Count: 1 } days ||
            file.FindVariable("Itime2") is not { IsNumeric: true, Dimensions.Count: 1 } milliseconds ||
            !string.Equals(days.Dimensions[0].Name, milliseconds.Dimensions[0].Name, StringComparison.Ordinal))
        {
            return null;
        }

        int timeIndex = CfGrid.IndexOf(variable, days.Dimensions[0]);
        if (timeIndex < 0 || days.Dimensions[0].Length == 0 || !IsUtc(days) || !IsUtc(milliseconds))
            return null;

        CfTimeUnits units;
        try
        {
            units = CfTimeUnits.Parse(days.GetText("units") ?? string.Empty, days.GetText("calendar"));
        }
        catch (CfConventionsException)
        {
            return null;
        }

        if (units.Unit != TimeSpan.FromDays(1) || !IsMilliseconds(milliseconds.GetText("units")))
            return null;

        var dayValues = file.ReadAll(days);
        var millisecondValues = file.ReadAll(milliseconds);
        var times = new DateTime[dayValues.Length];
        for (int i = 0; i < times.Length; i++)
        {
            double day = dayValues[i], millisecond = millisecondValues[i];
            if (!IsWhole(day) || !IsWhole(millisecond) || IsFill(days, day) || IsFill(milliseconds, millisecond) ||
                millisecond < 0 || millisecond >= MillisecondsPerDay)
            {
                return null;
            }

            try
            {
                times[i] = DateTime.SpecifyKind(units.Epoch.AddDays(day).AddMilliseconds(millisecond), DateTimeKind.Utc);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        return (times, timeIndex);
    }

    /// <summary>
    /// The times from the <c>Times</c> date strings along one of
    /// <paramref name="variable"/>'s dimensions, and that dimension's index, or
    /// <see langword="null"/> when there are none or one can't be read as an
    /// ISO 8601 time in UTC.
    /// </summary>
    internal static (IReadOnlyList<DateTime> Times, int TimeIndex)? ReadTimeStrings(NetCdfFile file, NetCdfVariable variable)
    {
        if (file.FindVariable("Times") is not { } strings || !IsUtc(strings))
            return null;

        bool characters = strings.DataType == NetCdfDataType.Char;
        if (!(characters && strings.Dimensions.Count == 2) && !(strings.DataType == NetCdfDataType.String && strings.Dimensions.Count == 1))
            return null;

        int timeIndex = CfGrid.IndexOf(variable, strings.Dimensions[0]);
        if (timeIndex < 0 || strings.Dimensions[0].Length == 0)
            return null;

        var texts = file.ReadText(strings);
        var times = new DateTime[texts.Count];
        for (int i = 0; i < times.Length; i++)
        {
            if (CfTimeUnits.ParseTime(texts[i]) is not { } time)
                return null;
            times[i] = time;
        }

        return (times, timeIndex);
    }

    // FVCOM writes time_zone "UTC" with real-world time and "none" for
    // idealised runs; DATETIME_OBJECT can name another zone for Times.
    private static bool IsUtc(NetCdfVariable variable) =>
        variable.GetText("time_zone") is not { Length: > 0 } zone ||
        zone.ToUpperInvariant() is "UTC" or "GMT" or "Z";

    private static bool IsMilliseconds(string? units)
    {
        if (string.IsNullOrWhiteSpace(units))
            return false;

        var unit = units.Trim().Split(' ', 2)[0].ToLowerInvariant();
        return unit is "msec" or "msecs" or "ms" or "millisecond" or "milliseconds";
    }

    private static bool IsWhole(double value) => double.IsFinite(value) && Math.Floor(value) == value;

    private static bool IsFill(NetCdfVariable variable, double value) =>
        variable.FindAttribute("_FillValue")?.FirstNumber is { } fill && fill.Equals(value);
}
