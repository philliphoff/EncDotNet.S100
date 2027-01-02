using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using EncDotNet.S100.Viewer.Diagnostics;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>What the user wants to say.</summary>
internal enum FeedbackKind
{
    /// <summary>Something went wrong.</summary>
    Problem,

    /// <summary>Something could be better.</summary>
    Idea,

    /// <summary>The user wants to know something.</summary>
    Question,
}

/// <summary>
/// What SoundCharts knows that could help with a report, before it's cut down
/// and worded by <see cref="FeedbackReport.From"/>.
/// </summary>
internal sealed record FeedbackSnapshot
{
    /// <summary>The app's name and full version.</summary>
    public required string Application { get; init; }

    /// <summary>The operating system and its version.</summary>
    public required string OperatingSystem { get; init; }

    /// <summary>The process architecture, such as <c>Arm64</c>.</summary>
    public required string Architecture { get; init; }

    /// <summary>The .NET runtime.</summary>
    public required string Framework { get; init; }

    /// <summary>The language of the app.</summary>
    public required string Language { get; init; }

    /// <summary>What draws the map, such as <c>Metal</c>; null before the first frame.</summary>
    public string? GraphicsBackend { get; init; }

    /// <summary>The bounds of the active map; null before it's laid out.</summary>
    public FeedbackMapArea? MapArea { get; init; }

    /// <summary>The loaded datasets.</summary>
    public IReadOnlyList<FeedbackDataset> Datasets { get; init; } = [];

    /// <summary>Catalogues that aren't the built-in ones, or that failed, each on a line of its own.</summary>
    public IReadOnlyList<string> UnusualCatalogues { get; init; } = [];

    /// <summary>The code of the error the user reports, when they started from its notification.</summary>
    public string? ReportedError { get; init; }

    /// <summary>The latest unhandled error of this session.</summary>
    public LastErrorRecord? LastError { get; init; }

    /// <summary>The versions of earlier sessions that ended in a crash, oldest first; null for an unknown one.</summary>
    public IReadOnlyList<string?> CrashedVersions { get; init; } = [];

    /// <summary>The end of the crash log, when there were crashes.</summary>
    public string? CrashLogTail { get; init; }

    /// <summary>The end of the newest crashed session's log.</summary>
    public string? CrashedSessionLogTail { get; init; }

    /// <summary>This session's log messages, oldest first.</summary>
    public IReadOnlyList<LogEntry> Logs { get; init; } = [];
}

/// <summary>The bounds of a map, in WGS-84 decimal degrees.</summary>
internal sealed record FeedbackMapArea(double South, double West, double North, double East);

/// <summary>A loaded dataset.</summary>
/// <param name="Name">Its name in the Datasets panel.</param>
/// <param name="Product">Its product, such as <c>S-101</c>.</param>
/// <param name="IsVisible">Whether the active map shows it.</param>
internal sealed record FeedbackDataset(string Name, string Product, bool IsVisible);

/// <summary>
/// The texts a feedback report can have. The dialog shows each of them for the
/// user to change, and nothing that isn't shown there is sent or saved.
/// </summary>
/// <remarks>
/// Error and log text goes through <see cref="FeedbackRedactor"/>. It's always
/// English, like the logs, because the project's maintainers read it.
/// </remarks>
internal sealed partial record FeedbackReport
{
    /// <summary>How many log messages <see cref="Logs"/> has at most, from each of this session and a crashed one.</summary>
    internal const int MaxLogEntries = 200;

    /// <summary>The app and its version: all that an idea or a question needs.</summary>
    public required string Version { get; init; }

    /// <summary>What a problem needs: versions, the kinds of data loaded, and the latest error and crash.</summary>
    public required string ProblemDetails { get; init; }

    /// <summary>The map area, rounded outwards to tenths of a degree; null when there's no map yet.</summary>
    public string? MapArea { get; init; }

    /// <summary>The names of the loaded datasets; null when none is loaded.</summary>
    public string? DatasetNames { get; init; }

    /// <summary>Recent warnings and errors; null when there are none.</summary>
    public string? Logs { get; init; }

    /// <summary>Words a report, leaving out what it must never carry.</summary>
    /// <param name="snapshot">What SoundCharts knows.</param>
    public static FeedbackReport From(FeedbackSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return new FeedbackReport
        {
            Version = snapshot.Application,
            ProblemDetails = DescribeProblem(snapshot),
            MapArea = snapshot.MapArea is { } area ? DescribeArea(area) : null,
            DatasetNames = snapshot.Datasets.Count == 0
                ? null
                : string.Join('\n', snapshot.Datasets.Select(d =>
                    $"{d.Product} {FeedbackRedactor.Redact(d.Name)}{(d.IsVisible ? "" : " (hidden)")}")),
            Logs = DescribeLogs(snapshot),
        };
    }

    private static string DescribeProblem(FeedbackSnapshot snapshot)
    {
        var sb = new StringBuilder();
        sb.Append(snapshot.Application).Append('\n')
            .AppendJoin(", ", snapshot.OperatingSystem, snapshot.Architecture, snapshot.Framework, snapshot.Language);
        if (snapshot.ReportedError is { } reported)
            sb.Append("\nReported error: ").Append(reported);
        if (snapshot.GraphicsBackend is { } graphics)
            sb.Append("\nGraphics: ").Append(graphics);

        var products = snapshot.Datasets
            .GroupBy(d => d.Product, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => string.Create(CultureInfo.InvariantCulture, $"{g.Key} x{g.Count()}"))
            .ToArray();
        sb.Append("\nLoaded: ").Append(products.Length == 0 ? "nothing" : string.Join(", ", products));

        foreach (var catalogue in snapshot.UnusualCatalogues)
            sb.Append("\nCatalogue: ").Append(catalogue);

        if (snapshot.LastError is { } error)
        {
            sb.Append("\n\nLast error");
            if (error.Code is { } code)
                sb.Append(' ').Append(code);

            // StackTrace is the exception's full text, so it starts with the
            // type and message.
            sb.Append(" (").Append(error.Source).Append("):\n")
                .Append(FeedbackRedactor.Redact(error.StackTrace
                    ?? (error.ExceptionType is null ? error.Message : $"{error.ExceptionType}: {error.Message}")).Trim());
        }

        if (snapshot.CrashedVersions.Count > 0)
        {
            sb.Append("\n\nCrashed before: ")
                .AppendJoin(", ", snapshot.CrashedVersions.Select(v => v ?? "unknown version"));
            if (snapshot.CrashLogTail is { } tail)
                sb.Append("\nEnd of the crash log:\n").Append(FeedbackRedactor.Redact(LastCrashLogEntry(tail)).Trim());
        }

        return sb.ToString();
    }

    private static string DescribeArea(FeedbackMapArea area)
    {
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{Down(area.South):0.0} to {Up(area.North):0.0} latitude, {Down(area.West):0.0} to {Up(area.East):0.0} longitude");

        static double Down(double degrees) => Math.Floor(degrees * 10) / 10;
        static double Up(double degrees) => Math.Ceiling(degrees * 10) / 10;
    }

    private static string? DescribeLogs(FeedbackSnapshot snapshot)
    {
        var sb = new StringBuilder();
        if (snapshot.CrashedSessionLogTail is { } crashed)
        {
            var entries = Entries(crashed, LogFileEntryStart())
                .Where(e => e.Contains("] ", StringComparison.Ordinal) && IsProblem(e))
                .TakeLast(MaxLogEntries)
                .ToArray();
            if (entries.Length > 0)
                sb.Append("Before the crash:\n").Append(FeedbackRedactor.Redact(string.Concat(entries)).Trim()).Append("\n\n");
        }

        LogEntry[] current = [.. snapshot.Logs.Where(e => e.Level >= LogLevel.Warning).TakeLast(MaxLogEntries)];
        if (current.Length > 0)
        {
            if (sb.Length > 0)
                sb.Append("This session:\n");
            sb.Append(LogEntry.ToText(current, FeedbackRedactor.Redact));
        }

        var text = sb.ToString().Trim();
        return text.Length == 0 ? null : text;

        static bool IsProblem(string entry) =>
            LogFileEntryStart().Match(entry).Groups["level"].Value is "Warning" or "Error" or "Critical";
    }

    /// <summary>The newest entry in the end of a crash log, or all of it when no entry starts there.</summary>
    private static string LastCrashLogEntry(string tail) => Entries(tail, CrashLogEntryStart()).LastOrDefault() ?? tail;

    /// <summary>Splits a log where entries start; text before the first start, the rest of a cut entry, is left out.</summary>
    private static IEnumerable<string> Entries(string log, Regex start)
    {
        var starts = start.Matches(log);
        for (var i = 0; i < starts.Count; i++)
            yield return log[starts[i].Index..(i + 1 < starts.Count ? starts[i + 1].Index : log.Length)];
    }

    /// <summary>How <see cref="CrashLog.Append"/> starts an entry.</summary>
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\S+ \[", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex CrashLogEntryStart();

    /// <summary>How <see cref="FileLoggerProvider.FormatLine"/> starts an entry.</summary>
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\S+ \[(?<level>[A-Za-z]+)\] ", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex LogFileEntryStart();
}

/// <summary>A report as the user left it in the dialog: exactly what's sent, copied or saved.</summary>
/// <param name="Kind">What the user wants to say.</param>
/// <param name="Message">The user's own words.</param>
/// <param name="Details">The technical details, with the map area and dataset names if chosen.</param>
/// <param name="Logs">Recent warnings and errors, if chosen. They're too long for the GitHub link, so they go in a file.</param>
/// <param name="ScreenshotPng">The screenshot, if chosen.</param>
internal sealed record FeedbackDraft(
    FeedbackKind Kind,
    string Message,
    string Details,
    string? Logs,
    byte[]? ScreenshotPng)
{
    /// <summary>The whole report as text, apart from the screenshot.</summary>
    public string ToText()
    {
        var sb = new StringBuilder();
        sb.Append(Kind).Append("\n\n").Append(Message.Trim());
        if (!string.IsNullOrWhiteSpace(Details))
            sb.Append("\n\n--- Technical details ---\n").Append(Details.Trim());
        if (!string.IsNullOrWhiteSpace(Logs))
            sb.Append("\n\n--- Recent warnings and errors ---\n").Append(Logs.Trim());
        return sb.Append('\n').ToString();
    }
}
