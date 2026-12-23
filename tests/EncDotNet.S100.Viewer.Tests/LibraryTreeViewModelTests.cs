using Avalonia.Threading;
using EncDotNet.S100.Collections;
using EncDotNet.S100.Collections.Indexing;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>The Library tree on its own (#1396): nodes, selection, node actions and status lines.</summary>
public sealed class LibraryTreeViewModelTests : IDisposable
{
    private readonly LibraryTestContext _context = new();
    private readonly CollectionLibrary _library;
    private readonly FakeLibraryLoader _loader = new();
    private readonly FakeLibraryDownloader _downloader = new();

    public LibraryTreeViewModelTests()
    {
        _library = _context.CreateService(CollectionIndexer.CreateDefault(feeds: [new RemoteIndexer()]));
        _library.Initialize();
    }

    public void Dispose()
    {
        _library.Dispose();
        _context.Dispose();
    }

    private LibraryTreeViewModel Tree(TestLibrary library) =>
        new(_library, new RecordingLibraryImporter(), new LibraryNodeStatus(_downloader, library.Download, sync: null, feedHealth: null, TimeProvider.System),
            timeFormat: null, action => action(), TimeProvider.System, identities: null, openKeys: null);

    private async Task<LibrarySource> OnlineAsync(string name = "Online")
    {
        _library.AddCollection(name, [new ChartCatalogsFeedSource(
            Guid.NewGuid(), null, new Uri("https://example.test/TEST_Catalog.xml"), ChartCatalogsFilter.All)]);
        await _library.WhenIdle();
        return _library.Collections.Single(c => c.Definition.Name == name).Sources.Single();
    }

    [Fact]
    public async Task The_tree_follows_the_Library_and_selects_the_first_collection()
    {
        var library = new TestLibrary(_library, _loader, _downloader);
        using var tree = Tree(library);
        Assert.True(tree.IsEmpty);
        var selections = 0;
        tree.SelectedNodeChanged += (_, _) => selections++;

        await OnlineAsync("First");
        await OnlineAsync("Second");

        Assert.Equal(["First", "Second"], tree.Nodes.Select(n => n.Name));
        Assert.Same(tree.Nodes[0], tree.SelectedNode);
        Assert.Equal(1, selections);
        Assert.False(tree.IsEmpty);

        // Removing the selected collection selects the next.
        tree.RemoveCommand.Execute(null);
        await _library.WhenIdle();
        Assert.Equal(["Second"], tree.Nodes.Select(n => n.Name));
        Assert.Same(tree.Nodes[0], tree.SelectedNode);
    }

    [Fact]
    public async Task A_download_started_outside_the_panel_shows_on_its_sources_status_line()
    {
        var source = await OnlineAsync();
        var library = new TestLibrary(_library, _loader, _downloader);
        using var tree = Tree(library);
        var node = tree.Nodes.Single().Children.Single();
        Assert.Null(node.DownloadStatus);

        // As the Timeline or MCP library_action would: through the workflow, not the panel.
        _downloader.Progress = new LibraryDownloadProgress(0, 0, 2, 0, 2_000);
        _downloader.Status = new LibraryDownloadItemStatus(LibraryDownloadItemState.Running, 0, 1_000);
        await library.Download.RunAsync([.. source.Index!.Items.Select(i => (i, source))], load: false, TestContext.Current.CancellationToken);
        tree.RefreshDownloadStatus();

        Assert.Equal(LibraryNodeText.Downloading(1, 2, 2_000), node.DownloadStatus);
        Assert.Equal(node.DownloadStatus, tree.Nodes.Single().DownloadStatus);

        // Once nothing is downloading, the line goes.
        _downloader.Progress = null;
        tree.RefreshDownloadStatus();
        Assert.Null(node.DownloadStatus);
    }

    [AvaloniaFact]
    public async Task A_change_from_another_thread_while_the_tree_is_created_waits_for_its_dispatcher()
    {
        // The indexing worker raises Changed on its own thread, possibly while the
        // constructor enumerates Nodes. Dispatched inline there, it changes them
        // under the enumeration ("Collection was modified").
        using var context = new LibraryTestContext();
        using var library = context.CreateService(new CollectionIndexer([new ForecastIndexer()]));
        library.Initialize();
        library.AddCollection("First", [new S100ForecastFeedSource(
            Guid.NewGuid(), null, new Uri("https://example.test/models/"), [new ForecastModel("cbofs", "Chesapeake Bay", 6, 48)])]);
        await library.WhenIdle();

        // The tree reads its clock while it enumerates the nodes for their counts.
        var time = new CallbackTime(() => RunOnOtherThread(() => library.AddCollection("Second", [])));
        var download = new TestLibrary(library, _loader, _downloader).Download;
        using var tree = new LibraryTreeViewModel(
            library, new RecordingLibraryImporter(), new LibraryNodeStatus(_downloader, download, sync: null, feedHealth: null, time),
            timeFormat: null, UiThread.RunOrPost, TimeProvider.System, identities: null, openKeys: null);

        Assert.True(time.WasRead);
        Assert.Equal(["First"], tree.Nodes.Select(n => n.Name));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["First", "Second"], tree.Nodes.Select(n => n.Name));
    }

    /// <summary>Runs <paramref name="action"/> to its end on a thread of its own, holding up the caller.</summary>
    private static void RunOnOtherThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => failure = Record.Exception(action));
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The change waited for the thread it was raised under.");
        Assert.Null(failure);
    }

    /// <summary>The system clock, which runs an action the first time it is read.</summary>
    private sealed class CallbackTime(Action onFirstRead) : TimeProvider
    {
        public bool WasRead { get; private set; }

        public override DateTimeOffset GetUtcNow()
        {
            if (!WasRead)
            {
                WasRead = true;
                onFirstRead();
            }

            return base.GetUtcNow();
        }
    }

    /// <summary>Indexes a forecast feed as no runs.</summary>
    private sealed class ForecastIndexer : ICollectionSourceIndexer
    {
        public bool CanIndex(CollectionSource source) => source is S100ForecastFeedSource;

        public ValueTask<string?> GetFingerprintAsync(CollectionSource source, CancellationToken cancellationToken) =>
            ValueTask.FromResult<string?>(null);

        public ValueTask<SourceIndex> IndexAsync(CollectionSource source, IProgress<IndexProgress>? progress, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new SourceIndex(source.Id, DateTimeOffset.UtcNow, null, [], []));
    }

    /// <summary>Indexes two online cells with a stated layout.</summary>
    private sealed class RemoteIndexer : ICollectionSourceIndexer
    {
        public bool CanIndex(CollectionSource source) => source is ChartCatalogsFeedSource;

        public ValueTask<string?> GetFingerprintAsync(CollectionSource source, CancellationToken cancellationToken) =>
            ValueTask.FromResult<string?>(null);

        public ValueTask<SourceIndex> IndexAsync(CollectionSource source, IProgress<IndexProgress>? progress, CancellationToken cancellationToken)
        {
            CollectionItem Cell(string name) => new()
            {
                Key = name,
                ProductSpec = "S-57",
                Name = name,
                Location = new RemoteItemLocation(new Uri($"https://example.test/{name}.zip"), 1_000, null, "community/TEST", null, new PackageLayout($"{name}.000", [])),
            };
            return ValueTask.FromResult(new SourceIndex(source.Id, DateTimeOffset.UtcNow, null, [Cell("RO1"), Cell("RO2")], []));
        }
    }
}
