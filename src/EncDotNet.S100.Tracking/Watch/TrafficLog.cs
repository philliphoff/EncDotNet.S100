using System.Globalization;
using System.Text;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// The session's traffic log: every reporting-line crossing, area entry and
/// area exit, operator answer, and compliance event, with their times.
/// </summary>
/// <remarks>
/// <para>
/// The traffic log of the shore watch design (design note
/// <c>vts-watch-ux.md</c>, P4). It is kept in memory only and is gone after a
/// restart (decision Q5); <see cref="WriteCsv"/> exports it.
/// </para>
/// <para>
/// The log is safe to use from several threads.
/// </para>
/// </remarks>
public sealed class TrafficLog
{
    /// <summary>The CSV header <see cref="WriteCsv"/> writes, in column order.</summary>
    public static readonly IReadOnlyList<string> CsvColumns =
    [
        "time", "event", "vessel_id", "vessel_name", "area_id", "area", "sector",
        "line_id", "line", "latitude", "longitude", "course", "report_required",
        "answer", "report_item_id", "zone_id", "zone", "compliance_rule",
        "compliance_severity", "summary",
    ];

    private readonly List<TrafficLogEntry> _entries = [];
    private readonly Lock _gate = new();

    /// <summary>Raised after an entry is added, on the thread that added it.</summary>
    public event EventHandler<TrafficLogEntry>? EntryAdded;

    /// <summary>The entries, in the order they were added; a snapshot.</summary>
    public IReadOnlyList<TrafficLogEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return _entries.ToArray();
            }
        }
    }

    /// <summary>How many entries the log holds.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>Adds an entry.</summary>
    /// <param name="entry">The entry.</param>
    public void Add(TrafficLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            _entries.Add(entry);
        }

        EntryAdded?.Invoke(this, entry);
    }

    /// <summary>Records a compliance lifecycle event and returns the created entry.</summary>
    /// <param name="kind">
    /// The compliance event kind: <see cref="TrafficLogEntryKind.ComplianceEntered"/>,
    /// <see cref="TrafficLogEntryKind.ComplianceCleared"/>, or
    /// <see cref="TrafficLogEntryKind.ComplianceAcknowledged"/>.
    /// </param>
    /// <param name="violation">The compliance violation.</param>
    /// <param name="time">When the event occurred.</param>
    /// <returns>The recorded <see cref="TrafficLogEntry"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="violation"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a compliance event kind.</exception>
    public TrafficLogEntry RecordCompliance(
        TrafficLogEntryKind kind,
        ComplianceViolation violation,
        DateTimeOffset time)
    {
        var entry = TrafficLogEntry.ForCompliance(kind, violation, time);
        Add(entry);
        return entry;
    }

    /// <summary>Empties the log.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
        }
    }

    /// <summary>
    /// Writes the log as CSV (RFC 4180): a header of <see cref="CsvColumns"/>,
    /// then one row per entry in the order added.
    /// </summary>
    /// <remarks>
    /// Times are ISO 8601 in UTC; numbers use the invariant culture, positions
    /// in decimal degrees (WGS 84) and course in degrees from true north.
    /// Booleans are <c>true</c>/<c>false</c>; an empty field is unknown or
    /// doesn't apply. Text that a spreadsheet would read as a formula (it
    /// starts with <c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>, a tab or a carriage
    /// return, as an AIS name may) is written with a leading apostrophe.
    /// </remarks>
    /// <param name="writer">Where to write.</param>
    public void WriteCsv(TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Write(string.Join(",", CsvColumns));
        writer.Write("\r\n");
        foreach (var entry in Entries)
        {
            WriteRow(writer, entry);
        }
    }

    /// <summary>The log as CSV, as <see cref="WriteCsv"/> writes it.</summary>
    /// <returns>The CSV text.</returns>
    public string ToCsv()
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        WriteCsv(writer);
        return writer.ToString();
    }

    private static void WriteRow(TextWriter writer, TrafficLogEntry entry)
    {
        string?[] fields =
        [
            entry.Time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            Kind(entry.Kind),
            Text(entry.VesselId.Value),
            Text(entry.VesselName),
            Text(entry.AreaId),
            Text(entry.AreaName),
            Text(entry.SectorName),
            Text(entry.LineId),
            Text(entry.LineName),
            entry.Position?.Latitude.ToString("0.######", CultureInfo.InvariantCulture),
            entry.Position?.Longitude.ToString("0.######", CultureInfo.InvariantCulture),
            entry.Course?.Normalized().TotalDegrees.ToString("0.#", CultureInfo.InvariantCulture),
            entry.ReportRequired switch { true => "true", false => "false", null => null },
            entry.Answer switch { ReportAnswer.Reported => "reported", ReportAnswer.NotRequired => "not_required", _ => null },
            Text(entry.ReportItemId),
            Text(entry.ZoneId),
            Text(entry.ZoneName),
            entry.ComplianceRule is { } rule ? FormatRule(rule) : null,
            entry.ComplianceSeverity is { } severity ? FormatSeverity(severity) : null,
            Text(entry.Summary),
        ];

        var row = new StringBuilder();
        for (var i = 0; i < fields.Length; i++)
        {
            if (i > 0)
            {
                row.Append(',');
            }

            row.Append(Quote(fields[i]));
        }

        row.Append("\r\n");
        writer.Write(row.ToString());
    }

    private static string Kind(TrafficLogEntryKind kind) => kind switch
    {
        TrafficLogEntryKind.LineCrossed => "crossing",
        TrafficLogEntryKind.AreaEntered => "entry",
        TrafficLogEntryKind.AreaExited => "exit",
        TrafficLogEntryKind.ReportAnswered => "answer",
        TrafficLogEntryKind.ComplianceEntered => "compliance_entered",
        TrafficLogEntryKind.ComplianceCleared => "compliance_cleared",
        TrafficLogEntryKind.ComplianceAcknowledged => "compliance_acknowledged",
        _ => kind.ToString(),
    };

    private static string FormatRule(ComplianceRuleKind rule) => rule switch
    {
        ComplianceRuleKind.TssWrongWay => "tss_wrong_way",
        ComplianceRuleKind.TssObliqueCrossing => "tss_oblique_crossing",
        ComplianceRuleKind.SeparationZoneIncursion => "separation_zone_incursion",
        ComplianceRuleKind.SpeedLimit => "speed_limit",
        ComplianceRuleKind.EntryProhibited => "entry_prohibited",
        ComplianceRuleKind.AnchoringOrStoppingProhibited => "anchoring_or_stopping_prohibited",
        ComplianceRuleKind.FishingProhibited => "fishing_prohibited",
        ComplianceRuleKind.RestrictedArea => "restricted_area",
        ComplianceRuleKind.NavigationalWarning => "navigational_warning",
        ComplianceRuleKind.EntryRestricted => "entry_restricted",
        ComplianceRuleKind.DimensionLimit => "dimension_limit",
        ComplianceRuleKind.UnderKeelClearance => "under_keel_clearance",
        ComplianceRuleKind.GroundingAhead => "grounding_ahead",
        _ => rule.ToString(),
    };

    private static string FormatSeverity(ComplianceSeverity severity) => severity switch
    {
        ComplianceSeverity.Caution => "caution",
        ComplianceSeverity.Warning => "warning",
        ComplianceSeverity.Critical => "critical",
        _ => severity.ToString(),
    };

    // Free text: neutralise a leading formula character.
    private static string? Text(string? value) =>
        value is { Length: > 0 } && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + value : value;

    private static string Quote(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.AsSpan().IndexOfAny(",\"\r\n") >= 0
            ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : value;
    }
}
