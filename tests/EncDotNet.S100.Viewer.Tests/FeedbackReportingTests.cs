using System.IO.Compression;
using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using EncDotNet.S100.Viewer.Diagnostics;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tests.Notifications;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Covers the feedback reporter's pure logic: the diagnostic report
/// serialisation, the GitHub issue-URL builder, and the on-disk bundle
/// writer, and the dialog.
/// </summary>
public class FeedbackReportingTests
{
    private static FeedbackReport SampleReport(bool withViewport = true, bool withError = true) =>
        new()
        {
            GeneratedUtc = new DateTimeOffset(2026, 6, 14, 12, 0, 0, TimeSpan.Zero),
            Application = new FeedbackAppInfo("SoundCharts", "1.2.3", "Dark", "Day"),
            Runtime = new FeedbackRuntimeInfo("macOS 15", "Arm64", ".NET 10.0", "en-US"),
            Viewport = withViewport
                ? new FeedbackViewportInfo(50.0, -5.0, 51.0, -4.0)
                : null,
            Datasets = new[]
            {
                new FeedbackDatasetInfo("US5MA1BO", "S-101", true, 0, 0, 2),
            },
            LastError = withError
                ? new FeedbackErrorInfo(
                    new DateTimeOffset(2026, 6, 14, 11, 59, 0, TimeSpan.Zero),
                    "UIThread.UnhandledException", "System.InvalidOperationException",
                    "boom", "System.InvalidOperationException: boom\n   at X()")
                : null,
        };

    [Fact]
    public void ToJson_IncludesKeyFields()
    {
        var json = SampleReport().ToJson();

        Assert.Contains("\"Version\": \"1.2.3\"", json);
        Assert.Contains("\"Palette\": \"Day\"", json);
        Assert.Contains("US5MA1BO", json);
        Assert.Contains("\"ProductSpec\": \"S-101\"", json);
        Assert.Contains("boom", json);
    }

    [Fact]
    public void ToJson_IncludesPreviousCrashes()
    {
        var report = SampleReport() with
        {
            PreviousCrashes = new[]
            {
                new FeedbackCrashInfo(
                    new DateTimeOffset(2026, 6, 14, 10, 0, 0, TimeSpan.Zero), 4242, "1.2.2"),
                new FeedbackCrashInfo(
                    new DateTimeOffset(2026, 6, 14, 11, 0, 0, TimeSpan.Zero), 4343, "1.2.3"),
            },
            CrashLogTail = "[UIThread.UnhandledException] kaboom",
        };

        var json = report.ToJson();

        Assert.Contains("PreviousCrashes", json);
        Assert.Contains("\"Pid\": 4242", json);
        Assert.Contains("\"Pid\": 4343", json);
        Assert.Contains("CrashLogTail", json);
        Assert.Contains("kaboom", json);
    }

    [Fact]
    public void ToJson_OmitsCrashLogTailWhenNoCrash()
    {
        // Default report has an empty crash list and a null tail.
        var json = SampleReport().ToJson();

        Assert.DoesNotContain("CrashLogTail", json);
    }

    [Fact]
    public void ToJson_OmitsNullSections()
    {
        var json = SampleReport(withViewport: false, withError: false).ToJson();

        Assert.DoesNotContain("Viewport", json);
        Assert.DoesNotContain("LastError", json);
    }

    private static string Field(string url, string name) => Uri.UnescapeDataString(
        url[(url.IndexOf('?', StringComparison.Ordinal) + 1)..].Split('&')
            .Select(p => p.Split('=', 2))
            .Single(p => p[0] == name)[1]);

    [Fact]
    public void BuildIssueUrl_TargetsFeedbackFormAndPrefillsFields()
    {
        var url = FeedbackService.BuildIssueUrl(
            SampleReport(), "Depth labels overlap", screenshotPath: null, screenshotOnClipboard: false);

        Assert.StartsWith("https://github.com/philliphoff/EncDotNet.S100/issues/new?template=feedback.yml&", url);
        Assert.Equal("Depth labels overlap", Field(url, "feedback"));
        Assert.Equal("[Feedback]: Depth labels overlap", Field(url, "title"));
        var diagnostics = Field(url, "diagnostics");
        Assert.Contains("SoundCharts 1.2.3", diagnostics);
        Assert.Contains("Loaded: S-101 x1", diagnostics);
        Assert.Contains("System.InvalidOperationException: boom", diagnostics);
        Assert.DoesNotContain("&screenshot=", url);
    }

    [Fact]
    public void BuildIssueUrl_LeavesOutTheMapViewDatasetNamesAndLocalPaths()
    {
        var url = FeedbackService.BuildIssueUrl(
            SampleReport(), "hi", "/Volumes/Secret/feedback-x-screenshot.png", screenshotOnClipboard: false);

        Assert.DoesNotContain("US5MA1BO", url);
        Assert.DoesNotContain("Latitude", url);
        Assert.DoesNotContain("Secret", url);
    }

    [Theory]
    [InlineData(true, "(Paste the screenshot here, or drag in feedback-y-screenshot.png)")]
    [InlineData(false, "(Drag feedback-y-screenshot.png here)")]
    public void BuildIssueUrl_SaysHowToAddTheScreenshot(bool onClipboard, string expected)
    {
        var url = FeedbackService.BuildIssueUrl(
            SampleReport(), "hi", "/tmp/S100ViewerFeedback/feedback-y-screenshot.png", onClipboard);

        Assert.Equal(expected, Field(url, "screenshot"));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("\n")]
    [InlineData("海")]
    [InlineData("🚢")]
    public void BuildIssueUrl_NeverExceedsTheLimit_AndKeepsTheStartOfTheError(string unit)
    {
        var text = string.Concat(Enumerable.Repeat(unit, 20_000));
        var report = SampleReport() with
        {
            LastError = new FeedbackErrorInfo(default, "UI", "T", "m", "FirstLine " + text),
            PreviousCrashes = [new FeedbackCrashInfo(default, 1, "1.2.2")],
            CrashLogTail = text,
        };

        var url = FeedbackService.BuildIssueUrl(
            report, "Start" + text, "/tmp/feedback-z-screenshot.png", screenshotOnClipboard: true);

        Assert.True(url.Length <= FeedbackService.MaxIssueUrlLength, $"URL too long: {url.Length}");
        Assert.StartsWith("Start", Field(url, "feedback"));
        Assert.Contains("shortened", Field(url, "feedback"));
        Assert.Contains("FirstLine", Field(url, "diagnostics"));
        Assert.EndsWith("\n```", Field(url, "diagnostics"));
        // Cut between characters, never inside one.
        Assert.DoesNotContain('\uFFFD', Uri.UnescapeDataString(url));
    }

    [Fact]
    public void The_error_survives_in_the_issue_with_many_catalogues_and_datasets()
    {
        var report = SampleReport() with
        {
            Catalogues = [.. Enumerable.Range(0, 30).Select(i =>
                new FeedbackCatalogueInfo($"S-{i}", "2.0.0", "BuiltIn", "InUse", "2.0.0", "BuiltIn", "InUse"))],
            Datasets = [.. Enumerable.Range(0, 200).Select(i =>
                new FeedbackDatasetInfo($"US5MA{i}", "S-101", true, 0, 0, 0))],
        };

        var diagnostics = Field(
            FeedbackService.BuildIssueUrl(report, "hi", screenshotPath: null, screenshotOnClipboard: false), "diagnostics");

        Assert.Contains("Loaded: S-101 x200", diagnostics);
        Assert.Contains("InvalidOperationException: boom\n   at X()", diagnostics);
    }

    [Fact]
    public void ToIssueText_HasOnlyTheNewestCrashLogEntry()
    {
        var report = SampleReport(withError: false) with
        {
            PreviousCrashes = [new FeedbackCrashInfo(default, 4242, "1.2.2")],
            CrashLogTail = "2026-06-01T10:00:00.0000000Z [UI] older\n\n2026-06-14T10:00:00.0000000Z [UI] newest\n   at Y()\n\n",
        };

        var text = report.ToIssueText();

        Assert.Contains("Crashed before: 1.2.2", text);
        Assert.Contains("newest\n   at Y()", text);
        Assert.DoesNotContain("older", text);
        Assert.DoesNotContain("4242", text);
    }

    [Theory]
    [InlineData(null, false, false, false, "bundle.zip")]
    [InlineData("/t/s.png", true, false, false, "/t/s.png")]
    [InlineData(null, false, true, true, "clipboard")]
    [InlineData(null, false, true, false, "feedback.txt")]
    public void The_confirmation_names_what_was_saved_and_copied(
        string? screenshot, bool screenshotCopied, bool shortened, bool messageCopied, string expected)
    {
        var text = FeedbackDialogViewModel.SubmittedText(
            new FeedbackSubmitResult("/t/bundle.zip", "u", screenshotCopied, screenshot, shortened, messageCopied));

        Assert.Contains(expected, text);
        if (screenshot is null)
            Assert.DoesNotContain("screenshot", text, StringComparison.OrdinalIgnoreCase);
    }

    [AvaloniaFact]
    public async Task The_dialog_warns_that_feedback_is_public_and_sends_no_screenshot_unless_chosen()
    {
        var service = new FakeFeedbackService();
        var dialog = new FeedbackDialogViewModel(
            new ShadUI.DialogManager(), service,
            new NotificationService(new ImmediateUiDispatcher(), TimeProvider.System, new RecordingUrls()));
        await dialog.InitializeAsync();
        using var host = ViewHost.Show(new FeedbackDialogView { DataContext = dialog }, 560, 600);

        Assert.Contains("public", host.Find<TextBlock>("Feedback.PublicNotice").Text);
        var include = host.Find<CheckBox>("Feedback.IncludeScreenshot");
        Assert.False(include.IsChecked);

        host.Click(host.Find<ToggleButton>("Feedback.ShowRawData"));
        Assert.Equal(SampleReport().ToIssueText(), host.Find<SelectableTextBlock>("Feedback.IssueDetails").Text);

        host.Click(host.Find<Button>("Feedback.Submit"));
        Assert.NotNull(service.Submitted);
        Assert.Null(service.Submitted.ScreenshotPng);

        host.Click(include);
        host.Click(host.Find<Button>("Feedback.Submit"));
        Assert.NotNull(service.Submitted.ScreenshotPng);
    }

    private sealed class FakeFeedbackService : IFeedbackService
    {
        private static readonly byte[] Png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

        public FeedbackSubmitRequest? Submitted { get; private set; }

        public Task<FeedbackCollectResult> CollectAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new FeedbackCollectResult(SampleReport(), Png));

        public Task<FeedbackSubmitResult> SubmitAsync(
            FeedbackSubmitRequest request, CancellationToken cancellationToken = default)
        {
            Submitted = request;
            return Task.FromResult(new FeedbackSubmitResult("/t/b.zip", "u", false, null, false, false));
        }
    }

    [Fact]
    public void WriteArtifacts_WritesBundleAndStandaloneScreenshot()
    {
        var json = SampleReport().ToJson();
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        var (bundlePath, screenshotPath) = FeedbackService.WriteArtifacts(json, "please fix", png);
        try
        {
            Assert.True(File.Exists(bundlePath));
            Assert.NotNull(screenshotPath);
            Assert.True(File.Exists(screenshotPath));
            // The loose PNG carries the raw bytes (the reliable drag source).
            Assert.Equal(png, File.ReadAllBytes(screenshotPath!));
            Assert.EndsWith("-screenshot.png", screenshotPath);
        }
        finally
        {
            File.Delete(bundlePath);
            if (screenshotPath is not null)
                File.Delete(screenshotPath);
        }
    }

    [Fact]
    public void WriteArtifacts_OmitsStandaloneScreenshotWhenNull()
    {
        var (bundlePath, screenshotPath) = FeedbackService.WriteArtifacts("{}", "", screenshotPng: null);
        try
        {
            Assert.True(File.Exists(bundlePath));
            Assert.Null(screenshotPath);
        }
        finally
        {
            File.Delete(bundlePath);
        }
    }

    [Fact]
    public void WriteBundle_WritesJsonMessageAndScreenshot()
    {
        var json = SampleReport().ToJson();
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };

        var path = FeedbackService.WriteBundle(json, "please fix", png);
        try
        {
            Assert.True(File.Exists(path));
            using var archive = ZipFile.OpenRead(path);

            var names = archive.Entries.Select(e => e.FullName).ToArray();
            Assert.Contains("diagnostics.json", names);
            Assert.Contains("feedback.txt", names);
            Assert.Contains("screenshot.png", names);

            using var reader = new StreamReader(
                archive.GetEntry("diagnostics.json")!.Open(), Encoding.UTF8);
            Assert.Contains("US5MA1BO", reader.ReadToEnd());

            using var msg = new StreamReader(
                archive.GetEntry("feedback.txt")!.Open(), Encoding.UTF8);
            Assert.Equal("please fix", msg.ReadToEnd());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void WriteBundle_OmitsScreenshotWhenNull()
    {
        var path = FeedbackService.WriteBundle("{}", "", screenshotPng: null);
        try
        {
            using var archive = ZipFile.OpenRead(path);
            Assert.DoesNotContain("screenshot.png", archive.Entries.Select(e => e.FullName));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── Recent logs (#1080) ─────────────────────────────────────────────

    private static readonly DateTimeOffset LogTime = new(2026, 6, 14, 11, 58, 0, TimeSpan.Zero);

    private static FeedbackReport ReportWithLogs() => FeedbackService.Redacted(
        SampleReport() with { CrashLogTail = "[Crash] at /Users/alice/Charts/US5MA1BO.000" },
        [
            new LogEntry(1, LogTime, LogTime, LogLevel.Information, "EncDotNet.S100.Viewer.Services.DatasetLoaderService", "Opened /Users/alice/Charts/US5MA1BO.000", null),
            new LogEntry(2, LogTime, LogTime.AddSeconds(4), LogLevel.Warning, "EncDotNet.S100.Viewer.Services.Secom.SecomClient", "SECOM fetch failed", "System.Net.Http.HttpRequestException: 503\n   at /Users/alice/src/x.cs:line 1", Count: 3),
        ],
        text => HomePathRedactor.Redact(text, "/Users/alice", ignoreCase: false));

    [Fact]
    public void Report_carries_recent_logs_with_the_home_directory_redacted()
    {
        var report = ReportWithLogs();

        Assert.Equal(2, report.RecentLogs.Count);
        Assert.Equal("Opened ~/Charts/US5MA1BO.000", report.RecentLogs[0].Message);
        Assert.Contains("at ~/src/x.cs", report.RecentLogs[1].Exception);
        Assert.Equal("[Crash] at ~/Charts/US5MA1BO.000", report.CrashLogTail);

        var text = report.LogsToText();
        Assert.Contains("INFO  [Datasets] EncDotNet.S100.Viewer.Services.DatasetLoaderService: Opened ~/Charts/US5MA1BO.000", text);
        Assert.Contains("WARN  [SECOM]", text);
        Assert.Contains("(×3, last ", text);
        Assert.DoesNotContain("/Users/alice", text);
    }

    [Fact]
    public void Recent_logs_stay_out_of_the_json_and_the_issue_url()
    {
        var report = ReportWithLogs();
        var json = report.ToJson();

        Assert.DoesNotContain("RecentLogs", json);
        Assert.DoesNotContain("SECOM fetch failed", json);

        var url = FeedbackService.BuildIssueUrl(report, "Broken", screenshotPath: null, screenshotOnClipboard: false);
        Assert.DoesNotContain(Uri.EscapeDataString("SECOM fetch failed"), url);
        Assert.DoesNotContain("SECOM%20fetch%20failed", url);
    }

    [Fact]
    public void WriteBundle_WritesLogsTxt()
    {
        var report = ReportWithLogs();

        var path = FeedbackService.WriteBundle(report.ToJson(), "please fix", screenshotPng: null, report.LogsToText());
        try
        {
            using var archive = ZipFile.OpenRead(path);
            using var reader = new StreamReader(archive.GetEntry("logs.txt")!.Open(), Encoding.UTF8);
            var logs = reader.ReadToEnd();
            Assert.Equal(report.LogsToText(), logs);
            Assert.Contains("SECOM fetch failed", logs);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void WriteBundle_SaysSoWhenThereAreNoLogs()
    {
        var path = FeedbackService.WriteBundle("{}", "", screenshotPng: null, logsText: string.Empty);
        try
        {
            using var archive = ZipFile.OpenRead(path);
            using var reader = new StreamReader(archive.GetEntry("logs.txt")!.Open(), Encoding.UTF8);
            Assert.Equal("(no log entries)", reader.ReadToEnd());
        }
        finally
        {
            File.Delete(path);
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
            new ThemeService(),
            new ViewerSettingsService(new ViewerSettings()),
            new FakeAppScreenshotProvider(),
            new MapCapabilityAccessor<IImageRenderer>(),
            logs: null);

        Assert.True(Assert.Single(service.BuildReport().Datasets).IsVisible);

        activeMap.Activate(second);
        Assert.False(Assert.Single(service.BuildReport().Datasets).IsVisible);
    }
}
