using Avalonia.Controls;
using EncDotNet.S100.Addins.Alerts;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tests.Notifications;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views.Settings;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests.Addins;

/// <summary>Add-ins' alerts as notifications, and the <b>Raise alerts</b> toggle (#2178).</summary>
public sealed class AddinAlertServiceTests : IAsyncDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("s100-viewer-alerts-");

    public ValueTask DisposeAsync()
    {
        try
        {
            _temp.Delete(recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }

        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Alerts_show_by_severity_and_go_when_cleared_without_being_acknowledged()
    {
        await using var rig = await Rig.CreateAsync(_temp);
        var acknowledged = new List<string>();
        var announced = new List<string>();
        rig.Notifications.Announced += (_, text) => announced.Add(text);
        GeoPosition? centred = null;
        rig.CentreOn = p => centred = p;

        rig.Service.Show("acme.alarm", "Depth alarm", [
            Alert("a", AddinAlertSeverity.Alarm, new GeoPosition(50, -1)),
            Alert("w", AddinAlertSeverity.Warning),
            Alert("c", AddinAlertSeverity.Caution, text: ""),
        ], acknowledged.Add);

        Assert.Equal(3, rig.Notifications.Active.Count);
        var alarm = rig.Notifications.Active.Single(n => n.Title == "Title a");
        Assert.Equal(NotificationSeverity.Error, alarm.Severity);
        Assert.True(alarm.IsPersistent);
        Assert.Equal("Text a From Depth alarm.", alarm.Message);
        Assert.Equal(NotificationSeverity.Warning, rig.Notifications.Active.Single(n => n.Title == "Title w").Severity);
        var caution = rig.Notifications.Active.Single(n => n.Title == "Title c");
        Assert.Equal(NotificationSeverity.Info, caution.Severity);
        Assert.False(caution.IsPersistent);
        Assert.Equal("From Depth alarm.", caution.Message);
        Assert.Equal(3, announced.Count);

        alarm.Actions.Single(a => a.Label == Strings.AddinAlert_Show).Command.Execute(null);
        Assert.Equal(new GeoPosition(50, -1), centred);

        rig.Service.Show("acme.alarm", "Depth alarm", [Alert("w", AddinAlertSeverity.Warning)], acknowledged.Add);

        Assert.Equal("Title w", Assert.Single(rig.Notifications.Active).Title);
        Assert.Empty(acknowledged);
    }

    [Fact]
    public async Task Acknowledging_dismisses_and_tells_the_addin_and_an_escalation_shows_again()
    {
        await using var rig = await Rig.CreateAsync(_temp);
        var acknowledged = new List<string>();
        rig.Service.Show("acme.alarm", "Depth alarm", [Alert("a", AddinAlertSeverity.Warning)], acknowledged.Add);

        var shown = Assert.Single(rig.Notifications.Active);
        shown.Actions.Single(a => a.Label == Strings.AddinAlert_Acknowledge).Command.Execute(null);

        Assert.Empty(rig.Notifications.Active);
        Assert.Equal(["a"], acknowledged);

        // The feed marks it acknowledged: it stays away, the same severity too.
        rig.Service.Show("acme.alarm", "Depth alarm", [Alert("a", AddinAlertSeverity.Warning) with { IsAcknowledged = true }], acknowledged.Add);
        Assert.Empty(rig.Notifications.Active);

        // An alarm needs acknowledging again.
        rig.Service.Show("acme.alarm", "Depth alarm", [Alert("a", AddinAlertSeverity.Alarm)], acknowledged.Add);
        Assert.Equal(NotificationSeverity.Error, Assert.Single(rig.Notifications.Active).Severity);

        rig.Notifications.DismissAll();
        Assert.Equal(["a", "a"], acknowledged);
    }

    [Fact]
    public async Task A_live_alert_is_updated_in_place()
    {
        await using var rig = await Rig.CreateAsync(_temp);
        rig.Service.Show("acme.alarm", "Depth alarm", [Alert("a", AddinAlertSeverity.Caution)], static _ => { });
        var first = Assert.Single(rig.Notifications.Active);

        rig.Service.Show("acme.alarm", "Depth alarm", [Alert("a", AddinAlertSeverity.Warning, text: "Closer")], static _ => { });

        var updated = Assert.Single(rig.Notifications.Active);
        Assert.Same(first, updated);
        Assert.Equal(NotificationSeverity.Warning, updated.Severity);
        Assert.Equal("Closer From Depth alarm.", updated.Message);
    }

    [Fact]
    public async Task Switching_on_runs_a_feed_only_for_an_allowed_addin_and_is_kept()
    {
        await using var rig = await Rig.CreateAsync(_temp);
        Assert.False(rig.Service.IsEnabled("acme.alarm"));

        rig.Service.SetEnabled("acme.alarm", true);
        Assert.Equal(["acme.alarm"], rig.Settings.Addins?.AlertAddins);
        Assert.False(rig.Service.IsRunning("acme.alarm"));

        rig.Manager.Allow("acme.alarm");
        Assert.True(rig.Service.IsRunning("acme.alarm"));
        Assert.Equal(1, rig.FeedsMade);

        rig.Service.SetEnabled("acme.alarm", false);
        Assert.False(rig.Service.IsRunning("acme.alarm"));
        Assert.Null(rig.Settings.Addins?.AlertAddins);
    }

    [AvaloniaFact]
    public async Task The_row_toggle_shows_for_an_alerts_addin_and_switches_it_once_allowed()
    {
        await using var rig = await Rig.CreateAsync(_temp);
        using var page = new AddinsSettingsPageViewModel(rig.Manager, new NoShell(), rig.Paths, dispatch: static a => a(), alerts: rig.Service);
        var row = page.Items.Single(i => i.Id == "acme.alarm");
        Assert.True(row.OffersAlerts);
        Assert.False(row.CanRaiseAlerts);
        Assert.Contains(Strings.Addins_Capability_AlertsProviderV1, row.ServicesSummary, StringComparison.Ordinal);
        Assert.False(page.Items.Single(i => i.Id == "acme.ais").OffersAlerts);

        rig.Manager.Allow("acme.alarm");
        row = page.Items.Single(i => i.Id == "acme.alarm");
        Assert.True(row.CanRaiseAlerts);

        using var host = ViewHost.Show(new AddinsSettingsPage { DataContext = page }, width: 720, height: 640);
        var toggles = host.FindAll<ToggleSwitch>("Addins.Row.RaiseAlerts").Where(t => t.IsVisible).ToList();
        var toggle = Assert.Single(toggles);
        Assert.True(toggle.IsEnabled);
        host.Click(toggle);

        Assert.True(rig.Service.IsEnabled("acme.alarm"));
        Assert.True(rig.Service.IsRunning("acme.alarm"));
    }

    private static AddinAlert Alert(string id, AddinAlertSeverity severity, GeoPosition? position = null, string? text = null) =>
        new(id, severity, "Title " + id, text ?? "Text " + id, position, DateTimeOffset.UnixEpoch);

    private sealed class NoShell : IAddinReviewShell
    {
        public void ShowReview(DiscoveredAddin addin, Action<AddinTrustDecision>? onDecided = null)
        {
        }

        public void OpenFolder(string path)
        {
        }
    }

    private sealed class Rig : IAsyncDisposable
    {
        private int _feedsMade;

        private Rig(ViewerDataPaths paths, AddinHostManager manager)
        {
            Paths = paths;
            Manager = manager;
            Settings = new ViewerSettings { SettingsFilePath = Path.Combine(paths.AddinsDirectory, "..", "settings.json") };
            Notifications = new NotificationService(new ImmediateUiDispatcher(), new FakeTimeProvider(), new RecordingUrls());
            Service = new AddinAlertService(
                manager,
                Settings,
                Notifications,
                p => CentreOn(p),
                static a => a(),
                _ =>
                {
                    Interlocked.Increment(ref _feedsMade);
                    // Nothing listens there: the feed only waits and tries again.
                    return AddinAlertFeed.ForEndpoint(new Uri("http://127.0.0.1:9"), new Dictionary<string, string>(), TimeProvider.System);
                });
        }

        public ViewerDataPaths Paths { get; }

        public AddinHostManager Manager { get; }

        public ViewerSettings Settings { get; }

        public NotificationService Notifications { get; }

        public AddinAlertService Service { get; }

        public Action<GeoPosition> CentreOn { get; set; } = static _ => { };

        public int FeedsMade => Volatile.Read(ref _feedsMade);

        public static Task<Rig> CreateAsync(DirectoryInfo temp)
        {
            var paths = new ViewerDataPaths(baseDirectory: temp.FullName);
            Write(paths.AddinsDirectory, "alarm", """
                { "id": "acme.alarm", "version": "1.0.0", "displayName": "Depth alarm", "executable": "./alarm", "capabilities": ["alerts.provider.v1"] }
                """);
            Write(paths.AddinsDirectory, "ais", """
                { "id": "acme.ais", "version": "1.0.0", "executable": "./ais", "capabilities": ["ais.provider.v1"] }
                """);
            var manager = new AddinHostManager([paths.AddinsDirectory], new JsonAddinTrustStore(paths.AddinTrustFilePath));
            return Task.FromResult(new Rig(paths, manager));
        }

        public async ValueTask DisposeAsync()
        {
            Service.Dispose();
            await Manager.DisposeAsync();
        }

        private static void Write(string root, string folder, string json)
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, folder));
            File.WriteAllText(Path.Combine(dir.FullName, "addin.json"), json);
        }
    }
}
