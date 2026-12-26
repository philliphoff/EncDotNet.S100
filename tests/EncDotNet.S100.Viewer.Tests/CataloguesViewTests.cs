using Avalonia.Controls;
using EncDotNet.S100.Features;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The real Catalogues activity (design note <c>catalogue-panels.md</c> §6.1),
/// bound and laid out headlessly, driven through its <c>Catalogues.*</c>
/// automation ids.
/// </summary>
public sealed class CataloguesViewTests : IDisposable
{
    private readonly CatalogueFixtures _files = new();
    private readonly ViewerSettings _settings;
    private readonly FeatureCatalogueManager _features = new();
    private readonly PortrayalCatalogueManager _portrayals = new();

    public CataloguesViewTests()
    {
        _settings = new ViewerSettings { SettingsFilePath = Path.Combine(_files.Root, "settings.json") };
    }

    public void Dispose()
    {
        _features.Dispose();
        _portrayals.Dispose();
        _files.Dispose();
    }

    private CatalogueRegistry Registry()
    {
        var registry = new CatalogueRegistry(_settings, _features, _portrayals);
        registry.Initialize(null, null);
        return registry;
    }

    private static ViewHost Show(CataloguesViewModel vm) =>
        ViewHost.Show(new CataloguesView { DataContext = vm }, width: 820, height: 640);

    [AvaloniaFact]
    public void The_changed_pill_lists_a_custom_product_and_revert_in_its_details_puts_the_built_in_back()
    {
        var registry = Registry();
        registry.Use(CatalogueSpecDetection.Detect(_files.PortrayalFolder("9.1.0")).Catalogue!);
        var vm = TestCatalogues.ViewModel(registry, _settings);
        using var host = Show(vm);

        Assert.False(host.IsShown("Catalogues.Pill.Problems"));
        host.Click(host.Find<RadioButton>("Catalogues.Pill.Changed"));
        host.Settle();

        var list = host.Find<ListBox>("Catalogues.List");
        var row = Assert.Single(host.FindAll<ListBoxItem>("Catalogues.Row"));
        Assert.Same(vm.SelectedRow, list.SelectedItem);
        Assert.Equal("S-102", vm.SelectedRow?.Spec);
        Assert.Contains("Custom", Avalonia.Automation.AutomationProperties.GetName(row), StringComparison.Ordinal);
        Assert.True(host.IsShown("Catalogues.Details.Reload"));

        host.Click(host.Find<Button>("Catalogues.Details.Revert"));
        host.Settle();

        Assert.Equal(CatalogueFixtures.BuiltInVersion, _portrayals.GetProvider("S-102").Catalogue.Version);
        Assert.False(host.IsShown("Catalogues.Details.Revert"));
    }

    [AvaloniaFact]
    public void Choosing_an_edition_pins_it_shows_use_latest_and_a_product_at_one_edition_has_no_chooser()
    {
        var registry = Registry();
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var vm = TestCatalogues.ViewModel(registry, _settings, timeProvider: clock);
        vm.ShowProduct("S-101");
        using var host = Show(vm);

        var chooser = host.Find<ComboBox>("Catalogues.Details.Edition");
        Assert.True(chooser.IsEnabled);
        Assert.Equal("Edition", Avalonia.Automation.AutomationProperties.GetName(chooser));
        Assert.Equal("2.1.0, 2.0.0", host.Find<SelectableTextBlock>("Catalogues.Details.Edition.Included").Text);
        Assert.False(host.IsShown("Catalogues.Details.UseLatest"));

        chooser.SelectedItem = vm.SelectedRow?.Edition?.Items.Single(i => i.Text == "2.0.0");
        host.Settle();
        Assert.Equal(EncDotNet.S100.Core.CatalogueEditionPolicy.Latest, registry.Editions.GetPolicy("S-101"));

        // The pick applies once the chooser settles (catalogue-versions-ux.md §4).
        clock.Advance(CataloguesViewModel.EditionDebounce);
        host.Settle();
        Assert.Equal("Always 2.0.0", Assert.IsType<CatalogueEditionItemViewModel>(chooser.SelectedItem).ClosedText);

        Assert.Equal(
            EncDotNet.S100.Core.CatalogueEditionPolicy.Pin(new EncDotNet.S100.Core.SpecVersion(2, 0, 0)),
            registry.Editions.GetPolicy("S-101"));
        Assert.StartsWith("Every S-101 chart is drawn with 2.0.0", host.Find<SelectableTextBlock>("Catalogues.Details.Edition.Help").Text, StringComparison.Ordinal);
        Assert.True(host.IsShown("Catalogues.Details.UseLatest"));

        host.Click(host.Find<Button>("Catalogues.Details.UseLatest"));
        host.Settle();

        Assert.Equal(EncDotNet.S100.Core.CatalogueEditionPolicy.Latest, registry.Editions.GetPolicy("S-101"));
        Assert.False(host.IsShown("Catalogues.Details.UseLatest"));

        vm.ShowProduct("S-102");
        host.Settle();
        Assert.False(host.IsShown("Catalogues.Details.Edition"));
    }

    [AvaloniaFact]
    public void Typing_in_the_filter_narrows_the_list_and_updates_the_count()
    {
        var vm = TestCatalogues.ViewModel(Registry(), _settings);
        using var host = Show(vm);

        host.Click(host.Find<TextBox>("Catalogues.Filter"));
        host.Type("S-104");
        host.Settle();

        Assert.Single(host.FindAll<ListBoxItem>("Catalogues.Row"));
        Assert.Equal($"1 of {vm.AllCount}", host.Find<TextBlock>("Catalogues.Count").Text);
        Assert.Equal("S-104", vm.SelectedRow?.Spec);
    }

    [AvaloniaFact]
    public void A_product_missing_its_portrayal_offers_add_portrayal_catalogue_and_remove_product()
    {
        var registry = Registry();
        registry.Use(CatalogueSpecDetection.Detect(_files.FeatureFile("0.1.0", product: "S-199")).Catalogue!);
        var vm = TestCatalogues.ViewModel(registry, _settings);
        using var host = Show(vm);

        vm.ShowProduct("S-199");
        host.Settle();

        Assert.True(host.IsShown("Catalogues.Pill.Problems"));
        Assert.True(host.IsShown("Catalogues.Details.AddPortrayal"));
        Assert.True(host.IsShown("Catalogues.Details.RemoveProduct"));
        Assert.False(host.IsShown("Catalogues.Details.Revert"));
    }

    // On the UI thread: the view model refreshes there when the registry changes.
    [AvaloniaFact]
    public void Implements_ISettingsPage_and_surfaces_problem_status_for_settings_nav()
    {
        var registry = Registry();
        var vm = TestCatalogues.ViewModel(registry, _settings);
        ISettingsPage page = vm;

        Assert.Equal(SettingsCategory.Catalogues, page.Category);
        Assert.Equal("Settings.Category.Catalogues", page.AutomationId);
        Assert.Equal(35, page.Order);
        Assert.Null(page.StatusText);
        Assert.False(vm.HasStatus);

        registry.Use(CatalogueSpecDetection.Detect(_files.FeatureFile("0.1.0", product: "S-199")).Catalogue!);

        Assert.True(vm.HasStatus);
        Assert.True(vm.StatusIsWarning);
        Assert.Equal("1 catalogue problem", page.StatusText);
    }
}
