using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.ViewModels;
using Mapsui.Layers;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Covers the Datasets-panel tabs refactor (issue #378): source→dataset
/// grouping, per-source visibility fan-out, inspector selection
/// coordination across the two tabs, and the conditional default tab.
/// </summary>
public class DatasetsPanelTabsTests
{
    private sealed class StubAssetSource : IAssetSource
    {
        public Task<Stream> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
            => Task.FromResult<Stream>(new MemoryStream());
        public void Dispose() { }
    }

    private sealed class NoopLoader : IDatasetLoaderService
    {
        public IReadOnlyDictionary<DatasetEntry, IDatasetProcessor> Processors { get; }
            = new Dictionary<DatasetEntry, IDatasetProcessor>();
        public IReadOnlyDictionary<DatasetEntry, IReadOnlyList<ILayer>> EntryLayers { get; }
            = new Dictionary<DatasetEntry, IReadOnlyList<ILayer>>();
        public event Action<DatasetEntry>? DatasetLoaded { add { } remove { } }
        public event Action<DatasetEntry>? DatasetRemoved { add { } remove { } }
        public void Initialize(MapViews views, ViewerCommandSettings? options) { }
        public Task LoadAsync(DatasetEntry entry, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ReRenderAllAsync() => Task.CompletedTask;
        public void RemoveEntry(DatasetEntry entry) { }
        public void SetEntryOrder(IReadOnlyList<DatasetEntry> ordered) { }
        public IReadOnlyList<ILayer> CurrentStackedLayers => Array.Empty<ILayer>();
        public IReadOnlyList<LayerStackEntry> CurrentStackEntries => Array.Empty<LayerStackEntry>();
        public event Action? LayerStackChanged { add { } remove { } }
        public bool GetActive(string datasetId) => true;
        public void SetActive(string datasetId, bool active) { }
        public event Action<string>? ActiveChanged { add { } remove { } }
    }

    private static DatasetsViewModel NewVm() => new(new NoopLoader());

    // ── Grouping ─────────────────────────────────────────────────────

    [Fact]
    public void Grouping_NestsDatasetsUnderTheirSource()
    {
        var vm = NewVm();
        var srcA = new StubAssetSource();
        var headerA = vm.RegisterExchangeSetHeader(srcA, "/a", null, null, 2, _ => { });

        var d1 = vm.AddFromExchangeSet(srcA, "a/d1.000", "S-101");
        var d2 = vm.AddFromExchangeSet(srcA, "a/d2.000", "S-101");

        Assert.Equal(2, headerA.MemberCount);
        Assert.Contains(d1, headerA.Datasets);
        Assert.Contains(d2, headerA.Datasets);
    }

    [Fact]
    public void Grouping_LooseDatasets_AreNotNestedUnderAnySource()
    {
        var vm = NewVm();
        var srcA = new StubAssetSource();
        var headerA = vm.RegisterExchangeSetHeader(srcA, "/a", null, null, 1, _ => { });

        vm.AddFromExchangeSet(srcA, "a/d1.000", "S-101");
        var loose = vm.Add("/disk/loose.000", "S-101");

        Assert.DoesNotContain(loose, headerA.Datasets);
        Assert.Equal(1, headerA.MemberCount);
    }

    [Fact]
    public void Grouping_KeepsMembersInEntriesOrder()
    {
        var vm = NewVm();
        var srcA = new StubAssetSource();
        var headerA = vm.RegisterExchangeSetHeader(srcA, "/a", null, null, 2, _ => { });

        // AddFromExchangeSet inserts at index 0, so the most recently added
        // entry leads. The nested list must mirror that order.
        var first = vm.AddFromExchangeSet(srcA, "a/d1.000", "S-101");
        var second = vm.AddFromExchangeSet(srcA, "a/d2.000", "S-101");

        Assert.Same(second, headerA.Datasets[0]);
        Assert.Same(first, headerA.Datasets[1]);
    }

    [Fact]
    public void Grouping_TwoSources_DoNotCrossContaminate()
    {
        var vm = NewVm();
        var srcA = new StubAssetSource();
        var srcB = new StubAssetSource();
        var headerA = vm.RegisterExchangeSetHeader(srcA, "/a", null, null, 1, _ => { });
        var headerB = vm.RegisterExchangeSetHeader(srcB, "/b", null, null, 1, _ => { });

        var da = vm.AddFromExchangeSet(srcA, "a/d.000", "S-101");
        var db = vm.AddFromExchangeSet(srcB, "b/d.000", "S-102");

        Assert.Single(headerA.Datasets);
        Assert.Single(headerB.Datasets);
        Assert.Contains(da, headerA.Datasets);
        Assert.Contains(db, headerB.Datasets);
    }

    // ── Per-source visibility fan-out ────────────────────────────────

    [Fact]
    public void SourceVisibility_HidesAllMembers_WhenAnyVisible()
    {
        var vm = NewVm();
        var src = new StubAssetSource();
        var header = vm.RegisterExchangeSetHeader(src, "/a", null, null, 2, _ => { });
        var d1 = vm.AddFromExchangeSet(src, "a/d1.000", "S-101");
        var d2 = vm.AddFromExchangeSet(src, "a/d2.000", "S-101");

        Assert.True(header.IsAnyDatasetVisible);

        header.ToggleVisibilityCommand.Execute(null);

        Assert.False(d1.IsVisibleAnywhere);
        Assert.False(d2.IsVisibleAnywhere);
        Assert.False(header.IsAnyDatasetVisible);
    }

    [Fact]
    public void SourceVisibility_ShowsAllMembers_WhenAllHidden()
    {
        var vm = NewVm();
        var src = new StubAssetSource();
        var header = vm.RegisterExchangeSetHeader(src, "/a", null, null, 2, _ => { });
        var d1 = vm.AddFromExchangeSet(src, "a/d1.000", "S-101");
        var d2 = vm.AddFromExchangeSet(src, "a/d2.000", "S-101");
        d1.SetVisible(false);
        d2.SetVisible(false);

        Assert.False(header.IsAnyDatasetVisible);

        header.ToggleVisibilityCommand.Execute(null);

        Assert.True(d1.IsVisibleAnywhere);
        Assert.True(d2.IsVisibleAnywhere);
        Assert.True(header.IsAnyDatasetVisible);
    }

    [Fact]
    public void SourceVisibility_IsAnyDatasetVisible_TracksMemberChanges()
    {
        var vm = NewVm();
        var src = new StubAssetSource();
        var header = vm.RegisterExchangeSetHeader(src, "/a", null, null, 1, _ => { });
        var d1 = vm.AddFromExchangeSet(src, "a/d1.000", "S-101");

        var raised = false;
        header.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ExchangeSetHeader.IsAnyDatasetVisible)) raised = true;
        };

        d1.SetVisible(false);

        Assert.True(raised);
        Assert.False(header.IsAnyDatasetVisible);
    }

    // ── Inspector selection coordination ─────────────────────────────

    [Fact]
    public void Selection_SourceNode_DrivesExchangeSetInspector()
    {
        var vm = NewVm();
        var src = new StubAssetSource();
        var header = vm.RegisterExchangeSetHeader(src, "/a", "ACME", "2024-01-01", 1, _ => { });
        vm.AddFromExchangeSet(src, "a/d1.000", "S-101");

        Assert.True(vm.ShowGroupedView);
        vm.SelectedSourceNode = header;

        Assert.True(vm.HasExchangeSetSelection);
        Assert.False(vm.HasSelection);
        Assert.False(vm.HasNoInspectorSelection);
        Assert.True(vm.IsInspectorVisible);
        Assert.Same(header, vm.InspectedExchangeSet);
    }

    [Fact]
    public void Selection_NestedDataset_DrivesDatasetInspector()
    {
        var vm = NewVm();
        var src = new StubAssetSource();
        vm.RegisterExchangeSetHeader(src, "/a", null, null, 1, _ => { });
        var d1 = vm.AddFromExchangeSet(src, "a/d1.000", "S-101");

        Assert.True(vm.ShowGroupedView);
        vm.SelectedSourceNode = d1;

        Assert.True(vm.HasSelection);
        Assert.False(vm.HasExchangeSetSelection);
        Assert.True(vm.IsInspectorVisible);
        Assert.Same(d1, vm.SelectedEntry);
        Assert.Null(vm.InspectedExchangeSet);
    }

    [Fact]
    public void Selection_FlatView_UsesFlatListSelection()
    {
        var vm = NewVm();
        var d1 = vm.Add("/disk/loose.000", "S-101");

        Assert.True(vm.ShowFlatView);
        vm.SelectedDataset = d1;

        Assert.True(vm.HasSelection);
        Assert.True(vm.IsInspectorVisible);
        Assert.Same(d1, vm.SelectedEntry);
        Assert.False(vm.HasExchangeSetSelection);
    }

    [Fact]
    public void Grouping_BySourceDefault_AndTogglingPreservesSelectedDataset()
    {
        var vm = NewVm();
        var src = new StubAssetSource();
        var header = vm.RegisterExchangeSetHeader(src, "/a", null, null, 1, _ => { });
        var nested = vm.AddFromExchangeSet(src, "a/d1.000", "S-101");
        var loose = vm.Add("/disk/loose.000", "S-101");

        // Unified grouped view shows exchange set headers followed by loose datasets.
        Assert.True(vm.GroupBySource);
        Assert.True(vm.ShowGroupBySourceToggle);
        Assert.True(vm.ShowGroupedView);
        Assert.Equal(new object[] { header, loose }, vm.GroupedNodes);
        Assert.Contains(nested, header.Datasets);

        // Selecting a dataset in grouped mode and switching to flat preserves selection.
        vm.SelectedSourceNode = nested;
        Assert.Same(nested, vm.SelectedEntry);

        vm.GroupBySource = false;
        Assert.True(vm.ShowFlatView);
        Assert.Same(nested, vm.SelectedDataset);
        Assert.Same(nested, vm.SelectedEntry);

        // Selecting a loose dataset in flat mode and switching back preserves it too.
        vm.SelectedDataset = loose;
        vm.GroupBySource = true;
        Assert.True(vm.ShowGroupedView);
        Assert.Same(loose, vm.SelectedSourceNode);
        Assert.Same(loose, vm.SelectedEntry);
    }

    [Fact]
    public void Selection_NothingSelected_CollapsesInspector()
    {
        var vm = NewVm();
        vm.Add("/disk/loose.000", "S-101");

        Assert.True(vm.HasNoInspectorSelection);
        Assert.False(vm.HasSelection);
        Assert.False(vm.HasExchangeSetSelection);
        Assert.False(vm.IsInspectorVisible);
    }

    [Fact]
    public void ClearSelection_DismissesAndCollapsesInspector()
    {
        var vm = NewVm();
        var loose = vm.Add("/disk/loose.000", "S-101");
        vm.SelectDataset(loose);
        Assert.True(vm.IsInspectorVisible);

        vm.ClearSelectionCommand.Execute(null);

        Assert.True(vm.HasNoInspectorSelection);
        Assert.False(vm.IsInspectorVisible);
        Assert.Null(vm.SelectedDataset);
        Assert.Null(vm.SelectedEntry);
    }

    // ── Contextual By-source toggle ──────────────────────────────────

    [Fact]
    public void GroupedView_EnabledByDefaultWhenExchangeSetsExist()
    {
        var vm = NewVm();
        var src = new StubAssetSource();
        vm.RegisterExchangeSetHeader(src, "/a", null, null, 1, _ => { });
        vm.AddFromExchangeSet(src, "a/d1.000", "S-101");

        Assert.True(vm.HasExchangeSets);
        Assert.True(vm.GroupBySource);
        Assert.True(vm.ShowGroupBySourceToggle);
        Assert.True(vm.ShowGroupedView);
        Assert.False(vm.ShowFlatView);
        Assert.Equal(DatasetsViewModel.DatasetsTabIndex, vm.ActiveTabIndex);
    }

    [Fact]
    public void GroupedView_HiddenWhenOnlyLooseDatasets()
    {
        var vm = NewVm();
        vm.Add("/disk/loose.000", "S-101");

        Assert.False(vm.HasExchangeSets);
        Assert.False(vm.ShowGroupBySourceToggle);
        Assert.False(vm.ShowGroupedView);
        Assert.True(vm.ShowFlatView);
        Assert.Equal(DatasetsViewModel.DatasetsTabIndex, vm.ActiveTabIndex);
    }

    [Fact]
    public void HasExchangeSets_FalseWhenNoneRegistered()
    {
        var vm = NewVm();
        Assert.False(vm.HasExchangeSets);
    }

    // ── Inspector sub-layers state and programmatic selection ────────

    [Fact]
    public void InspectorTab_DefaultsToDataset_AndMirrorsIndexAndSubLayersExpanded()
    {
        var vm = NewVm();
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Equal(DatasetInspectorTab.Dataset, vm.InspectorTab);
        Assert.Equal(0, vm.InspectorTabIndex);
        Assert.False(vm.IsSubLayersExpanded);

        vm.InspectorTab = DatasetInspectorTab.Layers;
        Assert.Equal(1, vm.InspectorTabIndex);
        Assert.True(vm.IsSubLayersExpanded);
        Assert.Contains(nameof(DatasetsViewModel.InspectorTab), changed);
        Assert.Contains(nameof(DatasetsViewModel.InspectorTabIndex), changed);
        Assert.Contains(nameof(DatasetsViewModel.IsSubLayersExpanded), changed);

        vm.IsSubLayersExpanded = false;
        Assert.Equal(DatasetInspectorTab.Dataset, vm.InspectorTab);
        Assert.Equal(0, vm.InspectorTabIndex);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void InspectorTabIndex_IgnoresOutOfRangeValues(int index)
    {
        var vm = NewVm();
        vm.InspectorTab = DatasetInspectorTab.Layers;

        vm.InspectorTabIndex = index;

        Assert.Equal(DatasetInspectorTab.Layers, vm.InspectorTab);
    }

    [Fact]
    public void InspectorTab_SurvivesSelectionChanges()
    {
        var vm = NewVm();
        var a = vm.Add("/disk/a.000", "S-101");
        var b = vm.Add("/disk/b.000", "S-101");
        vm.SelectDataset(a);
        vm.InspectorTab = DatasetInspectorTab.Layers;

        vm.SelectDataset(b);

        Assert.Equal(DatasetInspectorTab.Layers, vm.InspectorTab);
        Assert.True(vm.IsSubLayersExpanded);
    }

    [Fact]
    public void SelectDataset_SelectsEntryInUnifiedTab_AndDrivesTheInspector()
    {
        var vm = NewVm();
        var src = new StubAssetSource();
        vm.RegisterExchangeSetHeader(src, "/a", null, null, 1, _ => { });
        var cell = vm.AddFromExchangeSet(src, "a/d1.000", "S-101");

        vm.SelectDataset(cell);

        Assert.Equal(DatasetsViewModel.DatasetsTabIndex, vm.ActiveTabIndex);
        Assert.Same(cell, vm.SelectedDataset);
        Assert.Same(cell, vm.SelectedSourceNode);
        Assert.Same(cell, vm.SelectedEntry);
        Assert.True(vm.HasSelection);
        Assert.True(vm.IsInspectorVisible);
    }

    [Fact]
    public void LayersTab_CollapsesInspectorAndShowsAttachedLayerStack()
    {
        var loader = new NoopLoader();
        var vm = new DatasetsViewModel(loader);
        var stack = new LayerStackViewModel(loader, dynamicSources: null, timeFormat: null, displayCombinations: null, datasets: vm, legend: null);
        var cell = vm.Add("/disk/a.000", "S-101");
        vm.SelectDataset(cell);

        Assert.False(vm.HasLayerStack);
        vm.AttachLayerStack(stack);
        Assert.True(vm.HasLayerStack);
        Assert.Same(stack, vm.LayerStack);
        Assert.True(vm.IsInspectorVisible);

        vm.ActiveTabIndex = DatasetsViewModel.LayersTabIndex;
        Assert.True(vm.IsLayersTabSelected);
        Assert.False(vm.IsInspectorVisible);

        vm.ActiveTabIndex = DatasetsViewModel.DatasetsTabIndex;
        Assert.False(vm.IsLayersTabSelected);
        Assert.True(vm.IsInspectorVisible);
    }
}
