using System.Collections.Concurrent;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.LazyLoading;
using EncDotNet.S100.Viewer.Services.Legends;
using EncDotNet.S100.Viewer.Services.Sources;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Unit and integration tests for <see cref="ViewportDebouncer{T}"/>,
/// <see cref="DebouncedMapViewportNotifier"/>, <see cref="DebouncedMapViewportSet"/>,
/// and their integration with settled viewport consumers.
/// </summary>
public sealed class DebouncedMapViewportTests
{
    private static MapViewportSnapshot Snapshot(double lonOffset, double resolution = 5.0) => new()
    {
        MinLatitude = 47.0,
        MaxLatitude = 48.0,
        MinLongitude = -123.0 + lonOffset,
        MaxLongitude = -122.0 + lonOffset,
        MercatorResolution = resolution,
    };

    private static DatasetEntry Cell(string name, double south, double west, double north, double east) => new(
        filePath: name + ".000",
        productSpec: "S-57",
        source: null,
        relativePath: name + ".000",
        displayName: name,
        geographicBounds: new BoundingBox
        {
            WestBoundLongitude = west,
            EastBoundLongitude = east,
            SouthBoundLatitude = south,
            NorthBoundLatitude = north,
        });

    private sealed class FakeNotifier : IMapViewportNotifier
    {
        public MapViewportSnapshot? Current { get; private set; }

        public event EventHandler<MapViewportSnapshot>? ViewportChanged;

        public void Publish(MapViewportSnapshot snapshot)
        {
            Current = snapshot;
            ViewportChanged?.Invoke(this, snapshot);
        }
    }

    private sealed class FakeHostedProcessor : IHostedDatasetProcessor
    {
        public SpecRef Spec => SpecRef.Parse("S-101");

        public bool IsActive { get; set; }

        public List<GeographicBounds?> Areas { get; } = [];

        public void Start()
        {
        }

        public void UpdateArea(GeographicBounds? area) => Areas.Add(area);

        public FeatureInfo? GetFeatureInfo(string featureRef) => null;

        public IEnumerable<FeatureSummary> EnumerateFeatures() => [];

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // ── ViewportDebouncer<T> ─────────────────────────────────────────────

    [Fact]
    public void Debouncer_coalesces_burst_and_resets_quiet_window()
    {
        var clock = new FakeTimeProvider();
        var delivered = new List<int>();
        using var debouncer = new ViewportDebouncer<int>(
            TimeSpan.FromMilliseconds(200),
            clock,
            delivered.Add);

        debouncer.Submit(1);
        Assert.True(debouncer.IsPending);
        clock.Advance(TimeSpan.FromMilliseconds(150));
        Assert.Empty(delivered);

        // Another submit resets the 200 ms window.
        debouncer.Submit(2);
        clock.Advance(TimeSpan.FromMilliseconds(150));
        Assert.Empty(delivered);
        Assert.True(debouncer.IsPending);

        debouncer.Submit(3);
        clock.Advance(TimeSpan.FromMilliseconds(199));
        Assert.Empty(delivered);

        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal([3], delivered);
        Assert.False(debouncer.IsPending);
    }

    [Fact]
    public void Debouncer_reports_IsPending_during_delivery_and_clears_after()
    {
        var clock = new FakeTimeProvider();
        bool? pendingInsideCallback = null;
        ViewportDebouncer<int>? debouncer = null;
        debouncer = new ViewportDebouncer<int>(
            TimeSpan.FromMilliseconds(200),
            clock,
            _ => pendingInsideCallback = debouncer!.IsPending);

        using (debouncer)
        {
            debouncer.Submit(42);
            clock.Advance(TimeSpan.FromMilliseconds(200));
            Assert.True(pendingInsideCallback);
            Assert.False(debouncer.IsPending);
        }
    }

    [Fact]
    public void Debouncer_EmitImmediately_delivers_synchronously_and_cancels_pending_timer()
    {
        var clock = new FakeTimeProvider();
        var delivered = new List<int>();
        using var debouncer = new ViewportDebouncer<int>(
            TimeSpan.FromMilliseconds(200),
            clock,
            delivered.Add);

        debouncer.Submit(1);
        Assert.True(debouncer.IsPending);

        debouncer.EmitImmediately(2);
        Assert.Equal([2], delivered);
        Assert.False(debouncer.IsPending);

        // Advancing past the original timer must not fire the superseded value.
        clock.Advance(TimeSpan.FromMilliseconds(500));
        Assert.Equal([2], delivered);
    }

    [Fact]
    public void Debouncer_zero_delay_delivers_synchronously()
    {
        var clock = new FakeTimeProvider();
        var delivered = new List<int>();
        using var debouncer = new ViewportDebouncer<int>(
            TimeSpan.Zero,
            clock,
            delivered.Add);

        debouncer.Submit(1);
        debouncer.Submit(2);

        Assert.Equal([1, 2], delivered);
        Assert.False(debouncer.IsPending);
    }

    [Fact]
    public void Debouncer_Dispose_suppresses_pending_and_future_callbacks()
    {
        var clock = new FakeTimeProvider();
        var delivered = new List<int>();
        var debouncer = new ViewportDebouncer<int>(
            TimeSpan.FromMilliseconds(200),
            clock,
            delivered.Add);

        debouncer.Submit(1);
        debouncer.Dispose();

        clock.Advance(TimeSpan.FromSeconds(1));
        debouncer.Submit(2);
        debouncer.EmitImmediately(3);

        Assert.Empty(delivered);
        Assert.False(debouncer.IsPending);
    }

    // ── DebouncedMapViewportNotifier ─────────────────────────────────────

    [Fact]
    public void SettledNotifier_emits_initial_snapshot_immediately_then_debounces_moves()
    {
        var clock = new FakeTimeProvider();
        var live = new FakeNotifier();
        using var settled = new DebouncedMapViewportNotifier(live, clock);

        var received = new List<MapViewportSnapshot>();
        settled.ViewportChanged += (_, s) => received.Add(s);

        // First non-null snapshot emits immediately so startup consumers don't wait.
        var initial = Snapshot(0);
        live.Publish(initial);
        Assert.Single(received);
        Assert.Same(initial, received[0]);
        Assert.False(settled.HasPending);

        // Rapid pan burst coalesces into one trailing settled event after 200 ms.
        var mid = Snapshot(0.5);
        var final = Snapshot(1.0);
        live.Publish(mid);
        Assert.Same(mid, settled.Current);
        Assert.True(settled.HasPending);

        clock.Advance(TimeSpan.FromMilliseconds(100));
        live.Publish(final);
        Assert.Same(final, settled.Current);
        Assert.Single(received);

        clock.Advance(TimeSpan.FromMilliseconds(199));
        Assert.Single(received);
        Assert.True(settled.HasPending);

        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, received.Count);
        Assert.Same(final, received[1]);
        Assert.False(settled.HasPending);
    }

    [Fact]
    public void SettledNotifier_when_inner_already_has_snapshot_debounces_first_move()
    {
        var clock = new FakeTimeProvider();
        var live = new FakeNotifier();
        live.Publish(Snapshot(0));

        using var settled = new DebouncedMapViewportNotifier(live, clock);
        var received = new List<MapViewportSnapshot>();
        settled.ViewportChanged += (_, s) => received.Add(s);

        var moved = Snapshot(1.0);
        live.Publish(moved);
        Assert.Empty(received);
        Assert.True(settled.HasPending);

        clock.Advance(DebouncedMapViewportNotifier.DefaultDelay);
        Assert.Single(received);
        Assert.Same(moved, received[0]);
    }

    [Fact]
    public void SettledNotifier_Dispose_unsubscribes_and_cancels_pending()
    {
        var clock = new FakeTimeProvider();
        var live = new FakeNotifier();
        live.Publish(Snapshot(0));

        var settled = new DebouncedMapViewportNotifier(live, clock);
        var count = 0;
        settled.ViewportChanged += (_, _) => count++;

        live.Publish(Snapshot(1.0));
        settled.Dispose();

        clock.Advance(TimeSpan.FromSeconds(1));
        live.Publish(Snapshot(2.0));
        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(0, count);
    }

    // ── DebouncedMapViewportSet ──────────────────────────────────────────

    [Fact]
    public void SettledViewportSet_emits_first_non_empty_immediately_then_debounces()
    {
        var clock = new FakeTimeProvider();
        var live = new FakeViewportSet();
        using var settled = new DebouncedMapViewportSet(live, clock);

        var received = new List<IReadOnlyList<MapViewViewport>>();
        settled.ViewportsChanged += (_, v) => received.Add(v);

        live.Publish(Snapshot(0));
        Assert.Single(received);
        Assert.False(settled.HasPending);

        live.Publish(Snapshot(0.5));
        live.Publish(Snapshot(1.0));
        Assert.Single(received);
        Assert.True(settled.HasPending);
        Assert.Equal(-122.0, settled.Current[0].Snapshot.MinLongitude);

        clock.Advance(TimeSpan.FromMilliseconds(199));
        Assert.Single(received);

        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, received.Count);
        Assert.Equal(-122.0, received[1][0].Snapshot.MinLongitude);
        Assert.False(settled.HasPending);
    }

    // ── Consumer integration ─────────────────────────────────────────────

    [Fact]
    public void LazyLoadCoordinator_reports_EvaluationPending_during_settled_set_debounce()
    {
        var clock = new FakeTimeProvider();
        var live = new FakeViewportSet { View = Snapshot(0) };
        using var settled = new DebouncedMapViewportSet(live, clock);

        var loaded = new ConcurrentBag<DatasetEntry>();
        using var coordinator = new ExchangeSetLazyLoadCoordinator(
            settled,
            (entry, _) => { loaded.Add(entry); return Task.CompletedTask; },
            _ => { },
            options: null,
            marshal: null,
            hasVisibleTileWork: null,
            unloadMany: null,
            planners: null);

        var farCell = Cell("US5WA99M", 47.0, -118.0, 48.0, -117.0);
        coordinator.Register([farCell]);
        Assert.Empty(loaded);

        // Pan onto the cell: settled set holds the event for 200 ms, and
        // GetVisibleWork().EvaluationPending stays true throughout the window.
        live.Publish(Snapshot(5.0));
        Assert.True(settled.HasPending);
        Assert.True(coordinator.GetVisibleWork().EvaluationPending);
        Assert.Empty(loaded);

        clock.Advance(TimeSpan.FromMilliseconds(199));
        Assert.True(coordinator.GetVisibleWork().EvaluationPending);
        Assert.Empty(loaded);

        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.False(settled.HasPending);
        Assert.Contains(farCell, loaded);
    }

    [Fact]
    public void HostedSourceActivator_with_settled_viewport_set_applies_without_double_debounce()
    {
        var clock = new FakeTimeProvider();
        var live = new FakeViewportSet { View = Snapshot(0) };
        using var settled = new DebouncedMapViewportSet(live, clock);

        var processor = new FakeHostedProcessor();
        using var activator = new HostedSourceActivator(
            processor,
            SourceActivation.Always,
            settled,
            isShownIn: _ => true,
            debounce: null,
            timeProvider: clock);

        // Initial area applied at construction.
        Assert.Single(processor.Areas);

        // Rapid pan burst -> single settled update at exactly 200 ms (no second 200 ms wait).
        live.Publish(Snapshot(1.0));
        live.Publish(Snapshot(2.0));
        Assert.Single(processor.Areas);

        clock.Advance(DebouncedMapViewportSet.DefaultDelay);
        Assert.Equal(2, processor.Areas.Count);
        Assert.Equal(-121.0, processor.Areas[1]!.Value.MinLongitude, 4);
    }

    [Fact]
    public void LegendFindService_skips_dispatcher_post_when_panning_without_active_rings()
    {
        var fixture = new LegendServiceTests.Fixture();
        fixture.Viewport.Publish(47.0, -123.0, 48.0, -122.0);
        using var legend = fixture.Create();

        var postCount = 0;
        using var find = new LegendFindService(
            legend,
            fixture.Viewport,
            fixture.Clock,
            action =>
            {
                postCount++;
                action();
            });

        // Rapid pan frames while no legend row is hovered / ringed should not post to UI thread.
        for (var i = 1; i <= 50; i++)
            fixture.Viewport.Publish(47.0, -123.0 + i * 0.01, 48.0, -122.0 + i * 0.01);

        Assert.Equal(0, postCount);
    }
}
