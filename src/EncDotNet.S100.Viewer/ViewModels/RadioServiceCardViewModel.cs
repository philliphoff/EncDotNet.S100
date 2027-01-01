using System.Globalization;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// View model of the radio card in Object Information: a
/// <see cref="RadioServiceSection"/> (for example an S-123 radio station or
/// service area) as frequency, schedule and contact rows.
/// </summary>
internal sealed class RadioServiceCardViewModel
{
    public RadioServiceCardViewModel(RadioServiceInfo service)
    {
        ArgumentNullException.ThrowIfNull(service);

        Title = Join(" · ", service.Category, service.Status);
        Frequencies = [.. service.Frequencies.Select(Frequency)];
        Schedules = [.. service.Schedules.Select(s => new RadioCardRow(Localized(s.LocalizableLabel, s.Label) ?? Strings.Pick_Radio_Schedule, Localized(s.LocalizableDetail, s.Text)))];
        Contacts = [.. service.Contacts.Select(Contact)];
    }

    /// <summary>The station or area category and status, or <c>null</c>.</summary>
    public string? Title { get; }

    /// <summary>Whether <see cref="Title"/> is shown.</summary>
    public bool HasTitle => Title is not null;

    /// <summary>One row per frequency or channel.</summary>
    public IReadOnlyList<RadioCardRow> Frequencies { get; }

    /// <summary>Whether there are frequencies.</summary>
    public bool HasFrequencies => Frequencies.Count > 0;

    /// <summary>One row per schedule.</summary>
    public IReadOnlyList<RadioCardRow> Schedules { get; }

    /// <summary>Whether there are schedules.</summary>
    public bool HasSchedules => Schedules.Count > 0;

    /// <summary>One row per contact.</summary>
    public IReadOnlyList<RadioCardRow> Contacts { get; }

    /// <summary>Whether there are contacts.</summary>
    public bool HasContacts => Contacts.Count > 0;

    private static RadioCardRow Frequency(RadioFrequencyInfo f)
    {
        var channel = f.Channel is null ? null : string.Format(CultureInfo.CurrentCulture, Strings.Pick_Radio_ChannelFormat, f.Channel);
        var value = Join(" · ", f.FrequencyText, channel) ?? Strings.Pick_Radio_Frequency;
        var detail = Join(" · ", f.Label, f.Band, f.Services.Count == 0 ? null : string.Join(", ", f.Services), f.ClassOfEmission, f.HoursOfWatch);
        return new RadioCardRow(value, detail);
    }

    private static RadioCardRow Contact(RadioContactInfo c)
    {
        var lines = new List<string?>
        {
            c.CallSign is null ? null : string.Format(CultureInfo.CurrentCulture, Strings.Pick_Radio_CallSignFormat, c.CallSign),
            c.Mmsi is null ? null : string.Format(CultureInfo.CurrentCulture, Strings.Pick_Radio_MmsiFormat, c.Mmsi),
        };
        lines.AddRange(c.Lines.Select(l => l.Service is null
            ? l.Value
            : string.Format(CultureInfo.CurrentCulture, Strings.Pick_Radio_ContactLineFormat, Localized(l.LocalizableService, l.Service), l.Value)));
        lines.Add(c.Instructions);
        return new RadioCardRow(Localized(c.LocalizableName, c.Name) ?? Strings.Pick_Radio_Contact, Join(Environment.NewLine, [.. lines]));
    }

    // A text in the UI language where a library words it, else as the dataset has it.
    private static string? Localized(LocalizableText? text, string? asGiven) => text is null ? asGiven : LocalizedText.Of(text);

    private static string? Join(string separator, params string?[] parts)
    {
        var present = parts.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        return present.Count == 0 ? null : string.Join(separator, present);
    }
}

/// <summary>A row of the radio card: a heading value and its details.</summary>
/// <param name="Name">The frequency, schedule label or contact name.</param>
/// <param name="Detail">The details, or <c>null</c>.</param>
internal sealed record RadioCardRow(string Name, string? Detail)
{
    /// <summary>Whether <see cref="Detail"/> is shown.</summary>
    public bool HasDetail => Detail is not null;
}
