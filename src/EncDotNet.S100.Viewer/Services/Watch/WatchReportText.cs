using System.Globalization;
using System.Text.RegularExpressions;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>Reports, reporting lines and the traffic log in words, for the Watch panel and the map.</summary>
internal static partial class WatchReportText
{
    /// <summary>"Overdue", "Due" or "Reported".</summary>
    /// <param name="state">Where the item stands.</param>
    public static string State(ReportItemState state) => state switch
    {
        ReportItemState.Due => Strings.Watch_Report_Due,
        ReportItemState.Overdue => Strings.Watch_Report_Overdue,
        ReportItemState.Reported => Strings.Watch_Report_Reported,
        _ => Strings.Watch_Report_NotRequired,
    };

    /// <summary>"1 report overdue".</summary>
    /// <param name="count">How many.</param>
    public static string Overdue(int count) => count == 1
        ? Strings.Watch_ReportOverdueOne
        : Format(Strings.Watch_ReportsOverdueFormat, count);

    /// <summary>How long a report has waited, in whole minutes: "8 min", or "just now".</summary>
    /// <param name="item">The item.</param>
    /// <param name="now">The time now.</param>
    public static string Waiting(ReportItem item, DateTimeOffset now)
    {
        var waited = now - item.CrossedAt;
        return waited < TimeSpan.FromMinutes(1)
            ? Strings.Watch_Report_JustNow
            : Format(Strings.Watch_MinutesFormat, Math.Floor(waited.TotalMinutes));
    }

    /// <summary>"inbound" where the line's charted flow says so, else by compass: "eastbound".</summary>
    /// <param name="line">The line, or <see langword="null"/> when it isn't known.</param>
    /// <param name="course">The vessel's course across it.</param>
    public static string Direction(ReportingLine? line, Angle course)
    {
        if (line is { IsDirectional: true, TrafficFlow: TrafficFlow.Inbound })
            return Strings.Watch_Direction_Inbound;
        if (line is { IsDirectional: true, TrafficFlow: TrafficFlow.Outbound })
            return Strings.Watch_Direction_Outbound;
        return ((int)Math.Round(course.Normalized().TotalDegrees / 90) % 4) switch
        {
            0 => Strings.Watch_Direction_Northbound,
            1 => Strings.Watch_Direction_Eastbound,
            2 => Strings.Watch_Direction_Southbound,
            _ => Strings.Watch_Direction_Westbound,
        };
    }

    /// <summary>Where to expect the report: "VHF 12, 14 · KESTREL VTS", or <see langword="null"/> when not charted.</summary>
    /// <param name="line">The line.</param>
    public static string? Expect(ReportingLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        string[] channels = [.. line.CommunicationChannels.Select(Channel).Distinct()];
        var text = VesselText.Join(
            channels.Length == 0 ? null : Format(Strings.Watch_Report_ChannelsFormat, string.Join(", ", channels)),
            line.CallSign);
        return text.Length == 0 ? null : text;
    }

    /// <summary>Who must report: "all vessels", "from 50 m" or "from 50 m or by type".</summary>
    /// <param name="rule">The rule.</param>
    public static string Rule(ReportingRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (rule.IsAll)
            return Strings.Watch_Rule_All;
        if (rule.MinimumLength is not { } length)
            return Strings.Watch_Rule_ByType;
        return Format(rule.ShipTypes.Count == 0 ? Strings.Watch_Rule_LengthFormat : Strings.Watch_Rule_LengthOrTypeFormat, length.TotalMetres);
    }

    /// <summary>Where a line came from: "Chart line", "From a point" or "Drawn".</summary>
    /// <param name="line">The line.</param>
    public static string Source(ReportingLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.IsFromPoint ? Strings.Watch_Line_FromPoint
            : line.Source is not null ? Strings.Watch_Line_FromChart
            : Strings.Watch_Drawn;
    }

    /// <summary>A traffic log entry: "KITTIWAKE crossed RP 2 Gull Point, inbound".</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="line">The line it's about, as it was then, or <see langword="null"/>.</param>
    public static string Entry(TrafficLogEntry entry, ReportingLine? line)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var vessel = VesselText.Name(entry.VesselName, ViewModels.Watch.WatchVessels.MmsiOf(entry.VesselId));
        return entry.Kind switch
        {
            TrafficLogEntryKind.LineCrossed => Format(
                Strings.Watch_Log_CrossedFormat, vessel, entry.LineName,
                entry.Course is { } course ? Direction(line, course) : null),
            TrafficLogEntryKind.AreaEntered => Format(Strings.Watch_Log_EnteredFormat, vessel, entry.SectorName ?? entry.AreaName),
            TrafficLogEntryKind.AreaExited => Format(Strings.Watch_Log_LeftFormat, vessel, entry.AreaName),
            TrafficLogEntryKind.ComplianceEntered => Format(
                Strings.Watch_Log_ComplianceEnteredFormat,
                vessel,
                entry.ComplianceRule is { } enteredRule ? WatchComplianceText.Rule(enteredRule) : Strings.Watch_Compliance_Rule_RestrictedArea,
                string.IsNullOrWhiteSpace(entry.ZoneName) ? Strings.Watch_Compliance_UnnamedZone : entry.ZoneName),
            TrafficLogEntryKind.ComplianceCleared => Format(
                Strings.Watch_Log_ComplianceClearedFormat,
                vessel,
                entry.ComplianceRule is { } clearedRule ? WatchComplianceText.Rule(clearedRule) : Strings.Watch_Compliance_Rule_RestrictedArea,
                string.IsNullOrWhiteSpace(entry.ZoneName) ? Strings.Watch_Compliance_UnnamedZone : entry.ZoneName),
            TrafficLogEntryKind.ComplianceAcknowledged => Format(
                Strings.Watch_Log_ComplianceAcknowledgedFormat,
                vessel,
                entry.ComplianceRule is { } ackRule ? WatchComplianceText.Rule(ackRule) : Strings.Watch_Compliance_Rule_RestrictedArea,
                string.IsNullOrWhiteSpace(entry.ZoneName) ? Strings.Watch_Compliance_UnnamedZone : entry.ZoneName),
            _ => Format(
                entry.Answer == ReportAnswer.NotRequired ? Strings.Watch_Log_NotRequiredFormat : Strings.Watch_Log_ReportedFormat,
                vessel, entry.LineName),
        };
    }

    private static string Format(string format, params object?[] args) => string.Format(CultureInfo.CurrentCulture, format, args);

    // Charted as "VHF0012", "[VHF0012]" or "12"; anything else is shown as charted.
    private static string Channel(string charted) =>
        VhfChannel().Match(charted) is { Success: true } match ? match.Groups[1].Value : charted;

    [GeneratedRegex(@"^\[?(?:VHF)?\s*0*(\d+[A-Z]?)\]?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VhfChannel();
}
