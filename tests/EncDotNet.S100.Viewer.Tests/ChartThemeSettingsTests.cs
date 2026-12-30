using Avalonia.Controls;
using EncDotNet.S100.Features;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views.Settings;
using ChartTheme = EncDotNet.S100.Pipelines.ChartTheme;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Tests <see cref="ChartTheme"/> persistence, <see cref="CatalogueRegistry"/>
/// live overlay switching and <see cref="AppearanceSettingsPageViewModel"/> binding.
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
