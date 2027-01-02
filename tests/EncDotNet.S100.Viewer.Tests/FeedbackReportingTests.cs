using Avalonia.Controls;
using Avalonia.Input.Platform;
using EncDotNet.S100.Core;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Viewer.Diagnostics;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tests.Notifications;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Covers the feedback report's texts, the GitHub issue link, the saved files
/// and the dialog.
/// </summary>
public class FeedbackReportingTests
{
    private static readonly DateTimeOffset LogTime = new(2026, 6, 14, 11, 58, 0, TimeSpan.Zero);

    private static LogEntry Log(LogLevel level, string message) =>
        new(1, LogTime, LogTime, level, "EncDotNet.S100.Viewer.Services.DatasetLoaderService", message, null);

    private static FeedbackSnapshot Snapshot() => new()
    {
        Application = "SoundCharts 1.2.3",
        OperatingSystem = "macOS 15",
        Architecture = "Arm64",
        Framework = ".NET 10.0",
        Language = "en",
        GraphicsBackend = "Metal",
        MapArea = new FeedbackMapArea(50.123456, -5.987654, 50.223456, -5.887654),
        Datasets = [new("US5MA1BO", "S-101", true), new("US5MA1BP", "S-101", false), new("Tides", "S-104", true)],
        LastError = new LastErrorRecord(
            default, "UIThread.UnhandledException", "System.InvalidOperationException", "boom",
            "System.InvalidOperationException: boom /Users/alice/Charts/a.000\n   at X()", "SND1005"),
        Logs =
        [
            Log(LogLevel.Information, "Opened the chart"),
            Log(LogLevel.Warning, "No answer from https://charts.example.com/feed"),
        ],
    };

    private static FeedbackDraft Draft(string message = "hi", string details = "SoundCharts 1.2.3", string? logs = null, byte[]? png = null) =>
        new(FeedbackKind.Problem, message, details, logs, png);

    // ── The report's texts ──────────────────────────────────────────────

    [Fact]
    public void A_problem_has_versions_products_and_the_error()
    {
        var details = FeedbackReport.From(Snapshot()).ProblemDetails;

        Assert.Equal(
            """
            SoundCharts 1.2.3
            macOS 15, Arm64, .NET 10.0, en
            Graphics: Metal
            Loaded: S-101 x2, S-104 x1

            Last error SND1005 (UIThread.UnhandledException):
            System.InvalidOperationException: boom a.000
               at X()
            """.ReplaceLineEndings("\n"),
            details);
    }

    [Fact]
    public void What_can_identify_the_user_is_only_in_the_parts_they_choose()
    {
        var report = FeedbackReport.From(Snapshot());

        Assert.Equal("SoundCharts 1.2.3", report.Version);
        Assert.DoesNotContain("US5MA1BO", report.ProblemDetails);
        Assert.DoesNotContain("50.1", report.ProblemDetails);
        Assert.Equal("50.1 to 50.3 latitude, -6.0 to -5.8 longitude", report.MapArea);
        Assert.Equal("S-101 US5MA1BO\nS-101 US5MA1BP (hidden)\nS-104 Tides", report.DatasetNames);
    }

    [Fact]
    public void Logs_have_only_warnings_and_errors_without_addresses()
    {
        var logs = FeedbackReport.From(Snapshot()).Logs;

        Assert.NotNull(logs);
        Assert.Contains("No answer from <address>", logs);
        Assert.DoesNotContain("Opened the chart", logs);
        Assert.Null(FeedbackReport.From(Snapshot() with { Logs = [Log(LogLevel.Information, "fine")] }).Logs);
    }

    [Fact]
    public void A_crash_adds_its_newest_log_entry_and_its_sessions_warnings()
    {
        var when = new DateTime(2026, 6, 14, 10, 0, 0, DateTimeKind.Utc);
        var report = FeedbackReport.From(Snapshot() with
        {
            CrashedVersions = ["1.2.2", null],
            CrashLogTail = "2026-06-01T10:00:00.0000000Z [UI] older\n\n2026-06-14T10:00:00.0000000Z [UI] newest\n   at Y()\n\n",
            CrashedSessionLogTail = "rest of a cut entry\n"
                + FileLoggerProvider.FormatLine(when, LogLevel.Information, "C", "all well", null)
                + FileLoggerProvider.FormatLine(when, LogLevel.Error, "C", "it broke", new InvalidOperationException("why")),
        });

        Assert.Contains("Crashed before: 1.2.2, unknown version", report.ProblemDetails);
        Assert.Contains("newest\n   at Y()", report.ProblemDetails);
        Assert.DoesNotContain("older", report.ProblemDetails);
        Assert.NotNull(report.Logs);
        Assert.Contains("it broke", report.Logs);
        Assert.Contains("why", report.Logs);
        Assert.DoesNotContain("all well", report.Logs);
        Assert.DoesNotContain("cut entry", report.Logs);
    }

    [Fact]
    public void Only_an_error_with_its_own_code_has_one()
    {
        var tracker = new LastErrorTracker(Microsoft.Extensions.Logging.Abstractions.NullLogger<LastErrorTracker>.Instance);

        tracker.Record("UI", new FileNotFoundException("x"));
        Assert.Equal(EncDotNet.S100.Core.FileErrors.NotFound.Id, tracker.Current?.Code);

        tracker.Record("UI", new InvalidOperationException("x"));
        Assert.NotNull(tracker.Current);
        Assert.Null(tracker.Current.Code);
    }

    // ── The GitHub link ─────────────────────────────────────────────────

    private static string Field(string url, string name) => Uri.UnescapeDataString(
        url[(url.IndexOf('?', StringComparison.Ordinal) + 1)..].Split('&')
            .Select(p => p.Split('=', 2))
            .Single(p => p[0] == name)[1]);

    [Theory]
    [InlineData(nameof(FeedbackKind.Problem))]
    [InlineData(nameof(FeedbackKind.Idea))]
    [InlineData(nameof(FeedbackKind.Question))]
    public void The_link_fills_in_the_feedback_form(string kind)
    {
        var link = FeedbackService.BuildIssueLink(
            Draft("Depth labels overlap\nMore") with { Kind = Enum.Parse<FeedbackKind>(kind) }, screenshotPath: null, screenshotOnClipboard: false);

        Assert.StartsWith("https://github.com/philliphoff/EncDotNet.S100/issues/new?template=feedback.yml&", link.Url);
        Assert.Equal($"[{kind}]: Depth labels overlap", Field(link.Url, "title"));
        Assert.Equal("Depth labels overlap\nMore", Field(link.Url, "feedback"));
        Assert.Equal("```text\nSoundCharts 1.2.3\n```", Field(link.Url, "diagnostics"));
        Assert.DoesNotContain("&screenshot=", link.Url);
        Assert.False(link.IsShortened);
    }

    [Theory]
    [InlineData(true, "(Paste the screenshot here, or drag in x-screenshot.png)")]
    [InlineData(false, "(Drag x-screenshot.png here)")]
    public void The_link_says_how_to_add_the_screenshot_without_its_folder(bool onClipboard, string expected)
    {
        var link = FeedbackService.BuildIssueLink(Draft(), "/Volumes/Secret/x-screenshot.png", onClipboard);

        Assert.Equal(expected, Field(link.Url, "screenshot"));
        Assert.DoesNotContain("Secret", link.Url);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("\n")]
    [InlineData("海")]
    [InlineData("🚢")]
    [InlineData("a🚢")]
    public void The_link_never_exceeds_the_limit_and_keeps_the_start_of_both_texts(string unit)
    {
        var text = string.Concat(Enumerable.Repeat(unit, 20_000)) + "end";

        var link = FeedbackService.BuildIssueLink(
            Draft("Start" + text, "FirstLine " + text), "/tmp/z-screenshot.png", screenshotOnClipboard: true);

        Assert.True(link.Url.Length <= FeedbackService.MaxIssueUrlLength, $"URL too long: {link.Url.Length}");
        Assert.True(link.IsShortened);
        Assert.StartsWith("Start", Field(link.Url, "feedback"));
        Assert.Contains("shortened", Field(link.Url, "feedback"));
        Assert.Contains("FirstLine", Field(link.Url, "diagnostics"));
        Assert.EndsWith("\n```", Field(link.Url, "diagnostics"));
        // Cut between characters, never inside one.
        Assert.DoesNotContain('\uFFFD', Uri.UnescapeDataString(link.Url));
    }

    [Fact]
    public void The_link_has_no_logs()
    {
        var link = FeedbackService.BuildIssueLink(Draft(logs: "SecretLog"), screenshotPath: null, screenshotOnClipboard: false);

        Assert.DoesNotContain("SecretLog", link.Url);
    }

    // ── Files ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Saving_writes_the_text_and_the_screenshot_next_to_it()
    {
        var folder = Directory.CreateTempSubdirectory("feedback-test");
        try
        {
            byte[] png = [1, 2, 3];
            var path = Path.Combine(folder.FullName, "report.txt");

            var (text, screenshot) = await FeedbackService.WriteAsync(
                Draft("It broke", logs: "a warning", png: png), path, withText: true, TestContext.Current.CancellationToken);

            Assert.Equal(path, text);
            Assert.Equal(Path.Combine(folder.FullName, "report-screenshot.png"), screenshot);
            Assert.Equal(png, await File.ReadAllBytesAsync(Path.Combine(folder.FullName, "report-screenshot.png"), TestContext.Current.CancellationToken));
            var written = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
            Assert.Contains("It broke", written);
            Assert.Contains("SoundCharts 1.2.3", written);
            Assert.Contains("a warning", written);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void The_next_steps_name_only_what_was_saved_and_copied()
    {
        var all = FeedbackDialogViewModel.NextSteps(new FeedbackGitHubResult("u", null, null, false, false));
        Assert.Equal(Strings.Feedback_GitHubOpened, all);

        var file = FeedbackDialogViewModel.NextSteps(new FeedbackGitHubResult("u", "/t/r.txt", null, false, true));
        Assert.Contains("/t/r.txt", file);
        Assert.Contains(Strings.Feedback_MessageOnClipboard, file);
        Assert.DoesNotContain("screenshot", file, StringComparison.OrdinalIgnoreCase);

        var screenshot = FeedbackDialogViewModel.NextSteps(new FeedbackGitHubResult("u", null, "/t/s.png", true, false));
        Assert.Contains("/t/s.png", screenshot);
    }

    // ── The dialog ──────────────────────────────────────────────────────

    private static async Task<(FeedbackDialogViewModel Dialog, FakeFeedbackService Service)> DialogAsync(
        IUrlOpener? urls = null, ErrorCode? error = null)
    {
        var service = new FakeFeedbackService();
        var dialog = new FeedbackDialogViewModel(
            new ShadUI.DialogManager(), service,
            new NotificationService(new ImmediateUiDispatcher(), TimeProvider.System, new RecordingUrls()),
            urls ?? new RecordingUrls());
        await dialog.InitializeAsync(error);
        return (dialog, service);
    }

    [AvaloniaFact]
    public async Task Nothing_optional_is_sent_unless_it_is_chosen()
    {
        var (dialog, service) = await DialogAsync();
        using var host = ViewHost.Show(new FeedbackDialogView { DataContext = dialog, Height = 1400 }, 600, 1400);

        Assert.Contains("public", host.Find<TextBlock>("Feedback.PublicNotice").Text);
        Assert.Equal(3, host.FindAll<CheckBox>("Feedback.Section.Include").Count);
        host.Click(host.Find<Button>("Feedback.Continue"));

        Assert.NotNull(service.Sent);
        Assert.Equal(dialog.Details, service.Sent.Details);
        Assert.Null(service.Sent.Logs);
        Assert.Null(service.Sent.ScreenshotPng);
    }

    [AvaloniaFact]
    public async Task What_is_chosen_is_sent_as_the_user_left_it()
    {
        var (dialog, service) = await DialogAsync();
        using var host = ViewHost.Show(new FeedbackDialogView { DataContext = dialog, Height = 1400 }, 600, 1400);

        host.Find<TextBox>("Feedback.Details").Text = "my details";
        host.Settle();
        foreach (var include in host.FindAll<CheckBox>("Feedback.Section.Include"))
            host.Click(include);
        host.FindAll<TextBox>("Feedback.Section.Text")[1].Text = "one chart";
        host.Settle();
        host.Click(host.Find<CheckBox>("Feedback.IncludeScreenshot"));
        host.Click(host.Find<Button>("Feedback.Copy"));

        Assert.NotNull(service.Copied);
        Assert.Equal(
            "my details\n\nMap area:\n50.1 to 50.3 latitude, -6.0 to -5.8 longitude\n\nDatasets:\none chart",
            service.Copied.Details);
        Assert.Contains("No answer from", service.Copied.Logs);
        Assert.NotNull(service.Copied.ScreenshotPng);
    }

    [AvaloniaFact]
    public async Task An_idea_has_only_the_version_and_going_back_keeps_changes()
    {
        var (dialog, service) = await DialogAsync();
        using var host = ViewHost.Show(new FeedbackDialogView { DataContext = dialog, Height = 1400 }, 600, 1400);
        foreach (var include in host.FindAll<CheckBox>("Feedback.Section.Include"))
            host.Click(include);
        host.Find<TextBox>("Feedback.Details").Text = "my details";
        host.Settle();

        host.Click(host.Find<RadioButton>("Feedback.Kind.Idea"));
        Assert.Equal("SoundCharts 1.2.3", host.Find<TextBox>("Feedback.Details").Text);
        host.Click(host.Find<Button>("Feedback.Save"));

        Assert.NotNull(service.Saved);
        Assert.Equal(FeedbackKind.Idea, service.Saved.Kind);
        Assert.Equal("SoundCharts 1.2.3", service.Saved.Details);
        Assert.Null(service.Saved.Logs);

        host.Click(host.Find<RadioButton>("Feedback.Kind.Problem"));
        Assert.Equal("my details", host.Find<TextBox>("Feedback.Details").Text);
    }

    [AvaloniaFact]
    public async Task A_report_of_an_error_has_its_code_but_an_idea_doesnt()
    {
        var (dialog, _) = await DialogAsync(error: ProtectionErrors.PermitMissing);

        Assert.Contains("\nReported error: SND2102\n", dialog.Draft.Details, StringComparison.Ordinal);
        dialog.IsIdea = true;
        Assert.DoesNotContain("SND2102", dialog.Draft.Details, StringComparison.Ordinal);

        var (plain, _) = await DialogAsync();
        Assert.DoesNotContain("Reported error", plain.Draft.Details, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task The_privacy_page_opens_and_the_dialog_stays()
    {
        var urls = new RecordingUrls();
        var (dialog, service) = await DialogAsync(urls);
        using var host = ViewHost.Show(new FeedbackDialogView { DataContext = dialog }, 600, 640);

        host.Click(host.Find<Button>("Feedback.Privacy"));

        Assert.Equal(["https://soundcharts.app/docs/privacy.html"], urls.Opened);
        Assert.Null(service.Sent);
    }

    private static FeedbackService Service(Control? window, IUrlOpener urls, Action<string> reveal) => new(
        new DatasetsViewModel(new FakeDatasetLoaderService()),
        new LegendServiceTests.FakeNotifier(),
        new FakeActiveMap(),
        new LastErrorTracker(Microsoft.Extensions.Logging.Abstractions.NullLogger<LastErrorTracker>.Instance),
        new CrashHistory(),
        new FakeAppScreenshotProvider { Target = window },
        new MapCapabilityAccessor<IImageRenderer>(),
        new FileDialogService(),
        urls,
        logs: null)
    {
        Reveal = reveal,
    };

    [AvaloniaFact]
    public async Task A_report_that_fits_the_page_leaves_no_file()
    {
        var urls = new RecordingUrls();
        var service = Service(window: null, urls, path => Assert.Fail($"Showed {path}"));

        var result = await service.ContinueOnGitHubAsync(Draft("A short one"), TestContext.Current.CancellationToken);

        Assert.Equal([result.IssueUrl], urls.Opened);
        Assert.Equal("A short one", Field(result.IssueUrl, "feedback"));
        Assert.Null(result.ReportPath);
        Assert.Null(result.ScreenshotPath);
    }

    [AvaloniaFact]
    public async Task A_long_message_goes_to_the_clipboard_and_a_file()
    {
        var message = string.Concat(Enumerable.Repeat("海図が読めない。", 200));
        using var host = ViewHost.Show(new TextBlock(), 100, 100);
        var shown = new List<string>();
        var service = Service(host.Window, new RecordingUrls(), shown.Add);

        var result = await service.ContinueOnGitHubAsync(Draft(message), TestContext.Current.CancellationToken);

        Assert.NotNull(result.ReportPath);
        try
        {
            Assert.True(result.MessageOnClipboard);
            Assert.NotNull(host.Window.Clipboard);
            Assert.Equal(message, await host.Window.Clipboard.TryGetTextAsync());
            Assert.Equal([result.ReportPath], shown);
            Assert.Contains(message, await File.ReadAllTextAsync(result.ReportPath, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(result.ReportPath);
        }
    }

    private sealed class FakeFeedbackService : IFeedbackService
    {
        private static readonly byte[] Png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

        public FeedbackDraft? Sent { get; private set; }

        public FeedbackDraft? Copied { get; private set; }

        public FeedbackDraft? Saved { get; private set; }

        public Task<FeedbackCollectResult> CollectAsync(ErrorCode? error = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new FeedbackCollectResult(FeedbackReport.From(Snapshot() with { ReportedError = error?.Id }), Png));

        public Task<FeedbackGitHubResult> ContinueOnGitHubAsync(FeedbackDraft draft, CancellationToken cancellationToken = default)
        {
            Sent = draft;
            return Task.FromResult(new FeedbackGitHubResult("u", null, null, false, false));
        }

        public Task<bool> CopyAsync(FeedbackDraft draft)
        {
            Copied = draft;
            return Task.FromResult(true);
        }

        public Task<string?> SaveAsync(FeedbackDraft draft, CancellationToken cancellationToken = default)
        {
            Saved = draft;
            return Task.FromResult<string?>("/t/r.txt");
        }
    }

    [Fact]
    public void The_report_says_whether_the_active_map_shows_each_dataset()
    {
        // Split map step 2 §2.6: the report is of the map the user works in.
        var second = new MapViewId("map-2");
        var datasets = new EncDotNet.S100.Viewer.ViewModels.DatasetsViewModel(new FakeDatasetLoaderService());
        var entry = datasets.Add("/data/US5MA1BO.000", "S-57");
        entry.SetVisibleIn(second, false);
        var activeMap = new FakeActiveMap();
        var service = new FeedbackService(
            datasets,
            new LegendServiceTests.FakeNotifier(),
            activeMap,
            new LastErrorTracker(Microsoft.Extensions.Logging.Abstractions.NullLogger<LastErrorTracker>.Instance),
            new CrashHistory(),
            new FakeAppScreenshotProvider(),
            new MapCapabilityAccessor<IImageRenderer>(),
            new FileDialogService(),
            new RecordingUrls(),
            logs: null);

        Assert.True(Assert.Single(service.TakeSnapshot().Datasets).IsVisible);

        activeMap.Activate(second);
        Assert.False(Assert.Single(service.TakeSnapshot().Datasets).IsVisible);
    }
}
