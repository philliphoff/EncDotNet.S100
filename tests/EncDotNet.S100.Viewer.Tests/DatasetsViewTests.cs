using Avalonia.Controls;
using Avalonia.Input;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The real Datasets panel, bound and laid out headlessly. The binding tests
/// cover what the MCP <c>select_dataset</c> tool relies on; the flow tests
/// drive the panel with pointer and keyboard input, as a user would, finding
/// controls by their <c>Datasets.*</c> automation ids.
/// </summary>
public sealed class DatasetsViewTests
{
    private static ViewHost Show(DatasetsViewModel datasets)
        => ViewHost.Show(new DatasetsView { DataContext = datasets }, width: 420, height: 900);

    [AvaloniaFact]
    public void Inspector_tabs_follow_the_view_model_both_ways()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var cell = datasets.Add("/data/US5SEAFL.000", "S-57");
        datasets.SelectDataset(cell);
        datasets.InspectorTab = DatasetInspectorTab.Layers;

        using var host = Show(datasets);
        var inspector = host.Find<TabControl>("Datasets.Inspector");
        Assert.Equal(1, inspector.SelectedIndex);

        ((TabItem)inspector.Items[0]!).IsSelected = true;
        Assert.Equal(DatasetInspectorTab.Dataset, datasets.InspectorTab);
    }

    [AvaloniaFact]
    public void Selecting_a_dataset_highlights_its_row_on_the_datasets_tab()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        datasets.Add("/data/US5OTHER.000", "S-57");
        var cell = datasets.Add("/data/US5SEAFL.000", "S-57");

        using var host = Show(datasets);
        datasets.SelectDataset(cell);
        host.Settle();

        Assert.Same(cell, host.Find<ListBox>("Datasets.List").SelectedItem);
        Assert.True(host.Find<TabControl>("Datasets.Inspector").IsVisible);
    }

    [AvaloniaFact]
    public void Clicking_a_row_selects_the_dataset_and_opens_its_inspector()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        datasets.Add("/data/US5OTHER.000", "S-57");
        var cell = datasets.Add("/data/US5SEAFL.000", "S-57");

        using var host = Show(datasets);
        host.Click(host.Find<TabItem>("Datasets.DatasetsTab"));
        Assert.False(datasets.HasSelection);

        host.Click(Row(host, cell));

        Assert.Same(cell, datasets.SelectedDataset);
        Assert.True(host.Find<TabControl>("Datasets.Inspector").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void Clicking_an_inspector_tab_switches_the_inspector()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var cell = datasets.Add("/data/US5SEAFL.000", "S-57");
        datasets.SelectDataset(cell);

        using var host = Show(datasets);
        host.Click(host.Find<TabItem>("Datasets.DatasetsTab"));
        Assert.Equal(DatasetInspectorTab.Dataset, datasets.InspectorTab);

        host.Click(host.Find<TabItem>("Datasets.Inspector.LayersTab"));
        Assert.Equal(DatasetInspectorTab.Layers, datasets.InspectorTab);

        // Findings are in the bottom dock now (validation-findings-ux D14).
        Assert.Empty(host.FindAll<TabItem>("Datasets.Inspector.ValidationTab"));
    }

    [AvaloniaFact]
    public void Arrow_keys_move_the_selection_through_the_list()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        datasets.Add("/data/US5OTHER.000", "S-57");
        datasets.Add("/data/US5SEAFL.000", "S-57");

        using var host = Show(datasets);
        host.Click(host.Find<TabItem>("Datasets.DatasetsTab"));
        // The list is in render order, newest on top; work down from the top row.
        var (top, next) = (datasets.Entries[0], datasets.Entries[1]);
        host.Click(Row(host, top));
        Assert.Same(top, datasets.SelectedDataset);

        host.Press(PhysicalKey.ArrowDown);
        Assert.Same(next, datasets.SelectedDataset);

        host.Press(PhysicalKey.ArrowUp);
        Assert.Same(top, datasets.SelectedDataset);
    }

    [AvaloniaFact]
    public void A_rows_buttons_act_on_that_dataset_only()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var other = datasets.Add("/data/US5OTHER.000", "S-57");
        var cell = datasets.Add("/data/US5SEAFL.000", "S-57");

        using var host = Show(datasets);
        host.Click(host.Find<TabItem>("Datasets.DatasetsTab"));
        Assert.Equal([cell, other], datasets.Entries);

        host.Click(host.Find<Button>("Datasets.Row.ToggleVisibility", Row(host, cell)));
        Assert.False(cell.IsVisibleAnywhere);
        Assert.True(other.IsVisibleAnywhere);

        host.Click(host.Find<Button>("Datasets.Row.MoveDown", Row(host, cell)));
        Assert.Equal([other, cell], datasets.Entries);

        host.Click(host.Find<Button>("Datasets.Row.Remove", Row(host, cell)));
        Assert.Equal([other], datasets.Entries);
    }

    [AvaloniaFact]
    public void Add_a_live_feed_lists_the_feeds_and_adds_the_one_chosen()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        SourceRegistration Feed(string id, string name) => new()
        {
            Id = id,
            DisplayName = name,
            Spec = "Test",
            Create = _ => throw new NotSupportedException(),
        };
        var tides = Feed("tides", "Tide stations");
        var currents = Feed("currents", "Current stations");
        var added = new List<SourceRegistration>();
        var view = new DatasetsView
        {
            DataContext = datasets,
            LiveFeeds = [tides, currents],
            AddLiveFeed = added.Add,
        };
        using var host = ViewHost.Show(view, width: 420, height: 900);

        var button = host.Find<Button>("Datasets.Empty.AddSource");
        host.Click(button);
        host.Settle();

        var menu = Assert.IsType<MenuFlyout>(button.Flyout);
        Assert.True(menu.IsOpen);
        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(["Tide stations", "Current stations"], items.Select(i => i.Header as string));

        host.Click(items[1]);
        host.Settle();
        Assert.Equal([currents], added);
    }

    [AvaloniaFact]
    public void Switching_to_layers_tab_shows_layer_stack_and_collapses_inspector()
    {
        var loader = new FakeDatasetLoaderService();
        var datasets = new DatasetsViewModel(loader);
        datasets.AttachLayerStack(new LayerStackViewModel(loader, dynamicSources: null, timeFormat: null, displayCombinations: null, datasets: datasets, legend: null));
        var cell = datasets.Add("/data/US5SEAFL.000", "S-57");
        datasets.SelectDataset(cell);

        using var host = Show(datasets);
        Assert.True(host.IsShown("Datasets.Inspector"));
        Assert.True(host.IsShown("Datasets.LayersTab"));

        host.Click(host.Find<TabItem>("Datasets.LayersTab"));
        host.Settle();

        Assert.Equal(DatasetsViewModel.LayersTabIndex, datasets.ActiveTabIndex);
        Assert.False(host.IsShown("Datasets.Inspector"));
        Assert.True(host.IsShown("LayerStack.ShowEmptyPlanes"));

        host.Click(host.Find<TabItem>("Datasets.DatasetsTab"));
        host.Settle();

        Assert.True(host.IsShown("Datasets.Inspector"));
    }

    private static ListBoxItem Row(ViewHost host, DatasetEntry entry)
        => host.Find<ListBoxItem>(item => ReferenceEquals(item.DataContext, entry));
}
