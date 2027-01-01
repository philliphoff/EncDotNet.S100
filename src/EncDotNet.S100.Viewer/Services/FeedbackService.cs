using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using EncDotNet.S100.Viewer.Diagnostics;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Default <see cref="IFeedbackService"/>. Gathers diagnostics from the
/// live view-models/services, captures an application screenshot, writes
/// a feedback bundle (zip) to a temp folder, and opens a prefilled
/// GitHub new-issue page.
/// </summary>
internal sealed class FeedbackService : IFeedbackService
{
    /// <summary>
    /// Target repository for feedback issues, in <c>owner/repo</c> form.
    /// </summary>
    private const string GitHubRepository = "philliphoff/EncDotNet.S100";

    /// <summary>
    /// Longest issue URL to open. GitHub answers a longer one with an error,
    /// and when the user isn't signed in it puts the whole URL, escaped again,
    /// into its sign-in link, which failed from about 5,000 characters when
    /// measured (January 2027). What doesn't fit is in the saved ZIP.
    /// </summary>
    internal const int MaxIssueUrlLength = 3500;

    /// <summary>
    /// Most of <see cref="MaxIssueUrlLength"/>, in escaped characters, that
    /// the user's message takes, so that there's room for the error.
    /// </summary>
    private const int MaxEscapedMessageLength = 2000;

    /// <summary>Ends a text that was cut to fit the issue URL.</summary>
    private const string CutMarker = "\n… (shortened; the full text is in the report ZIP)";

    private readonly DatasetsViewModel _datasets;
    private readonly IMapViewportNotifier _viewport;
    private readonly IActiveMap _activeMap;
    private readonly ILastErrorTracker _errors;
    private readonly ICrashHistory _crashes;
    private readonly IThemeService _theme;
    private readonly ViewerSettingsService _settings;
    private readonly IAppScreenshotProvider _screenshot;
    private readonly ICapabilityAccessor<IImageRenderer> _mapRendererAccessor;
    private readonly LogBuffer? _logs;
    private readonly CatalogueRegistry? _catalogues;

    public FeedbackService(
        DatasetsViewModel datasets,
        IMapViewportNotifier viewport,
        IActiveMap activeMap,
        ILastErrorTracker errors,
        ICrashHistory crashes,
        IThemeService theme,
        ViewerSettingsService settings,
        IAppScreenshotProvider screenshot,
        ICapabilityAccessor<IImageRenderer> mapRendererAccessor,
        LogBuffer? logs,
        CatalogueRegistry? catalogues = null)
    {
        ArgumentNullException.ThrowIfNull(datasets);
        ArgumentNullException.ThrowIfNull(viewport);
        ArgumentNullException.ThrowIfNull(activeMap);
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(crashes);
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(screenshot);
        ArgumentNullException.ThrowIfNull(mapRendererAccessor);

        _datasets = datasets;
        _viewport = viewport;
        _activeMap = activeMap;
        _errors = errors;
        _crashes = crashes;
        _theme = theme;
        _settings = settings;
        _screenshot = screenshot;
        _mapRendererAccessor = mapRendererAccessor;
        _logs = logs;
        _catalogues = catalogues;
    }

    /// <inheritdoc />
    public async Task<FeedbackCollectResult> CollectAsync(CancellationToken cancellationToken = default)
    {
        var report = BuildReport();
        var screenshot = await CaptureScreenshotAsync(cancellationToken).ConfigureAwait(false);
        return new FeedbackCollectResult(report, screenshot);
    }

    /// <summary>
    /// Builds the textual diagnostic snapshot. Pure and synchronous so it
    /// can be unit-tested and called on the UI thread (it only reads
    /// view-model state).
    /// </summary>
    public FeedbackReport BuildReport()
    {
        var assembly = typeof(FeedbackService).Assembly;
        var version =
            assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "0.0.0";

        var app = new FeedbackAppInfo(
            Name: Strings.Window_Title,
            Version: version,
            Theme: _theme.Current.ToString(),
            Palette: _settings.SelectedPalette.ToString());

        var runtime = new FeedbackRuntimeInfo(
            OperatingSystem: RuntimeInformation.OSDescription.Trim(),
            Architecture: RuntimeInformation.ProcessArchitecture.ToString(),
            FrameworkDescription: RuntimeInformation.FrameworkDescription.Trim(),
            Culture: CultureInfo.CurrentUICulture.Name);

        FeedbackViewportInfo? viewport = null;
        if (_viewport.Current is { } v)
        {
            viewport = new FeedbackViewportInfo(
                MinLatitude: v.MinLatitude,
                MinLongitude: v.MinLongitude,
                MaxLatitude: v.MaxLatitude,
                MaxLongitude: v.MaxLongitude);
        }

        var datasets = new List<FeedbackDatasetInfo>();
        foreach (var entry in _datasets.Entries)
        {
            datasets.Add(new FeedbackDatasetInfo(
                DisplayName: entry.DisplayName,
                ProductSpec: entry.ProductSpec,
                // The map the user reports on is the active one, whose view
                // the report carries too (split map step 2 §2.6).
                IsVisible: _activeMap.Shows(entry),
                ValidationCriticalCount: entry.ValidationCriticalCount,
                ValidationErrorCount: entry.ValidationErrorCount,
                ValidationWarningCount: entry.ValidationWarningCount));
        }

        FeedbackErrorInfo? lastError = null;
        if (_errors.Current is { } e)
        {
            lastError = new FeedbackErrorInfo(
                TimestampUtc: e.TimestampUtc,
                Source: e.Source,
                ExceptionType: e.ExceptionType,
                Message: e.Message,
                StackTrace: e.StackTrace);
        }

        var previousCrashes = new List<FeedbackCrashInfo>();
        foreach (var crash in _crashes.Crashes)
        {
            previousCrashes.Add(new FeedbackCrashInfo(
                StartedUtc: new DateTimeOffset(
                    DateTime.SpecifyKind(crash.StartedUtc, DateTimeKind.Utc)),
                Pid: crash.Pid,
                Version: crash.Version));
        }

        var report = new FeedbackReport
        {
            GeneratedUtc = DateTimeOffset.UtcNow,
            Application = app,
            Runtime = runtime,
            Viewport = viewport,
            Datasets = datasets,
            Catalogues = _catalogues is null ? [] : DescribeCatalogues(_catalogues),
            LastError = lastError,
            PreviousCrashes = previousCrashes,
            CrashLogTail = _crashes.HasCrashes ? _crashes.CrashLogTail : null,
            PreviousSessionLogTail = _crashes.HasCrashes ? _crashes.PreviousSessionLogTail : null,
        };
        return Redacted(report, _logs?.Snapshot() ?? Array.Empty<LogEntry>(), HomePathRedactor.Redact);
    }

    /// <summary>Every product's catalogues, as Help › About lists them (catalogue-panels §6.5).</summary>
    internal static IReadOnlyList<FeedbackCatalogueInfo> DescribeCatalogues(CatalogueRegistry registry) =>
        [.. registry.Products.Select(p => new FeedbackCatalogueInfo(
            p.Spec,
            p.Feature.Source?.Metadata?.Version,
            p.Feature.Source?.Origin.ToString(),
            p.Feature.Status.ToString(),
            p.Portrayal.Source?.Metadata?.Version,
            p.Portrayal.Source?.Origin.ToString(),
            p.Portrayal.Status.ToString()))];

    /// <summary>
    /// Adds <paramref name="recentLogs"/> to <paramref name="report"/> and
    /// runs <paramref name="redact"/> (which replaces the home directory with
    /// <c>~</c> in the app) over every free-text field that can hold a path:
    /// the log messages and exceptions, the last error and the crash-log tail.
    /// </summary>
    internal static FeedbackReport Redacted(
        FeedbackReport report,
        IReadOnlyList<LogEntry> recentLogs,
        Func<string, string> redact)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(recentLogs);
        ArgumentNullException.ThrowIfNull(redact);

        var logs = new LogEntry[recentLogs.Count];
        for (var i = 0; i < logs.Length; i++)
        {
            var entry = recentLogs[i];
            logs[i] = entry with
            {
                Message = redact(entry.Message),
                Exception = entry.Exception is null ? null : redact(entry.Exception),
            };
        }

        return report with
        {
            RecentLogs = logs,
            Datasets = [.. report.Datasets.Select(d => d with { DisplayName = redact(d.DisplayName) })],
            LastError = report.LastError is { } error
                ? error with
                {
                    Message = redact(error.Message),
                    StackTrace = error.StackTrace is null ? null : redact(error.StackTrace),
                }
                : null,
            CrashLogTail = report.CrashLogTail is null ? null : redact(report.CrashLogTail),
            PreviousSessionLogTail = report.PreviousSessionLogTail is null ? null : redact(report.PreviousSessionLogTail),
        };
    }

    private async Task<byte[]?> CaptureScreenshotAsync(CancellationToken cancellationToken)
    {
        try
        {
            var window = await _screenshot.CapturePngAsync(cancellationToken).ConfigureAwait(false);
            if (window is { Length: > 0 })
                return window;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Fall through to the map-only snapshot.
        }

        // Fallback: capture just the map if the window could not be rendered.
        var renderer = _mapRendererAccessor.Current;
        if (renderer is null)
            return null;

        try
        {
            return await renderer.RenderToPngAsync(1280, 800, 1.0, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<FeedbackSubmitResult> SubmitAsync(
        FeedbackSubmitRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var json = request.Report.ToJson();
        var logsText = request.Report.LogsToText();
        var userMessage = request.UserMessage?.Trim() ?? string.Empty;

        var hasScreenshot = request.ScreenshotPng is { Length: > 0 };

        var (bundlePath, screenshotPath) = await Task.Run(
            () => WriteArtifacts(json, userMessage, request.ScreenshotPng, logsText),
            cancellationToken).ConfigureAwait(false);

        // A message too long for the URL goes on the clipboard, so that the
        // user can paste all of it. Otherwise the screenshot does: pasting is
        // quick, but GitHub often reports "failed to upload image.png" for a
        // valid PNG, so the file revealed below is the dependable way.
        var messageShortened = IsMessageShortened(userMessage);
        var messageOnClipboard = messageShortened
            && await TryCopyTextToClipboardAsync(userMessage).ConfigureAwait(false);
        var screenshotOnClipboard = hasScreenshot
            && !messageOnClipboard
            && await TryCopyImageToClipboardAsync(request.ScreenshotPng!, cancellationToken).ConfigureAwait(false);

        var issueUrl = BuildIssueUrl(request.Report, userMessage, screenshotPath, screenshotOnClipboard);

        OpenInBrowser(issueUrl);

        // Reveal the standalone screenshot so it is ready to drag into the
        // issue; fall back to the bundle when there is no screenshot.
        RevealInFileManager(screenshotPath ?? bundlePath);

        return new FeedbackSubmitResult(
            bundlePath, issueUrl, screenshotOnClipboard, screenshotPath, messageShortened, messageOnClipboard);
    }

    /// <summary>
    /// Writes the on-disk feedback artifacts: the diagnostics/message/image
    /// zip bundle and, when a screenshot is included, a standalone
    /// <c>screenshot.png</c> next to it. The standalone file exists because
    /// GitHub's clipboard paste upload is unreliable; a loose PNG can be
    /// dragged straight into the issue form, which always succeeds.
    /// </summary>
    /// <returns>The bundle path and the standalone screenshot path (or
    /// <see langword="null"/> when no screenshot was provided).</returns>
    internal static (string BundlePath, string? ScreenshotPath) WriteArtifacts(
        string json, string userMessage, byte[]? screenshotPng, string? logsText = null)
    {
        var bundlePath = WriteBundle(json, userMessage, screenshotPng, logsText);

        string? screenshotPath = null;
        if (screenshotPng is { Length: > 0 })
        {
            // Mirror the bundle's stamp so the two files sort together.
            var fileName = Path.GetFileNameWithoutExtension(bundlePath);
            screenshotPath = Path.Combine(
                Path.GetDirectoryName(bundlePath)!, $"{fileName}-screenshot.png");
            File.WriteAllBytes(screenshotPath, screenshotPng);
        }

        return (bundlePath, screenshotPath);
    }

    /// <summary>
    /// Writes the feedback zip: <c>diagnostics.json</c>, <c>feedback.txt</c>,
    /// <c>logs.txt</c> when <paramref name="logsText"/> is given, and
    /// <c>screenshot.png</c> when one is included.
    /// </summary>
    internal static string WriteBundle(string json, string userMessage, byte[]? screenshotPng, string? logsText = null)
    {
        var folder = Path.Combine(Path.GetTempPath(), "S100ViewerFeedback");
        Directory.CreateDirectory(folder);

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var bundlePath = Path.Combine(folder, $"feedback-{stamp}.zip");

        using var archive = ZipFile.Open(bundlePath, ZipArchiveMode.Create);

        var jsonEntry = archive.CreateEntry("diagnostics.json", CompressionLevel.Optimal);
        using (var writer = new StreamWriter(jsonEntry.Open(), new UTF8Encoding(false)))
            writer.Write(json);

        var messageEntry = archive.CreateEntry("feedback.txt", CompressionLevel.Optimal);
        using (var writer = new StreamWriter(messageEntry.Open(), new UTF8Encoding(false)))
            writer.Write(string.IsNullOrWhiteSpace(userMessage)
                ? "(no message provided)"
                : userMessage);

        if (logsText is not null)
        {
            var logsEntry = archive.CreateEntry("logs.txt", CompressionLevel.Optimal);
            using var writer = new StreamWriter(logsEntry.Open(), new UTF8Encoding(false));
            writer.Write(logsText.Length == 0 ? "(no log entries)" : logsText);
        }

        if (screenshotPng is { Length: > 0 })
        {
            var imageEntry = archive.CreateEntry("screenshot.png", CompressionLevel.Optimal);
            using var imageStream = imageEntry.Open();
            imageStream.Write(screenshotPng, 0, screenshotPng.Length);
        }

        return bundlePath;
    }

    /// <summary>
    /// Builds a GitHub URL that opens the repository's <c>feedback.yml</c>
    /// issue form with its fields filled in. Blank issues are disabled on the
    /// repo, so targeting a form by template name (and prefilling by field id)
    /// is the only way to land the user on a form with the details.
    /// </summary>
    /// <remarks>
    /// GitHub receives the URL when the page opens, before the user posts
    /// anything, so it carries only <see cref="FeedbackReport.ToIssueText"/>,
    /// not the map view, dataset names, logs or local paths. It's never longer
    /// than <see cref="MaxIssueUrlLength"/>.
    /// </remarks>
    internal static string BuildIssueUrl(
        FeedbackReport report,
        string userMessage,
        string? screenshotPath,
        bool screenshotOnClipboard)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(userMessage);

        var query = new StringBuilder($"https://github.com/{GitHubRepository}/issues/new?template=feedback.yml");
        Append("title", BuildIssueTitle(userMessage));
        Append("feedback", CutToEscapedLength(userMessage, MaxEscapedMessageLength));
        if (screenshotPath is not null)
        {
            Append("screenshot", screenshotOnClipboard
                ? $"(Paste the screenshot here, or drag in {Path.GetFileName(screenshotPath)})"
                : $"(Drag {Path.GetFileName(screenshotPath)} here)");
        }

        const string open = "```text\n";
        const string close = "\n```";
        const string name = "diagnostics";
        var room = MaxIssueUrlLength - query.Length - name.Length - 2
            - EscapedLength(open) - EscapedLength(close);
        var details = CutToEscapedLength(report.ToIssueText(), room);
        if (details.Length > 0)
            Append(name, open + details + close);

        return query.ToString();

        void Append(string key, string value)
        {
            if (value.Length > 0)
                query.Append('&').Append(key).Append('=').Append(Uri.EscapeDataString(value));
        }
    }

    /// <summary>Whether <paramref name="userMessage"/> is too long for the issue URL to hold all of it.</summary>
    internal static bool IsMessageShortened(string userMessage) =>
        EscapedLength(userMessage) > MaxEscapedMessageLength;

    /// <summary>
    /// <paramref name="text"/>, cut between characters and marked as cut when
    /// escaping it for a URL would take more than <paramref name="maxLength"/>
    /// characters; empty when not even the mark fits.
    /// </summary>
    internal static string CutToEscapedLength(string text, int maxLength)
    {
        if (EscapedLength(text) <= maxLength)
            return text;

        var room = maxLength - EscapedLength(CutMarker);
        if (room < 0)
            return string.Empty;

        var end = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            room -= EscapedLength(rune);
            if (room < 0)
                break;
            end += rune.Utf16SequenceLength;
        }

        return text[..end] + CutMarker;
    }

    private static int EscapedLength(string text)
    {
        var length = 0;
        foreach (var rune in text.EnumerateRunes())
            length += EscapedLength(rune);
        return length;
    }

    /// <summary>The characters <see cref="Uri.EscapeDataString(string)"/> writes for <paramref name="rune"/>.</summary>
    private static int EscapedLength(Rune rune) =>
        rune.IsAscii && (char.IsAsciiLetterOrDigit((char)rune.Value) || rune.Value is '-' or '_' or '.' or '~')
            ? 1
            : rune.Utf8SequenceLength * 3;

    private static string BuildIssueTitle(string userMessage)
    {
        const string prefix = "[Feedback]: ";
        if (string.IsNullOrWhiteSpace(userMessage))
            return prefix;

        var firstLine = userMessage;
        var newline = userMessage.IndexOf('\n');
        if (newline >= 0)
            firstLine = userMessage[..newline];
        firstLine = firstLine.Trim();

        const int maxTitle = 80;
        if (firstLine.Length > maxTitle - prefix.Length)
            firstLine = firstLine[..(maxTitle - prefix.Length - 1)] + "…";

        return prefix + firstLine;
    }

    private static void OpenInBrowser(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Best-effort: the bundle path is still surfaced to the user.
        }
    }

    private static void RevealInFileManager(string path)
    {
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                Process.Start("open", new[] { "-R", path });
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")
                {
                    UseShellExecute = true,
                });
            }
            else
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                    Process.Start(new ProcessStartInfo("xdg-open", dir) { UseShellExecute = true });
            }
        }
        catch
        {
            // Best-effort.
        }
    }

    /// <summary>Best-effort copy of text onto the clipboard, through the main window.</summary>
    private async Task<bool> TryCopyTextToClipboardAsync(string text)
    {
        try
        {
            return await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                if (_screenshot.Target is not { } target || TopLevel.GetTopLevel(target)?.Clipboard is not { } clipboard)
                    return false;
                await clipboard.SetTextAsync(text);
                return true;
            }).ConfigureAwait(false);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Best-effort copy of a PNG image onto the system clipboard using the
    /// platform's native tool, so the user can paste the screenshot directly
    /// into the GitHub issue. Returns <see langword="false"/> when the
    /// platform tool is unavailable or fails.
    /// </summary>
    private static async Task<bool> TryCopyImageToClipboardAsync(
        byte[] png,
        CancellationToken cancellationToken)
    {
        string? tempPng = null;
        try
        {
            tempPng = Path.Combine(Path.GetTempPath(), $"s100-feedback-{Guid.NewGuid():N}.png");
            await File.WriteAllBytesAsync(tempPng, png, cancellationToken).ConfigureAwait(false);

            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                // AppleScript reads the file as PNG data onto the pasteboard.
                var script =
                    $"set the clipboard to (read (POSIX file \"{tempPng}\") as «class PNGf»)";
                return await RunAsync("osascript", new[] { "-e", script }, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var ps =
                    "Add-Type -AssemblyName System.Windows.Forms,System.Drawing; " +
                    $"$img = [System.Drawing.Image]::FromFile('{tempPng}'); " +
                    "[System.Windows.Forms.Clipboard]::SetImage($img); $img.Dispose()";
                return await RunAsync(
                    "powershell",
                    new[] { "-NoProfile", "-STA", "-Command", ps },
                    cancellationToken).ConfigureAwait(false);
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                // Prefer Wayland's wl-copy, fall back to X11's xclip.
                if (await RunAsync("wl-copy", new[] { "--type", "image/png", tempPng }, cancellationToken)
                        .ConfigureAwait(false))
                    return true;
                return await RunAsync(
                    "xclip",
                    new[] { "-selection", "clipboard", "-t", "image/png", "-i", tempPng },
                    cancellationToken).ConfigureAwait(false);
            }

            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (tempPng is not null)
            {
                try { File.Delete(tempPng); } catch { /* best-effort */ }
            }
        }
    }

    private static async Task<bool> RunAsync(string fileName, string[] arguments, CancellationToken cancellationToken)
    {
        try
        {
            var psi = new ProcessStartInfo(fileName)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            foreach (var arg in arguments)
                psi.ArgumentList.Add(arg);

            using var process = Process.Start(psi);
            if (process is null)
                return false;

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode == 0;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }
}
