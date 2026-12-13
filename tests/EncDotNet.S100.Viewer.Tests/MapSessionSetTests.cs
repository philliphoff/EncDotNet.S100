using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// <see cref="MapSessionSet"/> (split map, #1731): the loader's session calls
/// reach every map's session, a map added later catches up, and a removed
/// map's session is released.
/// </summary>
public sealed class MapSessionSetTests
{
    private static readonly MapPresentationState Presentation = MapPresentationState.Default;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static MapDataset Dataset(string id) => new(
        new MapDatasetId(id),
        id,
        new DatasetMetadata { Spec = new SpecRef("S-101", new SpecVersion(1, 0, 0)) });

    // The same state in every map.
    private static void SetEverywhere(MapSessionSet set, MapDataset dataset, int? minimum, int? maximum) =>
        set.SetDataset(dataset.Id, _ => dataset, minimum, maximum);

    private static MapViewportSnapshot Viewport(double south, double west) => new()
    {
        MinLatitude = south,
        MinLongitude = west,
        MaxLatitude = south + 1,
        MaxLongitude = west + 1,
        MercatorResolution = 5,
    };

    private static async Task<(MapSessionSet Set, FakeMapDatasetSession First, FakeMapDatasetSession Second)> TwoAsync(
        IMapViewportNotifier? firstViewport = null,
        IMapViewportNotifier? secondViewport = null)
    {
        var set = new MapSessionSet(NullLogger.Instance);
        var first = new FakeMapDatasetSession();
        var second = new FakeMapDatasetSession();
        await set.AddAsync(new MapViewId("map-1"), first, firstViewport, Presentation, Ct);
        await set.AddAsync(new MapViewId("map-2"), second, secondViewport, Presentation, Ct);
        return (set, first, second);
    }

    [Fact]
    public async Task Each_map_gets_its_own_projection_and_a_later_map_asks_it_again()
    {
        // Split map step 2 §2.2: the set records the projection, so a replay
        // and a re-set of one map get that map's value at that time.
        var (set, first, second) = await TwoAsync();
        var hidden = new HashSet<MapViewId> { new("map-2") };
        MapDataset For(MapViewId map) => new(
            new MapDatasetId("a"),
            "a",
            new DatasetMetadata { Spec = new SpecRef("S-101", new SpecVersion(1, 0, 0)) },
            isVisible: !hidden.Contains(map));

        set.SetDataset(new MapDatasetId("a"), For, null, null);

        Assert.True(first.GetDataset(new MapDatasetId("a"))?.Dataset.IsVisible);
        Assert.False(second.GetDataset(new MapDatasetId("a"))?.Dataset.IsVisible);

        hidden.Add(new MapViewId("map-3"));
        var third = new FakeMapDatasetSession();
        await set.AddAsync(new MapViewId("map-3"), third, null, Presentation, Ct);

        Assert.All(third.SetDatasets, dataset => Assert.False(dataset.IsVisible));
        Assert.NotEmpty(third.SetDatasets);

        hidden.Clear();
        var firstSets = first.SetDatasets.Count;
        set.ReapplyDataset(new MapDatasetId("a"), new MapViewId("map-2"));

        Assert.True(second.GetDataset(new MapDatasetId("a"))?.Dataset.IsVisible);
        Assert.False(third.GetDataset(new MapDatasetId("a"))?.Dataset.IsVisible);
        Assert.Equal(firstSets, first.SetDatasets.Count);

        // A map without a session, or a dataset the set doesn't hold, is ignored.
        set.ReapplyDataset(new MapDatasetId("a"), new MapViewId("map-9"));
        set.ReapplyDataset(new MapDatasetId("b"), new MapViewId("map-2"));
    }

    [Fact]
    public async Task A_projection_that_gives_another_dataset_is_refused()
    {
        var (set, _, _) = await TwoAsync();

        Assert.Throws<InvalidOperationException>(() =>
            set.SetDataset(new MapDatasetId("a"), _ => Dataset("b"), null, null));
    }

    [Fact]
    public async Task A_load_reaches_both_sessions_and_returns_the_primary_result()
    {
        var (set, first, second) = await TwoAsync();

        SetEverywhere(set, Dataset("a"), 1_000_000, 22_000);
        var result = await set.RenderAsync(new MapDatasetId("a"), Presentation, Ct);

        Assert.NotNull(result);
        Assert.Contains(new MapDatasetId("a"), first.Drawn);
        Assert.Contains(new MapDatasetId("a"), second.Drawn);
        Assert.Same(first, set.Primary);
    }

    [Fact]
    public async Task A_stored_scene_gives_each_other_session_its_own_copy()
    {
        var (set, first, second) = await TwoAsync();
        var id = new MapDatasetId("a");
        SetEverywhere(set, Dataset("a"), null, null);
        var copies = 0;

        var published = await set.PublishStoredAsync(
            id,
            FakeMapDatasetSession.Result(id),
            _ =>
            {
                copies++;
                return Task.FromResult(FakeMapDatasetSession.Result(id));
            },
            Ct);

        Assert.True(published);
        Assert.Equal(1, copies);
        Assert.Contains(id, first.Drawn);
        Assert.Contains(id, second.Drawn);
    }

    [Fact]
    public async Task Refreshes_reach_both_sessions_each_at_its_own_viewport()
    {
        var north = new MapViewsTests.FakeNotifier();
        var south = new MapViewsTests.FakeNotifier();
        north.Publish(Viewport(50, 0));
        south.Publish(Viewport(10, 0));
        var (set, first, second) = await TwoAsync(north, south);

        Assert.True(await set.RefreshAsync(Presentation, Ct));
        await set.RefreshTimeAsync(new MapViewId("map-1"), Presentation, Ct);
        await set.RefreshTimeAsync(new MapViewId("map-2"), Presentation, Ct);
        Assert.True(await set.RefreshDepthAdjustedAsync(null, Presentation, Ct));
        await set.RefreshRevealedAsync(fallback: null);

        foreach (var session in new[] { first, second })
        {
            Assert.Contains("Refresh", session.Calls);
            Assert.Contains("RefreshTime", session.Calls);
            Assert.Contains("RefreshDepthAdjusted", session.Calls);
            Assert.Contains("RefreshRevealed", session.Calls);
        }
        Assert.Equal(MapSessionSet.ToMercatorViewport(Viewport(50, 0)), first.LastRefreshViewport);
        Assert.Equal(MapSessionSet.ToMercatorViewport(Viewport(10, 0)), second.LastRefreshViewport);
    }

    [Fact]
    public async Task Each_map_renders_with_its_own_depth_adjustment()
    {
        // Split map step 3 §2.5: one presentation, each map's own water level.
        var (set, first, second) = await TwoAsync();
        SetEverywhere(set, Dataset("a"), null, null);
        var low = new FakeDepthAdjustment("low");
        var high = new FakeDepthAdjustment("high");
        set.SetDepthAdjustment(new MapViewId("map-1"), low);
        set.SetDepthAdjustment(new MapViewId("map-2"), high);

        await set.RenderAsync(new MapDatasetId("a"), Presentation, Ct);
        Assert.True(await set.RefreshAsync(Presentation, Ct));
        await set.RefreshTimeAsync(new MapViewId("map-2"), Presentation, Ct);

        Assert.All(first.Adjustments, a => Assert.Same(low, a.Adjustment));
        Assert.All(second.Adjustments, a => Assert.Same(high, a.Adjustment));
        Assert.Contains(second.Adjustments, a => a.Call == "RefreshTime");

        // One map's depth refresh reaches only that map.
        first.Adjustments.Clear();
        second.Adjustments.Clear();
        var later = new FakeDepthAdjustment("later");
        set.SetDepthAdjustment(new MapViewId("map-2"), later);
        Assert.True(await set.RefreshDepthAdjustedAsync(new MapViewId("map-2"), Presentation, Ct));
        Assert.Empty(first.Adjustments);
        Assert.Equal([("RefreshDepthAdjusted", (IDepthAdjustment?)later)], second.Adjustments);
    }

    [Fact]
    public async Task Each_map_renders_with_its_own_map_id()
    {
        // #1836: a live source reads the map id to draw that map's own view.
        var (set, first, second) = await TwoAsync();
        SetEverywhere(set, Dataset("a"), null, null);

        await set.RenderAsync(new MapDatasetId("a"), Presentation, Ct);
        Assert.True(await set.RefreshAsync(Presentation, Ct));
        await set.RefreshTimeAsync(new MapViewId("map-2"), Presentation, Ct);

        Assert.NotEmpty(first.MapIds);
        Assert.All(first.MapIds, id => Assert.Equal("map-1", id));
        Assert.All(second.MapIds, id => Assert.Equal("map-2", id));
        Assert.Null(Presentation.MapId);
    }

    [Fact]
    public async Task A_map_that_joins_catches_up_with_its_recorded_depth_adjustment()
    {
        var set = new MapSessionSet(NullLogger.Instance);
        var first = new FakeMapDatasetSession();
        await set.AddAsync(new MapViewId("map-1"), first, null, Presentation, Ct);
        SetEverywhere(set, Dataset("a"), null, null);
        await set.RenderAsync(new MapDatasetId("a"), Presentation, Ct);

        // Recorded before the map has a session; its refresh has nothing to do yet.
        var adjustment = new FakeDepthAdjustment("seeded");
        set.SetDepthAdjustment(new MapViewId("map-2"), adjustment);
        Assert.True(await set.RefreshDepthAdjustedAsync(new MapViewId("map-2"), Presentation, Ct));

        var second = new FakeMapDatasetSession();
        await set.AddAsync(new MapViewId("map-2"), second, null, Presentation, Ct);
        Assert.Equal([("Render(a)", (IDepthAdjustment?)adjustment)], second.Adjustments);
        Assert.All(first.Adjustments, a => Assert.Null(a.Adjustment));

        // Every map's at once, and a closed map forgets its own.
        set.SetDepthAdjustment(null, null);
        Assert.Null(set.DepthAdjustmentOf(new MapViewId("map-2")));
        set.SetDepthAdjustment(new MapViewId("map-2"), adjustment);
        set.Remove(new MapViewId("map-2"));
        Assert.Null(set.DepthAdjustmentOf(new MapViewId("map-2")));
    }

    private sealed class FakeDepthAdjustment(string key) : IDepthAdjustment
    {
        public string Key => key;

        public IReadOnlyList<EncDotNet.S100.DataModel.CoverageArea> Footprint => [];

        public DepthAdjustmentSample? At(double latitude, double longitude, int? depthDatum) => new(1.0);

        public bool Accepts(int? depthDatum) => true;

        public DepthAdjustmentSample? ClearanceWaterLevelAt(double latitude, double longitude, int? soundingDatum) => null;
    }

    [Fact]
    public async Task Mariner_settings_and_order_reach_both_sessions()
    {
        var (set, first, second) = await TwoAsync();
        SetEverywhere(set, Dataset("a"), null, null);
        SetEverywhere(set, Dataset("b"), null, null);
        var mariner = MarinerSettings.Default with { SafetyContour = Depth.FromMetres(12) };

        set.SetMarinerSettings(mariner);
        set.SetOrder([new MapDatasetId("b"), new MapDatasetId("a")]);

        foreach (var session in new[] { first, second })
        {
            Assert.Same(mariner, session.Mariner);
            Assert.Equal([new MapDatasetId("b"), new MapDatasetId("a")], session.Order);
        }
    }

    [Fact]
    public async Task Each_map_has_its_own_time_and_refreshes_alone()
    {
        // Split map step 3 §2.2.
        var (set, first, second) = await TwoAsync();
        SetEverywhere(set, Dataset("a"), null, null);
        var low = new DateTime(2026, 11, 24, 6, 0, 0, DateTimeKind.Utc);
        var high = new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);

        set.SetCurrentTime(new MapViewId("map-1"), low);
        set.SetCurrentTime(new MapViewId("map-2"), high);
        await set.RefreshTimeAsync(new MapViewId("map-2"), Presentation, Ct);

        Assert.Equal(low, first.CurrentTime);
        Assert.Equal(high, second.CurrentTime);
        Assert.Equal(low, set.TimeOf(new MapViewId("map-1")));
        Assert.DoesNotContain("RefreshTime", first.Calls);
        Assert.Contains("RefreshTime", second.Calls);
    }

    [Fact]
    public async Task A_map_renders_one_dataset_alone()
    {
        var (set, first, second) = await TwoAsync();
        SetEverywhere(set, Dataset("a"), null, null);

        Assert.NotNull(await set.RenderAsync(new MapDatasetId("a"), new MapViewId("map-2"), Presentation, Ct));

        Assert.DoesNotContain(new MapDatasetId("a"), first.Drawn);
        Assert.Contains(new MapDatasetId("a"), second.Drawn);
        Assert.Null(await set.RenderAsync(new MapDatasetId("a"), new MapViewId("map-9"), Presentation, Ct));
    }

    [Fact]
    public async Task Removal_reaches_both_sessions_and_never_retires_the_processor()
    {
        var (set, first, second) = await TwoAsync();
        SetEverywhere(set, Dataset("a"), null, null);
        SetEverywhere(set, Dataset("b"), null, null);
        await set.RenderAsync(new MapDatasetId("a"), Presentation, Ct);

        set.RemoveDatasets([new MapDatasetId("a")], preserveState: true);
        set.RemoveDataset(new MapDatasetId("b"));

        foreach (var session in new[] { first, second })
        {
            Assert.Empty(session.Drawn);
            // An eviction keeps the dataset's place; a removal drops it.
            Assert.Equal([new MapDatasetId("a")], session.Order);
            Assert.All(
                session.Calls.Where(call => call.StartsWith("RemoveDatasets", StringComparison.Ordinal)),
                call => Assert.EndsWith("processor=False)", call));
        }
    }

    [Fact]
    public async Task A_session_added_later_catches_up_to_the_others()
    {
        var set = new MapSessionSet(NullLogger.Instance);
        var first = new FakeMapDatasetSession();
        await set.AddAsync(new MapViewId("map-1"), first, null, Presentation, Ct);
        var mariner = MarinerSettings.Default with { SafetyContour = Depth.FromMetres(12) };
        var time = new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);
        set.SetMarinerSettings(mariner);
        foreach (var id in new[] { "a", "b", "c", "gone" })
            SetEverywhere(set, Dataset(id), null, null);
        await set.RenderAsync(new MapDatasetId("a"), Presentation, Ct);
        await set.RenderAsync(new MapDatasetId("b"), Presentation, Ct);
        // c is present but not drawn (outside the time window); gone is removed.
        set.ClearLayers(new MapDatasetId("c"));
        set.RemoveDataset(new MapDatasetId("gone"));
        set.SetOrder([new MapDatasetId("c"), new MapDatasetId("b"), new MapDatasetId("a")]);
        set.SetCurrentTime(new MapViewId("map-1"), time.AddHours(-6));
        // The new map's own time, recorded before its session joins.
        set.SetCurrentTime(new MapViewId("map-2"), time);

        var late = new FakeMapDatasetSession();
        await set.AddAsync(new MapViewId("map-2"), late, null, Presentation, Ct);

        Assert.Same(mariner, late.Mariner);
        Assert.Equal(first.Order, late.Order);
        Assert.Equal([new MapDatasetId("a"), new MapDatasetId("b")], late.Drawn.OrderBy(id => id.Value));
        Assert.Equal(time, late.CurrentTime);
        // Its clock is set before it renders anything.
        Assert.True(late.Calls.FindIndex(call => call.StartsWith("SetCurrentTime", StringComparison.Ordinal)) is >= 0 and var clockAt
            && clockAt < late.Calls.IndexOf("Render(a)"));
        Assert.Equal(time.AddHours(-6), first.CurrentTime);
        Assert.DoesNotContain("Render(c)", late.Calls);
        Assert.DoesNotContain("SetDataset(gone)", late.Calls);
        // Then it takes part like any other session.
        SetEverywhere(set, Dataset("d"), null, null);
        await set.RenderAsync(new MapDatasetId("d"), Presentation, Ct);
        Assert.Contains(new MapDatasetId("d"), late.Drawn);
    }

    [Fact]
    public async Task A_removed_session_is_released()
    {
        var (set, first, second) = await TwoAsync();
        SetEverywhere(set, Dataset("a"), null, null);
        await set.RenderAsync(new MapDatasetId("a"), Presentation, Ct);

        Assert.Same(second, set.Remove(new MapViewId("map-2")));

        Assert.False(second.HasSubscribers);
        Assert.Empty(second.Order);
        Assert.Contains("RemoveDatasets(a, preserve=False, processor=False)", second.Calls);
        var calls = second.Calls.Count;
        SetEverywhere(set, Dataset("b"), null, null);
        set.SetCurrentTime(new MapViewId("map-2"), DateTime.UnixEpoch);
        await set.RefreshTimeAsync(new MapViewId("map-2"), Presentation, Ct);
        Assert.Equal(calls, second.Calls.Count);
        Assert.Equal([new MapViewId("map-1")], set.Views);
        Assert.Null(set.Remove(new MapViewId("map-2")));
    }

    [Fact]
    public async Task Removing_the_primary_makes_the_next_session_primary_and_forwards_its_events()
    {
        var (set, first, second) = await TwoAsync();
        var layersChanged = 0;
        var primaryChanged = 0;
        set.LayersChanged += (_, _) => layersChanged++;
        set.PrimaryChanged += (_, _) => primaryChanged++;

        // Only the primary's layer changes are forwarded.
        second.RaiseLayersChanged();
        Assert.Equal(0, layersChanged);
        first.RaiseLayersChanged();
        Assert.Equal(1, layersChanged);

        set.Remove(new MapViewId("map-1"));

        Assert.Equal(1, primaryChanged);
        Assert.Same(second, set.Primary);
        second.RaiseLayersChanged();
        Assert.Equal(2, layersChanged);
    }

    [Fact]
    public async Task A_failing_session_that_is_not_the_primary_does_not_fail_the_call()
    {
        var (set, first, second) = await TwoAsync();
        SetEverywhere(set, Dataset("a"), null, null);
        second.RenderFailure = new InvalidOperationException("boom");

        var result = await set.RenderAsync(new MapDatasetId("a"), Presentation, Ct);

        Assert.NotNull(result);
        Assert.Contains(new MapDatasetId("a"), first.Drawn);
        Assert.Empty(second.Drawn);
    }

    [Fact]
    public async Task A_view_can_add_only_one_session()
    {
        var set = new MapSessionSet(NullLogger.Instance);
        await set.AddAsync(new MapViewId("map-1"), new FakeMapDatasetSession(), null, Presentation, Ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            set.AddAsync(new MapViewId("map-1"), new FakeMapDatasetSession(), null, Presentation, Ct));
    }

    [Fact]
    public async Task The_reader_is_the_named_view_and_forwards_its_layer_changes()
    {
        // Split map (#1732, D6): the layer stack, Legend and picks read the active map.
        var (set, first, second) = await TwoAsync();
        var readerChanges = 0;
        var layerChanges = 0;
        set.ReaderChanged += (_, _) => readerChanges++;
        set.LayersChanged += (_, _) => layerChanges++;
        Assert.Same(first, set.Reader);

        set.SetReader(new MapViewId("map-2"));

        Assert.Same(second, set.Reader);
        Assert.Equal(1, readerChanges);
        first.RaiseLayersChanged();
        Assert.Equal(0, layerChanges);
        second.RaiseLayersChanged();
        Assert.Equal(1, layerChanges);
    }

    [Fact]
    public async Task Removing_the_reader_falls_back_to_the_primary()
    {
        var (set, first, _) = await TwoAsync();
        set.SetReader(new MapViewId("map-2"));
        var readerChanges = 0;
        set.ReaderChanged += (_, _) => readerChanges++;

        set.Remove(new MapViewId("map-2"));

        Assert.Same(first, set.Reader);
        Assert.Equal(1, readerChanges);
    }

    [Fact]
    public async Task A_reader_named_before_its_view_joins_takes_over_when_it_does()
    {
        var set = new MapSessionSet(NullLogger.Instance);
        var first = new FakeMapDatasetSession();
        var second = new FakeMapDatasetSession();
        await set.AddAsync(new MapViewId("map-1"), first, null, Presentation, Ct);
        set.SetReader(new MapViewId("map-2"));
        Assert.Same(first, set.Reader);
        var readerChanges = 0;
        set.ReaderChanged += (_, _) => readerChanges++;

        await set.AddAsync(new MapViewId("map-2"), second, null, Presentation, Ct);

        Assert.Same(second, set.Reader);
        Assert.Equal(1, readerChanges);
    }
}
