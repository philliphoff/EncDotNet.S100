using Avalonia.Controls;
using EncDotNet.S100.Features;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.McpCapabilities;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views.Settings;
using ChartTheme = EncDotNet.S100.Pipelines.ChartTheme;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Tests <see cref="ChartTheme"/> persistence, <see cref="CatalogueRegistry"/>
/// live overlay switching (built-in and custom catalogues),
/// <see cref="PaletteMenuViewModel"/>, <see cref="ViewerChartThemeController"/>,
/// and <see cref="AppearanceSettingsPageViewModel"/> binding.
/// </summary>
public sealed class ChartThemeSettingsTests : IDisposable
{
    private readonly string _settingsPath = Path.Combine(Path.GetTempPath(), $"chart-theme-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        if (File.Exists(_settingsPath)) File.Delete(_settingsPath);
    }

    [Fact]
    public void ViewerSettingsService_SelectedChartTheme_PersistsAndRaisesEvent()
    {
        var raw = new ViewerSettings { SettingsFilePath = _settingsPath, ChartTheme = "PaperChart" };
        var service = new ViewerSettingsService(raw);
        Assert.Equal(ChartTheme.PaperChart, service.SelectedChartTheme);

        ChartTheme? observed = null;
        service.ChartThemeChanged += theme => observed = theme;

        service.SelectedChartTheme = ChartTheme.Ecdis;

        Assert.Equal(ChartTheme.Ecdis, observed);
        Assert.Equal("Ecdis", raw.ChartTheme);
    }

    [Fact]
    public async Task CatalogueRegistry_SetChartTheme_SwapsS101HashAndRaisesCataloguesChanged()
    {
        var ct = TestContext.Current.CancellationToken;
        var raw = new ViewerSettings { SettingsFilePath = _settingsPath, ChartTheme = "Ecdis" };
        using var features = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
        using var portrayals = new PortrayalCatalogueManager();
        var registry = new CatalogueRegistry(raw, features, portrayals);
        registry.Initialize(featureCatalogues: null, portrayalCatalogues: null);

        var ecdisIdentity = registry.Identity;
        var ecdisHash = await portrayals.GetCatalogueHashAsync(new Core.SpecRef("S-101", default), ct);

        string? changedSpec = null;
        registry.CataloguesChanged += (_, e) => changedSpec = e.Spec.Name;

        Assert.True(registry.SetChartTheme(ChartTheme.PaperChart));
        Assert.Equal("S-101", changedSpec);
        Assert.Equal(ChartTheme.PaperChart, registry.ChartTheme);
        Assert.NotEqual(ecdisIdentity, registry.Identity);

        var paperHash = await portrayals.GetCatalogueHashAsync(new Core.SpecRef("S-101", default), ct);
        Assert.NotNull(ecdisHash);
        Assert.NotNull(paperHash);
        Assert.NotEqual(ecdisHash, paperHash);

        // Switching back restores the exact upstream ECDIS catalogue hash.
        Assert.True(registry.SetChartTheme(ChartTheme.Ecdis));
        Assert.Equal(ecdisIdentity, registry.Identity);
        Assert.Equal(ecdisHash, await portrayals.GetCatalogueHashAsync(new Core.SpecRef("S-101", default), ct));
    }

    [Fact]
    public async Task CatalogueRegistry_SetChartTheme_AppliesOverlayToCustomS101Catalogue()
    {
        var ct = TestContext.Current.CancellationToken;
        using var files = new CatalogueFixtures();
        var customDir = files.PortrayalFolder("9.0.0", product: "S-101");
        // Seed the custom folder with the bundled S-101 colorProfile.xml so the
        // paper-chart overlay transforms real S-101 colour tokens.
        using (var bundled = Specification.CreatePortrayalCatalogueSource("S-101"))
        await using (var src = await bundled.OpenAsync("ColorProfiles/colorProfile.xml", ct))
        {
            var destPath = Path.Combine(customDir, "ColorProfiles", "colorProfile.xml");
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            await using var dst = File.Create(destPath);
            await src.CopyToAsync(dst, ct);
        }

        var raw = new ViewerSettings { SettingsFilePath = _settingsPath, ChartTheme = "Ecdis" };
        using var features = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
        using var portrayals = new PortrayalCatalogueManager();
        var registry = new CatalogueRegistry(raw, features, portrayals);
        registry.Initialize(featureCatalogues: null, portrayalCatalogues: null);

        var detected = CatalogueSpecDetection.Detect(customDir).Catalogue!;
        registry.Use(detected, keepAfterRestart: false);

        var ecdisHash = await portrayals.GetCatalogueHashAsync(new Core.SpecRef("S-101", default), ct);
        Assert.True(registry.SetChartTheme(ChartTheme.PaperChart));
        var paperHash = await portrayals.GetCatalogueHashAsync(new Core.SpecRef("S-101", default), ct);

        Assert.NotNull(ecdisHash);
        Assert.NotNull(paperHash);
        Assert.NotEqual(ecdisHash, paperHash);

        Assert.True(registry.SetChartTheme(ChartTheme.Ecdis));
        Assert.Equal(ecdisHash, await portrayals.GetCatalogueHashAsync(new Core.SpecRef("S-101", default), ct));
    }

    [Fact]
    public void PaletteMenuViewModel_ChartThemePropertiesAndCommands_SyncWithSettings()
    {
        var service = new ViewerSettingsService(new ViewerSettings { SettingsFilePath = _settingsPath });
        var vm = new PaletteMenuViewModel(service);

        Assert.True(vm.IsChartThemeEcdis);
        Assert.False(vm.IsChartThemePaperChart);

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.SetChartThemePaperChartCommand.Execute(null);

        Assert.Equal(ChartTheme.PaperChart, service.SelectedChartTheme);
        Assert.False(vm.IsChartThemeEcdis);
        Assert.True(vm.IsChartThemePaperChart);
        Assert.Contains(nameof(PaletteMenuViewModel.IsChartThemeEcdis), changed);
        Assert.Contains(nameof(PaletteMenuViewModel.IsChartThemePaperChart), changed);

        vm.SetChartThemeEcdisCommand.Execute(null);

        Assert.Equal(ChartTheme.Ecdis, service.SelectedChartTheme);
        Assert.True(vm.IsChartThemeEcdis);
        Assert.False(vm.IsChartThemePaperChart);
    }

    [Fact]
    public async Task ViewerChartThemeController_SetThemeAsync_UpdatesSettingsRedrawsAndReturnsAffectedDatasets()
    {
        var ct = TestContext.Current.CancellationToken;
        var raw = new ViewerSettings { SettingsFilePath = _settingsPath, ChartTheme = "Ecdis" };
        var settings = new ViewerSettingsService(raw);
        using var features = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
        using var portrayals = new PortrayalCatalogueManager();
        var registry = new CatalogueRegistry(raw, features, portrayals);
        registry.Initialize(featureCatalogues: null, portrayalCatalogues: null);

        var s101 = new DatasetEntry("/tmp/chart.000", "S-101") { IsLoaded = true };
        var s57 = new DatasetEntry("/tmp/enc.000", "S-57") { IsLoaded = true };
        s57.SetPortrayalSpec("S-101");
        var s102 = new DatasetEntry("/tmp/bathy.h5", "S-102") { IsLoaded = true };
        var entries = new List<DatasetEntry> { s101, s57, s102 };
        var loader = new FakeDatasetLoaderService();
        using var redraw = new CatalogueRedrawCoordinator(registry, () => entries, loader);

        var controller = new ViewerChartThemeController(settings, registry, redraw, work => work());
        Assert.Equal(ChartTheme.Ecdis, controller.CurrentTheme);

        var datasets = await controller.SetThemeAsync(ChartTheme.PaperChart, ct);

        Assert.Equal(ChartTheme.PaperChart, controller.CurrentTheme);
        Assert.Equal(ChartTheme.PaperChart, settings.SelectedChartTheme);
        Assert.Equal([s101.Id.Value, s57.Id.Value], datasets);
        Assert.Equal([s101, s57], Assert.Single(loader.Reloaded));

        // Setting the already-active theme is idempotent and does not reload again.
        var again = await controller.SetThemeAsync(ChartTheme.PaperChart, ct);
        Assert.Equal([s101.Id.Value, s57.Id.Value], again);
        Assert.Single(loader.Reloaded);
    }

    [Fact]
    public void AppearanceSettingsPageViewModel_ExposesChartThemesAndConverterLabels()
    {
        var service = new ViewerSettingsService(new ViewerSettings { SettingsFilePath = _settingsPath });
        var vm = new AppearanceSettingsPageViewModel(service);

        Assert.Equal([ChartTheme.Ecdis, ChartTheme.PaperChart], AppearanceSettingsPageViewModel.AvailableChartThemes);
        Assert.Equal(ChartTheme.Ecdis, vm.SelectedChartTheme);

        vm.SelectedChartTheme = ChartTheme.PaperChart;
        Assert.Equal(ChartTheme.PaperChart, service.SelectedChartTheme);

        Assert.Equal(Strings.ChartTheme_Ecdis, ChartThemeNameConverter.Instance.Convert(ChartTheme.Ecdis, typeof(string), null, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(Strings.ChartTheme_PaperChart, ChartThemeNameConverter.Instance.Convert(ChartTheme.PaperChart, typeof(string), null, System.Globalization.CultureInfo.InvariantCulture));
    }

    [AvaloniaFact]
    public void AppearanceSettingsPage_ChartThemeComboBox_UpdatesService()
    {
        var service = new ViewerSettingsService(new ViewerSettings { SettingsFilePath = _settingsPath });
        var vm = new AppearanceSettingsPageViewModel(service);
        using var host = ViewHost.Show(new AppearanceSettingsPage { DataContext = vm });

        var combo = host.Find<ComboBox>("Settings.ChartTheme");
        Assert.Equal(ChartTheme.Ecdis, combo.SelectedItem);

        combo.SelectedItem = ChartTheme.PaperChart;
        host.Settle();

        Assert.Equal(ChartTheme.PaperChart, service.SelectedChartTheme);
    }
}
