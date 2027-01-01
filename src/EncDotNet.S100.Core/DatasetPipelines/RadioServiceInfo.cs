using System.Globalization;
using System.Text.Json.Serialization;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// One radio frequency or channel of a radio service, for object information
/// UIs.
/// </summary>
/// <param name="Label">What the frequency is for, such as a transmission's name (<c>"NAVTEX 518 kHz"</c>), or <c>null</c>.</param>
/// <param name="Services">The radio services on it, such as <c>"Digital Selective Calling"</c>.</param>
/// <param name="Band">The frequency band, such as <c>"VHF"</c>, or <c>null</c>.</param>
/// <param name="Channel">The channel number or numbers, such as <c>"16"</c>, or <c>null</c>.</param>
/// <param name="TransmitHz">The shore station's transmit frequency in hertz, or <c>null</c>.</param>
/// <param name="ReceiveHz">The shore station's receive frequency in hertz, or <c>null</c>.</param>
/// <param name="HoursOfWatch">When the frequency is watched, such as <c>"H24"</c>, or <c>null</c>.</param>
public sealed record RadioFrequencyInfo(
    string? Label,
    IReadOnlyList<string> Services,
    string? Band,
    string? Channel,
    long? TransmitHz,
    long? ReceiveHz,
    string? HoursOfWatch)
{
    /// <summary>The class of emission, such as <c>"F1B"</c>, or <c>null</c>.</summary>
    public string? ClassOfEmission { get; init; }

    /// <summary>
    /// The frequencies as a mariner reads them: the transmit frequency, and
    /// the receive frequency after a slash when it differs, each in kHz below
    /// 30 MHz and in MHz above (e.g. <c>"518 kHz"</c>, <c>"156.525 MHz"</c>);
    /// or <c>null</c> when neither is given.
    /// </summary>
    [JsonIgnore]
    public string? FrequencyText
    {
        get
        {
            var transmit = Format(TransmitHz);
            var receive = Format(ReceiveHz);
            if (transmit is null)
                return receive;
            return receive is null || receive == transmit ? transmit : transmit + " / " + receive;
        }
    }

    private static string? Format(long? hz) => hz switch
    {
        null => null,
        >= 30_000_000 => string.Format(CultureInfo.InvariantCulture, "{0:0.###} MHz", hz.Value / 1_000_000d),
        _ => string.Format(CultureInfo.InvariantCulture, "{0:0.###} kHz", hz.Value / 1_000d),
    };
}

/// <summary>A schedule line of a radio service: service hours, transmission times or hours of watch.</summary>
/// <param name="Label">What the schedule is for, such as <c>"Normal Operation"</c> or a broadcast's name, or <c>null</c>.</param>
/// <param name="Text">The schedule, such as <c>"Monday–Friday 08:00–17:00 UTC"</c>.</param>
public sealed record RadioScheduleInfo(string? Label, string Text)
{
    /// <summary><see cref="Label"/> when this library words it, for hosts that show it in another language.</summary>
    [JsonIgnore]
    public LocalizableText? LocalizableLabel { get; init; }

    /// <summary><see cref="Text"/> when this library words it, for hosts that show it in another language.</summary>
    [JsonIgnore]
    public LocalizableText? LocalizableDetail { get; init; }
}

/// <summary>One way of reaching a radio contact, such as a telephone number or e-mail address.</summary>
/// <param name="Service">The service, such as <c>"Voice"</c> or <c>"Email"</c>, or <c>null</c>.</param>
/// <param name="Value">The number, address or URL.</param>
public sealed record RadioContactLine(string? Service, string Value)
{
    /// <summary><see cref="Service"/> when this library words it, for hosts that show it in another language.</summary>
    [JsonIgnore]
    public LocalizableText? LocalizableService { get; init; }
}

/// <summary>A contact of a radio service: a station, coast radio, rescue centre or authority.</summary>
/// <param name="Name">The contact's name, or <c>null</c>.</param>
/// <param name="CallSign">The call sign, or <c>null</c>.</param>
/// <param name="Mmsi">The MMSI, or <c>null</c>.</param>
/// <param name="Lines">The telephone numbers, e-mail addresses, web addresses and channels.</param>
/// <param name="Instructions">How to make contact, or <c>null</c>.</param>
public sealed record RadioContactInfo(
    string? Name,
    string? CallSign,
    string? Mmsi,
    IReadOnlyList<RadioContactLine> Lines,
    string? Instructions)
{
    /// <summary><see cref="Name"/> when this library words it, for hosts that show it in another language.</summary>
    [JsonIgnore]
    public LocalizableText? LocalizableName { get; init; }
}

/// <summary>
/// The radio information of a picked feature, projected for object
/// information UIs: its frequencies and channels, schedules and contacts.
/// Products whose features carry radio services, such as S-123 Marine Radio
/// Services, fill it from the information types the feature references.
/// </summary>
public sealed record RadioServiceInfo
{
    /// <summary>The feature's name, or <c>null</c>.</summary>
    public string? Name { get; init; }

    /// <summary>What kind of station or area it is, such as <c>"Radio Telephone Station"</c>, or <c>null</c>.</summary>
    public string? Category { get; init; }

    /// <summary>Its status, such as <c>"Permanent"</c>, or <c>null</c>.</summary>
    public string? Status { get; init; }

    /// <summary>The frequencies and channels.</summary>
    public IReadOnlyList<RadioFrequencyInfo> Frequencies { get; init; } = [];

    /// <summary>The schedules: service hours, transmission times and hours of watch.</summary>
    public IReadOnlyList<RadioScheduleInfo> Schedules { get; init; } = [];

    /// <summary>The contacts.</summary>
    public IReadOnlyList<RadioContactInfo> Contacts { get; init; } = [];

    /// <summary>Whether there are no frequencies, schedules or contacts.</summary>
    [JsonIgnore]
    public bool IsEmpty => Frequencies.Count == 0 && Schedules.Count == 0 && Contacts.Count == 0;
}

/// <summary>
/// The radio information of a feature (<see cref="RadioServiceInfo"/>):
/// frequencies, schedules and contacts. Object Information shows it as a
/// radio card.
/// </summary>
/// <param name="Service">The radio information.</param>
public sealed record RadioServiceSection(RadioServiceInfo Service) : PickSection
{
    /// <summary>The kind of a <see cref="RadioServiceSection"/>.</summary>
    public const string KindName = "radio-service";

    /// <inheritdoc />
    [JsonIgnore]
    public override string Kind => KindName;

    /// <inheritdoc />
    public override IReadOnlyList<PickAttribute> ToRows()
    {
        var rows = new List<PickAttribute>();
        foreach (var f in Service.Frequencies)
        {
            var parts = new[] { f.FrequencyText, f.Channel is null ? null : "Ch " + f.Channel, f.Band, string.Join(", ", f.Services), f.HoursOfWatch }
                .Where(p => !string.IsNullOrWhiteSpace(p));
            Add("frequency", f.Label is null ? "Frequency" : "Frequency (" + f.Label + ")", string.Join(", ", parts));
        }

        foreach (var s in Service.Schedules)
            Add("schedule", s.Label is null ? "Schedule" : "Schedule (" + s.Label + ")", s.Text);

        foreach (var c in Service.Contacts)
        {
            var parts = new[] { c.CallSign, c.Mmsi is null ? null : "MMSI " + c.Mmsi }
                .Concat(c.Lines.Select(l => l.Service is null ? l.Value : l.Service + " " + l.Value))
                .Where(p => !string.IsNullOrWhiteSpace(p));
            Add("contact", c.Name ?? "Contact", string.Join(", ", parts));
        }

        return rows;

        void Add(string code, string name, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                rows.Add(new PickAttribute { Code = code, Name = name, RawValue = value });
        }
    }
}
