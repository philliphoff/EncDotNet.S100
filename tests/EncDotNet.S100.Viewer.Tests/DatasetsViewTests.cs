using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Viewer.Services.ProtectedData;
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
    public void Inspector_sublayers_follow_the_view_model_both_ways_and_hide_when_empty()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var cell = datasets.Add("/data/US5SEAFL.000", "S-57");
        datasets.SelectDataset(cell);

        using var host = Show(datasets);
        Assert.True(host.IsShown("Datasets.Inspector"));
        // Single-layer datasets hide the Sub-layers expander completely.
        Assert.False(host.IsShown("Datasets.Inspector.SubLayers"));

        cell.SubLayers.Add(new DatasetSubLayer("base", "Base chart"));
        cell.SubLayers.Add(new DatasetSubLayer("contours", "Depth contours"));
        host.Settle();

        var subLayers = host.Find<Expander>("Datasets.Inspector.SubLayers");
        Assert.True(host.IsShown("Datasets.Inspector.SubLayers"));
        Assert.False(subLayers.IsExpanded);

        datasets.InspectorTab = DatasetInspectorTab.Layers;
        host.Settle();
        Assert.True(subLayers.IsExpanded);

        subLayers.IsExpanded = false;
        host.Settle();
        Assert.Equal(DatasetInspectorTab.Dataset, datasets.InspectorTab);
    }

    [AvaloniaFact]
    public void The_inspector_says_in_full_what_the_dataset_holds_and_why_nothing_is_drawn()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var warnings = datasets.Add("/data/warnings.gml", "S-124");
        warnings.IsLoaded = true;
        datasets.SelectDataset(warnings);

        using var host = Show(datasets);
        warnings.Summary = new PortrayalSummary { FeatureCount = 1 };
        host.Settle();
        var line = host.Find<TextBlock>("Datasets.Inspector.Summary");
        Assert.Equal("1 feature", line.Text);
        var oneLine = line.Bounds.Height;

        warnings.Summary = new PortrayalSummary { FeatureCount = 5, NothingDrawn = NothingDrawnReason.WarningsHidden };
        host.Settle();

        // The reason is longer than the panel is wide: it wraps, never cut off.
        Assert.EndsWith("or they're turned off.", line.Text, StringComparison.Ordinal);
        Assert.True(line.Bounds.Height > 2 * oneLine, $"{line.Bounds.Height} against {oneLine}");
    }

    [AvaloniaFact]
    public void Selecting_a_dataset_highlights_its_row_on_the_datasets_tab()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        datasets.Add("/data/US5OTHER.000", "S-57");
        var cell = datasets.Add("/data/US5SEAFL.000", "S-57");

        using var host = Show(datasets);
        Assert.False(host.IsShown("Datasets.Inspector"));

        datasets.SelectDataset(cell);
        host.Settle();

        Assert.Same(cell, host.Find<ListBox>("Datasets.List").SelectedItem);
        Assert.True(host.Find<DockPanel>("Datasets.Inspector").IsVisible);
    }

    [AvaloniaFact]
    public void Clicking_a_row_opens_the_inspector_and_close_dismisses_it()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        datasets.Add("/data/US5OTHER.000", "S-57");
        var cell = datasets.Add("/data/US5SEAFL.000", "S-57");

        using var host = Show(datasets);
        host.Click(host.Find<TabItem>("Datasets.DatasetsTab"));
        Assert.False(datasets.HasSelection);
        Assert.False(host.IsShown("Datasets.Inspector"));

        host.Click(Row(host, cell));

        Assert.Same(cell, datasets.SelectedDataset);
        Assert.True(host.Find<DockPanel>("Datasets.Inspector").IsEffectivelyVisible);

        host.Click(host.Find<Button>("Datasets.Inspector.Close"));
        host.Settle();

        Assert.False(datasets.HasSelection);
        Assert.False(host.IsShown("Datasets.Inspector"));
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
    public void A_rows_controls_and_menu_act_on_that_dataset_only()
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

        var menu = host.RightClick(Row(host, cell).GetVisualDescendants().OfType<Border>().First(b => b.ContextMenu is not null));
        var moveDown = menu.Items.OfType<MenuItem>().Single(m => AutomationProperties.GetAutomationId(m) == "Datasets.RowMenu.MoveDown");
        moveDown.Command!.Execute(moveDown.CommandParameter);
        Assert.Equal([other, cell], datasets.Entries);
        host.Settle();

        var menuAfterMove = host.RightClick(Row(host, cell).GetVisualDescendants().OfType<Border>().First(b => b.ContextMenu is not null));
        var remove = menuAfterMove.Items.OfType<MenuItem>().Single(m => AutomationProperties.GetAutomationId(m) == "Datasets.RowMenu.Remove");
        remove.Command!.Execute(remove.CommandParameter);
        Assert.Equal([other], datasets.Entries);
    }

    [AvaloniaFact]
    public void By_source_toggle_groups_exchange_sets_by_default_and_switches_to_flat_order()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var source = new EmptyAssetSource();
        var header = datasets.RegisterExchangeSetHeader(source, "/data/ENC_ROOT", "ACME", "2026-10-01", 1, _ => { });
        var member = datasets.AddFromExchangeSet(source, "US5A.000", "S-57");
        var loose = datasets.Add("/data/LOOSE.000", "S-57");

        using var host = Show(datasets);
        var toggle = host.Find<ToggleButton>("Datasets.Toolbar.GroupBySource");
        Assert.True(toggle.IsEffectivelyVisible);
        Assert.True(toggle.IsChecked);
        Assert.True(host.IsShown("Datasets.Sources"));
        Assert.False(host.IsShown("Datasets.List"));
        Assert.Equal(new object[] { header, loose }, datasets.GroupedNodes);
        Assert.Contains(member, header.Datasets);

        host.Click(toggle);
        host.Settle();

        Assert.False(toggle.IsChecked);
        Assert.False(host.IsShown("Datasets.Sources"));
        Assert.True(host.IsShown("Datasets.List"));
    }

    [AvaloniaFact]
    public void The_exchange_set_inspector_says_which_protected_datasets_stay_closed()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var opened = 0;
        datasets.AttachProtectedData(() => opened++);
        var source = new EmptyAssetSource();
        var header = datasets.RegisterExchangeSetHeader(source, "/data/ENC-2026-52", "ACME", "2026-10-01", 5, _ => { });
        datasets.AddFromExchangeSet(source, "101AAA.000", "S-101");
        datasets.SelectedSourceNode = header;

        using var host = Show(datasets);
        Assert.True(host.IsShown("Datasets.ExchangeSetInspector"));
        Assert.False(host.IsShown("Datasets.ExchangeSetInspector.Protection"));

        header.Protection = ProtectionSummary.Of(2, [ProtectedDataProblem.PermitMissing, ProtectedDataProblem.PermitUntrusted, ProtectedDataProblem.PermitUntrusted]);
        host.Settle();

        Assert.Equal("2 of 5 protected datasets open", host.Find<TextBlock>("Datasets.ExchangeSetInspector.Protection").Text);
        Assert.Equal(
            ["2 closed: permit's issuer isn't trusted (SND2104)", "1 closed: no permit (SND2102)"],
            host.Find<ItemsControl>("Datasets.ExchangeSetInspector.Closed").GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        host.Click(host.Find<Button>("Datasets.ExchangeSetInspector.ProtectedData"));
        Assert.Equal(1, opened);

        header.Protection = ProtectionSummary.Of(5, []);
        host.Settle();
        Assert.False(host.IsShown("Datasets.ExchangeSetInspector.ProtectedData"));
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

    private sealed class EmptyAssetSource : IAssetSource
    {
        public Task<Stream> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
            => Task.FromResult<Stream>(new MemoryStream());
        public void Dispose() { }
    }
}
