using System.Globalization;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.S123.DataModel;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// Projects an S-123 feature's <see cref="S123RadioInformation"/> into the
/// product-neutral <see cref="RadioServiceInfo"/> that object information UIs
/// show as a radio card.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>
/// Frequencies: one per frequency pair of each <c>radioChannelDetails</c> of
/// each <c>TransmissionDetails</c>, labelled with the transmission's name.
/// </description></item>
/// <item><description>
/// Schedules: the feature's <c>hoursOfWatch</c>, each <c>ServiceHours</c>
/// schedule, each <c>BroadcastDetails</c>' transmission times and weekly
/// times, and each <c>RadioControlCentre</c>'s hours of watch.
/// </description></item>
/// <item><description>
/// Contacts: a radio station's own call sign and MMSI (unless a contact it
/// references carries them), each
/// <c>ContactDetails</c> (named after its authority or centre when it has no
/// name of its own) and each <c>TelemedicalAssistanceService</c>.
/// </description></item>
/// </list>
/// Times are UTC, as S-123 encodes them.
/// </remarks>
internal static class S123RadioServiceInfo
{
    public static RadioServiceInfo From(S123RadioInformation information)
    {
        ArgumentNullException.ThrowIfNull(information);
        var feature = information.Feature;

        var frequencies = new List<RadioFrequencyInfo>();
        foreach (var transmission in information.Transmissions)
        {
            var services = transmission.RadioServices.Select(s => s.Label).ToList();
            foreach (var channel in transmission.Channels)
            {
                var channelText = channel.Channels.Count == 0 ? null : string.Join(", ", channel.Channels);
                IReadOnlyList<S123FrequencyPair?> pairs = channel.FrequencyPairs.Count == 0 ? [null] : [.. channel.FrequencyPairs];
                foreach (var pair in pairs)
                {
                    frequencies.Add(new RadioFrequencyInfo(
                        transmission.Name,
                        services,
                        transmission.FrequencyBand?.Label,
                        channelText,
                        pair?.ShoreStationTransmitsHz,
                        pair?.ShoreStationReceivesHz,
                        channel.HoursOfWatch)
                    {
                        ClassOfEmission = transmission.ClassOfEmission,
                    });
                }
            }
        }

        var schedules = new List<RadioScheduleInfo>();
        var featureHours = feature switch
        {
            S123RadioStation station => station.HoursOfWatch,
            _ => feature.Attributes.GetValueOrDefault("hoursOfWatch"),
        };
        if (featureHours is not null)
            schedules.Add(Labelled("Radio_HoursOfWatch", featureHours));

        foreach (var hours in information.ServiceHours)
        {
            foreach (var schedule in hours.Schedules)
            {
                var text = string.Join("; ", schedule.Intervals.Select(FormatIntervals).Where(t => t.Length > 0));
                if (text.Length > 0)
                    schedules.Add((schedule.Category?.Label ?? hours.Name) is { } label ? new RadioScheduleInfo(label, text) : Labelled("Radio_ServiceHours", text));
            }
        }

        foreach (var broadcast in information.Broadcasts)
        {
            var broadcastSchedule = broadcast.Name is { } name ? new RadioScheduleInfo(name, string.Empty) : Labelled("Radio_Broadcast", string.Empty);
            foreach (var times in broadcast.TransmissionTimes)
            {
                if (TransmissionTimes(times) is { } text)
                    schedules.Add(broadcastSchedule with { Text = text.ToString(), LocalizableDetail = text });
            }

            foreach (var intervals in broadcast.Intervals)
            {
                if (FormatIntervals(intervals) is { Length: > 0 } text)
                    schedules.Add(broadcastSchedule with { Text = text });
            }
        }

        foreach (var centre in information.ControlCentres)
        {
            if (centre.HoursOfWatch is { } watch)
                schedules.Add(centre.Name is { } name ? new RadioScheduleInfo(name, watch) : Labelled("Radio_ControlCentre", watch));
        }

        var contacts = new List<RadioContactInfo>();
        // The station's own identifiers, unless a contact it references already
        // carries them.
        if (feature is S123RadioStation { } s && (s.CallSigns.Count > 0 || s.MmsiCodes.Count > 0)
            && !information.Contacts.Any(c => (c.Details.CallSign is { } call && s.CallSigns.Contains(call))
                || (c.Details.Mmsi is { } mmsi && s.MmsiCodes.Contains(mmsi))))
        {
            contacts.Add(new RadioContactInfo(
                s.Name,
                s.CallSigns.Count == 0 ? null : string.Join(", ", s.CallSigns),
                s.MmsiCodes.Count == 0 ? null : string.Join(", ", s.MmsiCodes),
                [],
                null));
        }

        foreach (var entry in information.Contacts)
        {
            var details = entry.Details;
            var lines = new List<RadioContactLine>();
            lines.AddRange(details.Telecommunications.Select(t => new RadioContactLine(t.Service?.Label, t.Identifier)));
            if (details.Channels.Count > 0)
                lines.Add(Line("Radio_Channel", string.Join(", ", details.Channels)));
            lines.AddRange(details.OnlineResources.Select(o => Line("Radio_Web", o.Linkage)));
            contacts.Add(new RadioContactInfo(entry.DisplayName ?? details.CallName, details.CallSign, details.Mmsi, lines, details.Instructions));
        }

        foreach (var tmas in information.TelemedicalServices)
        {
            var lines = tmas.Telecommunications.Select(t => new RadioContactLine(t.Service?.Label, t.Identifier))
                .Concat(tmas.OnlineResources.Select(o => Line("Radio_Web", o.Linkage)))
                .ToList();
            var fallback = tmas.Name is null ? PickText.Of("Radio_TelemedicalAssistance") : null;
            contacts.Add(new RadioContactInfo(tmas.Name ?? fallback?.ToString(), null, null, lines, tmas.Instructions) { LocalizableName = fallback });
        }

        return new RadioServiceInfo
        {
            Name = feature.Name,
            Category = feature switch
            {
                S123RadioStation station when station.Categories.Count > 0 => string.Join(", ", station.Categories.Select(c => c.Label)),
                S123ServiceArea area => area.Category?.Label,
                _ => null,
            },
            Status = feature.Status?.Label,
            Frequencies = frequencies,
            Schedules = schedules,
            Contacts = contacts,
        };
    }

    // A schedule and a contact line under a label of ours, not the dataset's.
    private static RadioScheduleInfo Labelled(string key, string text)
    {
        var label = PickText.Of(key);
        return new RadioScheduleInfo(label.ToString(), text) { LocalizableLabel = label };
    }

    private static RadioContactLine Line(string key, string value)
    {
        var service = PickText.Of(key);
        return new RadioContactLine(service.ToString(), value) { LocalizableService = service };
    }

    // "Monday–Friday 08:00–17:00 UTC", "Sunday", "08:00–12:00, 13:00–17:00 UTC".
    internal static string FormatIntervals(S123TimeIntervals intervals)
    {
        var days = intervals.Days.Select(d => d.Label).ToList();
        var dayText = intervals.DaysAreRange && days.Count == 2
            ? days[0] + "–" + days[1]
            : string.Join(", ", days);

        var periods = new List<string>();
        var count = Math.Max(intervals.Starts.Count, intervals.Ends.Count);
        for (var i = 0; i < count; i++)
        {
            var start = i < intervals.Starts.Count ? Time(intervals.Starts[i]) : null;
            var end = i < intervals.Ends.Count ? Time(intervals.Ends[i]) : null;
            periods.Add(end is null ? start ?? string.Empty : (start ?? string.Empty) + "–" + end);
        }

        var timeText = periods.Count == 0 ? string.Empty : string.Join(", ", periods) + " UTC";
        return string.Join(" ", new[] { dayText, timeText }.Where(t => t.Length > 0));
    }

    // "00:40, 04:40 UTC; H+05 every even hour".
    internal static string FormatTransmissionTimes(S123TransmissionTimes times) => TransmissionTimes(times)?.ToString() ?? string.Empty;

    private static LocalizableText? TransmissionTimes(S123TransmissionTimes times)
    {
        static string Minute(int minute) => minute.ToString("00", CultureInfo.InvariantCulture);
        var parts = new List<object>();
        if (times.Times.Count > 0)
            parts.Add(string.Join(", ", times.Times.Select(t => Time(t) ?? t)) + " UTC");
        if (times.MinutePastEveryHour is { } every)
            parts.Add(PickText.Of("Radio_EveryHour", Minute(every)));
        if (times.MinutePastEvenHours is { } even)
            parts.Add(PickText.Of("Radio_EveryEvenHour", Minute(even)));
        if (times.MinutePastOddHours is { } odd)
            parts.Add(PickText.Of("Radio_EveryOddHour", Minute(odd)));
        return parts.Count == 0 ? null : LocalizableText.Join("; ", parts);
    }

    // An S-100 time ("08:00:00Z", "08:00:00", "08:00") as "08:00".
    private static string? Time(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var trimmed = value.Trim();
        return trimmed.Length >= 5 && trimmed[2] == ':' ? trimmed[..5] : trimmed;
    }
}
