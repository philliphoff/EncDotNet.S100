using Avalonia.Controls;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Addins;
using EncDotNet.S100.Viewer.Views;
using EncDotNet.S100.Viewer.Views.Settings;

namespace EncDotNet.S100.Viewer.Tests.Addins;

/// <summary>
/// Generic Settings → Add-ins page and shared AddinReviewDialogView tests (#1999).
/// </summary>
public sealed class AddinsSettingsAndReviewTests : IAsyncDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("s100-viewer-addins-");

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

    [AvaloniaFact]
    public async Task Settings_addins_page_lists_all_capabilities_invalid_manifests_and_review_status()
    {
        var paths = new ViewerDataPaths(baseDirectory: _temp.FullName);
        WriteManifest(paths.AddinsDirectory, "ais-one", """
            {
              "id": "acme.ais",
              "version": "2.1.0",
              "publisher": "Acme Marine",
              "displayName": "Acme AIS",
              "description": "Streams vessel traffic.",
              "executable": "dotnet",
              "arguments": ["acme.dll"],
              "capabilities": ["ais.provider.v1"],
              "options": [
                { "name": "ApiKey", "label": "API key", "kind": "secret", "required": true }
              ],
              "environment": { "ACME_MODE": "live" }
            }
            """);
        WriteManifest(paths.AddinsDirectory, "weather-one", """
            {
              "id": "acme.weather",
              "version": "0.9.0",
              "displayName": "Acme Weather",
              "executable": "./weather-addin",
              "capabilities": ["weather.grid.v1"]
            }
            """);
        WriteManifest(paths.AddinsDirectory, "bad-one", """
            {
              "id": "bad.no-caps",
              "version": "1.0.0",
              "executable": "./bad"
            }
            """);

        var trustStore = new JsonAddinTrustStore(paths.AddinTrustFilePath);
        await using var manager = new AddinHostManager([paths.AddinsDirectory], trustStore);
        var shell = new RecordingReviewShell();
        using var page = new AddinsSettingsPageViewModel(manager, shell, paths, dispatch: static a => a());

        Assert.Equal(3, page.Items.Count);
        Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.Addins_NeedsReviewStatusFormat, 2), page.StatusText);

        var aisRow = page.Items.Single(i => i.Id == "acme.ais");
        Assert.True(aisRow.CanReview);
        Assert.False(aisRow.CanRevoke);
        Assert.Contains("not verified", aisRow.Publisher, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Strings.Addins_Capability_AisProviderV1, aisRow.ServicesSummary);

        var invalidRow = page.Items.Single(i => i.HasError);
        Assert.Equal(AddinTrustState.Invalid, invalidRow.Addin.TrustState);
        Assert.False(invalidRow.CanReview);

        using var host = ViewHost.Show(new AddinsSettingsPage { DataContext = page }, width: 720, height: 640);
        Assert.True(host.IsShown("Addins.List"));
        Assert.False(host.IsShown("Addins.Empty"));

        // Review and allow the AIS add-in through the shared dialog.
        aisRow.ReviewCommand.Execute(null);
        var reviewed = Assert.Single(shell.Reviewed);
        var dialogVm = new AddinReviewDialogViewModel(reviewed, manager);
        using (var dialogHost = ViewHost.Show(new AddinReviewDialogView { DataContext = dialogVm }, width: 520, height: 640))
        {
            var allowButton = dialogHost.Find<Button>("AddinReview.Allow");
            var dontRunButton = dialogHost.Find<Button>("AddinReview.DontRun");
            // Neither Don't run nor Run add-in is the default button (#1999).
            Assert.False(allowButton.IsDefault);
            Assert.False(dontRunButton.IsDefault);
            Assert.False(dialogHost.IsShown("AddinReview.ChangedBanner"));
            Assert.False(dialogHost.IsShown("AddinReview.HostServices"));
            Assert.Contains("Acme Marine", dialogVm.Publisher, StringComparison.Ordinal);
            Assert.Contains("not verified", dialogVm.Publisher, StringComparison.OrdinalIgnoreCase);
            Assert.Single(dialogVm.Options);
            Assert.Single(dialogVm.EnvironmentEntries);

            dialogHost.Click(allowButton);
        }

        Assert.Equal(AddinTrustState.Allowed, manager.Get("acme.ais")!.TrustState);
        Assert.Equal(Strings.Addins_NeedsReviewStatusOne, page.StatusText);

        var updatedAisRow = page.Items.Single(i => i.Id == "acme.ais");
        Assert.True(updatedAisRow.CanRevoke);
        await updatedAisRow.RevokeCommand.ExecuteAsync(null);
        Assert.Equal(AddinTrustState.PendingReview, manager.Get("acme.ais")!.TrustState);
    }

    [AvaloniaFact]
    public async Task Review_dialog_lists_what_the_addin_reads_from_SoundCharts()
    {
        var paths = new ViewerDataPaths(baseDirectory: _temp.FullName);
        WriteManifest(paths.AddinsDirectory, "alarm", """
            {
              "id": "acme.alarm",
              "version": "1.0.0",
              "executable": "dotnet",
              "capabilities": ["ais.provider.v1"],
              "hostServices": ["host.ownship.v1", "host.environment.v1", "host.view.v1", "host.fleet.v1", "host.tides.v1"]
            }
            """);
        await using var manager = new AddinHostManager([paths.AddinsDirectory], new JsonAddinTrustStore(paths.AddinTrustFilePath));
        var dialogVm = new AddinReviewDialogViewModel(manager.Get("acme.alarm")!, manager);

        Assert.Equal(
            [
                $"{Strings.Addins_HostService_OwnShipV1} (host.ownship.v1)",
                $"{Strings.Addins_HostService_EnvironmentV1} (host.environment.v1)",
                $"{Strings.Addins_HostService_ViewV1} (host.view.v1)",
                $"{Strings.Addins_HostService_FleetV1} (host.fleet.v1)",
                string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.Addins_HostService_UnknownFormat, "host.tides.v1"),
            ],
            dialogVm.HostServices);

        using var dialogHost = ViewHost.Show(new AddinReviewDialogView { DataContext = dialogVm }, width: 520, height: 640);
        Assert.True(dialogHost.IsShown("AddinReview.HostServices"));
        dialogHost.Click(dialogHost.Find<Button>("AddinReview.Allow"));

        Assert.Equal(["host.ownship.v1", "host.environment.v1", "host.view.v1", "host.fleet.v1", "host.tides.v1"], manager.Get("acme.alarm")!.TrustRecord?.HostServices);
    }

    [Fact]
    public async Task Search_directories_combine_generic_settings_and_legacy_ais_overlay_directories()
    {
        var paths = new ViewerDataPaths(baseDirectory: _temp.FullName);
        var extraGeneric = Path.Combine(_temp.FullName, "extra-generic");
        var extraLegacy = Path.Combine(_temp.FullName, "extra-legacy");
        var settings = new ViewerSettings
        {
            SettingsFilePath = paths.SettingsFilePath,
            Addins = new AddinSettings { SearchDirectories = [extraGeneric] },
            AisOverlay = new AisOverlaySettings { AddinDirectories = [extraLegacy] },
        };

        var dirs = AddinsServiceCollectionExtensions.CollectSearchDirectories(paths, settings);
        Assert.Equal([paths.AddinsDirectory, extraGeneric, extraLegacy], dirs);
        await Task.CompletedTask;
    }

    [Fact]
    public void Search_directories_put_session_folders_first_as_full_paths()
    {
        var paths = new ViewerDataPaths(baseDirectory: _temp.FullName);
        var configured = Path.Combine(_temp.FullName, "configured");
        var session = Path.Combine(_temp.FullName, "session");
        var settings = new ViewerSettings
        {
            SettingsFilePath = paths.SettingsFilePath,
            Addins = new AddinSettings { SearchDirectories = [configured] },
        };

        var dirs = AddinsServiceCollectionExtensions.CollectSearchDirectories(paths, settings, [session, "relative", " ", session]);

        Assert.Equal([session, Path.GetFullPath("relative"), paths.AddinsDirectory, configured], dirs);
    }

    private static void WriteManifest(string root, string folderName, string json)
    {
        var dir = Directory.CreateDirectory(Path.Combine(root, folderName));
        File.WriteAllText(Path.Combine(dir.FullName, "addin.json"), json);
    }

    private sealed class RecordingReviewShell : IAddinReviewShell
    {
        public List<DiscoveredAddin> Reviewed { get; } = [];
        public List<string> OpenedFolders { get; } = [];

        public void ShowReview(DiscoveredAddin addin, Action<AddinTrustDecision>? onDecided = null) => Reviewed.Add(addin);
        public void OpenFolder(string path) => OpenedFolders.Add(path);
    }
}
