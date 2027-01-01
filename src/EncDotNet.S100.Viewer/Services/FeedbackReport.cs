using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using EncDotNet.S100.Viewer.Diagnostics;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Read-only snapshot of the diagnostic data the feedback reporter
/// collects automatically. Everything the dialog lists under what the report
/// contains, everything in the issue link and everything written to the
/// feedback bundle comes from this record — there is no hidden collection.
/// </summary>
/// <remarks>
/// <para>
/// The screenshot is deliberately <b>not</b> part of this model: it is a
/// separate, optional PNG that the user can preview and exclude. This
/// record contains only textual diagnostics.
/// </para>
/// <para>
/// <see cref="RecentLogs"/> is shown in the raw-data section and written to
/// the bundle as <c>logs.txt</c> (<see cref="LogsToText"/>), but is left out
/// of <see cref="ToJson"/>. Only <see cref="ToIssueText"/> goes in the issue
/// URL; the rest stays on the computer unless the user attaches the bundle.
/// Paths in the report have the user's home directory replaced with <c>~</c>.
/// </para>
/// </remarks>
internal sealed partial record FeedbackReport
{
    /// <summary>When the report was generated (UTC, ISO-8601).</summary>
    public required DateTimeOffset GeneratedUtc { get; init; }

    /// <summary>Application identity / build information.</summary>
    public required FeedbackAppInfo Application { get; init; }

    /// <summary>Operating-system and .NET runtime information.</summary>
    public required FeedbackRuntimeInfo Runtime { get; init; }

    /// <summary>Current map viewport, or <see langword="null"/> when the
    /// map has no laid-out viewport yet.</summary>
    public FeedbackViewportInfo? Viewport { get; init; }

    /// <summary>Currently-loaded datasets (may be empty).</summary>
    public required IReadOnlyList<FeedbackDatasetInfo> Datasets { get; init; }

    /// <summary>
    /// Every product's catalogues and where they come from, as Help › About
    /// shows them (catalogue-panels §6.5). Empty when not collected.
    /// </summary>
    public IReadOnlyList<FeedbackCatalogueInfo> Catalogues { get; init; } = Array.Empty<FeedbackCatalogueInfo>();

    /// <summary>The most recent unhandled error this session, or
    /// <see langword="null"/> when none was recorded.</summary>
    public FeedbackErrorInfo? LastError { get; init; }

    /// <summary>
    /// Unclean shutdowns detected from previous runs (oldest first), or an
    /// empty list when the previous run(s) exited cleanly. A crash is a far
    /// stronger signal than a recovered-from runtime error, so this channel
    /// is captured once at startup and never evicted — it is always carried
    /// in the bundle when present, independent of <see cref="LastError"/>.
    /// </summary>
    public IReadOnlyList<FeedbackCrashInfo> PreviousCrashes { get; init; } =
        Array.Empty<FeedbackCrashInfo>();

    /// <summary>
    /// Best-effort tail of the shared crash log captured when the crashes in
    /// <see cref="PreviousCrashes"/> were detected, or <see langword="null"/>
    /// when none was available or no crash was detected.
    /// </summary>
    public string? CrashLogTail { get; init; }

    /// <summary>
    /// Best-effort tail of the rolling viewer log written by the most recent
    /// session in <see cref="PreviousCrashes"/>, with the home directory
    /// replaced by <c>~</c>, or <see langword="null"/> when none was
    /// available or no crash was detected.
    /// </summary>
    public string? PreviousSessionLogTail { get; init; }

    /// <summary>
    /// The viewer's recent log entries (#1080), oldest first, from the Logs
    /// panel's buffer; empty when nothing was logged. Not serialised by
    /// <see cref="ToJson"/>: <see cref="LogsToText"/> writes them to
    /// <c>logs.txt</c> in the bundle instead.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<LogEntry> RecentLogs { get; init; } = Array.Empty<LogEntry>();

    private static readonly ReportJsonContext ReportJson = new(new JsonSerializerOptions
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    });

    /// <summary>
    /// Serialises the report to indented JSON — exactly the text shown in
    /// the dialog and written to the bundle.
    /// </summary>
    public string ToJson() => JsonSerializer.Serialize(this, ReportJson.FeedbackReport);

    /// <summary>
    /// Formats <see cref="RecentLogs"/> as plain text, one entry per line —
    /// exactly the text written to <c>logs.txt</c> in the bundle. Entries are
    /// redacted when the report is built, not here.
    /// </summary>
    public string LogsToText() => LogEntry.ToText(RecentLogs);

    /// <summary>
    /// The short technical summary filled in on the public GitHub page: the
    /// app, system and products loaded, then the latest error and crash. It
    /// leaves out the map view, dataset names and logs. An error's own text
    /// can still name a file. Always English, like the logs.
    /// </summary>
    public string ToIssueText()
    {
        var sb = new StringBuilder();
        sb.Append(Application.Name).Append(' ').Append(Application.Version)
            .Append(" (").Append(Application.Theme).Append(", ").Append(Application.Palette).Append(")\n");
        sb.Append(Runtime.OperatingSystem).Append(", ").Append(Runtime.Architecture).Append(", ")
            .Append(Runtime.FrameworkDescription).Append(", ").Append(Runtime.Culture).Append('\n');

        var products = Datasets
            .GroupBy(d => d.ProductSpec, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => string.Create(CultureInfo.InvariantCulture, $"{g.Key} x{g.Count()}"))
            .ToArray();
        sb.Append("Loaded: ").Append(products.Length == 0 ? "nothing" : string.Join(", ", products));

        if (LastError is { } error)
        {
            // StackTrace is the exception's full text, so it starts with the
            // type and message.
            sb.Append("\n\nLast error (").Append(error.Source).Append("):\n")
                .Append(error.StackTrace
                    ?? (error.ExceptionType is null ? error.Message : $"{error.ExceptionType}: {error.Message}"));
        }

        if (PreviousCrashes.Count > 0)
        {
            sb.Append("\n\nCrashed before: ")
                .AppendJoin(", ", PreviousCrashes.Select(c => c.Version ?? "unknown version"));
            if (CrashLogTail is { } tail)
                sb.Append("\nEnd of the crash log:\n").Append(LastCrashLogEntry(tail));
        }

        // The text goes in a Markdown code block.
        return sb.ToString().Trim().Replace("```", "'''", StringComparison.Ordinal);
    }

    /// <summary>The newest entry in the end of a crash log, or all of it when no entry starts there.</summary>
    private static string LastCrashLogEntry(string tail)
    {
        var starts = CrashLogEntryStart().Matches(tail);
        return starts.Count == 0 ? tail : tail[starts[^1].Index..];
    }

    /// <summary>How <see cref="CrashLog.Append"/> starts an entry.</summary>
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\S+ \[", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex CrashLogEntryStart();

    [JsonSerializable(typeof(FeedbackReport))]
    private sealed partial class ReportJsonContext : JsonSerializerContext;
}

/// <summary>A product's catalogues as in effect (catalogue-panels §6.5).</summary>
/// <param name="Spec">The product, e.g. <c>S-101</c>.</param>
/// <param name="FeatureVersion">The feature catalogue's version; null when missing or unreadable.</param>
/// <param name="FeatureSource">BuiltIn, Custom or CommandLine; null when missing.</param>
/// <param name="FeatureStatus">InUse, Error, Missing or NotRequired.</param>
/// <param name="PortrayalVersion">The portrayal catalogue's version; null when missing or unreadable.</param>
/// <param name="PortrayalSource">BuiltIn, Custom or CommandLine; null when missing.</param>
/// <param name="PortrayalStatus">InUse, Error, Missing or NotRequired.</param>
internal sealed record FeedbackCatalogueInfo(
    string Spec,
    string? FeatureVersion,
    string? FeatureSource,
    string FeatureStatus,
    string? PortrayalVersion,
    string? PortrayalSource,
    string PortrayalStatus);

/// <summary>Application identity / build information.</summary>
/// <param name="Name">Product name.</param>
/// <param name="Version">Informational/assembly version string.</param>
/// <param name="Theme">Active chrome theme (e.g. <c>Dark</c>).</param>
/// <param name="Palette">Active S-100 portrayal palette (e.g. <c>Day</c>).</param>
internal sealed record FeedbackAppInfo(
    string Name,
    string Version,
    string Theme,
    string Palette);

/// <summary>Operating-system and .NET runtime information.</summary>
/// <param name="OperatingSystem">OS description string.</param>
/// <param name="Architecture">Process architecture (e.g. <c>Arm64</c>).</param>
/// <param name="FrameworkDescription">.NET runtime description.</param>
/// <param name="Culture">Current UI culture name.</param>
internal sealed record FeedbackRuntimeInfo(
    string OperatingSystem,
    string Architecture,
    string FrameworkDescription,
    string Culture);

/// <summary>Map viewport bounds, in WGS-84 decimal degrees.</summary>
/// <param name="MinLatitude">South edge.</param>
/// <param name="MinLongitude">West edge.</param>
/// <param name="MaxLatitude">North edge.</param>
/// <param name="MaxLongitude">East edge.</param>
internal sealed record FeedbackViewportInfo(
    double MinLatitude,
    double MinLongitude,
    double MaxLatitude,
    double MaxLongitude);

/// <summary>Summary of a single loaded dataset.</summary>
/// <param name="DisplayName">User-facing dataset name (no full path).</param>
/// <param name="ProductSpec">S-1xx product spec code.</param>
/// <param name="IsVisible">Whether the dataset layer is currently shown.</param>
/// <param name="ValidationCriticalCount">Validation findings of critical severity, not counting expected ones.</param>
/// <param name="ValidationErrorCount">Validation findings of error severity, not counting expected ones.</param>
/// <param name="ValidationWarningCount">Validation findings of warning severity.</param>
internal sealed record FeedbackDatasetInfo(
    string DisplayName,
    string ProductSpec,
    bool IsVisible,
    int ValidationCriticalCount,
    int ValidationErrorCount,
    int ValidationWarningCount);

/// <summary>The most recent unhandled error.</summary>
/// <param name="TimestampUtc">When the error occurred (UTC).</param>
/// <param name="Source">Short origin label.</param>
/// <param name="ExceptionType">CLR exception type, when known.</param>
/// <param name="Message">Error message.</param>
/// <param name="StackTrace">Full exception text / stack trace.</param>
internal sealed record FeedbackErrorInfo(
    DateTimeOffset TimestampUtc,
    string Source,
    string? ExceptionType,
    string Message,
    string? StackTrace);

/// <summary>A previous session that terminated without a clean shutdown.</summary>
/// <param name="StartedUtc">When the crashed session started (UTC).</param>
/// <param name="Pid">Process id of the crashed session.</param>
/// <param name="Version">Application version string of the crashed session.</param>
internal sealed record FeedbackCrashInfo(
    DateTimeOffset StartedUtc,
    int Pid,
    string? Version);
