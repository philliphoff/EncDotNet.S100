using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.ViewModels;
using Mapsui.Layers;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Tests for <see cref="ExchangeSetService.OpenSubsetAsync"/> — opening the
/// datasets chosen in the Library panel rather than a whole exchange set
/// (issue #655).
/// </summary>
public sealed class ExchangeSetServiceSubsetTests
{
    private static string Fixture(string name) => LibraryTestContext.Datasets("ExchangeSets", name);

    private static (DatasetsViewModel Datasets, ExchangeSetService Service, CountingLoader Loader) CreateSystem()
    {
        var loader = new CountingLoader();
        var datasets = new DatasetsViewModel(loader);
        return (datasets, new ExchangeSetService(datasets, Notifications.TestNotifications.Create(), lazyCoordinator: null, metadataReader: null, s57CatalogCache: null), loader);
    }

    private static ExchangeSetSubsetItem Cell(string name) =>
        new($"{name}/{name}.000", [], "S-57", name);

    [Fact]
    public async Task Opens_only_the_requested_items_under_one_header()
    {
        var (datasets, service, loader) = CreateSystem();
        using var _ = service;
        var root = Fixture("Synthetic-S57-Framed");

        var entries = await service.OpenSubsetAsync(
            new ExchangeSetSubsetRequest(root, "CATALOG.031", [Cell("US5WA52M")]), defer: false, cancellationToken: TestContext.Current.CancellationToken);

        var entry = Assert.Single(entries);
        Assert.Equal("US5WA52M", entry.DisplayName);
        Assert.Equal(Path.Combine("US5WA52M", "US5WA52M.000"), entry.RelativePath);
        Assert.Equal(5, entry.UsageBand);
        Assert.False(entry.IsDeferred);  // loaded now, not left to the lazy loader
        Assert.Single(datasets.Entries);
        Assert.Equal(1, loader.Loads);
        var header = Assert.Single(datasets.ExchangeSetHeaders);
        Assert.Equal(1, header.LoadedCount);
    }

    [Fact]
    public async Task An_explicit_load_takes_a_dataset_loaded_as_you_pan_out_of_the_lazy_loader()
    {
        var loader = new CountingLoader();
        var datasets = new DatasetsViewModel(loader);
        using var coordinator = new EncDotNet.S100.Viewer.Services.LazyLoading.ExchangeSetLazyLoadCoordinator(
            new FakeViewportSet(), (_, _) => Task.CompletedTask, _ => { },
            options: null,
            marshal: null,
            hasVisibleTileWork: null,
            unloadMany: null,
            planners: null);
        using var service = new ExchangeSetService(datasets, Notifications.TestNotifications.Create(), coordinator, metadataReader: null, s57CatalogCache: null);
        var request = new ExchangeSetSubsetRequest(Fixture("Synthetic-S57-Framed"), "CATALOG.031", [Cell("US5WA52M")]);
        var ct = TestContext.Current.CancellationToken;

        var entry = Assert.Single(await service.OpenSubsetAsync(request, defer: true, ct));
        Assert.Equal(1, coordinator.DeferredCount);
        // As the lazy loader leaves a cell it loaded while panning.
        entry.IsLoaded = true;
        entry.IsDeferred = false;

        await service.OpenSubsetAsync(request, defer: false, ct);

        // It stays loaded, and panning away no longer unloads it.
        Assert.Equal(0, coordinator.DeferredCount);
        Assert.Equal(0, coordinator.LoadedCount);
        Assert.False(entry.IsDeferred);
        Assert.Equal(0, loader.Loads);
    }

    [Fact]
    public async Task A_second_subset_of_the_same_set_reuses_its_header_and_entries()
    {
        var (datasets, service, _) = CreateSystem();
        using var __ = service;
        var root = Fixture("Synthetic-S57-Framed");

        var first = await service.OpenSubsetAsync(
            new ExchangeSetSubsetRequest(root, "CATALOG.031", [Cell("US5WA51M")]), defer: false, cancellationToken: TestContext.Current.CancellationToken);
        var second = await service.OpenSubsetAsync(
            new ExchangeSetSubsetRequest(root, "CATALOG.031", [Cell("US5WA51M"), Cell("US5WA52M")]), defer: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Same(first[0], second[0]);
        Assert.Equal(2, datasets.Entries.Count);
        Assert.Equal(2, Assert.Single(datasets.ExchangeSetHeaders).LoadedCount);
    }

    [Fact]
    public async Task A_set_already_opened_from_the_File_menu_is_reused()
    {
        var (datasets, service, _) = CreateSystem();
        using var __ = service;
        var root = Fixture("Synthetic-S57-Framed");
        await service.OpenAsync(root, cancellationToken: TestContext.Current.CancellationToken);

        var entries = await service.OpenSubsetAsync(
            new ExchangeSetSubsetRequest(root + Path.DirectorySeparatorChar, "CATALOG.031", [Cell("US5WA52M")]), defer: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains(entries[0], datasets.Entries);
        Assert.Equal(2, datasets.Entries.Count);
        Assert.Single(datasets.ExchangeSetHeaders);
    }

    [Fact]
    public async Task S100_subset_carries_updates_and_display_scales()
    {
        var (datasets, service, _) = CreateSystem();
        using var __ = service;

        var entries = await service.OpenSubsetAsync(
            new ExchangeSetSubsetRequest(
                Fixture("Synthetic-S101Updates"),
                "CATALOG.XML",
                [new ExchangeSetSubsetItem("S-101/SYNTH101.000", ["S-101/SYNTH101.001", "S-101/SYNTH101.002"], "S-101", "SYNTH101",
                    MinimumDisplayScale: 90_000, MaximumDisplayScale: 12_000)]),
            defer: false,
            cancellationToken: TestContext.Current.CancellationToken);

        var entry = Assert.Single(entries);
        Assert.Equal(2, entry.UpdateRelativePaths.Count);
        Assert.Equal(90_000, entry.MinimumDisplayScale);
        Assert.Null(entry.UsageBand);  // S-101 names carry no S-57 band
        Assert.Single(datasets.ExchangeSetHeaders);
    }

    [Fact]
    public async Task A_library_sources_sets_share_one_header_until_the_last_closes()
    {
        var (datasets, service, _) = CreateSystem();
        using var __ = service;
        var label = new EncDotNet.S100.Collections.Library.LibrarySourceLabel(Guid.NewGuid(), "Warnings — Canada");
        var ct = TestContext.Current.CancellationToken;

        // Two folders of one Library source (as downloaded objects or cells are), then one of another source.
        await service.OpenSubsetAsync(
            new ExchangeSetSubsetRequest(Fixture("Synthetic-S57-Framed"), "CATALOG.031", [Cell("US5WA51M")], label), defer: false, ct);
        await service.OpenSubsetAsync(
            new ExchangeSetSubsetRequest(
                Fixture("Synthetic-S101Updates"), "CATALOG.XML",
                [new ExchangeSetSubsetItem("S-101/SYNTH101.000", [], "S-101", "SYNTH101")], label),
            defer: false, ct);

        var header = Assert.Single(datasets.ExchangeSetHeaders);
        Assert.Equal("Warnings — Canada", header.DisplayName);
        Assert.Equal(2, header.SetCount);
        Assert.Equal(2, header.MemberCount);
        Assert.Equal(2, header.LoadedCount);
        Assert.Null(header.Producer);  // several sets: no single producer
        Assert.Equal(Path.GetFullPath(LibraryTestContext.Datasets("ExchangeSets")), header.SourcePath);  // the folder they share

        // Closing one dataset keeps the source's header for the other.
        datasets.Entries.Remove(datasets.Entries.Single(e => e.DisplayName == "US5WA51M"));
        Assert.Same(header, Assert.Single(datasets.ExchangeSetHeaders));
        Assert.Equal((1, 1), (header.SetCount, header.LoadedCount));

        header.CloseCommand.Execute(null);
        Assert.Empty(datasets.Entries);
        Assert.Empty(datasets.ExchangeSetHeaders);
    }

    [Fact]
    public async Task Different_library_sources_keep_their_own_headers()
    {
        var (datasets, service, _) = CreateSystem();
        using var __ = service;
        var ct = TestContext.Current.CancellationToken;

        await service.OpenSubsetAsync(new ExchangeSetSubsetRequest(Fixture("Synthetic-S57-Framed"), "CATALOG.031", [Cell("US5WA51M")],
            new EncDotNet.S100.Collections.Library.LibrarySourceLabel(Guid.NewGuid(), "A")), defer: false, ct);
        await service.OpenSubsetAsync(new ExchangeSetSubsetRequest(Fixture("Synthetic-S101Updates"), "CATALOG.XML",
            [new ExchangeSetSubsetItem("S-101/SYNTH101.000", [], "S-101", "SYNTH101")],
            new EncDotNet.S100.Collections.Library.LibrarySourceLabel(Guid.NewGuid(), "B")), defer: false, ct);

        Assert.Equal(["A", "B"], datasets.ExchangeSetHeaders.Select(h => h.DisplayName));
    }

    [Fact]
    public async Task Closing_the_header_releases_the_subset()
    {
        var (datasets, service, _) = CreateSystem();
        using var __ = service;
        await service.OpenSubsetAsync(
            new ExchangeSetSubsetRequest(Fixture("Synthetic-S57-Framed"), "CATALOG.031", [Cell("US5WA51M")]), defer: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Single(datasets.ExchangeSetHeaders).CloseCommand.Execute(null);

        Assert.Empty(datasets.Entries);
        Assert.Empty(datasets.ExchangeSetHeaders);
    }

    [Fact]
    public async Task Deferred_open_keeps_its_header_through_the_batch_insert()
    {
        // Regression: the batch registration raises a collection Reset before
        // the tracked set's entries are recorded; the set must not be released.
        var loader = new CountingLoader();
        var datasets = new DatasetsViewModel(loader);
        using var coordinator = new Services.LazyLoading.ExchangeSetLazyLoadCoordinator(
            new FakeViewportSet(), (_, _) => Task.CompletedTask, _ => { },
            new Services.LazyLoading.LazyLoadOptions { CellThreshold = 1 },
            marshal: null,
            hasVisibleTileWork: null,
            unloadMany: null,
            planners: null);
        using var service = new ExchangeSetService(datasets, Notifications.TestNotifications.Create(), coordinator, metadataReader: null, s57CatalogCache: null);

        await service.OpenAsync(Fixture("Synthetic-S57-Framed"), cancellationToken: TestContext.Current.CancellationToken);
        var subset = await service.OpenSubsetAsync(
            new ExchangeSetSubsetRequest(Fixture("Synthetic-S101Updates"), "CATALOG.XML",
                [new ExchangeSetSubsetItem("S-101/SYNTH101.000", [], "S-101", "SYNTH101")]),
            defer: true,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(3, datasets.Entries.Count);
        Assert.Equal(2, datasets.ExchangeSetHeaders.Count);
        Assert.True(subset[0].IsDeferred);
        Assert.Equal(0, loader.Loads);
    }

    private static ExchangeSetSubsetRequest Framed(
        EncDotNet.S100.Collections.Library.LibrarySourceLabel? label, params string[] cells) =>
        new(Fixture("Synthetic-S57-Framed"), "CATALOG.031", [.. cells.Select(Cell)], label);

    private static ExchangeSetSubsetRequest Updates(EncDotNet.S100.Collections.Library.LibrarySourceLabel? label) =>
        new(Fixture("Synthetic-S101Updates"), "CATALOG.XML", [new ExchangeSetSubsetItem("S-101/SYNTH101.000", [], "S-101", "SYNTH101")], label);

    private static (DatasetsViewModel Datasets, ExchangeSetService Service, Services.LazyLoading.ExchangeSetLazyLoadCoordinator Coordinator) CreateDeferringSystem()
    {
        var datasets = new DatasetsViewModel(new CountingLoader());
        var coordinator = new Services.LazyLoading.ExchangeSetLazyLoadCoordinator(
            new FakeViewportSet(), (_, _) => Task.CompletedTask, _ => { },
            options: null, marshal: null, hasVisibleTileWork: null, unloadMany: null, planners: null);
        return (datasets, new ExchangeSetService(datasets, Notifications.TestNotifications.Create(), coordinator, metadataReader: null, s57CatalogCache: null), coordinator);
    }

    [Fact]
    public async Task Several_sets_are_listed_in_one_update()
    {
        var (datasets, service, coordinator) = CreateDeferringSystem();
        using var _ = coordinator;
        using var __ = service;
        var label = new EncDotNet.S100.Collections.Library.LibrarySourceLabel(Guid.NewGuid(), "Charts");
        var updates = new List<System.Collections.Specialized.NotifyCollectionChangedAction>();
        datasets.Entries.CollectionChanged += (_, e) => updates.Add(e.Action);

        var results = await service.OpenSubsetsDeferredAsync(
            [Framed(label, "US5WA51M", "US5WA52M"), Updates(label)], TestContext.Current.CancellationToken);

        Assert.Single(updates);
        Assert.All(results, r => Assert.Null(r.Error));
        Assert.Equal(["US5WA51M", "US5WA52M"], results[0].Entries.Select(e => e.DisplayName));
        Assert.Equal(["SYNTH101"], results[1].Entries.Select(e => e.DisplayName));
        // As when opened one after another: the later set on top.
        Assert.Equal(["SYNTH101", "US5WA51M", "US5WA52M"], datasets.Entries.Select(e => e.DisplayName));
        Assert.All(datasets.Entries, e => Assert.True(e.IsDeferred));
        Assert.Equal(3, coordinator.DeferredCount);
        var header = Assert.Single(datasets.ExchangeSetHeaders);
        Assert.Equal((2, 3, 3), (header.SetCount, header.LoadedCount, header.MemberCount));

        // Each set is still released on its own.
        service.CloseEntries(results[1].Entries);
        Assert.Equal((1, 2, 2), (header.SetCount, header.LoadedCount, header.MemberCount));
    }

    [Fact]
    public async Task Several_sets_reuse_what_is_listed_and_list_a_repeated_dataset_once()
    {
        var (datasets, service, coordinator) = CreateDeferringSystem();
        using var _ = coordinator;
        using var __ = service;
        var ct = TestContext.Current.CancellationToken;
        var first = Assert.Single(await service.OpenSubsetAsync(Framed(null, "US5WA51M"), defer: true, ct));

        var results = await service.OpenSubsetsDeferredAsync([Framed(null, "US5WA51M", "US5WA52M"), Framed(null, "US5WA52M")], ct);

        Assert.Equal(2, datasets.Entries.Count);
        Assert.Same(first, results[0].Entries[0]);
        Assert.Same(results[0].Entries[1], Assert.Single(results[1].Entries));
        Assert.Single(datasets.ExchangeSetHeaders);
    }

    [Fact]
    public async Task A_set_that_cannot_be_read_does_not_stop_the_others()
    {
        var (datasets, service, coordinator) = CreateDeferringSystem();
        using var _ = coordinator;
        using var __ = service;
        var broken = Path.Combine(Path.GetTempPath(), $"broken-{Guid.NewGuid():N}.zip");
        await File.WriteAllTextAsync(broken, "not a zip", TestContext.Current.CancellationToken);
        try
        {
            var results = await service.OpenSubsetsDeferredAsync(
                [new ExchangeSetSubsetRequest(broken, null, [Cell("GONE")]), Updates(null)], TestContext.Current.CancellationToken);

            Assert.IsType<InvalidDataException>(results[0].Error);
            Assert.Empty(results[0].Entries);
            Assert.Equal("SYNTH101", Assert.Single(results[1].Entries).DisplayName);
            Assert.Single(datasets.Entries);
        }
        finally
        {
            File.Delete(broken);
        }
    }

    [Fact]
    public async Task Cancelling_several_sets_lists_nothing_and_releases_them()
    {
        var (datasets, service, coordinator) = CreateDeferringSystem();
        using var _ = coordinator;
        using var __ = service;
        using var cancel = new CancellationTokenSource();
        // Cancel once the first set is open.
        datasets.ExchangeSetHeaders.CollectionChanged += (_, _) => cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.OpenSubsetsDeferredAsync([Framed(null, "US5WA51M"), Updates(null)], cancel.Token));

        Assert.Empty(datasets.Entries);
        Assert.Empty(datasets.ExchangeSetHeaders);
    }

    private sealed class CountingLoader : IDatasetLoaderService
    {
        public int Loads { get; private set; }
        public IReadOnlyDictionary<DatasetEntry, IDatasetProcessor> Processors { get; } = new Dictionary<DatasetEntry, IDatasetProcessor>();
        public IReadOnlyDictionary<DatasetEntry, IReadOnlyList<ILayer>> EntryLayers { get; } = new Dictionary<DatasetEntry, IReadOnlyList<ILayer>>();
        public event Action<DatasetEntry>? DatasetLoaded { add { } remove { } }
        public event Action<DatasetEntry>? DatasetRemoved { add { } remove { } }
        public void Initialize(MapViews views, ViewerCommandSettings? options) { }
        public Task LoadAsync(DatasetEntry entry, CancellationToken cancellationToken = default)
        {
            Loads++;
            return Task.CompletedTask;
        }
        public Task ReRenderAllAsync() => Task.CompletedTask;
        public void RemoveEntry(DatasetEntry entry) { }
        public void SetEntryOrder(IReadOnlyList<DatasetEntry> ordered) { }
        public IReadOnlyList<ILayer> CurrentStackedLayers => [];
        public IReadOnlyList<LayerStackEntry> CurrentStackEntries => [];
        public event Action? LayerStackChanged { add { } remove { } }
        public bool GetActive(string datasetId) => true;
        public void SetActive(string datasetId, bool active) { }
        public event Action<string>? ActiveChanged { add { } remove { } }
    }
}
