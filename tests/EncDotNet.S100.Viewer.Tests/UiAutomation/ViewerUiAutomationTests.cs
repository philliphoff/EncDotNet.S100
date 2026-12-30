using EncDotNet.S100.Collections;
using EncDotNet.S100.Collections.KnownSources;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Collections.Noaa;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests.UiAutomation;

/// <summary>
/// <see cref="ViewerUiAutomation"/> against real views: the element tree, every
/// action, and the failures, driven only through automation peers (the
/// <c>ui_*</c> MCP tools' backend), not through pointer input.
/// </summary>
public sealed class ViewerUiAutomationTests
{
    private static readonly UiTreeQuery Interactive = new(Root: null, Depth: 30, InteractiveOnly: true, MaxNodes: 2000);

    [AvaloniaFact]
    public async Task The_interactive_tree_lists_ids_and_actions_but_not_template_parts()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        datasets.Add("/data/US5SEAFL.000", "S-57");
        using var host = ViewHost.Show(new DatasetsView { DataContext = datasets }, width: 420, height: 900);
        var automation = Automation(host);

        var tree = await automation.GetTreeAsync(Interactive);

        var root = Assert.Single(tree.Roots);
        Assert.Equal("window", root.Kind);
        var all = Flatten(root.Element).ToList();
        var tab = Assert.Single(all, e => e.Id == "Datasets.DatasetsTab");
        Assert.Contains("selectionItem", tab.Patterns);
        Assert.Equal("tabItem", tab.Role);
        Assert.Contains(all, e => e.Id == "Datasets.List");
        Assert.DoesNotContain(all, e => e.Id?.StartsWith("PART_", StringComparison.Ordinal) == true);
        Assert.False(tree.Truncated);
        Assert.Equal(all.Count, tree.NodeCount);
    }

    [AvaloniaFact]
    public async Task A_masked_fields_text_is_not_in_the_tree()
    {
        using var data = new Keys.ProtectedDataTestSupport();
        var dialog = new EncDotNet.S100.Viewer.ViewModels.Keys.AddSystemDialogViewModel(data.Keyring, TimeProvider.System)
        {
            HardwareIdText = Keys.ProtectedDataTestSupport.HardwareIdText,
            Name = "Bridge",
        };
        using var host = ViewHost.Show(new AddSystemDialogView { DataContext = dialog });

        var tree = await Automation(host).GetTreeAsync(Interactive);

        Assert.Equal("Bridge", tree.Roots.SelectMany(r => Flatten(r.Element)).Single(e => e.Id == "AddSystem.Name").Value);
        Assert.DoesNotContain(Keys.ProtectedDataTestSupport.HardwareIdText, System.Text.Json.JsonSerializer.Serialize(tree), StringComparison.OrdinalIgnoreCase);
    }

    [AvaloniaFact]
    public async Task Selecting_and_invoking_drive_the_datasets_panel_and_within_scopes_a_rows_button()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var other = datasets.Add("/data/US5OTHER.000", "S-57");
        var cell = datasets.Add("/data/US5SEAFL.000", "S-57");
        using var host = ViewHost.Show(new DatasetsView { DataContext = datasets }, width: 420, height: 900);
        var automation = Automation(host);

        var tab = await automation.ActAsync(new UiTarget("Datasets.DatasetsTab", null), UiAction.Select, null);
        Assert.True(tab.Selected);

        // Rows have no id; the tree gives each a ref and its dataset's name.
        var tree = await automation.GetTreeAsync(Interactive);
        var row = Assert.Single(Flatten(tree.Roots[0].Element), e => e.Role == "listItem" && e.Name == cell.DisplayName);
        await automation.ActAsync(new UiTarget(null, row.Ref), UiAction.Select, null);
        Assert.Same(cell, datasets.SelectedDataset);

        // The row's ToggleVisibility button repeats per row: unscoped, the id is ambiguous.
        var ambiguous = await Assert.ThrowsAsync<UiAutomationException>(
            () => automation.ActAsync(new UiTarget("Datasets.Row.ToggleVisibility", null), UiAction.Invoke, null));
        Assert.Equal(UiFailure.Ambiguous, ambiguous.Failure);
        Assert.Equal(2, ambiguous.Candidates.Count);
        Assert.Contains(ambiguous.Candidates, c => c.Context?.Contains("US5SEAFL") == true);

        await automation.ActAsync(new UiTarget("Datasets.Row.ToggleVisibility", null, Within: row.Ref), UiAction.Invoke, null);
        Assert.False(cell.IsVisibleAnywhere);
        Assert.True(other.IsVisibleAnywhere);
    }

    [AvaloniaFact]
    public async Task The_wizard_can_be_completed_by_value_selection_toggle_and_invoke()
    {
        using var context = new LibraryTestContext();
        using var library = context.CreateService();
        library.Initialize();
        var wizard = new AddOnlineCatalogueWizardViewModel(
            TestCatalogueDirectory.Create(KnownCatalogueSources.All),
            () => new AddToLibraryDialogViewModel(library, new LibraryCatalogueReaders
            {
                NoaaEnc = (_, _) => Task.FromResult(NoaaEncProductCatalogReader.Read(
                    LibraryTestContext.RepoFile("tests", "EncDotNet.S100.Collections.Tests", "Fixtures", "noaa-enc-prodcat.xml"))),
            }, timeProvider: TimeProvider.System),
            openKeys: null,
            connectionFactory: null);
        wizard.Start(null);
        using var host = ViewHost.Show(new AddOnlineCatalogueWizardView { DataContext = wizard }, width: 640, height: 760);
        var automation = Automation(host);

        // There is nothing to go back to on the first step, so Back isn't shown.
        var hidden = await Assert.ThrowsAsync<UiAutomationException>(
            () => automation.ActAsync(new UiTarget("Wizard.Back", null), UiAction.Invoke, null));
        Assert.Equal(UiFailure.NotFound, hidden.Failure);

        var search = await automation.ActAsync(new UiTarget("Catalogues.Search", null), UiAction.SetValue, "NOAA ENC");
        Assert.Equal("NOAA ENC", search.Value);
        var list = (await automation.GetTreeAsync(Interactive with { Root = new UiTarget("Catalogues.List", null) })).Roots[0].Element;
        var row = Flatten(list).First(e => e.Role == "listItem" && e.Name?.Contains("all U.S. waters") == true);
        await automation.ActAsync(new UiTarget(null, row.Ref), UiAction.Select, null);
        await automation.ActAsync(new UiTarget("Wizard.Next", null), UiAction.Invoke, null);
        Assert.True(wizard.IsIncludeStep);  // NOAA ENC has no Connection step (#883)

        var state = wizard.Scope!.Choices("States")[0];
        var options = await Assert.ThrowsAsync<UiAutomationException>(
            () => automation.ActAsync(new UiTarget("CatalogueScope.Option", null), UiAction.Toggle, "on"));
        var first = options.Candidates.First(c => c.Context?.Contains(state.Label) == true);
        var toggled = await automation.ActAsync(new UiTarget(null, first.Ref), UiAction.Toggle, "on");
        Assert.Equal("on", toggled.Toggle);
        Assert.True(state.IsSelected);
        await automation.ActAsync(new UiTarget(null, first.Ref), UiAction.Toggle, "on");
        Assert.True(state.IsSelected);
    }

    [AvaloniaFact]
    public async Task A_context_menu_opens_as_a_popup_whose_items_can_be_invoked()
    {
        using var context = new LibraryTestContext();
        using var library = context.CreateService();
        library.Initialize();
        library.AddCollection("Charts", [new ExchangeSetSource(Guid.NewGuid(), null, context.CreateS57ExchangeSet("Charts"))]);
        await library.WhenIdle();
        using var panel = TestLibrary.Panel(
            library, new RecordingLibraryImporter(), new FakeLibraryLoader(), new FakeLibraryDownloader(), action => action(), coalesce: action => action(), time: TimeProvider.System,
            feedHealth: null,
            notifications: null,
            viewTime: null,
            timeFormat: null,
            sync: null);
        using var host = ViewHost.Show(new LibraryPanelView { DataContext = panel }, width: 420, height: 900);
        var automation = Automation(host);
        var collection = panel.Tree.Nodes.Single();

        var tree = await automation.GetTreeAsync(Interactive with { Root = new UiTarget("Library.Tree", null) });
        var node = Flatten(tree.Roots[0].Element).First(e => e.Role == "treeItem" && e.Name == "Charts");

        var collapsed = await automation.ActAsync(new UiTarget(null, node.Ref), UiAction.Collapse, null);
        Assert.False(collapsed.Expanded);
        var expanded = await automation.ActAsync(new UiTarget(null, node.Ref), UiAction.Expand, null);
        Assert.True(expanded.Expanded);

        // The menu acts on the node it opened on, which it selects first, as for
        // a right-click: open it on the source node while the collection is
        // selected. (Headless popups are overlays inside the window; on the
        // desktop the menu is a popup root, listed as a root of kind "popup".)
        var source = collection.Children.Single();
        var sourceNode = Flatten(tree.Roots[0].Element).Last(e => e.Role == "treeItem");
        Assert.Same(collection, panel.Tree.SelectedNode);
        await automation.ActAsync(new UiTarget(null, sourceNode.Ref), UiAction.ContextMenu, null);
        Assert.Same(source, panel.Tree.SelectedNode);
        await automation.ActAsync(new UiTarget(null, node.Ref), UiAction.ContextMenu, null);
        Assert.Same(collection, panel.Tree.SelectedNode);
        var withMenu = await automation.GetTreeAsync(Interactive);
        Assert.Contains(withMenu.Roots.SelectMany(r => Flatten(r.Element)), e => e.Id == "Library.NodeMenu.Rename");
        await automation.ActAsync(new UiTarget("Library.NodeMenu.Rename", null), UiAction.Invoke, null);

        Assert.True(collection.IsRenaming);
        await automation.ActAsync(new UiTarget("Library.Tree.RenameBox", null), UiAction.SetValue, "Harbour charts");
        // Leaving the box commits, as for a user.
        await automation.ActAsync(new UiTarget("Library.Filter", null), UiAction.Focus, null);
        await library.WhenIdle();

        Assert.False(collection.IsRenaming);
        Assert.Equal("Harbour charts", Assert.Single(library.Collections).Definition.Name);
    }

    [AvaloniaFact]
    public async Task Failures_say_what_is_wrong()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        datasets.Add("/data/US5SEAFL.000", "S-57");
        using var host = ViewHost.Show(new DatasetsView { DataContext = datasets }, width: 420, height: 900);
        var automation = Automation(host);

        var missing = await Assert.ThrowsAsync<UiAutomationException>(
            () => automation.ActAsync(new UiTarget("Datasets.Tab", null), UiAction.Select, null));
        Assert.Equal(UiFailure.NotFound, missing.Failure);
        Assert.Contains("Datasets.DatasetsTab", missing.Suggestions);

        var unsupported = await Assert.ThrowsAsync<UiAutomationException>(
            () => automation.ActAsync(new UiTarget("Datasets.DatasetsTab", null), UiAction.Invoke, null));
        Assert.Equal(UiFailure.NotSupported, unsupported.Failure);
        Assert.Contains("selectionItem", unsupported.Patterns);

        var stale = await Assert.ThrowsAsync<UiAutomationException>(
            () => automation.ActAsync(new UiTarget(null, "e999999"), UiAction.Invoke, null));
        Assert.Equal(UiFailure.NotFound, stale.Failure);
    }

    [AvaloniaFact]
    public async Task Max_nodes_truncates_the_tree()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        datasets.Add("/data/US5SEAFL.000", "S-57");
        using var host = ViewHost.Show(new DatasetsView { DataContext = datasets }, width: 420, height: 900);

        var tree = await Automation(host).GetTreeAsync(new UiTreeQuery(null, Depth: 30, InteractiveOnly: false, MaxNodes: 5));

        Assert.True(tree.Truncated);
        Assert.Equal(5, tree.NodeCount);
    }

    // #1225: an element whose children depth left out is marked, and listing
    // it as a root reaches them.
    [AvaloniaFact]
    public async Task Depth_cut_marks_elements_with_more_and_their_ref_lists_the_rest()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        datasets.Add("/data/US5SEAFL.000", "S-57");
        using var host = ViewHost.Show(new DatasetsView { DataContext = datasets }, width: 420, height: 900);
        var automation = Automation(host);

        var full = await automation.GetTreeAsync(new UiTreeQuery(null, Depth: 100, InteractiveOnly: false, MaxNodes: 5000));
        var shallow = await automation.GetTreeAsync(new UiTreeQuery(null, Depth: 2, InteractiveOnly: false, MaxNodes: 5000));

        Assert.False(full.Truncated);
        Assert.DoesNotContain(full.Roots.SelectMany(r => Flatten(r.Element)), e => e.More is not null);
        Assert.True(shallow.Truncated);
        var cut = shallow.Roots.SelectMany(r => Flatten(r.Element)).Where(e => e.More == true).ToList();
        Assert.NotEmpty(cut);
        Assert.All(cut, e => Assert.Null(e.Children));

        // Every element is reachable from the marked refs.
        var reached = new HashSet<string>(shallow.Roots.SelectMany(r => Flatten(r.Element)).Select(e => e.Ref));
        var pending = new Queue<string>(cut.Select(e => e.Ref));
        while (pending.TryDequeue(out var reference))
        {
            var next = await automation.GetTreeAsync(new UiTreeQuery(new UiTarget(null, reference), Depth: 2, InteractiveOnly: false, MaxNodes: 5000));
            foreach (var element in next.Roots.SelectMany(r => Flatten(r.Element)))
            {
                reached.Add(element.Ref);
                if (element.More == true)
                    pending.Enqueue(element.Ref);
            }
        }
        Assert.Equal(full.Roots.SelectMany(r => Flatten(r.Element)).Select(e => e.Ref).ToHashSet(), reached);
    }

    // In the interactive view an element is marked only when a listable
    // element (one with an id or an action) lies below it.
    [AvaloniaFact]
    public async Task Interactive_view_marks_only_elements_with_listable_descendants()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        datasets.Add("/data/US5SEAFL.000", "S-57");
        using var host = ViewHost.Show(new DatasetsView { DataContext = datasets }, width: 420, height: 900);
        var automation = Automation(host);

        var tree = await automation.GetTreeAsync(new UiTreeQuery(null, Depth: 1, InteractiveOnly: true, MaxNodes: 5000));

        var marked = tree.Roots.SelectMany(r => Flatten(r.Element)).Where(e => e.More == true).ToList();
        Assert.NotEmpty(marked);
        foreach (var element in marked)
        {
            var below = await automation.GetTreeAsync(new UiTreeQuery(new UiTarget(null, element.Ref), Depth: 1, InteractiveOnly: true, MaxNodes: 5000));
            Assert.NotNull(Assert.Single(below.Roots).Element.Children);
        }
    }

    private static ViewerUiAutomation Automation(ViewHost host) => new(() => [host.Window]);

    private static IEnumerable<UiElementSnapshot> Flatten(UiElementSnapshot element)
        => new[] { element }.Concat((element.Children ?? []).SelectMany(Flatten));
}
