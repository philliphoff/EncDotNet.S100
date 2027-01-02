using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using EncDotNet.S100.Core;
using EncDotNet.S100.Viewer.Diagnostics;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Default <see cref="IFeedbackService"/>. Reads the live view-models and
/// services for the report, and opens a prefilled GitHub new-issue page.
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
    /// measured (January 2027). What doesn't fit is in the saved text file.
    /// </summary>
    internal const int MaxIssueUrlLength = 3500;

    /// <summary>
    /// Most of <see cref="MaxIssueUrlLength"/>, in escaped characters, that
    /// the user's message takes, so that there's room for the error.
    /// </summary>
    private const int MaxEscapedMessageLength = 2000;

    /// <summary>Ends a text that was cut to fit the issue URL.</summary>
    private const string CutMarker = "\n… (shortened)";

    private readonly DatasetsViewModel _datasets;
    private readonly IMapViewportNotifier _viewport;
    private readonly IActiveMap _activeMap;
    private readonly ILastErrorTracker _errors;
    private readonly ICrashHistory _crashes;
    private readonly IAppScreenshotProvider _screenshot;
    private readonly ICapabilityAccessor<IImageRenderer> _mapRendererAccessor;
    private readonly IFileDialogService _files;
    private readonly IUrlOpener _urls;
    private readonly LogBuffer? _logs;
    private readonly CatalogueRegistry? _catalogues;

    public FeedbackService(
        DatasetsViewModel datasets,
        IMapViewportNotifier viewport,
        IActiveMap activeMap,
        ILastErrorTracker errors,
        ICrashHistory crashes,
        IAppScreenshotProvider screenshot,
        ICapabilityAccessor<IImageRenderer> mapRendererAccessor,
        IFileDialogService files,
        IUrlOpener urls,
        LogBuffer? logs,
        CatalogueRegistry? catalogues = null)
    {
        ArgumentNullException.ThrowIfNull(datasets);
        ArgumentNullException.ThrowIfNull(viewport);
        ArgumentNullException.ThrowIfNull(activeMap);
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(crashes);
        ArgumentNullException.ThrowIfNull(screenshot);
        ArgumentNullException.ThrowIfNull(mapRendererAccessor);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(urls);

        _datasets = datasets;
        _viewport = viewport;
        _activeMap = activeMap;
        _errors = errors;
        _crashes = crashes;
        _screenshot = screenshot;
        _mapRendererAccessor = mapRendererAccessor;
        _files = files;
        _urls = urls;
        _logs = logs;
        _catalogues = catalogues;
    }

    /// <summary>Shows a saved file in the file manager. Tests replace it, so that they open no window.</summary>
    internal Action<string> Reveal { get; init; } = RevealInFileManager;

    /// <inheritdoc />
    public async Task<FeedbackCollectResult> CollectAsync(
        ErrorCode? error = null, CancellationToken cancellationToken = default)
    {
        var report = FeedbackReport.From(TakeSnapshot() with { ReportedError = error?.Id });
        var screenshot = await CaptureScreenshotAsync(cancellationToken).ConfigureAwait(false);
        return new FeedbackCollectResult(report, screenshot);
    }

    /// <summary>Reads what SoundCharts knows now. Call it on the UI thread: it reads view-model state.</summary>
    internal FeedbackSnapshot TakeSnapshot()
    {
        var assembly = typeof(FeedbackService).Assembly;
        var version =
            assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "0.0.0";

        return new FeedbackSnapshot
        {
            Application = $"{Strings.Window_Title} {version}",
            OperatingSystem = RuntimeInformation.OSDescription.Trim(),
            Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            Framework = RuntimeInformation.FrameworkDescription.Trim(),
            Language = CultureInfo.CurrentUICulture.Name,
            GraphicsBackend = GpuAccelerationProbe.LastResult?.BackendName,
            MapArea = _viewport.Current is { } v
                ? new FeedbackMapArea(v.MinLatitude, v.MinLongitude, v.MaxLatitude, v.MaxLongitude)
                : null,
            // The map the user reports on is the active one, whose area the
            // report can carry too (split map step 2 §2.6).
            Datasets = [.. _datasets.Entries.Select(e =>
                new FeedbackDataset(e.DisplayName, e.ProductSpec, _activeMap.Shows(e)))],
            UnusualCatalogues = _catalogues is null ? [] : DescribeUnusual(_catalogues.Products),
            LastError = _errors.Current,
            CrashedVersions = [.. _crashes.Crashes.Select(c => c.Version)],
            CrashLogTail = _crashes.HasCrashes ? _crashes.CrashLogTail : null,
            CrashedSessionLogTail = _crashes.HasCrashes ? _crashes.PreviousSessionLogTail : null,
            Logs = _logs?.Snapshot() ?? [],
        };
    }

    /// <summary>
    /// The catalogues that aren't built in, are missing or didn't load, and the
    /// editions that aren't the latest: what can explain a chart drawn
    /// differently. Without their paths.
    /// </summary>
    internal static IReadOnlyList<string> DescribeUnusual(IEnumerable<CatalogueProductState> products)
    {
        ArgumentNullException.ThrowIfNull(products);
        var lines = new List<string>();
        foreach (var product in products)
        {
            Add(product.Spec, "feature", product.Feature);
            Add(product.Spec, "portrayal", product.Portrayal);
            if (product.Edition is { Policy.Kind: not CatalogueEditionPolicyKind.Latest } edition)
                lines.Add($"{product.Spec} edition {edition.Policy}");
        }

        return lines;

        void Add(string spec, string kind, CatalogueState state)
        {
            if (!state.HasProblem && state.Origin is null or CatalogueOrigin.BuiltIn)
                return;
            lines.Add(state.Source is { } source
                ? $"{spec} {kind} {source.Metadata?.Version ?? "unknown version"}, {source.Origin}, {state.Status}"
                : $"{spec} {kind} {state.Status}");
        }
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
    public async Task<FeedbackGitHubResult> ContinueOnGitHubAsync(
        FeedbackDraft draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var baseName = $"soundcharts-feedback-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}";
        var hasScreenshot = draft.ScreenshotPng is { Length: > 0 };
        var messageShortened = IsMessageShortened(draft.Message);

        // A message too long for the URL goes on the clipboard, so that the
        // user can paste all of it. Otherwise the screenshot does: pasting is
        // quick, but GitHub often reports "failed to upload image.png" for a
        // valid PNG, so the file shown below is the dependable way.
        var messageOnClipboard = messageShortened
            && await TryCopyTextToClipboardAsync(draft.Message).ConfigureAwait(false);
        var screenshotOnClipboard = hasScreenshot
            && !messageOnClipboard
            && await TryCopyImageToClipboardAsync(draft.ScreenshotPng!, cancellationToken).ConfigureAwait(false);

        var link = BuildIssueLink(
            draft, hasScreenshot ? ScreenshotPath(baseName + ".txt") : null, screenshotOnClipboard);

        // Nothing is written when the page has the whole report.
        string? reportPath = null;
        string? screenshotPath = null;
        if (hasScreenshot || link.IsShortened || !string.IsNullOrWhiteSpace(draft.Logs))
        {
            var folder = Path.Combine(Path.GetTempPath(), "SoundChartsFeedback");
            Directory.CreateDirectory(folder);
            var needsText = link.IsShortened || !string.IsNullOrWhiteSpace(draft.Logs);
            (reportPath, screenshotPath) = await WriteAsync(
                draft, Path.Combine(folder, baseName + ".txt"), needsText, cancellationToken).ConfigureAwait(false);
        }

        _urls.Open(link.Url);
        if ((screenshotPath ?? reportPath) is { } shown)
            Reveal(shown);

        return new FeedbackGitHubResult(
            link.Url, reportPath, screenshotPath, screenshotOnClipboard, messageOnClipboard);
    }

    /// <inheritdoc />
    public Task<bool> CopyAsync(FeedbackDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return TryCopyTextToClipboardAsync(draft.ToText());
    }

    /// <inheritdoc />
    public async Task<string?> SaveAsync(FeedbackDraft draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var topLevel = _screenshot.Target is { } target ? TopLevel.GetTopLevel(target) : null;
        var path = await _files.SaveFeedbackAsync(topLevel, "soundcharts-feedback.txt").ConfigureAwait(false);
        if (path is null)
            return null;

        await WriteAsync(draft, path, withText: true, cancellationToken).ConfigureAwait(false);
        return path;
    }

    /// <summary>
    /// Writes the report's text to <paramref name="path"/> and its screenshot,
    /// if it has one, next to it.
    /// </summary>
    /// <returns>The paths of the files written.</returns>
    internal static async Task<(string? TextPath, string? ScreenshotPath)> WriteAsync(
        FeedbackDraft draft, string path, bool withText, CancellationToken cancellationToken)
    {
        if (withText)
            await File.WriteAllTextAsync(path, draft.ToText(), cancellationToken).ConfigureAwait(false);

        string? screenshotPath = null;
        if (draft.ScreenshotPng is { Length: > 0 } png)
        {
            screenshotPath = ScreenshotPath(path);
            await File.WriteAllBytesAsync(screenshotPath, png, cancellationToken).ConfigureAwait(false);
        }

        return (withText ? path : null, screenshotPath);
    }

    private static string ScreenshotPath(string reportPath) =>
        Path.Combine(
            Path.GetDirectoryName(reportPath) ?? string.Empty,
            Path.GetFileNameWithoutExtension(reportPath) + "-screenshot.png");

    /// <summary>
    /// Builds a GitHub URL that opens the repository's <c>feedback.yml</c>
    /// issue form with its fields filled in. Blank issues are disabled on the
    /// repo, so targeting a form by template name (and prefilling by field id)
    /// is the only way to land the user on a form with the details.
    /// </summary>
    /// <remarks>
    /// GitHub receives the URL when the page opens, before the user posts
    /// anything, so it carries only what the dialog shows as sent. It's never
    /// longer than <see cref="MaxIssueUrlLength"/>.
    /// </remarks>
    /// <param name="draft">The report.</param>
    /// <param name="screenshotPath">The screenshot's file, whose name the form mentions; null when there's none.</param>
    /// <param name="screenshotOnClipboard">Whether the screenshot can be pasted.</param>
    internal static FeedbackIssueLink BuildIssueLink(
        FeedbackDraft draft, string? screenshotPath, bool screenshotOnClipboard)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var message = draft.Message.Trim();
        var query = new StringBuilder($"https://github.com/{GitHubRepository}/issues/new?template=feedback.yml");
        Append("title", BuildIssueTitle(draft.Kind, message));
        Append("feedback", CutToEscapedLength(message, MaxEscapedMessageLength));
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

        // The text goes in a Markdown code block.
        var all = draft.Details.Trim().Replace("```", "'''", StringComparison.Ordinal);
        var details = CutToEscapedLength(all, room);
        if (details.Length > 0)
            Append(name, open + details + close);

        return new FeedbackIssueLink(query.ToString(), IsMessageShortened(draft.Message) || details != all);

        void Append(string key, string value)
        {
            if (value.Length > 0)
                query.Append('&').Append(key).Append('=').Append(Uri.EscapeDataString(value));
        }
    }

    /// <summary>Whether <paramref name="userMessage"/> is too long for the issue URL to hold all of it.</summary>
    internal static bool IsMessageShortened(string userMessage) =>
        EscapedLength(userMessage.Trim()) > MaxEscapedMessageLength;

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

    private static string BuildIssueTitle(FeedbackKind kind, string userMessage)
    {
        // English, like the repository's other issue forms.
        var prefix = $"[{kind}]: ";
        if (string.IsNullOrWhiteSpace(userMessage))
            return prefix;

        var firstLine = userMessage;
        var newline = userMessage.IndexOf('\n');
        if (newline >= 0)
            firstLine = userMessage[..newline];
        firstLine = firstLine.Trim();

        const int maxTitle = 80;
        if (firstLine.Length > maxTitle - prefix.Length)
        {
            var end = maxTitle - prefix.Length - 1;
            if (char.IsHighSurrogate(firstLine[end - 1]))
                end--;
            firstLine = firstLine[..end] + "…";
        }

        return prefix + firstLine;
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

/// <summary>A filled-in GitHub issue page.</summary>
/// <param name="Url">Its address.</param>
/// <param name="IsShortened">Whether the address holds only the start of the message or the details.</param>
internal sealed record FeedbackIssueLink(string Url, bool IsShortened);
