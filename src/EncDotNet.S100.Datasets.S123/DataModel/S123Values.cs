using System.Globalization;
using EncDotNet.S100.Features;

namespace EncDotNet.S100.Datasets.S123.DataModel;

/// <summary>
/// An enumeration value as encoded: its numeric code (S-100 Part 10b
/// §10b-8.2.4 <c>code="…"</c>) and its label.
/// </summary>
/// <param name="Code">The listed value's code, or <c>null</c> when only text was encoded.</param>
/// <param name="Label">The label, or the encoded text when there is no label.</param>
public sealed record S123ListedValue(int? Code, string Label)
{
    /// <summary>The label.</summary>
    public override string ToString() => Label;

    internal static S123ListedValue? From(S100Attribute? attribute)
    {
        if (attribute is null || attribute.IsComplex || string.IsNullOrWhiteSpace(attribute.Value))
            return null;
        var value = attribute.Value.Trim();
        int? code = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var c) ? c : null;
        return new S123ListedValue(code, string.IsNullOrWhiteSpace(attribute.Label) ? value : attribute.Label.Trim());
    }
}

/// <summary>A name of a feature or information type (complex attribute <c>featureName</c>).</summary>
/// <param name="Name">The name.</param>
/// <param name="Language">The ISO 639-2/T language code, or <c>null</c>.</param>
/// <param name="IsDefault">Whether <c>nameUsage</c> is 1, "default name display".</param>
public sealed record S123FeatureName(string Name, string? Language, bool IsDefault);

/// <summary>
/// One telecommunications entry of a contact (complex attribute
/// <c>telecommunications</c>): a telephone or fax number, an e-mail address,
/// a telex number and so on.
/// </summary>
/// <param name="Identifier">The number or address (<c>telecommunicationIdentifier</c>).</param>
/// <param name="Service">The service, such as Voice or Email (<c>telecommunicationService</c>), or <c>null</c>.</param>
/// <param name="Instructions">The <c>contactInstructions</c>, or <c>null</c>.</param>
public sealed record S123Telecommunication(string Identifier, S123ListedValue? Service, string? Instructions);

/// <summary>An online resource (complex attribute <c>onlineResource</c>).</summary>
/// <param name="Linkage">The URL.</param>
/// <param name="Name">The <c>nameOfResource</c>, or <c>null</c>.</param>
public sealed record S123OnlineResource(string Linkage, string? Name);

/// <summary>
/// A shore station's transmit and receive frequencies in hertz (complex
/// attribute <c>frequencyPair</c>, S-123 Feature Catalogue Edition 2.0.0).
/// </summary>
/// <param name="ShoreStationTransmitsHz">The shore station transmitter frequency, or <c>null</c>.</param>
/// <param name="ShoreStationReceivesHz">The shore station receiver frequency, or <c>null</c>.</param>
public sealed record S123FrequencyPair(long? ShoreStationTransmitsHz, long? ShoreStationReceivesHz);

/// <summary>
/// One radio channel of a <see cref="S123TransmissionDetails"/> (complex
/// attribute <c>radioChannelDetails</c>, S-123 Feature Catalogue Edition
/// 2.0.0).
/// </summary>
public sealed class S123RadioChannel
{
    /// <summary>The channel numbers (<c>communicationChannel</c>), such as <c>"16"</c> or <c>"70"</c>.</summary>
    public IReadOnlyList<string> Channels { get; init; } = [];

    /// <summary>The frequency pairs (<c>frequencyPair</c>).</summary>
    public IReadOnlyList<S123FrequencyPair> FrequencyPairs { get; init; } = [];

    /// <summary>Data transmission rates in bits per second (<c>dataTransmissionRate</c>).</summary>
    public IReadOnlyList<int> DataTransmissionRatesBps { get; init; } = [];

    /// <summary>The <c>transmissionOfTrafficLists</c> text, or <c>null</c>.</summary>
    public string? TransmissionOfTrafficLists { get; init; }

    /// <summary>The hours the channel is watched, in UTC or a service symbol such as <c>"H24"</c> (<c>hoursOfWatch</c>).</summary>
    public string? HoursOfWatch { get; init; }
}

/// <summary>
/// The days and times of one entry of a schedule (complex attribute
/// <c>timeIntervalsByDayOfWeek</c>, S-123 Feature Catalogue Edition 2.0.0).
/// </summary>
public sealed class S123TimeIntervals
{
    /// <summary>The days of week (<c>dayOfWeek</c>, 1 = Sunday … 7 = Saturday).</summary>
    public IReadOnlyList<S123ListedValue> Days { get; init; } = [];

    /// <summary>
    /// Whether <see cref="Days"/> gives the first and last day of a range
    /// (<c>dayOfWeekIsRange</c>) rather than a list.
    /// </summary>
    public bool DaysAreRange { get; init; }

    /// <summary>The start times (<c>timeOfDayStart</c>), as encoded (e.g. <c>"08:00:00Z"</c>).</summary>
    public IReadOnlyList<string> Starts { get; init; } = [];

    /// <summary>The end times (<c>timeOfDayEnd</c>), as encoded.</summary>
    public IReadOnlyList<string> Ends { get; init; } = [];
}

/// <summary>
/// One weekly schedule of a <see cref="S123ServiceHours"/> (complex attribute
/// <c>scheduleByDayOfWeek</c>, S-123 Feature Catalogue Edition 2.0.0).
/// </summary>
public sealed class S123Schedule
{
    /// <summary>The kind of schedule, such as Normal Operation or Closure (<c>categoryOfSchedule</c>), or <c>null</c>.</summary>
    public S123ListedValue? Category { get; init; }

    /// <summary>The days and times (<c>timeIntervalsByDayOfWeek</c>).</summary>
    public IReadOnlyList<S123TimeIntervals> Intervals { get; init; } = [];
}

/// <summary>
/// When a broadcast is transmitted (complex attribute
/// <c>timesOfTransmission</c>, S-123 Feature Catalogue Edition 2.0.0).
/// </summary>
public sealed class S123TransmissionTimes
{
    /// <summary>The minute past even hours a routine transmission starts, or <c>null</c>.</summary>
    public int? MinutePastEvenHours { get; init; }

    /// <summary>The minute past odd hours a routine transmission starts, or <c>null</c>.</summary>
    public int? MinutePastOddHours { get; init; }

    /// <summary>The minute past every hour a routine transmission starts, or <c>null</c>.</summary>
    public int? MinutePastEveryHour { get; init; }

    /// <summary>The times of day scheduled transmissions start (<c>transmissionTime</c>), as encoded.</summary>
    public IReadOnlyList<string> Times { get; init; } = [];
}

internal static class S123AttributeReading
{
    public static IReadOnlyList<S123FeatureName> Names(S100AttributeSet attributes) =>
        [.. attributes.GetComplex("featureName")
            .Select(n => n.SubAttributes)
            .Where(s => s.GetValueOrDefault("name") is not null)
            .Select(s => new S123FeatureName(
                s.GetValueOrDefault("name") ?? string.Empty,
                s.GetValueOrDefault("language"),
                s.GetValueOrDefault("nameUsage") == "1"))];

    public static string? PreferredName(IReadOnlyList<S123FeatureName> names) =>
        names.FirstOrDefault(n => n.IsDefault)?.Name ?? names.FirstOrDefault()?.Name;

    public static S123ListedValue? Listed(S100AttributeSet attributes, string code) =>
        S123ListedValue.From(attributes.FirstOrDefault(a => !a.IsComplex && a.Code == code && !string.IsNullOrWhiteSpace(a.Value)));

    public static IReadOnlyList<S123ListedValue> ListedValues(S100AttributeSet attributes, string code) =>
        [.. attributes.Where(a => !a.IsComplex && a.Code == code)
            .Select(S123ListedValue.From)
            .OfType<S123ListedValue>()];

    public static int? Int(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    public static long? Long(string? value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    public static double? Double(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    public static bool? Bool(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "true" or "1" => true,
        "false" or "0" => false,
        _ => null,
    };

    public static IReadOnlyList<S123Telecommunication> Telecommunications(S100AttributeSet attributes) =>
        [.. attributes.GetComplex("telecommunications")
            .Select(t => t.SubAttributes)
            .Where(s => s.GetValueOrDefault("telecommunicationIdentifier") is not null)
            .Select(s => new S123Telecommunication(
                s.GetValueOrDefault("telecommunicationIdentifier") ?? string.Empty,
                Listed(s, "telecommunicationService"),
                s.GetValueOrDefault("contactInstructions")))];

    public static IReadOnlyList<S123OnlineResource> OnlineResources(S100AttributeSet attributes) =>
        [.. attributes.GetComplex("onlineResource")
            .Select(o => o.SubAttributes)
            .Where(s => s.GetValueOrDefault("linkage") is not null)
            .Select(s => new S123OnlineResource(s.GetValueOrDefault("linkage") ?? string.Empty, s.GetValueOrDefault("nameOfResource")))];

    public static S123RadioChannel Channel(S100AttributeSet s) => new()
    {
        Channels = s.GetValues("communicationChannel"),
        FrequencyPairs = [.. s.GetComplex("frequencyPair")
            .Select(p => new S123FrequencyPair(
                Long(p.SubAttributes.GetValueOrDefault("frequencyShoreStationTransmits")),
                Long(p.SubAttributes.GetValueOrDefault("frequencyShoreStationReceives"))))
            .Where(p => p.ShoreStationTransmitsHz is not null || p.ShoreStationReceivesHz is not null)],
        DataTransmissionRatesBps = [.. s.GetValues("dataTransmissionRate").Select(Int).OfType<int>()],
        TransmissionOfTrafficLists = s.GetValueOrDefault("transmissionOfTrafficLists"),
        HoursOfWatch = s.GetValueOrDefault("hoursOfWatch"),
    };

    public static S123TimeIntervals Intervals(S100AttributeSet s) => new()
    {
        Days = ListedValues(s, "dayOfWeek"),
        DaysAreRange = Bool(s.GetValueOrDefault("dayOfWeekIsRange")) ?? false,
        Starts = s.GetValues("timeOfDayStart"),
        Ends = s.GetValues("timeOfDayEnd"),
    };

    public static S123Schedule Schedule(S100AttributeSet s) => new()
    {
        Category = Listed(s, "categoryOfSchedule"),
        Intervals = [.. s.GetComplex("timeIntervalsByDayOfWeek").Select(i => Intervals(i.SubAttributes))],
    };

    public static S123TransmissionTimes TransmissionTimes(S100AttributeSet s) => new()
    {
        MinutePastEvenHours = Int(s.GetValueOrDefault("minutePastEvenHours")),
        MinutePastOddHours = Int(s.GetValueOrDefault("minutePastOddHours")),
        MinutePastEveryHour = Int(s.GetValueOrDefault("minutePastEveryHour")),
        Times = s.GetValues("transmissionTime"),
    };
}
