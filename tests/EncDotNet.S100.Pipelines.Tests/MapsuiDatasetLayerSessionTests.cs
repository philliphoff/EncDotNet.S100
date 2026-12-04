using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Rendering.Engine;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Projections;

namespace EncDotNet.S100.Pipelines.Tests;

public sealed class MapsuiDatasetLayerSessionTests
{
    [Fact]
    public void S411ProcessorExposesSharedTimeCapability()
    {
        Assert.True(typeof(ITimeAwareDatasetProcessor)
            .IsAssignableFrom(typeof(S411DatasetProcessor)));
    }

    [Fact]
    public async Task RenderReplaceAndRemoveOwnTheDatasetBand()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var processor = new StubProcessor("dataset");
        var id = new MapDatasetId("dataset");
        Assert.True(owner.TryRegister(id, processor));
        session.SetDataset(Dataset(id));

        var first = await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        var firstLayer = Assert.Single(first!.Layers);
        Assert.Same(firstLayer, Assert.Single(map.DatasetLayers()));

        processor.Version = 2;
        var second = await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        var secondLayer = Assert.Single(second!.Layers);
        Assert.NotSame(firstLayer, secondLayer);
        Assert.Same(secondLayer, Assert.Single(map.DatasetLayers()));

        Assert.True(session.RemoveDataset(id));
        Assert.Empty(map.DatasetLayers());
        Assert.Empty(session.GetLayerStackEntries());
        Assert.Empty(session.GetStackedLayers());
        Assert.Equal(1, processor.DisposeCount);
    }

    [Fact]
    public async Task RenderCreatesProductContextFromPresentationState()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var id = new MapDatasetId("bathymetry");
        var processor = new StubProcessor(id.Value)
        {
            ProductSpec = "S-102",
        };
        var mariner = MarinerSettings.Default with { FourShades = true };
        var presentation = new MapPresentationState(
            PaletteType.Dusk,
            1.25,
            0.75,
            new EcdisDisplaySettings(),
            mariner);
        Assert.True(owner.TryRegister(id, processor));
        session.SetDataset(Dataset(id, productSpec: "S-102"));

        await session.RenderAsync(id, presentation, TestContext.Current.CancellationToken);

        var context = processor.LastContext;
        Assert.NotNull(context);
        Assert.Equal(PaletteType.Dusk, context.Palette);
        Assert.Equal(1.25, context.SymbolScale);
        Assert.Equal(0.75, context.TextScale);
        Assert.Same(presentation.EcdisDisplay, context.EcdisDisplay);
        Assert.Same(mariner, context.Mariner);
    }

    [Fact]
    public async Task RenderPassesTheDatasetsOwnViewingGroupsAndSetDatasetKeepsThem()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var id = new MapDatasetId("route");
        var processor = new StubProcessor(id.Value);
        Assert.True(owner.TryRegister(id, processor));
        var filter = ViewingGroupFilter.ShowOnly([52270]);
        session.SetDataset(new MapDataset(
            id,
            id.Value,
            new DatasetMetadata { Spec = new SpecRef("S-421", new SpecVersion(1, 0, 0)) },
            viewingGroups: filter));

        await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        Assert.Equal(filter, processor.LastContext!.ViewingGroups);
        Assert.Equal(filter, session.GetDataset(id)!.Dataset.ViewingGroups);

        session.SetDataset(Dataset(id, productSpec: "S-421"));
        await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        Assert.Null(processor.LastContext!.ViewingGroups);
    }

    [Fact]
    public async Task VisibleAndActiveAreIndependentAndOrderIsBottomToTop()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var firstId = new MapDatasetId("first");
        var secondId = new MapDatasetId("second");
        Assert.True(owner.TryRegister(firstId, new StubProcessor(firstId.Value)));
        Assert.True(owner.TryRegister(secondId, new StubProcessor(secondId.Value)));
        session.SetDataset(Dataset(firstId));
        session.SetDataset(Dataset(secondId));
        await session.RenderAsync(firstId, MapPresentationState.Default, TestContext.Current.CancellationToken);
        await session.RenderAsync(secondId, MapPresentationState.Default, TestContext.Current.CancellationToken);

        session.SetOrder([secondId, firstId]);
        Assert.Equal(
            ["second-v1", "first-v1"],
            map.DatasetLayers().Select(layer => layer.Name));

        session.SetDataset(Dataset(firstId, isVisible: false, isActive: true));
        Assert.Equal(2, map.DatasetLayers().Count);
        Assert.False(map.DatasetLayers().ElementAt(1).Enabled);

        session.SetDataset(Dataset(firstId, isVisible: true, isActive: false));
        Assert.Single(map.DatasetLayers());
        Assert.Equal("second-v1", map.DatasetLayers().First().Name);
        Assert.True(session.GetDataset(firstId)!.Dataset.IsVisible);
        Assert.False(session.GetDataset(firstId)!.Dataset.IsActive);
    }

    [Fact]
    public async Task TiledLayersOfEveryDatasetShareOneChartLayer()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var firstId = new MapDatasetId("first");
        var secondId = new MapDatasetId("second");
        Assert.True(owner.TryRegister(firstId, new StubProcessor(firstId.Value)));
        Assert.True(owner.TryRegister(secondId, new StubProcessor(secondId.Value)));
        session.SetDataset(Dataset(firstId));
        session.SetDataset(Dataset(secondId));
        await session.RenderAsync(firstId, MapPresentationState.Default, TestContext.Current.CancellationToken);
        await session.RenderAsync(secondId, MapPresentationState.Default, TestContext.Current.CancellationToken);

        var chart = Assert.IsType<ChartLayer>(Assert.Single(map.Layers));
        Assert.Equal(
            session.GetStackedLayers().Cast<object>(),
            chart.Stack.Entries.Select(entry => entry.Source));

        // A hidden dataset keeps its place in the stack, as a stack setting.
        session.SetDataset(Dataset(firstId, isVisible: false, isActive: true));
        chart = Assert.IsType<ChartLayer>(Assert.Single(map.Layers));
        Assert.Equal([false, true], chart.Stack.Entries.Select(entry => entry.Visible));

        session.RemoveDataset(firstId);
        session.RemoveDataset(secondId);
        Assert.Empty(map.Layers);
    }

    [Fact]
    public async Task DepthRefreshReportraysOnlyDepthAdjustableDatasets()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);

        var chart = new DepthAdjustableStubProcessor("chart");
        var other = new StubProcessor("other");
        foreach (var processor in new StubProcessor[] { chart, other })
        {
            var id = new MapDatasetId(processor.DatasetId);
            Assert.True(owner.TryRegister(id, processor));
            session.SetDataset(Dataset(id));
            await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        }

        var adjustment = new ConstantDepthAdjustment();
        var applied = await session.RefreshDepthAdjustedAsync(
            MapPresentationState.Default.WithDepthAdjustment(adjustment),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(applied);
        Assert.Equal(2, chart.RenderCount);
        Assert.Same(adjustment, chart.LastContext!.DepthAdjustment);
        Assert.Equal(1, other.RenderCount);
    }

    private sealed class ConstantDepthAdjustment : IDepthAdjustment
    {
        public string Key => "constant";

        public IReadOnlyList<EncDotNet.S100.DataModel.CoverageArea> Footprint => [];

        public DepthAdjustmentSample? At(double latitude, double longitude, int? depthDatum) => new(1.0);

        public bool Accepts(int? depthDatum) => true;
    }

    [Fact]
    public async Task RefreshReportraysEveryDatasetButComposesTheStackOnce()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);

        var ids = new[]
        {
            new MapDatasetId("a"),
            new MapDatasetId("b"),
            new MapDatasetId("c"),
        };
        var processors = new List<StubProcessor>();
        foreach (var id in ids)
        {
            var processor = new StubProcessor(id.Value);
            processors.Add(processor);
            Assert.True(owner.TryRegister(id, processor));
            session.SetDataset(Dataset(id));
            await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        }

        // Each dataset has been portrayed once by the per-cell RenderAsync above.
        Assert.All(processors, p => Assert.Equal(1, p.RenderCount));

        var layersChanged = 0;
        session.LayersChanged += (_, _) => layersChanged++;

        var applied = await session.RefreshAsync(MapPresentationState.Default, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(applied);
        // Every dataset is re-portrayed (a presentation change can alter any
        // cell's output)...
        Assert.All(processors, p => Assert.Equal(2, p.RenderCount));
        // ...but the whole-stack composition — and the LayersChanged notification
        // that drives the live map redraw — happens exactly once for the batch,
        // not once per cell. See MapsuiDatasetLayerSession.RenderCoreAsync(compose).
        Assert.Equal(1, layersChanged);
        Assert.Equal(3, map.DatasetLayers().Count);
    }

    [Fact]
    public async Task RefreshReportraysDatasetsConcurrently()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);

        // Two cells so the assertion holds regardless of core count: the refresh
        // concurrency cap is at least two.
        var processors = new List<StubProcessor>();
        var ids = new[] { new MapDatasetId("a"), new MapDatasetId("b") };
        foreach (var id in ids)
        {
            var processor = new StubProcessor(id.Value);
            processors.Add(processor);
            Assert.True(owner.TryRegister(id, processor));
            session.SetDataset(Dataset(id));
            await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        }

        // Arm each processor to signal when its portrayal starts and then block
        // until released.
        var started = new List<TaskCompletionSource>();
        foreach (var processor in processors)
        {
            var startedSignal =
                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            started.Add(startedSignal);
            processor.RenderStarted = startedSignal;
            processor.HoldUntilReleased = true;
        }

        var refresh = session.RefreshAsync(MapPresentationState.Default, cancellationToken: TestContext.Current.CancellationToken);

        // Both portrayals must start before either is released — proof the refresh
        // re-portrays concurrently. A serial refresh would block on the first
        // cell's hold and never start the second.
        var allStarted = Task.WhenAll(started.Select(s => s.Task));
        var winner = await Task.WhenAny(allStarted, Task.Delay(TestWaits.Signal, TestContext.Current.CancellationToken));
        Assert.Same(allStarted, winner);

        foreach (var processor in processors)
            processor.ReleaseDelayedRender.TrySetResult();

        Assert.True(await refresh);
        Assert.Equal(2, map.DatasetLayers().Count);
        Assert.All(processors, p => Assert.Equal(2, p.RenderCount));
    }

    [Fact]
    public async Task RendersOfDifferentDatasetsRunConcurrently()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);

        var processors = new List<StubProcessor>();
        var renders = new List<Task<MapsuiDatasetResult?>>();
        foreach (var id in new[] { new MapDatasetId("a"), new MapDatasetId("b") })
        {
            var processor = new StubProcessor(id.Value)
            {
                HoldUntilReleased = true,
                RenderStarted = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously),
            };
            processors.Add(processor);
            Assert.True(owner.TryRegister(id, processor));
            session.SetDataset(Dataset(id));
            renders.Add(session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken));
        }

        // Both portrayals start before either is released. A render that waited
        // for every other render would block on the first cell's 30s delay.
        var allStarted = Task.WhenAll(processors.Select(p => p.RenderStarted!.Task));
        var winner = await Task.WhenAny(allStarted, Task.Delay(TestWaits.Signal, TestContext.Current.CancellationToken));
        Assert.Same(allStarted, winner);

        foreach (var processor in processors)
            processor.ReleaseDelayedRender.TrySetResult();

        Assert.All(await Task.WhenAll(renders), Assert.NotNull);
        Assert.Equal(2, map.DatasetLayers().Count);
    }

    [Fact]
    public async Task RefreshWaitsForRunningRenderAndHoldsBackLaterRenders()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var a = new MapDatasetId("a");
        var b = new MapDatasetId("b");
        var processorA = new StubProcessor(a.Value);
        var processorB = new StubProcessor(b.Value);
        Assert.True(owner.TryRegister(a, processorA));
        Assert.True(owner.TryRegister(b, processorB));
        session.SetDataset(Dataset(a));
        session.SetDataset(Dataset(b));
        await session.RenderAsync(a, MapPresentationState.Default, TestContext.Current.CancellationToken);
        await session.RenderAsync(b, MapPresentationState.Default, TestContext.Current.CancellationToken);

        // A single render of a is in flight and blocked.
        processorA.HoldUntilReleased = true;
        processorA.RenderStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var renderA = session.RenderAsync(a, MapPresentationState.Default, TestContext.Current.CancellationToken);
        await processorA.RenderStarted.Task.WaitAsync(TestWaits.Signal, TestContext.Current.CancellationToken);
        processorA.HoldUntilReleased = false;
        processorA.RenderStarted = null;

        // The refresh waits for that render; a render of b asked for after the
        // refresh waits behind it.
        var refresh = session.RefreshAsync(MapPresentationState.Default, cancellationToken: TestContext.Current.CancellationToken);
        var renderB = session.RenderAsync(b, MapPresentationState.Default, TestContext.Current.CancellationToken);
        await Task.Delay(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);
        Assert.False(refresh.IsCompleted);
        Assert.False(renderB.IsCompleted);
        Assert.Equal(1, processorB.RenderCount);

        processorA.ReleaseDelayedRender.TrySetResult();

        Assert.NotNull(await renderA.WaitAsync(TestWaits.Signal, TestContext.Current.CancellationToken));
        Assert.True(await refresh.WaitAsync(TestWaits.Signal, TestContext.Current.CancellationToken));
        Assert.NotNull(await renderB.WaitAsync(TestWaits.Signal, TestContext.Current.CancellationToken));
        Assert.Equal(3, processorB.RenderCount);
    }

    [Fact]
    public async Task RefreshComposesOnceEvenWhenAnOutOfRangeTimeAwareCellIsCleared()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);

        // Two S-111 (range-gated) cells with non-overlapping time windows sharing
        // one clock: with the clock in the late cell's window, the early cell has
        // no sample and is cleared during the refresh.
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var earlyTimes = new[] { t0, t0.AddMinutes(20) };
        var lateTimes = new[] { t0.AddHours(2), t0.AddHours(2).AddMinutes(20) };
        var earlyId = new MapDatasetId("early");
        var lateId = new MapDatasetId("late");
        Assert.True(owner.TryRegister(
            earlyId,
            new StubProcessor(earlyId.Value) { ProductSpec = "S-111", AvailableTimes = earlyTimes }));
        Assert.True(owner.TryRegister(
            lateId,
            new StubProcessor(lateId.Value) { ProductSpec = "S-111", AvailableTimes = lateTimes }));
        session.SetDataset(Dataset(earlyId, productSpec: "S-111", availableTimes: earlyTimes, currentTime: t0));
        session.SetDataset(Dataset(
            lateId, productSpec: "S-111", availableTimes: lateTimes, currentTime: t0.AddHours(2)));
        await session.RenderAsync(earlyId, MapPresentationState.Default, TestContext.Current.CancellationToken);
        await session.RenderAsync(lateId, MapPresentationState.Default, TestContext.Current.CancellationToken);
        Assert.Equal(2, map.DatasetLayers().Count);

        session.SetCurrentTime(t0.AddHours(2));

        // The early cell is now out of range: its clear defers composition to the
        // single post-loop pass rather than composing inline on a
        // Parallel.ForEachAsync worker thread.
        var layersChanged = 0;
        session.LayersChanged += (_, _) => layersChanged++;
        Assert.True(await session.RefreshAsync(MapPresentationState.Default, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(1, layersChanged);
        Assert.Single(map.DatasetLayers());
    }

    [Fact]
    public async Task ViewportGatedRefreshDefersOffViewCellsAndRevealRefreshesThem()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);

        var nearId = new MapDatasetId("near");
        var farId = new MapDatasetId("far");
        var near = new StubProcessor(nearId.Value)
        {
            GeographicExtent = new GeographicBounds(-0.1, -0.1, 0.1, 0.1),
        };
        var far = new StubProcessor(farId.Value)
        {
            GeographicExtent = new GeographicBounds(99.9, -0.1, 100.1, 0.1),
        };
        Assert.True(owner.TryRegister(nearId, near));
        Assert.True(owner.TryRegister(farId, far));
        session.SetDataset(Dataset(nearId));
        session.SetDataset(Dataset(farId));
        await session.RenderAsync(nearId, MapPresentationState.Default, TestContext.Current.CancellationToken);
        await session.RenderAsync(farId, MapPresentationState.Default, TestContext.Current.CancellationToken);
        Assert.Equal(1, near.RenderCount);
        Assert.Equal(1, far.RenderCount);
        Assert.Equal(2, map.DatasetLayers().Count);

        // Viewport-gated refresh covering only the near cell: the far cell is
        // deferred, not re-portrayed.
        Assert.True(await session.RefreshAsync(
            MapPresentationState.Default, MercatorViewport(-1, -1, 1, 1), TestContext.Current.CancellationToken));
        Assert.Equal(2, near.RenderCount);
        Assert.Equal(1, far.RenderCount);
        Assert.Equal(2, map.DatasetLayers().Count);

        // A reveal pass over the far cell's area re-portrays it (and only it).
        Assert.True(await session.RefreshRevealedAsync(MercatorViewport(99, -1, 101, 1), TestContext.Current.CancellationToken));
        Assert.Equal(2, far.RenderCount);
        Assert.Equal(2, near.RenderCount);
        Assert.Equal(2, map.DatasetLayers().Count);

        // A second reveal is a no-op — nothing is stale any more.
        Assert.True(await session.RefreshRevealedAsync(MercatorViewport(99, -1, 101, 1), TestContext.Current.CancellationToken));
        Assert.Equal(2, far.RenderCount);
        Assert.Equal(2, near.RenderCount);
    }

    [Fact]
    public async Task InactiveDatasetRemainsInStackButCannotDraw()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var id = new MapDatasetId("dataset");
        Assert.True(owner.TryRegister(id, new StubProcessor(id.Value)));
        session.SetDataset(Dataset(id));
        await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        session.SetDataset(Dataset(id, isActive: false));

        Assert.Empty(map.DatasetLayers());
        Assert.Single(session.GetLayerStackEntries());
        Assert.Empty(session.GetStackedLayers());
        Assert.False(session.GetDataset(id)!.IsDrawing);
    }

    [Fact]
    public async Task S98OrdersProductsAndVisibleS102SuppressesS101Depth()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var s101Id = new MapDatasetId("s101");
        var s102Id = new MapDatasetId("s102");
        var s101 = new StubProcessor(s101Id.Value)
        {
            ProductSpec = "S-101",
            Plane = S98DisplayPlane.BaseChartUnder,
            FeatureType = "DepthArea",
        };
        var s102 = new StubProcessor(s102Id.Value)
        {
            ProductSpec = "S-102",
            Plane = S98DisplayPlane.Bathymetry,
        };
        Assert.True(owner.TryRegister(s102Id, s102));
        Assert.True(owner.TryRegister(s101Id, s101));
        session.SetDataset(Dataset(s102Id, productSpec: "S-102"));
        session.SetDataset(Dataset(s101Id));
        await session.RenderAsync(s102Id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        await session.RenderAsync(s101Id, MapPresentationState.Default, TestContext.Current.CancellationToken);

        Assert.Equal(
            ["s101-v1", "s102-v1"],
            map.DatasetLayers().Select(layer => layer.Name));
        // The S-101 depth area is suppressed under the visible S-102: a filter
        // on the layer's scene ops, carried by its stack entry.
        Assert.NotEmpty(Assert.IsType<HashSet<string>>(session.GetLayerStackEntries()[0].SuppressedFeatures));
        Assert.Equal(2, session.GetLayerStackEntries().Count);

        session.SetDataset(Dataset(s102Id, isVisible: false, productSpec: "S-102"));

        Assert.Null(session.GetLayerStackEntries()[0].SuppressedFeatures);
        Assert.False(map.DatasetLayers().ElementAt(1).Enabled);
    }

    [Fact]
    public async Task AuthoritySwapReprojectsTheOwnedStack()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        var provider = new InteroperabilityAuthorityProvider(
            new InteroperabilityAuthority());
        using var session = CreateSession(map, owner, provider);
        var underId = new MapDatasetId("under");
        var overId = new MapDatasetId("over");
        Assert.True(owner.TryRegister(
            underId,
            new StubProcessor(underId.Value)
            {
                Plane = S98DisplayPlane.BaseChartUnder,
            }));
        Assert.True(owner.TryRegister(
            overId,
            new StubProcessor(overId.Value)
            {
                Plane = S98DisplayPlane.BaseChartOver,
            }));
        session.SetDataset(Dataset(overId));
        session.SetDataset(Dataset(underId));
        await session.RenderAsync(overId, MapPresentationState.Default, TestContext.Current.CancellationToken);
        await session.RenderAsync(underId, MapPresentationState.Default, TestContext.Current.CancellationToken);
        Assert.Equal(
            ["under-v1", "over-v1"],
            map.DatasetLayers().Select(layer => layer.Name));

        provider.Set(new LoadOrderInteroperabilityAuthority(
            new InteroperabilityAuthority()));

        Assert.Equal(
            ["over-v1", "under-v1"],
            map.DatasetLayers().Select(layer => layer.Name));
    }

    [Fact]
    public async Task CompositionUsesOneAuthoritySnapshot()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        var failingAuthority = new ThrowingAuthority { Throw = true };
        var provider = new AlternatingAuthorityProvider(
            new InteroperabilityAuthority(),
            failingAuthority);
        using var session = CreateSession(map, owner, provider);
        var id = new MapDatasetId("dataset");
        Assert.True(owner.TryRegister(id, new StubProcessor(id.Value)));

        // Registering a dataset without layers composes nothing; its first
        // render composes once.
        session.SetDataset(Dataset(id));
        Assert.NotNull(await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken));

        Assert.Single(map.DatasetLayers());
        Assert.Equal(1, provider.ReadCount);
    }

    [Fact]
    public async Task OpacityScaleAndSubLayerStateSurviveReplacement()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var id = new MapDatasetId("dataset");
        var processor = new StubProcessor(id.Value) { SubLayerCount = 2 };
        Assert.True(owner.TryRegister(id, processor));
        session.SetDataset(Dataset(id), minimumDisplayScale: 50_000);
        await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);

        var renderedState = session.GetDataset(id)!.Dataset;
        Assert.Equal(2, renderedState.SubLayers.Count);
        session.SetDataset(new MapDataset(
            id,
            renderedState.Name,
            renderedState.Metadata,
            opacity: 0.5,
            subLayers:
            [
                new MapDatasetSubLayer("layer-0", "layer-0", opacity: 0.4),
                new MapDatasetSubLayer("layer-1", "layer-1", isVisible: false),
            ]),
            minimumDisplayScale: 50_000);

        processor.Version = 2;
        await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);

        var layers = session.GetDataset(id)!.Layers;
        Assert.Equal(0.2, layers[0].Opacity, precision: 10);
        Assert.False(layers[1].Enabled);
        Assert.All(
            layers.OfType<BaseLayer>(),
            layer => Assert.True(layer.MaxVisible < double.MaxValue));
        Assert.Equal(
            [0.4, 1.0],
            session.GetDataset(id)!.Dataset.SubLayers.Select(layer => layer.Opacity));

        var capped = ((BaseLayer)layers[0]).MaxVisible;
        session.SetIgnoreScaleMinimum(true);
        Assert.Equal(double.MaxValue, ((BaseLayer)layers[0]).MaxVisible);
        session.SetIgnoreScaleMinimum(false);
        Assert.Equal(capped, ((BaseLayer)layers[0]).MaxVisible);
        session.SetMarinerSettings(new MarinerSettings
        {
            IgnoreScaleMinimum = true,
        });
        Assert.Equal(double.MaxValue, ((BaseLayer)layers[0]).MaxVisible);
        session.SetMarinerSettings(new MarinerSettings());
        Assert.Equal(capped, ((BaseLayer)layers[0]).MaxVisible);

        var retainedState = session.GetDataset(id)!.Dataset;
        session.ClearLayers(id);
        session.SetDataset(retainedState, minimumDisplayScale: 50_000);
        processor.Version = 3;
        await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        var reloaded = session.GetDataset(id)!;
        Assert.Equal(0.2, reloaded.Layers[0].Opacity, precision: 10);
        Assert.False(reloaded.Layers[1].Enabled);
    }

    [Fact]
    public async Task CancelledReplacementLeavesPreviousLayersInstalled()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var id = new MapDatasetId("dataset");
        var processor = new StubProcessor(id.Value);
        Assert.True(owner.TryRegister(id, processor));
        session.SetDataset(Dataset(id));
        await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        var original = Assert.Single(map.DatasetLayers());

        processor.HoldUntilReleased = true;
        using var cancellation = new CancellationTokenSource(
            TimeSpan.FromMilliseconds(25));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => session.RenderAsync(
                id,
                MapPresentationState.Default,
                cancellation.Token));

        Assert.Same(original, Assert.Single(map.DatasetLayers()));
        Assert.Same(
            original,
            Assert.Single(session.GetDataset(id)!.Layers));
    }

    [Fact]
    public async Task ProjectionFailureRollsBackReplacement()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        var authority = new ThrowingAuthority();
        using var session = CreateSession(
            map,
            owner,
            new InteroperabilityAuthorityProvider(authority));
        var id = new MapDatasetId("dataset");
        var processor = new StubProcessor(id.Value);
        Assert.True(owner.TryRegister(id, processor));
        session.SetDataset(Dataset(id));
        await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        var original = Assert.Single(map.DatasetLayers());
        authority.Throw = true;
        processor.Version = 2;
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken));

        Assert.Same(original, Assert.Single(map.DatasetLayers()));
        Assert.Same(
            original,
            Assert.Single(session.GetDataset(id)!.Layers));
    }

    [Fact]
    public async Task ProjectionFailureRollsBackStateAndRegistration()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        var authority = new ThrowingAuthority();
        using var session = CreateSession(
            map,
            owner,
            new InteroperabilityAuthorityProvider(authority));
        var existingId = new MapDatasetId("existing");
        Assert.True(owner.TryRegister(
            existingId,
            new StubProcessor(existingId.Value)));
        session.SetDataset(Dataset(existingId));
        await session.RenderAsync(existingId, MapPresentationState.Default, TestContext.Current.CancellationToken);
        var existingLayer = Assert.Single(map.DatasetLayers());
        authority.Throw = true;
        Assert.Throws<InvalidOperationException>(() =>
            session.SetDataset(Dataset(
                existingId,
                isVisible: false)));
        Assert.True(existingLayer.Enabled);
        Assert.True(session.GetDataset(existingId)!.Dataset.IsVisible);

        // A dataset without layers adds nothing to the stack, so registering
        // it does not compose and cannot fail on the projection.
        var newId = new MapDatasetId("new");
        session.SetDataset(Dataset(newId));
        Assert.NotNull(session.GetDataset(newId));
        Assert.Same(existingLayer, Assert.Single(map.DatasetLayers()));
    }

    [Fact]
    public async Task ProjectionFailureRollsBackClearRemoveAndScaleSetting()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        var authority = new ThrowingAuthority();
        using var session = CreateSession(
            map,
            owner,
            new InteroperabilityAuthorityProvider(authority));
        var id = new MapDatasetId("dataset");
        var processor = new StubProcessor(id.Value);
        Assert.True(owner.TryRegister(id, processor));
        session.SetDataset(Dataset(id), minimumDisplayScale: 50_000);
        await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        var original = Assert.Single(map.DatasetLayers());
        var capped = ((BaseLayer)original).MaxVisible;
        authority.Throw = true;
        Assert.Throws<InvalidOperationException>(() => session.ClearLayers(id));
        Assert.Same(original, Assert.Single(map.DatasetLayers()));
        Assert.Same(original, Assert.Single(session.GetDataset(id)!.Layers));

        Assert.Throws<InvalidOperationException>(() => session.RemoveDataset(id));
        Assert.NotNull(session.GetDataset(id));
        Assert.Equal(0, processor.DisposeCount);

        Assert.Throws<InvalidOperationException>(
            () => session.SetIgnoreScaleMinimum(true));
        authority.Throw = false;
        session.SetIgnoreScaleMinimum(true);
        Assert.Equal(double.MaxValue, ((BaseLayer)original).MaxVisible);
        session.SetIgnoreScaleMinimum(false);
        Assert.Equal(capped, ((BaseLayer)original).MaxVisible);
    }

    [Fact]
    public async Task RemovingSeveralDatasetsComposesOnce()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var ids = new[] { new MapDatasetId("a"), new MapDatasetId("b"), new MapDatasetId("c") };
        foreach (var id in ids)
        {
            Assert.True(owner.TryRegister(id, new StubProcessor(id.Value)));
            session.SetDataset(Dataset(id));
            await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        }
        var changes = 0;
        session.LayersChanged += (_, _) => changes++;

        var removed = session.RemoveDatasets(
            [ids[0], ids[2], new MapDatasetId("unknown")], preserveState: true);

        Assert.Equal(2, removed);
        Assert.Equal(1, changes);
        Assert.Equal("b-v1", Assert.Single(map.DatasetLayers()).Name);
        // Preserved for a lazy reload, without layers or processors.
        Assert.Empty(session.GetDataset(ids[0])!.Layers);
        Assert.Empty(session.GetDataset(ids[2])!.Layers);
        Assert.False(owner.TryAcquire(ids[0], out _));
        Assert.True(owner.TryAcquire(ids[1], out var kept));
        kept.Dispose();
    }

    [Fact]
    public async Task ProjectionFailureRollsBackEveryDatasetInABatchRemoval()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        var authority = new ThrowingAuthority();
        using var session = CreateSession(
            map,
            owner,
            new InteroperabilityAuthorityProvider(authority));
        var ids = new[] { new MapDatasetId("a"), new MapDatasetId("b") };
        var processors = new List<StubProcessor>();
        foreach (var id in ids)
        {
            var processor = new StubProcessor(id.Value);
            processors.Add(processor);
            Assert.True(owner.TryRegister(id, processor));
            session.SetDataset(Dataset(id));
            await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        }
        var before = map.DatasetLayers().ToArray();

        authority.Throw = true;
        Assert.Throws<InvalidOperationException>(() => session.RemoveDatasets(ids));

        Assert.Equal(before, map.DatasetLayers().ToArray());
        Assert.All(ids, id => Assert.Single(session.GetDataset(id)!.Layers));
        Assert.All(processors, p => Assert.Equal(0, p.DisposeCount));
    }

    [Fact]
    public async Task ReapplyingUnchangedStateDoesNotRecompose()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        var provider = new CountingAuthorityProvider();
        using var session = CreateSession(map, owner, provider);
        var id = new MapDatasetId("dataset");
        Assert.True(owner.TryRegister(id, new StubProcessor(id.Value)));
        session.SetDataset(Dataset(id));
        await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        var layer = Assert.Single(map.DatasetLayers());
        var changes = 0;
        session.LayersChanged += (_, _) => changes++;

        var composes = provider.Reads;
        session.SetDataset(Dataset(id));
        Assert.Equal(composes, provider.Reads);
        Assert.Equal(1, changes);
        Assert.Same(layer, Assert.Single(map.DatasetLayers()));

        // A change composition reads still recomposes.
        session.SetDataset(Dataset(id, isVisible: false));
        Assert.True(provider.Reads > composes);
        Assert.False(Assert.Single(map.DatasetLayers()).Enabled);
    }

    [Fact]
    public void RegisteringADatasetWithoutLayersDoesNotRecompose()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        var provider = new CountingAuthorityProvider();
        using var session = CreateSession(map, owner, provider);

        var composes = provider.Reads;
        session.SetDataset(Dataset(new MapDatasetId("a")));
        session.SetDataset(Dataset(new MapDatasetId("a"), isActive: false));

        Assert.Equal(composes, provider.Reads);
        Assert.NotNull(session.GetDataset(new MapDatasetId("a")));
    }

    [Fact]
    public async Task LayersChangedCanReenterSessionWithoutOverwritingNewState()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var id = new MapDatasetId("dataset");
        Assert.True(owner.TryRegister(id, new StubProcessor(id.Value)));
        session.SetDataset(Dataset(id));
        await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        var changeCount = 0;
        session.LayersChanged += (_, _) =>
        {
            changeCount++;
            if (changeCount == 1)
                session.SetDataset(Dataset(id, isVisible: false));
        };

        session.SetDataset(Dataset(id));

        Assert.Equal(2, changeCount);
        Assert.False(Assert.Single(map.DatasetLayers()).Enabled);
        Assert.False(session.GetDataset(id)!.Dataset.IsVisible);
    }

    [Fact]
    public async Task LaterConcurrentRenderPreventsStaleReplacement()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var id = new MapDatasetId("dataset");
        var processor = new StubProcessor(id.Value);
        Assert.True(owner.TryRegister(id, processor));
        session.SetDataset(Dataset(id));
        await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);

        processor.Version = 2;
        processor.HoldUntilReleased = true;
        processor.RenderStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var staleRender = session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        await processor.RenderStarted.Task.WaitAsync(TestWaits.Signal, TestContext.Current.CancellationToken);

        processor.Version = 3;
        processor.HoldUntilReleased = false;
        processor.RenderStarted = null;
        var current = await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        processor.ReleaseDelayedRender.TrySetResult();
        var stale = await staleRender;

        Assert.NotNull(current);
        Assert.Null(stale);
        Assert.Equal("dataset-v3", Assert.Single(map.DatasetLayers()).Name);
        Assert.Equal(
            "dataset-v3",
            Assert.Single(session.GetStackedLayers()).Name);
    }

    [Fact]
    public async Task RemovalDuringRenderCannotReinstallStaleLayers()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var id = new MapDatasetId("dataset");
        var processor = new StubProcessor(id.Value)
        {
            Version = 2,
            HoldUntilReleased = true,
            RenderStarted = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously),
        };
        Assert.True(owner.TryRegister(id, processor));
        session.SetDataset(Dataset(id));

        var render = session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        await processor.RenderStarted.Task.WaitAsync(TestWaits.Signal, TestContext.Current.CancellationToken);
        Assert.True(session.RemoveDataset(id));
        processor.ReleaseDelayedRender.TrySetResult();

        Assert.Null(await render);
        Assert.Empty(map.DatasetLayers());
        Assert.Empty(session.GetLayerStackEntries());
        Assert.Empty(session.GetStackedLayers());
    }

    [Fact]
    public async Task RemoveAndReaddDuringRenderCannotInstallIntoReplacementEntry()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var id = new MapDatasetId("dataset");
        var processor = new StubProcessor(id.Value)
        {
            Version = 2,
            HoldUntilReleased = true,
            RenderStarted = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously),
        };
        Assert.True(owner.TryRegister(id, processor));
        session.SetDataset(Dataset(id));

        var staleRender = session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        await processor.RenderStarted.Task.WaitAsync(TestWaits.Signal, TestContext.Current.CancellationToken);
        Assert.True(session.RemoveDataset(id, removeProcessor: false));
        session.SetDataset(Dataset(id));
        processor.Version = 3;
        processor.HoldUntilReleased = false;
        processor.RenderStarted = null;
        var current = await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        processor.ReleaseDelayedRender.TrySetResult();

        Assert.NotNull(current);
        Assert.Null(await staleRender);
        Assert.Equal("dataset-v3", Assert.Single(map.DatasetLayers()).Name);
        Assert.Equal(
            "dataset-v3",
            Assert.Single(session.GetStackedLayers()).Name);
    }

    [Fact]
    public async Task FinerVisibleCoverageSuppressesCoarserUntilHidden()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var coarseId = new MapDatasetId("coarse");
        var fineId = new MapDatasetId("fine");
        var coverage = new CoverageArea
        {
            ExteriorRing =
            [
                new GeoPosition(0, 0),
                new GeoPosition(0, 2),
                new GeoPosition(2, 2),
                new GeoPosition(2, 0),
                new GeoPosition(0, 0),
            ],
        };
        Assert.True(owner.TryRegister(
            coarseId,
            new StubProcessor(coarseId.Value)
            {
                CellMinimumDisplayScale = 100_000,
                CoverageAreas = [coverage],
            }));
        Assert.True(owner.TryRegister(
            fineId,
            new StubProcessor(fineId.Value)
            {
                CellMinimumDisplayScale = 20_000,
                CoverageAreas = [coverage],
            }));
        session.SetDataset(Dataset(coarseId));
        session.SetDataset(Dataset(fineId));
        await session.RenderAsync(coarseId, MapPresentationState.Default, TestContext.Current.CancellationToken);
        await session.RenderAsync(fineId, MapPresentationState.Default, TestContext.Current.CancellationToken);

        var coarseLayer = Assert.Single(session.GetDataset(coarseId)!.Layers);
        Assert.NotNull(CoverageClip.Get(coarseLayer));

        session.SetDataset(Dataset(fineId, isVisible: false));

        Assert.Null(CoverageClip.Get(coarseLayer));
    }

    [Fact]
    public async Task OverlapRanksByCompilationScaleWhenWindowsTie()
    {
        // NOAA band-1 and band-2 S-57 cells both carry SCAMIN 19,999,999, so
        // their whole-cell windows tie; the compilation scale (CSCL) must still
        // rank the band-2 cell as finer, for both suppression and paint order.
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var coarseId = new MapDatasetId("band1");
        var fineId = new MapDatasetId("band2");
        var coverage = new CoverageArea
        {
            ExteriorRing =
            [
                new GeoPosition(0, 0),
                new GeoPosition(0, 2),
                new GeoPosition(2, 2),
                new GeoPosition(2, 0),
                new GeoPosition(0, 0),
            ],
        };
        Assert.True(owner.TryRegister(
            coarseId,
            new StubProcessor(coarseId.Value)
            {
                CellMinimumDisplayScale = 19_999_999,
                CellCompilationScale = 3_500_000,
                CoverageAreas = [coverage],
            }));
        Assert.True(owner.TryRegister(
            fineId,
            new StubProcessor(fineId.Value)
            {
                CellMinimumDisplayScale = 19_999_999,
                CellCompilationScale = 700_000,
                CoverageAreas = [coverage],
            }));
        session.SetDataset(Dataset(coarseId));
        session.SetDataset(Dataset(fineId));
        await session.RenderAsync(coarseId, MapPresentationState.Default, TestContext.Current.CancellationToken);
        await session.RenderAsync(fineId, MapPresentationState.Default, TestContext.Current.CancellationToken);

        var coarse = session.GetDataset(coarseId)!;
        var fine = session.GetDataset(fineId)!;
        Assert.NotNull(CoverageClip.Get(Assert.Single(coarse.Layers)));
        Assert.Null(CoverageClip.Get(Assert.Single(fine.Layers)));
        Assert.Equal(19_999_999, coarse.MinimumDisplayScale);
        Assert.Equal(3_500_000, Assert.Single(coarse.StackEntries!).SourceScaleDenominator);
        Assert.Equal(700_000, Assert.Single(fine.StackEntries!).SourceScaleDenominator);
    }

    [Fact]
    public async Task OverlapRanksConvertedCellsByOptimumDisplayScale()
    {
        // S-101 cells converted from S-57 carry the compilation scale as
        // DataCoverage.optimumDisplayScale and no minimumDisplayScale (S-65
        // Annex B §2.2.6). A 1:12k harbour cell must still suppress the
        // 1:3.5M overview under it, as US5SEAQJ over US1GLBDD does.
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var overviewId = new MapDatasetId("US1GLBDD");
        var harbourId = new MapDatasetId("US5SEAQJ");
        var coverage = new CoverageArea
        {
            ExteriorRing =
            [
                new GeoPosition(0, 0),
                new GeoPosition(0, 2),
                new GeoPosition(2, 2),
                new GeoPosition(2, 0),
                new GeoPosition(0, 0),
            ],
        };
        Assert.True(owner.TryRegister(
            overviewId,
            new StubProcessor(overviewId.Value) { CellOptimumDisplayScale = 3_500_000, CoverageAreas = [coverage] }));
        Assert.True(owner.TryRegister(
            harbourId,
            new StubProcessor(harbourId.Value)
            {
                CellOptimumDisplayScale = 12_000,
                CellOverlapCutoffScale = 45_000,
                CoverageAreas = [coverage],
            }));
        session.SetDataset(Dataset(overviewId));
        session.SetDataset(Dataset(harbourId));
        await session.RenderAsync(overviewId, MapPresentationState.Default, TestContext.Current.CancellationToken);
        await session.RenderAsync(harbourId, MapPresentationState.Default, TestContext.Current.CancellationToken);

        var overview = session.GetDataset(overviewId)!;
        var harbour = session.GetDataset(harbourId)!;
        // The harbour cell hides the overview out to its overlap cutoff (its
        // S-57 original's window), not just to its optimum display scale.
        var clip = Assert.Single(CoverageClip.Get(Assert.Single(overview.Layers))!);
        Assert.Equal(OverlapSuppression.ContentCutoffResolution(45_000, clip.Coverage), clip.CutoffResolution);
        Assert.Null(CoverageClip.Get(Assert.Single(harbour.Layers)));
        Assert.Null(overview.MinimumDisplayScale);
        Assert.Equal(3_500_000, Assert.Single(overview.StackEntries!).SourceScaleDenominator);
        Assert.Equal(12_000, Assert.Single(harbour.StackEntries!).SourceScaleDenominator);
    }

    [Fact]
    public void A_timed_dataset_carries_its_issue_time()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var first = new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc);
        var issued = first.AddMinutes(105);
        var id = new MapDatasetId("cbofs");
        Assert.True(owner.TryRegister(id, new StubProcessor(id.Value)
        {
            ProductSpec = "S-111",
            AvailableTimes = [first, first.AddHours(1)],
            IssueTime = issued,
        }));

        session.SetDataset(Dataset(id, productSpec: "S-111"));

        Assert.Equal(issued, Assert.Single(session.GetTimeSnapshot().Datasets).IssueTime);
    }

    [Fact]
    public void TimeRegistrationAggregatesSamplesAndS111CoverageTolerance()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var first = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var id = new MapDatasetId("current");
        var processor = new StubProcessor(id.Value)
        {
            ProductSpec = "S-111",
            AvailableTimes =
            [
                first,
                first.AddMinutes(20),
                first.AddMinutes(40),
            ],
        };
        Assert.True(owner.TryRegister(id, processor));

        session.SetDataset(Dataset(id, productSpec: "S-111"));

        var time = session.GetTimeSnapshot();
        Assert.Equal(first, time.Minimum);
        Assert.Equal(first.AddMinutes(40), time.Maximum);
        Assert.Equal(first, time.Current);
        Assert.Equal(processor.AvailableTimes, time.Samples);
        var segment = Assert.Single(time.CoverageSegments);
        Assert.Equal(first, segment.Start);
        Assert.Equal(first.AddMinutes(40), segment.End);
        Assert.Equal(
            first,
            session.GetDataset(id)!.Dataset.CurrentTime);
    }

    [Fact]
    public void TimePolicyComesFromTheProcessorsTimeSemanticsWithNoHostRules()
    {
        // A product the host knows nothing about: a six-hourly run held for
        // three hours after each step, from a model run it reports itself.
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var first = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var id = new MapDatasetId("grid");
        var run = new DatasetForecastRun("gfs", first.AddHours(-3));
        Assert.True(owner.TryRegister(id, new StubProcessor(id.Value)
        {
            AvailableTimes = [first, first.AddHours(6)],
            TimeSemantics = new TimeSemantics(TimeStepKind.Forecast, TimeStepSelection.AtOrBefore, TimeSpan.FromHours(3)),
            ForecastRun = run,
        }));

        session.SetDataset(Dataset(id));

        var timed = Assert.Single(session.GetTimeSnapshot().Datasets);
        Assert.Equal(MapsuiTimeSelectionKind.AtOrBefore, timed.Selection);
        Assert.Equal(TimeSpan.FromHours(3), timed.Tolerance);
        Assert.Equal(run, timed.ForecastRun);
        Assert.Equal(
            [new MapsuiMapTimeSegment(first, first.AddHours(3)), new MapsuiMapTimeSegment(first.AddHours(6), first.AddHours(9))],
            timed.Coverage);
        Assert.Equal(first.AddHours(6), timed.SampleAt(first.AddHours(8)));
        Assert.Null(timed.SampleAt(first.AddHours(4)));
    }

    [Fact]
    public async Task ContinuousSelectionDrawsEveryMinuteOfItsRangeFromBeforeTheFirstStep()
    {
        // A tropical cyclone (#1297): forecast points every 12 h, drawn from
        // its past track 18 h before the first, at the clock itself.
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var first = new DateTime(2026, 11, 4, 18, 0, 0, DateTimeKind.Utc);
        var id = new MapDatasetId("storm");
        var processor = new StubProcessor(id.Value)
        {
            AvailableTimes = [first, first.AddHours(12), first.AddHours(24)],
            TimeSemantics = new TimeSemantics(TimeStepKind.Forecast, TimeStepSelection.Continuous, TimeSpan.FromHours(18)),
            IssueTime = first.AddHours(3),
            NextIssueTime = first.AddHours(9),
        };
        Assert.True(owner.TryRegister(id, processor));

        session.SetDataset(Dataset(id));

        var time = session.GetTimeSnapshot();
        var timed = Assert.Single(time.Datasets);
        Assert.Equal(MapsuiTimeSelectionKind.Continuous, timed.Selection);
        Assert.Equal(first.AddHours(-18), timed.First);
        Assert.Equal(first.AddHours(-18), time.Minimum);
        Assert.Equal(first.AddHours(24), time.Maximum);
        Assert.Equal(first.AddHours(9), timed.NextIssueTime);
        Assert.Equal([new MapsuiMapTimeSegment(first.AddHours(-18), first.AddHours(24))], timed.Coverage);
        Assert.Equal(processor.AvailableTimes, timed.Samples);

        // Any time is drawn, to the minute; outside its range the processor
        // draws only what doesn't move (a storm's cone), so it never hides.
        Assert.Equal(first.AddHours(5).AddMinutes(7), timed.SampleAt(first.AddHours(5).AddMinutes(7).AddSeconds(42)));
        Assert.Equal(first.AddHours(-18), timed.SampleAt(first.AddHours(-18)));
        Assert.Equal(first.AddHours(30), timed.SampleAt(first.AddHours(30)));
        Assert.True(timed.Covers(first.AddHours(24)));
        Assert.False(timed.Covers(first.AddHours(24).AddMinutes(1)));

        // The processor gets the clock, not a forecast point, so the storm moves.
        session.SetCurrentTime(first.AddHours(5).AddMinutes(7));
        await session.RefreshTimeAsync(MapPresentationState.Default, TestContext.Current.CancellationToken);
        Assert.Equal(first.AddHours(5).AddMinutes(7), processor.LastContext!.TimeStep);
        var renders = processor.RenderCount;

        session.SetCurrentTime(first.AddHours(5).AddMinutes(7).AddSeconds(30));
        await session.RefreshTimeAsync(MapPresentationState.Default, TestContext.Current.CancellationToken);
        Assert.Equal(renders, processor.RenderCount);

        session.SetCurrentTime(first.AddHours(6));
        await session.RefreshTimeAsync(MapPresentationState.Default, TestContext.Current.CancellationToken);
        Assert.Equal(first.AddHours(6), processor.LastContext!.TimeStep);

        // Beyond the range it still draws, with the time it's at.
        session.SetCurrentTime(first.AddHours(30));
        await session.RefreshTimeAsync(MapPresentationState.Default, TestContext.Current.CancellationToken);
        Assert.Equal(first.AddHours(30), processor.LastContext!.TimeStep);
        Assert.NotEmpty(session.GetDataset(id)!.Layers);
    }

    [Fact]
    public void DefaultTimeSemanticsSnapToTheNearestStepWithinTheTypicalStep()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var first = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var id = new MapDatasetId("plain");
        Assert.True(owner.TryRegister(id, new StubProcessor(id.Value)
        {
            AvailableTimes = [first, first.AddHours(1), first.AddHours(2)],
        }));

        session.SetDataset(Dataset(id));

        var timed = Assert.Single(session.GetTimeSnapshot().Datasets);
        Assert.Equal(MapsuiTimeSelectionKind.Nearest, timed.Selection);
        Assert.Equal(TimeSpan.FromHours(1), timed.Tolerance);
        Assert.Null(timed.ForecastRun);
        Assert.Equal(first.AddHours(1), timed.SampleAt(first.AddMinutes(40)));
    }

    [Fact]
    public void TimeSnapshotDefensivelyMaterializesCollections()
    {
        var first = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var samples = new List<DateTime> { first };
        var segments = new List<MapsuiMapTimeSegment>
        {
            new(first, first.AddHours(1)),
        };
        var snapshot = new MapsuiMapTimeSnapshot
        {
            Samples = samples,
            CoverageSegments = segments,
        };

        samples.Add(first.AddHours(2));
        segments.Clear();

        Assert.Equal([first], snapshot.Samples);
        Assert.Single(snapshot.CoverageSegments);
        Assert.Throws<NotSupportedException>(
            () => ((IList<DateTime>)snapshot.Samples).Add(first.AddHours(3)));
        Assert.Throws<NotSupportedException>(
            () => ((IList<MapsuiMapTimeSegment>)snapshot.CoverageSegments).Clear());
    }

    [Fact]
    public void StaticDatasetRegistrationClearsStaleTimeState()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var id = new MapDatasetId("static");
        var staleTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.True(owner.TryRegister(id, new StaticProcessor()));

        session.SetDataset(Dataset(
            id,
            availableTimes: [staleTime],
            currentTime: staleTime));

        Assert.Empty(session.GetDataset(id)!.Dataset.AvailableTimes);
        Assert.Null(session.GetDataset(id)!.Dataset.CurrentTime);
    }

    [Fact]
    public void RemovingADatasetKeepsTheClockOutsideTheNewRange()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var first = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var earlyId = new MapDatasetId("early");
        var lateId = new MapDatasetId("late");
        Assert.True(owner.TryRegister(
            earlyId,
            new StubProcessor(earlyId.Value)
            {
                ProductSpec = "S-104",
                AvailableTimes = [first],
            }));
        Assert.True(owner.TryRegister(
            lateId,
            new StubProcessor(lateId.Value)
            {
                ProductSpec = "S-104",
                AvailableTimes = [first.AddHours(6)],
            }));
        var observed = new List<DateTime>();
        session.CurrentTimeChanged += (_, e) => observed.Add(e.CurrentTime);

        session.SetDataset(Dataset(earlyId, productSpec: "S-104"));
        Assert.Equal([first], observed);
        session.SetDataset(Dataset(lateId, productSpec: "S-104"));
        session.SetCurrentTime(first.AddHours(6));
        observed.Clear();

        Assert.True(session.RemoveDataset(lateId));

        // The clock is not clamped (#713): a pinned or live time stays put and
        // the remaining dataset's policy decides whether it draws.
        Assert.Empty(observed);
        Assert.Equal(first.AddHours(6), session.GetTimeSnapshot().Current);
    }

    [Fact]
    public async Task TheClockCanSitPastAllDataAndEachDatasetReportsItsCoverage()
    {
        var first = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
        var run = Hourly(first, 3);
        using var timed = await TimedSessionAsync(("run", "S-111", run));
        var (session, ids) = (timed.Session, timed.Ids);

        session.SetCurrentTime(first.AddDays(2));
        await session.RefreshTimeAsync(MapPresentationState.Default, TestContext.Current.CancellationToken);

        var time = session.GetTimeSnapshot();
        Assert.Equal(first.AddDays(2), time.Current);
        AssertDrawn(session, ids[0], null);
        var dataset = Assert.Single(time.Datasets);
        Assert.Equal(new MapsuiMapTimeSegment(first.AddHours(-1), first.AddHours(3)), Assert.Single(dataset.Coverage));
        Assert.True(dataset.Covers(first.AddHours(2).AddMinutes(30)));
        Assert.False(dataset.Covers(first.AddDays(2)));
    }

    [Fact]
    public async Task TimeRefreshGatesS111WindowsAndRendersNearestSample()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var first = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var earlyId = new MapDatasetId("early");
        var lateId = new MapDatasetId("late");
        var early = new StubProcessor(earlyId.Value)
        {
            ProductSpec = "S-111",
            AvailableTimes = [first, first.AddMinutes(20), first.AddMinutes(40)],
        };
        var late = new StubProcessor(lateId.Value)
        {
            ProductSpec = "S-111",
            AvailableTimes =
            [
                first.AddHours(3),
                first.AddHours(3).AddMinutes(20),
                first.AddHours(3).AddMinutes(40),
            ],
        };
        Assert.True(owner.TryRegister(earlyId, early));
        Assert.True(owner.TryRegister(lateId, late));
        session.SetDataset(Dataset(earlyId, productSpec: "S-111"));
        session.SetDataset(Dataset(lateId, productSpec: "S-111"));
        await session.RenderAsync(earlyId, MapPresentationState.Default, TestContext.Current.CancellationToken);

        session.SetCurrentTime(first.AddHours(3).AddMinutes(18));
        await session.RefreshTimeAsync(MapPresentationState.Default, TestContext.Current.CancellationToken);

        Assert.Empty(session.GetDataset(earlyId)!.Layers);
        Assert.Null(session.GetDataset(earlyId)!.Dataset.CurrentTime);
        Assert.Single(session.GetDataset(lateId)!.Layers);
        Assert.Equal(
            first.AddHours(3).AddMinutes(20),
            session.GetDataset(lateId)!.Dataset.CurrentTime);
        var context = late.LastContext;
        Assert.NotNull(context);
        Assert.Equal(
            first.AddHours(3).AddMinutes(20),
            context.TimeStep);
    }

    [Fact]
    public async Task RapidTimeRefreshesCoalesceToLatestClock()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var first = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var id = new MapDatasetId("current");
        var processor = new StubProcessor(id.Value)
        {
            ProductSpec = "S-111",
            AvailableTimes =
            [
                first,
                first.AddMinutes(20),
                first.AddMinutes(40),
            ],
        };
        Assert.True(owner.TryRegister(id, processor));
        session.SetDataset(Dataset(id, productSpec: "S-111"));
        await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);

        session.SetCurrentTime(first.AddMinutes(20));
        var stale = session.RefreshTimeAsync(MapPresentationState.Default, TestContext.Current.CancellationToken);
        session.SetCurrentTime(first.AddMinutes(40));
        var current = session.RefreshTimeAsync(MapPresentationState.Default, TestContext.Current.CancellationToken);
        await Task.WhenAll(stale, current);

        Assert.Equal(2, processor.RenderCount);
        Assert.Equal(
            first.AddMinutes(40),
            session.GetDataset(id)!.Dataset.CurrentTime);
    }

    [Fact]
    public async Task S411SnapshotIsHiddenUntilClockReachesIssueTime()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var first = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var waterId = new MapDatasetId("water");
        var iceId = new MapDatasetId("ice");
        Assert.True(owner.TryRegister(
            waterId,
            new StubProcessor(waterId.Value)
            {
                ProductSpec = "S-104",
                AvailableTimes = [first, first.AddHours(12)],
            }));
        var ice = new StubProcessor(iceId.Value)
        {
            ProductSpec = "S-411",
            AvailableTimes = [first.AddHours(6)],
        };
        Assert.True(owner.TryRegister(iceId, ice));
        session.SetDataset(Dataset(waterId, productSpec: "S-104"));
        session.SetDataset(Dataset(iceId, productSpec: "S-411"));
        Assert.Null(session.GetDataset(iceId)!.Dataset.CurrentTime);

        session.SetCurrentTime(first.AddHours(7));
        await session.RefreshTimeAsync(MapPresentationState.Default, TestContext.Current.CancellationToken);

        Assert.Equal(
            first.AddHours(6),
            session.GetDataset(iceId)!.Dataset.CurrentTime);
        Assert.Single(session.GetDataset(iceId)!.Layers);
    }

    [Fact]
    public async Task RefreshWaitsForInitialRenderWithoutCancellingLoad()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var id = new MapDatasetId("dataset");
        var processor = new StubProcessor(id.Value)
        {
            HoldUntilReleased = true,
            RenderStarted = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously),
        };
        Assert.True(owner.TryRegister(id, processor));
        session.SetDataset(Dataset(id));
        var initial = session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        await processor.RenderStarted.Task.WaitAsync(TestWaits.Signal, TestContext.Current.CancellationToken);

        var refresh = session.RefreshAsync(MapPresentationState.Default, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(initial.IsCompleted);
        processor.ReleaseDelayedRender.TrySetResult();

        Assert.NotNull(await initial);
        Assert.True(await refresh);
        Assert.Equal(2, processor.RenderCount);
    }

    [Fact]
    public async Task RefreshFailureDoesNotPreventLaterDatasets()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var failingId = new MapDatasetId("failing");
        var healthyId = new MapDatasetId("healthy");
        Assert.True(owner.TryRegister(
            failingId,
            new StubProcessor(failingId.Value)
            {
                ThrowOnRender = true,
            }));
        var healthy = new StubProcessor(healthyId.Value);
        Assert.True(owner.TryRegister(healthyId, healthy));
        session.SetDataset(Dataset(failingId));
        session.SetDataset(Dataset(healthyId));
        MapSessionDatasetRenderFailedEventArgs? failure = null;
        session.DatasetRenderFailed += (_, e) => failure = e;

        Assert.True(await session.RefreshAsync(MapPresentationState.Default, cancellationToken: TestContext.Current.CancellationToken));

        Assert.NotNull(failure);
        Assert.Equal(failingId, failure!.DatasetId);
        Assert.Equal(MapSessionRenderKind.PresentationRefresh, failure.Kind);
        Assert.NotNull(failure.Exception);
        Assert.Equal(1, healthy.RenderCount);
        Assert.Single(session.GetDataset(healthyId)!.Layers);
    }

    [Fact]
    public async Task RenderAsyncRaisesStartedThenCompleted()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var id = new MapDatasetId("dataset");
        Assert.True(owner.TryRegister(id, new StubProcessor(id.Value)));
        session.SetDataset(Dataset(id));
        var events = new List<(string Phase, MapSessionRenderKind Kind, MapDatasetId Id)>();
        session.DatasetRenderStarted += (_, e) => events.Add(("started", e.Kind, e.DatasetId));
        session.DatasetRenderCompleted += (_, e) => events.Add(("completed", e.Kind, e.DatasetId));

        Assert.NotNull(await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken));

        Assert.Equal(
            [
                ("started", MapSessionRenderKind.Render, id),
                ("completed", MapSessionRenderKind.Render, id),
            ],
            events);
    }

    [Fact]
    public async Task RenderStartedNotRaisedWhenProcessorLeaseUnavailable()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var id = new MapDatasetId("dataset");
        // Register the dataset with the session but not the processor with the
        // owner, so the render's lease acquisition fails.
        session.SetDataset(Dataset(id));
        var started = 0;
        var completed = 0;
        session.DatasetRenderStarted += (_, _) => started++;
        session.DatasetRenderCompleted += (_, _) => completed++;

        Assert.Null(await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken));

        Assert.Equal(0, started);
        Assert.Equal(0, completed);
    }

    [Fact]
    public async Task RefreshAsyncRaisesLifecycleWithPresentationRefreshKind()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var id = new MapDatasetId("dataset");
        Assert.True(owner.TryRegister(id, new StubProcessor(id.Value)));
        session.SetDataset(Dataset(id));
        await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        var started = new List<MapSessionRenderKind>();
        var completed = new List<MapSessionRenderKind>();
        session.DatasetRenderStarted += (_, e) => started.Add(e.Kind);
        session.DatasetRenderCompleted += (_, e) => completed.Add(e.Kind);

        Assert.True(await session.RefreshAsync(MapPresentationState.Default, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal([MapSessionRenderKind.PresentationRefresh], started);
        Assert.Equal([MapSessionRenderKind.PresentationRefresh], completed);
    }

    [Fact]
    public async Task RefreshTimeAsyncRaisesLifecycleWithTimeRefreshKind()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var first = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var id = new MapDatasetId("current");
        Assert.True(owner.TryRegister(
            id,
            new StubProcessor(id.Value)
            {
                ProductSpec = "S-111",
                AvailableTimes = [first, first.AddMinutes(20), first.AddMinutes(40)],
            }));
        session.SetDataset(Dataset(id, productSpec: "S-111"));
        await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        var started = new List<MapSessionDatasetRenderEventArgs>();
        var completed = new List<MapSessionDatasetRenderEventArgs>();
        session.DatasetRenderStarted += (_, e) => started.Add(e);
        session.DatasetRenderCompleted += (_, e) => completed.Add(e);

        session.SetCurrentTime(first.AddMinutes(20));
        await session.RefreshTimeAsync(MapPresentationState.Default, TestContext.Current.CancellationToken);

        Assert.Equal(MapSessionRenderKind.TimeRefresh, Assert.Single(started).Kind);
        Assert.Equal(id, Assert.Single(started).DatasetId);
        Assert.Equal(MapSessionRenderKind.TimeRefresh, Assert.Single(completed).Kind);
    }

    [Fact]
    public async Task LazyReloadRestoresSelectedTimeWithoutRangeChange()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = CreateSession(map, owner);
        var first = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var retainedId = new MapDatasetId("retained");
        var peerId = new MapDatasetId("peer");
        var times = new[] { first, first.AddHours(1) };
        Assert.True(owner.TryRegister(
            retainedId,
            new StubProcessor(retainedId.Value)
            {
                ProductSpec = "S-104",
                AvailableTimes = times,
            }));
        Assert.True(owner.TryRegister(
            peerId,
            new StubProcessor(peerId.Value)
            {
                ProductSpec = "S-104",
                AvailableTimes = times,
            }));
        session.SetDataset(Dataset(retainedId, productSpec: "S-104"));
        session.SetDataset(Dataset(peerId, productSpec: "S-104"));
        session.SetCurrentTime(first.AddHours(1));
        await session.RefreshTimeAsync(MapPresentationState.Default, TestContext.Current.CancellationToken);
        var retainedState = session.GetDataset(retainedId)!.Dataset;

        Assert.True(session.RemoveDataset(retainedId, preserveState: true));
        Assert.True(owner.TryRegister(
            retainedId,
            new StubProcessor(retainedId.Value)
            {
                ProductSpec = "S-104",
                AvailableTimes = times,
            }));
        session.SetDataset(retainedState);

        Assert.Equal(
            first.AddHours(1),
            session.GetDataset(retainedId)!.Dataset.CurrentTime);
        Assert.Equal(
            first.AddHours(1),
            session.GetTimeSnapshot().Current);
    }

    [Theory]
    [InlineData(90, false)] // 1.5 steps past the run end: hidden
    [InlineData(40, true)] // within one step: the last sample
    public async Task S111HidesBeyondOneStepOfItsRun(int minutesPastEnd, bool drawn)
    {
        var first = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
        var run = Hourly(first, 3); // 00:00–02:00Z
        using var timed = await TimedSessionAsync(
            ("run", "S-111", run),
            ("later", "S-111", Hourly(first.AddHours(6), 3)));
        var (session, ids) = (timed.Session, timed.Ids);

        session.SetCurrentTime(run[^1].AddMinutes(minutesPastEnd));
        await session.RefreshTimeAsync(MapPresentationState.Default, TestContext.Current.CancellationToken);

        AssertDrawn(session, ids[0], drawn ? run[^1] : null);
    }

    [Theory]
    [InlineData(5, true)] // within the 6-minute step: held
    [InlineData(7, false)] // beyond it: hidden
    public async Task S104DrawsTheSampleAtOrBeforeTheClockForOneStep(int minutesPastLast, bool drawn)
    {
        var first = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
        var levels = Enumerable.Range(0, 10).Select(i => first.AddMinutes(6 * i)).ToArray();
        using var timed = await TimedSessionAsync(
            ("levels", "S-104", levels),
            ("currents", "S-111", Hourly(first, 3)));
        var (session, ids) = (timed.Session, timed.Ids);

        session.SetCurrentTime(levels[^1].AddMinutes(minutesPastLast));
        await session.RefreshTimeAsync(MapPresentationState.Default, TestContext.Current.CancellationToken);

        AssertDrawn(session, ids[0], drawn ? levels[^1] : null);

        // At or before: 3 minutes after a sample still draws that sample, not the next.
        session.SetCurrentTime(levels[2].AddMinutes(4));
        await session.RefreshTimeAsync(MapPresentationState.Default, TestContext.Current.CancellationToken);
        AssertDrawn(session, ids[0], levels[2]);
    }

    [Fact]
    public async Task StaleS104NeverDrawsAtTodaysTime()
    {
        // Scenario 7: the NOAA S-104 Charleston pilot (December 2025) next to a current run.
        var pilot = Hourly(new DateTime(2025, 12, 17, 12, 0, 0, DateTimeKind.Utc), 48);
        var run = Hourly(new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc), 49);
        using var timed = await TimedSessionAsync(
            ("charleston", "S-104", pilot),
            ("cbofs", "S-111", run));
        var (session, ids) = (timed.Session, timed.Ids);

        session.SetCurrentTime(run[8]);
        await session.RefreshTimeAsync(MapPresentationState.Default, TestContext.Current.CancellationToken);

        AssertDrawn(session, ids[0], null);
        AssertDrawn(session, ids[1], run[8]);
    }

    [Fact]
    public async Task GapsInsideOneDatasetHideItAndSplitItsCoverage()
    {
        // One exchange set with two forecast windows six weeks apart.
        var first = new DateTime(2026, 1, 12, 0, 0, 0, DateTimeKind.Utc);
        var early = Hourly(first, 24);
        var late = Hourly(first.AddDays(42), 24);
        using var timed = await TimedSessionAsync(
            ("rotterdam", "S-111", [.. early, .. late]));
        var (session, ids) = (timed.Session, timed.Ids);

        var segments = session.GetTimeSnapshot().CoverageSegments;
        Assert.Equal(2, segments.Count);
        Assert.Equal(early[^1].AddHours(1), segments[0].End);
        Assert.Equal(late[0].AddHours(-1), segments[1].Start);

        session.SetCurrentTime(first.AddDays(21));
        await session.RefreshTimeAsync(MapPresentationState.Default, TestContext.Current.CancellationToken);
        AssertDrawn(session, ids[0], null);
    }

    [Theory]
    [InlineData(13, true)]
    [InlineData(15, false)]
    public async Task S411SnapshotIsValidForFourteenDays(int daysAfter, bool drawn)
    {
        var issued = new DateTime(2026, 9, 1, 12, 0, 0, DateTimeKind.Utc);
        using var timed = await TimedSessionAsync(
            ("ice", "S-411", [issued]),
            ("levels", "S-104", [issued, issued.AddDays(30)]));
        var (session, ids) = (timed.Session, timed.Ids);

        session.SetCurrentTime(issued.AddDays(daysAfter));
        await session.RefreshTimeAsync(MapPresentationState.Default, TestContext.Current.CancellationToken);

        AssertDrawn(session, ids[0], drawn ? issued : null);
    }

    private static DateTime[] Hourly(DateTime start, int count) =>
        Enumerable.Range(0, count).Select(h => start.AddHours(h)).ToArray();

    private static async Task<TimedSession> TimedSessionAsync(
        params (string Id, string ProductSpec, DateTime[] Times)[] datasets)
    {
        var timed = new TimedSession();
        var ids = new List<MapDatasetId>();
        foreach (var (name, productSpec, times) in datasets)
        {
            var id = new MapDatasetId(name);
            Assert.True(timed.Owner.TryRegister(
                id,
                new StubProcessor(name) { ProductSpec = productSpec, AvailableTimes = times }));
            timed.Session.SetDataset(Dataset(id, productSpec: productSpec));
            await timed.Session.RenderAsync(id, MapPresentationState.Default);
            ids.Add(id);
        }
        timed.Ids = [.. ids];
        return timed;
    }

    private static void AssertDrawn(MapsuiDatasetLayerSession session, MapDatasetId id, DateTime? sample)
    {
        var dataset = session.GetDataset(id)!;
        Assert.Equal(sample, dataset.Dataset.CurrentTime);
        if (sample is null)
            Assert.Empty(dataset.Layers);
        else
            Assert.NotEmpty(dataset.Layers);
    }

    private static MapsuiDatasetLayerSession CreateSession(
        Map map,
        DatasetProcessorOwner owner,
        IInteroperabilityAuthorityProvider? authorityProvider = null) =>
        new(
            new MapsuiLayerBands(map),
            owner,
            new MapsuiDatasetRenderer(new IdentityCrsTransformFactory()),
            authorityProvider ?? new InteroperabilityAuthorityProvider(
                new InteroperabilityAuthority()));

    private static MRect MercatorViewport(
        double west, double south, double east, double north)
    {
        var (minX, minY) = SphericalMercator.FromLonLat(west, south);
        var (maxX, maxY) = SphericalMercator.FromLonLat(east, north);
        return new MRect(minX, minY, maxX, maxY);
    }

    private static MapDataset Dataset(
        MapDatasetId id,
        bool isVisible = true,
        bool isActive = true,
        string productSpec = "S-101",
        IReadOnlyList<DateTime>? availableTimes = null,
        DateTime? currentTime = null) =>
        new(
            id,
            id.Value,
            new DatasetMetadata
            {
                Spec = new SpecRef(productSpec, new SpecVersion(1, 0, 0)),
            },
            isVisible,
            isActive,
            availableTimes: availableTimes,
            currentTime: currentTime);

    /// <summary>A session with time-aware stub datasets, disposed together.</summary>
    private sealed class TimedSession : IDisposable
    {
        private readonly Map _map = new();

        public TimedSession()
        {
            Session = CreateSession(_map, Owner);
        }

        public DatasetProcessorOwner Owner { get; } = new();

        public MapsuiDatasetLayerSession Session { get; }

        public MapDatasetId[] Ids { get; set; } = [];

        public void Dispose()
        {
            Session.Dispose();
            Owner.Dispose();
            _map.Dispose();
        }
    }

    private sealed class StaticProcessor : IDatasetProcessor
    {
        public SpecRef Spec => new("S-101", new SpecVersion(1, 0, 0));

        public FeatureInfo? GetFeatureInfo(string featureRef) => null;
    }

    private sealed class ThrowingAuthority : IInteroperabilityAuthority
    {
        private readonly InteroperabilityAuthority _inner = new();

        public bool Throw { get; set; }

        public S98DisplayPlane GetDefaultPlane(
            string productSpec,
            string? featureTypeOrLayerKind = null) =>
            _inner.GetDefaultPlane(productSpec, featureTypeOrLayerKind);

        public IReadOnlyList<SubLayerStackItem> Sort(
            IEnumerable<SubLayerStackItem> entries)
        {
            if (Throw)
                throw new InvalidOperationException("Projection failed.");
            return _inner.Sort(entries);
        }

        public IReadOnlyList<SubLayerStackItem> ApplyRules(
            IReadOnlyList<SubLayerStackItem> sortedStack,
            IReadOnlyList<LoadedDatasetInfo> loadedDatasets,
            MarinerSettings? mariner = null,
            IReadOnlyCollection<S98InteroperabilityRule>? rules = null) =>
            _inner.ApplyRules(sortedStack, loadedDatasets, mariner, rules);
    }

    /// <summary>Counts compositions: each one reads <see cref="Current"/> once.</summary>
    private sealed class CountingAuthorityProvider : IInteroperabilityAuthorityProvider
    {
        private readonly InteroperabilityAuthority _authority = new();
        private int _reads;

        public int Reads => Volatile.Read(ref _reads);

        public IInteroperabilityAuthority Current
        {
            get
            {
                Interlocked.Increment(ref _reads);
                return _authority;
            }
        }

        public event Action? CurrentChanged
        {
            add { }
            remove { }
        }
    }

    private sealed class AlternatingAuthorityProvider(
        IInteroperabilityAuthority first,
        IInteroperabilityAuthority subsequent) : IInteroperabilityAuthorityProvider
    {
        private int _readCount;

        public int ReadCount => Volatile.Read(ref _readCount);

        public IInteroperabilityAuthority Current =>
            Interlocked.Increment(ref _readCount) == 1 ? first : subsequent;

        public event Action? CurrentChanged
        {
            add { }
            remove { }
        }
    }
}
