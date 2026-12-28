using System.Collections.Concurrent;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Mcp.Tools.Tests.Fakes;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.LazyLoading;
using EncDotNet.S100.Viewer.Services.PassageCheck;
using EncDotNet.S100.Viewer.ViewModels;
using CellBounds = EncDotNet.S100.ExchangeSets.BoundingBox;
using DatasetBounds = EncDotNet.S100.Pipelines.BoundingBox;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Reading an area of a large exchange set on request
/// (<see cref="ExchangeSetLazyLoadCoordinator.ReadAreaAsync"/>), and Check
/// route using it: its findings don't depend on where the map has been.
/// </summary>
public sealed class LazyAreaReadTests
{
    private static readonly GeoBoundingBox Equator = new(-0.01, 0, 0.01, 10);

    // A view with none of the cells in it.
    private static readonly MapViewportSnapshot Elsewhere = View(50, 50, 51, 51);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static MapViewportSnapshot View(double south, double west, double north, double east) => new()
    {
        MinLatitude = south,
        MinLongitude = west,
        MaxLatitude = north,
        MaxLongitude = east,
        MercatorResolution = 5,
    };

    private static DatasetEntry Cell(string name, double west, double east, double south = -0.05, double north = 0.05) => new(
        name + ".000", "S-57", source: null, relativePath: name + ".000", displayName: name,
        geographicBounds: new CellBounds
        {
            SouthBoundLatitude = south,
            WestBoundLongitude = west,
            NorthBoundLatitude = north,
            EastBoundLongitude = east,
        });

    // Sixty harbour cells in a row along the equator, 0.1° wide.
    private static DatasetEntry[] Row() =>
        [.. Enumerable.Range(0, 60).Select(i => Cell($"US5ROW{i:00}", i * 0.1, (i + 1) * 0.1))];

    private static ExchangeSetLazyLoadCoordinator Coordinator(
        FakeViewportSet views, Func<DatasetEntry, CancellationToken, Task> load, LazyLoadOptions? options = null, Action<DatasetEntry>? unload = null) =>
        new(
            views,
            load,
            unload ?? (_ => { }),
            options ?? new LazyLoadOptions { ViewportDebounce = TimeSpan.Zero },
            marshal: null,
            hasVisibleTileWork: null,
            unloadMany: null,
            planners: null);

    private static Task Load(DatasetEntry entry, CancellationToken token)
    {
        entry.IsLoaded = true;
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Every_cell_of_the_area_is_read_with_the_map_elsewhere()
    {
        var views = new FakeViewportSet();
        using var coordinator = Coordinator(views, Load);
        var row = Row();
        var other = Cell("US5OTHER", 0, 0.1, south: 5, north: 6);
        coordinator.Register([.. row, other]);
        views.Publish(Elsewhere);
        Assert.All(row, c => Assert.False(c.IsLoaded));

        var read = await coordinator.ReadAreaAsync([Equator], null, Ct);

        Assert.True(read.IsComplete);
        Assert.All(row, c => Assert.True(c.IsLoaded));
        Assert.False(other.IsLoaded);
    }

    [Fact]
    public async Task An_area_is_read_before_any_map_has_a_viewport()
    {
        using var coordinator = Coordinator(new FakeViewportSet(), Load);
        var row = Row();
        coordinator.Register(row);

        await coordinator.ReadAreaAsync([Equator], null, Ct);

        Assert.All(row, c => Assert.True(c.IsLoaded));
    }

    [Fact]
    public async Task Only_the_products_asked_for_are_read_and_the_rest_are_listed()
    {
        using var coordinator = Coordinator(new FakeViewportSet(), Load);
        var chart = Cell("US5A", 0, 0.1);
        var tide = new DatasetEntry(
            "104A.h5", "S-104", source: null, relativePath: "104A.h5", displayName: "104A", geographicBounds: chart.GeographicBounds);
        coordinator.Register([chart, tide]);
        Assert.Equal(["104A", "US5A"], coordinator.ListUnread(null));

        await coordinator.ReadAreaAsync([Equator], ["S-104"], Ct);

        Assert.True(tide.IsLoaded);
        Assert.False(chart.IsLoaded);
        Assert.Equal(["US5A"], coordinator.ListUnread(null));
        Assert.Empty(coordinator.ListUnread(["S-104"]));
    }

    [Fact]
    public async Task A_request_over_the_limit_says_so_and_one_with_a_bad_cell_does_not()
    {
        using var coordinator = Coordinator(
            new FakeViewportSet(),
            (entry, token) => entry.DisplayName == "US5ROW00" ? Task.CompletedTask : Load(entry, token),
            new LazyLoadOptions { ViewportDebounce = TimeSpan.Zero, MaxAreaCells = 50 });
        coordinator.Register(Row());

        Assert.True((await coordinator.ReadAreaAsync([Equator], null, Ct)).ReachedLimit);

        var rest = await coordinator.ReadAreaAsync([Equator], null, Ct);
        Assert.False(rest.ReachedLimit);
        Assert.Equal(["US5ROW00"], rest.Unread);
    }

    [Fact]
    public async Task A_large_request_unloads_its_cells_as_it_goes_but_not_those_in_view()
    {
        var views = new FakeViewportSet();
        var held = 0;
        var most = 0;
        var loads = 0;
        using var coordinator = Coordinator(
            views,
            async (entry, token) =>
            {
                Interlocked.Increment(ref loads);
                await Load(entry, token);
                most = Math.Max(most, Interlocked.Increment(ref held));
            },
            new LazyLoadOptions { ViewportDebounce = TimeSpan.Zero, RequestedRetention = 5, MaxConcurrency = 2 },
            entry =>
            {
                entry.IsLoaded = false;
                Interlocked.Decrement(ref held);
            });
        var row = Row();
        coordinator.Register(row);
        var first = row[0].GeographicBounds!;
        views.Publish(View(first.SouthBoundLatitude, first.WestBoundLongitude + 0.01, first.NorthBoundLatitude, first.EastBoundLongitude - 0.01));
        Assert.True(row[0].IsLoaded);
        var inView = row.Count(c => c.IsLoaded);

        Assert.True((await coordinator.ReadAreaAsync([Equator], null, Ct)).IsComplete);

        Assert.True(row[0].IsLoaded);
        Assert.InRange(row.Count(c => c.IsLoaded), 5, inView + 5);
        Assert.InRange(most, 5, inView + 5 + 2);
        Assert.Empty(coordinator.ListUnread(null));

        // What was read is kept, so asking again loads nothing.
        var before = loads;
        Assert.True((await coordinator.ReadAreaAsync([Equator], null, Ct)).IsComplete);
        Assert.Equal(before, loads);
    }

    [Fact]
    public async Task Moving_the_map_does_not_cancel_a_requested_cell()
    {
        var views = new FakeViewportSet();
        var release = new TaskCompletionSource();
        CancellationToken seen = default;
        using var coordinator = Coordinator(views, async (entry, token) =>
        {
            seen = token;
            await release.Task;
            entry.IsLoaded = true;
        });
        coordinator.Register([Cell("US5A", 0, 0.1)]);
        views.Publish(Elsewhere);

        var reading = coordinator.ReadAreaAsync([Equator], null, Ct);
        views.Publish(View(-51, -51, -50, -50));

        Assert.False(seen.IsCancellationRequested);
        Assert.False(reading.IsCompleted);
        release.SetResult();
        Assert.True((await reading).IsComplete);
    }

    [Fact]
    public async Task A_cell_whose_load_the_map_had_cancelled_is_read_all_the_same()
    {
        var views = new FakeViewportSet();
        var loads = 0;
        var unwind = new TaskCompletionSource();
        using var coordinator = Coordinator(views, async (entry, token) =>
        {
            if (Interlocked.Increment(ref loads) == 1)
            {
                await unwind.Task;
                token.ThrowIfCancellationRequested();
            }

            entry.IsLoaded = true;
        });
        var cell = Cell("US5A", 0, 0.1);
        coordinator.Register([cell]);
        views.Publish(View(-0.05, 0, 0.05, 0.1));
        views.Publish(Elsewhere);

        var reading = coordinator.ReadAreaAsync([Equator], null, Ct);
        unwind.SetResult();

        Assert.True((await reading).IsComplete);
        Assert.True(cell.IsLoaded);
        Assert.Equal(2, loads);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cells_that_cannot_be_read_are_named_and_not_tried_again(bool throws)
    {
        var tries = new ConcurrentQueue<string>();
        using var coordinator = Coordinator(new FakeViewportSet(), (entry, token) =>
        {
            tries.Enqueue(entry.DisplayName);
            if (entry.DisplayName != "US5BAD")
                return Load(entry, token);
            // The loader reports most failures itself and returns normally.
            return throws ? throw new InvalidDataException() : Task.CompletedTask;
        });
        coordinator.Register([Cell("US5BAD", 0, 0.1), Cell("US5GOOD", 0.1, 0.2)]);

        var first = await coordinator.ReadAreaAsync([Equator], null, Ct);
        var second = await coordinator.ReadAreaAsync([Equator], null, Ct);
        var elsewhere = await coordinator.ReadAreaAsync([new GeoBoundingBox(-0.01, 0.15, 0.01, 0.2)], null, Ct);

        Assert.Equal(["US5BAD"], first.Unread);
        Assert.Equal(["US5BAD"], second.Unread);
        Assert.True(elsewhere.IsComplete);
        Assert.Equal(2, tries.Count);
    }

    [Fact]
    public async Task Cells_beyond_the_limit_are_reported_from_the_far_end()
    {
        using var coordinator = Coordinator(new FakeViewportSet(), Load, new LazyLoadOptions { ViewportDebounce = TimeSpan.Zero, MaxAreaCells = 2 });
        var cells = Row()[..4];
        coordinator.Register(cells.Reverse());

        var read = await coordinator.ReadAreaAsync([.. cells.Select((_, i) => new GeoBoundingBox(-0.01, (i * 0.1) + 0.01, 0.01, (i * 0.1) + 0.09))], null, Ct);

        Assert.Equal(["US5ROW02", "US5ROW03"], read.Unread);
        Assert.True(cells[0].IsLoaded && cells[1].IsLoaded);
    }

    [Fact]
    public async Task An_evicted_cell_is_not_read_again()
    {
        var views = new FakeViewportSet();
        var loads = 0;
        var unloaded = new ConcurrentQueue<DatasetEntry>();
        using var coordinator = Coordinator(
            views,
            (entry, token) =>
            {
                Interlocked.Increment(ref loads);
                return Load(entry, token);
            },
            new LazyLoadOptions { ViewportDebounce = TimeSpan.Zero, RetentionBudget = 10 },
            entry =>
            {
                entry.IsLoaded = false;
                unloaded.Enqueue(entry);
            });
        coordinator.Register(Row());
        views.Publish(Elsewhere);

        await coordinator.ReadAreaAsync([Equator], null, Ct);
        // The request lets go of what it loaded beyond the budget by itself.
        SpinWait.SpinUntil(() => coordinator.LoadedCount <= 10, TimeSpan.FromSeconds(5));
        Assert.Equal(10, coordinator.LoadedCount);
        Assert.Equal(50, unloaded.Count);

        Assert.True((await coordinator.ReadAreaAsync([Equator], null, Ct)).IsComplete);
        Assert.Equal(60, loads);
    }

    [Fact]
    public async Task Cancelling_drops_the_cells_not_started()
    {
        var release = new TaskCompletionSource();
        var started = 0;
        using var coordinator = Coordinator(new FakeViewportSet(), async (entry, _) =>
        {
            Interlocked.Increment(ref started);
            await release.Task;
            entry.IsLoaded = true;
        }, new LazyLoadOptions { ViewportDebounce = TimeSpan.Zero, MaxConcurrency = 3 });
        coordinator.Register(Row());
        using var cancel = new CancellationTokenSource();

        var reading = coordinator.ReadAreaAsync([Equator], null, cancel.Token);
        // One slot stays free for a cell that comes into view.
        Assert.Equal(2, started);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
        release.SetResult();
        await Task.Delay(50, Ct);
        Assert.Equal(2, started);
    }

    [Fact]
    public async Task Closing_the_set_ends_a_request()
    {
        var release = new TaskCompletionSource();
        using var coordinator = Coordinator(new FakeViewportSet(), (_, _) => release.Task);
        var row = Row();
        coordinator.Register(row);
        var reading = coordinator.ReadAreaAsync([Equator], null, Ct);

        coordinator.Unregister(row);

        Assert.True((await reading.WaitAsync(TimeSpan.FromSeconds(5), Ct)).IsComplete);
        release.SetResult();
    }

    [Fact]
    public async Task Check_route_finds_the_same_wherever_the_map_has_been()
    {
        var never = await CheckAsync(visit: false);
        var visited = await CheckAsync(visit: true);

        Assert.Equal([RouteFindingCodes.CrossesDrying], never.Select(f => f.Code));
        Assert.Equal(visited.Select(f => f.Id), never.Select(f => f.Id));
    }

    [Fact]
    public async Task Check_route_runs_once_for_all_the_charts_it_waits_for_and_says_what_was_not_read()
    {
        using var set = new LazySet(unreadable: "US5ROW07");
        var dataChanged = 0;
        set.Check.DataChanged += (_, _) => Interlocked.Increment(ref dataChanged);

        var report = await set.CheckAsync();

        // Cell 7's water isn't charted by any other cell, and the finding names it.
        Assert.Equal(
            [RouteFindingCodes.CrossesDrying, RouteFindingCodes.DatasetsNotRead, RouteFindingCodes.OutsideChartCoverage],
            report.Findings.Select(f => f.Code).OrderBy(c => c.Value == RouteFindingCodes.CrossesDrying.Value ? 0 : 1).ThenBy(c => c.Value));
        var details = Assert.IsType<UnreadDatasetsDetails>(report.Findings.Single(f => f.Code == RouteFindingCodes.DatasetsNotRead).Details);
        Assert.Equal(["US5ROW07"], details.Datasets);
        Assert.Equal(1, set.Runs);
        Assert.Equal(1, dataChanged);
    }

    [Fact]
    public async Task Opening_a_set_while_checking_checks_again()
    {
        using var set = new LazySet(register: false);
        Assert.Equal([RouteFindingCodes.OutsideChartCoverage], (await set.CheckAsync()).Findings.Select(f => f.Code));

        set.Register();
        await set.Check.WhenIdle();

        Assert.Equal([RouteFindingCodes.CrossesDrying], set.Check.Report!.Findings.Select(f => f.Code));
    }

    private static async Task<IReadOnlyList<RouteFinding>> CheckAsync(bool visit)
    {
        using var set = new LazySet();
        if (visit)
        {
            for (var i = 0; i < 60; i++)
                set.Views.Publish(View(-0.05, i * 0.1, 0.05, (i + 1) * 0.1));
        }

        return (await set.CheckAsync()).Findings;
    }

    /// <summary>
    /// The row of sixty cells behind the lazy loader, with drying ground in cell
    /// 30 only, a map that shows none of it, and a route along it.
    /// </summary>
    private sealed class LazySet : IDisposable, IDatasetCatalog
    {
        private readonly DatasetEntry[] _row = Row();
        private readonly ExchangeSetLazyLoadCoordinator _coordinator;
        private readonly RoutesService _routes = new(new ClockViewTime(TimeProvider.System));
        private readonly Lock _gate = new();
        private IReadOnlyList<LoadedDataset> _datasets = [];

        public LazySet(string? unreadable = null, bool register = true)
        {
            _coordinator = Coordinator(Views, async (entry, _) =>
            {
                await Task.Yield();
                if (entry.DisplayName == unreadable)
                    return;
                entry.IsLoaded = true;
                Add(entry);
            });
            _coordinator.UnreadChanged += (_, _) => Changed?.Invoke(this, new DatasetCatalogChangedEventArgs { Kind = DatasetCatalogChangeKind.UnreadChanged });
            Views.Publish(Elsewhere);
            if (register)
                Register();

            var route = _routes.Routes.CreateRoute("Far");
            route.AppendWaypoint(new GeoPosition(0, 0.05));
            route.AppendWaypoint(new GeoPosition(0, 5.05));
            Check = new PassageCheckService(
                _routes, this,
                post: PassageCheckFixture.SerialPost,
                weather: new FixedWeatherLimits(),
                sources: PassageCheckFixture.NewSources(),
                checks: () =>
                {
                    Runs++;
                    return [new ChartCheck()];
                },
                warnings: null, mariner: null, options: null, debounce: TimeSpan.Zero);
        }

        public FakeViewportSet Views { get; } = new();

        public PassageCheckService Check { get; }

        /// <summary>How many sets of loaded data the check has run over.</summary>
        public int Runs { get; private set; }

        public IReadOnlyList<LoadedDataset> Datasets => _datasets;

        public event EventHandler<DatasetCatalogChangedEventArgs>? Changed;

        public Task<DatasetAreaRead> ReadAreaAsync(
            IReadOnlyList<GeoBoundingBox> area,
            IReadOnlyCollection<string>? products = null,
            CancellationToken cancellationToken = default) =>
            _coordinator.ReadAreaAsync(area, products, cancellationToken);

        public IReadOnlyList<string> ListUnread(IReadOnlyCollection<string>? products = null) => _coordinator.ListUnread(products);

        public void Register() => _coordinator.Register(_row);

        public async Task<RouteCheckReport> CheckAsync()
        {
            PassageCheckFixture.Serially(() => _routes.IsCheckModeActive = true);
            await Check.WhenIdle();
            Assert.False(Check.IsReadingCharts);
            return Assert.IsType<RouteCheckReport>(Check.Report);
        }

        public void Dispose()
        {
            Check.Dispose();
            _coordinator.Dispose();
        }

        private void Add(DatasetEntry entry)
        {
            var west = entry.GeographicBounds!.WestBoundLongitude;
            var box = S101AreaSynth.Box(-0.05, west, 0.05, west + 0.1);
            var depth = entry.DisplayName == "US5ROW30" ? -1 : 20;
            var dataset = new LoadedDataset(
                new DatasetId(entry.DisplayName),
                new SpecRef("S-101", new SpecVersion(2, 0, 0)),
                new DatasetBounds(-0.05, west, 0.05, west + 0.1),
                null,
                new S101DatasetData(S101AreaSynth.Cell([S101AreaSynth.DataCoverage(box), S101AreaSynth.DepthArea(depth, box)])));
            lock (_gate)
                _datasets = [.. _datasets, dataset];
            Changed?.Invoke(this, new DatasetCatalogChangedEventArgs { Kind = DatasetCatalogChangeKind.Added, DatasetId = dataset.Id });
        }
    }
}
