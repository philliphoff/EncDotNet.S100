using System.Globalization;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.DynamicSources.Ndbc;

/// <summary>
/// Formats an <see cref="NdbcObservation"/> for a pick report: every value
/// present, with its unit, and the observation time.
/// </summary>
/// <remarks>
/// Wind speeds are given in knots and in the metres per second NDBC reports;
/// wave height in metres and feet. The labels are English: the library is
/// host-agnostic and has no resources of its own.
/// </remarks>
public static class NdbcObservationFormatter
{
    /// <summary>Describes <paramref name="observation"/>.</summary>
    /// <param name="observation">The observation.</param>
    /// <param name="stationName">The station's name, or <see langword="null"/> to title it by id.</param>
    /// <param name="stationType">The station's type from the station table, e.g. <c>buoy</c>, or <see langword="null"/>.</param>
    /// <param name="stale">Whether the observation is stale.</param>
    /// <param name="now">The time the observation's age is measured at.</param>
    /// <param name="formatProvider">The culture for numbers.</param>
    public static DynamicFeatureDescription Describe(
        NdbcObservation observation,
        string? stationName,
        string? stationType,
        bool stale,
        DateTimeOffset now,
        IFormatProvider? formatProvider = null)
    {
        ArgumentNullException.ThrowIfNull(observation);
        var c = formatProvider ?? CultureInfo.InvariantCulture;
        var rows = new List<DynamicFeatureProperty>(16)
        {
            new(PickText.Of("Station"), stationType is { Length: > 0 }
                ? LocalizableText.Join(" ", [observation.StationId, LocalizableText.Join("", ["(", DescribeType(stationType), ")"])])
                : observation.StationId),
            new(PickText.Of("Observed"), stale ? PickText.Of("Stale", TimeText(observation.Time, now, c)) : TimeText(observation.Time, now, c)),
        };

        if (observation.WindSpeed is { } speed)
        {
            string direction = observation.WindFromDirection is { } from
                ? string.Format(c, "{0:000}° ", from.TotalDegrees)
                : string.Empty;
            rows.Add(new(PickText.Of("Wind"), string.Format(c, "{0}{1:0.0} kn ({2:0.0} m/s)", direction, speed.TotalKnots, speed.TotalMetresPerSecond)));
        }
        else if (observation.WindFromDirection is { } fromOnly)
        {
            rows.Add(new(PickText.Of("WindDirection"), string.Format(c, "{0:000}°", fromOnly.TotalDegrees)));
        }

        if (observation.WindGust is { } gust)
            rows.Add(new(PickText.Of("Gust"), string.Format(c, "{0:0.0} kn ({1:0.0} m/s)", gust.TotalKnots, gust.TotalMetresPerSecond)));

        if (observation.WaveHeight is { } height)
        {
            string metresAndFeet = string.Format(c, "{0:0.0} m ({1:0.0} ft)", height.TotalMetres, height.TotalMetres / 0.3048);
            object value = observation.WaveTime is { } waveTime && waveTime != observation.Time
                ? PickText.Of("WaveHeightAt", metresAndFeet, string.Format(c, "{0:HH:mm}", waveTime.UtcDateTime))
                : metresAndFeet;
            rows.Add(new(PickText.Of("WaveHeight"), value));
        }

        Add(rows, "DominantWavePeriod", observation.DominantWavePeriodSeconds, "{0:0.#} s", c);
        Add(rows, "AverageWavePeriod", observation.AverageWavePeriodSeconds, "{0:0.#} s", c);
        if (observation.MeanWaveDirection is { } mwd)
            rows.Add(new(PickText.Of("WaveDirection"), PickText.Of("DirectionFrom", string.Format(c, "{0:000}°", mwd.TotalDegrees))));
        Add(rows, "Pressure", observation.PressureHectopascals, "{0:0.0} hPa", c);
        if (observation.PressureTendencyHectopascals is { } tendency)
            rows.Add(new(PickText.Of("PressureTendency"), PickText.Of("PressureChange", string.Format(c, "{0:+0.0;-0.0;0.0}", tendency))));
        Add(rows, "AirTemperature", observation.AirTemperatureCelsius, "{0:0.0} °C", c);
        Add(rows, "WaterTemperature", observation.WaterTemperatureCelsius, "{0:0.0} °C", c);
        Add(rows, "DewPoint", observation.DewPointCelsius, "{0:0.0} °C", c);
        Add(rows, "Visibility", observation.VisibilityNauticalMiles, "{0:0.#} nmi", c);
        Add(rows, "Tide", observation.TideFeet, "{0:+0.00;-0.00;0.00} ft (MLLW)", c);
        rows.Add(new(PickText.Of("Source"), PickText.Of("SourceNote")));

        return new DynamicFeatureDescription(
            string.IsNullOrWhiteSpace(stationName) ? observation.StationId : stationName,
            rows);
    }

    /// <summary>Formats an observation time as UTC with its age, e.g. <c>2026-10-27 14:50 UTC (35 min ago)</c>.</summary>
    /// <param name="time">The observation time.</param>
    /// <param name="now">The time the age is measured at.</param>
    /// <param name="formatProvider">The culture for numbers.</param>
    public static string FormatTime(DateTimeOffset time, DateTimeOffset now, IFormatProvider? formatProvider = null) =>
        TimeText(time, now, formatProvider ?? CultureInfo.InvariantCulture).ToString();

    private static LocalizableText TimeText(DateTimeOffset time, DateTimeOffset now, IFormatProvider c)
    {
        var age = now - time;
        var ago = age < TimeSpan.Zero ? PickText.Of("InTheFuture")
            : age < TimeSpan.FromMinutes(1) ? PickText.Of("JustNow")
            : age < TimeSpan.FromHours(1) ? PickText.Of("MinutesAgo", string.Format(c, "{0:0}", Math.Floor(age.TotalMinutes)))
            : PickText.Of("HoursAndMinutesAgo", string.Format(c, "{0}", (int)age.TotalHours), string.Format(c, "{0:00}", age.Minutes));
        return PickText.Of("TimeAndAge", string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-dd HH:mm}", time.UtcDateTime), ago);
    }

    private static object DescribeType(string type) => type.ToLowerInvariant() switch
    {
        "buoy" => PickText.Of("Type_Buoy"),
        "fixed" => PickText.Of("Type_Fixed"),
        "dart" => PickText.Of("Type_Dart"),
        "tao" => PickText.Of("Type_Tao"),
        var other => other,
    };

    private static void Add(List<DynamicFeatureProperty> rows, string key, double? value, string format, IFormatProvider c)
    {
        if (value is { } v)
            rows.Add(new(PickText.Of(key), string.Format(c, format, v)));
    }
}
