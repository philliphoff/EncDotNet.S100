using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.Tests;

public class ViewerPresentationCoordinatorTests
{
    [Fact]
    public void ViewerChanges_ApplyExplicitPresentationSnapshots()
    {
        var settings = new ViewerSettings
        {
            SettingsFilePath = Path.Combine(
                Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json"),
        };
        var settingsViewModel = new ViewerSettingsService(settings);
        var ecdis = new EcdisDisplayState();
        var mariner = new StubMarinerSettingsProvider();
        var projection = new MapPresentationStateProjection(
            settingsViewModel, ecdis, mariner, TimeProvider.System, new FakeAmlClbPresence());
        var controller = new RecordingPresentationController();
        using var coordinator = new ViewerPresentationCoordinator(
            settingsViewModel, ecdis, mariner, projection, controller, new FakeRequests(), new FakeAmlClbPresence());

        settingsViewModel.SelectedPalette = PaletteType.Night;
        settingsViewModel.SymbolScale = 1.25;
        ecdis.SetDisplayMode("S-411", "Navigational");
        mariner.Set(MarinerSettings.Default with { FourShades = false });

        Assert.Equal(4, controller.Presentations.Count);
        var final = controller.Presentations[^1];
        Assert.Equal(PaletteType.Night, final.Palette);
        Assert.Equal(1.25, final.SymbolScale);
        Assert.Equal("Navigational", final.EcdisDisplay.ActiveDisplayModes["S-411"]);
        Assert.False(final.Mariner.FourShades);
    }

    [Fact]
    public void Dispose_StopsPresentationApplications()
    {
        var settings = new ViewerSettings
        {
            SettingsFilePath = Path.Combine(
                Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json"),
        };
        var settingsViewModel = new ViewerSettingsService(settings);
        var ecdis = new EcdisDisplayState();
        var mariner = new StubMarinerSettingsProvider();
        var projection = new MapPresentationStateProjection(
            settingsViewModel, ecdis, mariner, TimeProvider.System, new FakeAmlClbPresence());
        var controller = new RecordingPresentationController();
        var coordinator = new ViewerPresentationCoordinator(
            settingsViewModel, ecdis, mariner, projection, controller, new FakeRequests(), new FakeAmlClbPresence());

        coordinator.Dispose();
        settingsViewModel.SelectedPalette = PaletteType.Dusk;

        Assert.Empty(controller.Presentations);
    }

    [Fact]
    public void A_requested_depth_adjustment_redraws_the_depths_and_is_marked_applied()
    {
        var settings = new ViewerSettings
        {
            SettingsFilePath = Path.Combine(
                Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json"),
        };
        var settingsViewModel = new ViewerSettingsService(settings);
        var ecdis = new EcdisDisplayState();
        var mariner = new StubMarinerSettingsProvider();
        var projection = new MapPresentationStateProjection(settingsViewModel, ecdis, mariner, TimeProvider.System, new FakeAmlClbPresence());
        var controller = new RecordingPresentationController();
        var requests = new FakeRequests();
        using var coordinator = new ViewerPresentationCoordinator(
            settingsViewModel, ecdis, mariner, projection, controller, requests, new FakeAmlClbPresence());

        var adjustment = new FakeDepthAdjustment();
        requests.Request(null, adjustment);

        var drawn = Assert.Single(controller.DepthAdjustments);
        Assert.Null(drawn.Map);
        Assert.Same(adjustment, drawn.Presentation.DepthAdjustment);
        Assert.Empty(controller.Presentations);
        Assert.Same(adjustment, requests.Applied[default]);

        // A full presentation change leaves the adjustment to the maps' own
        // (the controller keeps it) and marks the request applied again.
        requests.Applied.Clear();
        settingsViewModel.SelectedPalette = PaletteType.Dusk;
        Assert.Null(Assert.Single(controller.Presentations).DepthAdjustment);
        Assert.Same(adjustment, requests.Applied[default]);
    }

    [Fact]
    public void Each_map_draws_and_marks_its_own_requested_depth_adjustment()
    {
        var settings = new ViewerSettings
        {
            SettingsFilePath = Path.Combine(
                Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json"),
        };
        var settingsViewModel = new ViewerSettingsService(settings);
        var ecdis = new EcdisDisplayState();
        var mariner = new StubMarinerSettingsProvider();
        var clb = new FakeAmlClbPresence();
        var projection = new MapPresentationStateProjection(settingsViewModel, ecdis, mariner, TimeProvider.System, clb);
        var controller = new RecordingPresentationController();
        var requests = new FakeRequests();
        var a = new MapViewId("a");
        var b = new MapViewId("b");
        requests.Open(a, b);
        using var coordinator = new ViewerPresentationCoordinator(
            settingsViewModel, ecdis, mariner, projection, controller, requests, clb);

        var low = new FakeDepthAdjustment();
        var high = new FakeDepthAdjustment();
        requests.Request(a, low);
        requests.Request(b, high);

        // Each request re-draws only its own map's depths.
        Assert.Collection(
            controller.DepthAdjustments,
            first => { Assert.Equal(a, first.Map); Assert.Same(low, first.Presentation.DepthAdjustment); },
            second => { Assert.Equal(b, second.Map); Assert.Same(high, second.Presentation.DepthAdjustment); });
        Assert.Same(low, requests.Applied[a]);
        Assert.Same(high, requests.Applied[b]);

        // The safety contour halo re-draws every map's depths, each with its own water level.
        controller.DepthAdjustments.Clear();
        clb.Set(true);
        Assert.Equal(2, controller.DepthAdjustments.Count);
        Assert.Contains(controller.DepthAdjustments, d => d.Map == a && ReferenceEquals(d.Presentation.DepthAdjustment, low));
        Assert.Contains(controller.DepthAdjustments, d => d.Map == b && ReferenceEquals(d.Presentation.DepthAdjustment, high));
    }

    [Fact]
    public void A_map_redraws_one_water_level_at_a_time_and_then_its_latest_request()
    {
        // #1836: a re-draw takes seconds, and the map's time moves meanwhile.
        // Cancelling it for each new time meant none landed.
        var settings = new ViewerSettings
        {
            SettingsFilePath = Path.Combine(
                Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json"),
        };
        var settingsViewModel = new ViewerSettingsService(settings);
        var ecdis = new EcdisDisplayState();
        var mariner = new StubMarinerSettingsProvider();
        var clb = new FakeAmlClbPresence();
        var projection = new MapPresentationStateProjection(settingsViewModel, ecdis, mariner, TimeProvider.System, clb);
        var controller = new RecordingPresentationController { HoldDepthAdjustments = true };
        var requests = new FakeRequests();
        var a = new MapViewId("a");
        var b = new MapViewId("b");
        requests.Open(a, b);
        using var coordinator = new ViewerPresentationCoordinator(
            settingsViewModel, ecdis, mariner, projection, controller, requests, clb);

        var first = new FakeDepthAdjustment();
        var second = new FakeDepthAdjustment();
        var third = new FakeDepthAdjustment();
        var other = new FakeDepthAdjustment();
        requests.Request(a, first);
        requests.Request(a, second);
        requests.Request(a, third);
        requests.Request(b, other);

        // Map a draws its first request; the two after it wait. Map b isn't held up.
        Assert.Collection(
            controller.DepthAdjustments,
            d => { Assert.Equal(a, d.Map); Assert.Same(first, d.Presentation.DepthAdjustment); },
            d => { Assert.Equal(b, d.Map); Assert.Same(other, d.Presentation.DepthAdjustment); });

        // It lands and is applied, then only the latest request is drawn.
        controller.Complete(0);
        Assert.Same(first, requests.Applied[a]);
        Assert.Equal(3, controller.DepthAdjustments.Count);
        Assert.Equal(a, controller.DepthAdjustments[2].Map);
        Assert.Same(third, controller.DepthAdjustments[2].Presentation.DepthAdjustment);

        controller.Complete(2);
        Assert.Same(third, requests.Applied[a]);
        Assert.Equal(3, controller.DepthAdjustments.Count);

        controller.Complete(1);
        Assert.Same(other, requests.Applied[b]);
    }

    [Fact]
    public void Drawing_AML_CLB_gives_the_safety_contour_a_halo_on_the_depth_layers_only()
    {
        var settings = new ViewerSettings
        {
            SettingsFilePath = Path.Combine(
                Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json"),
        };
        var settingsViewModel = new ViewerSettingsService(settings);
        var ecdis = new EcdisDisplayState();
        var mariner = new StubMarinerSettingsProvider();
        var clb = new FakeAmlClbPresence();
        var projection = new MapPresentationStateProjection(settingsViewModel, ecdis, mariner, TimeProvider.System, clb);
        var controller = new RecordingPresentationController();
        using var coordinator = new ViewerPresentationCoordinator(
            settingsViewModel, ecdis, mariner, projection, controller, new FakeRequests(), clb);

        clb.Set(true);

        // Like a water level, the halo re-draws only the depth layers.
        Assert.True(Assert.Single(controller.DepthAdjustments).Presentation.SafetyContourHalo);
        Assert.Empty(controller.Presentations);

        // Every later presentation keeps it while CLB is drawn, and drops it after.
        settingsViewModel.SelectedPalette = PaletteType.Dusk;
        Assert.True(Assert.Single(controller.Presentations).SafetyContourHalo);
        clb.Set(false);
        Assert.False(controller.DepthAdjustments[^1].Presentation.SafetyContourHalo);
    }

    private sealed class FakeDepthAdjustment : IDepthAdjustment
    {
        public string Key => "fake";

        public IReadOnlyList<EncDotNet.S100.DataModel.CoverageArea> Footprint => [];

        public DepthAdjustmentSample? At(double latitude, double longitude, int? depthDatum) => new(1.0);

        public bool Accepts(int? depthDatum) => true;

        public DepthAdjustmentSample? ClearanceWaterLevelAt(double latitude, double longitude, int? soundingDatum) => null;
    }

    private sealed class FakeRequests : EncDotNet.S100.Viewer.Services.Depth.IDepthAdjustmentRequests
    {
        private readonly Dictionary<MapViewId, IDepthAdjustment?> _requested = [];
        private IDepthAdjustment? _detached;

        public IReadOnlyList<MapViewId> Maps => [.. _requested.Keys];

        // What each map marked applied; default(MapViewId) for "the map".
        public Dictionary<MapViewId, IDepthAdjustment?> Applied { get; } = [];

        public event EventHandler<MapViewId?>? RequestChanged;

        public void Open(params MapViewId[] maps)
        {
            foreach (var map in maps)
                _requested[map] = null;
        }

        public IDepthAdjustment? Requested(MapViewId? map) =>
            map is { } id ? _requested[id] : _detached;

        public void Request(MapViewId? map, IDepthAdjustment adjustment)
        {
            if (map is { } id)
                _requested[id] = adjustment;
            else
                _detached = adjustment;
            RequestChanged?.Invoke(this, map);
        }

        public void MarkApplied(MapViewId? map, IDepthAdjustment? adjustment) =>
            Applied[map ?? default] = adjustment;
    }

    private sealed class RecordingPresentationController : IMapDepthAdjustmentController
    {
        public List<MapPresentationState> Presentations { get; } = [];

        public List<(MapViewId? Map, MapPresentationState Presentation)> DepthAdjustments { get; } = [];

        // When set, each depth re-draw waits for Complete(index).
        public bool HoldDepthAdjustments { get; init; }

        private readonly List<TaskCompletionSource<bool>> _held = [];

        public Task<bool> SetDepthAdjustmentAsync(
            MapViewId? map,
            MapPresentationState presentation,
            CancellationToken cancellationToken = default)
        {
            DepthAdjustments.Add((map, presentation));
            if (!HoldDepthAdjustments)
                return Task.FromResult(true);
            var held = new TaskCompletionSource<bool>();
            _held.Add(held);
            return held.Task;
        }

        // Continuations run inline, so the coordinator has moved on when this returns.
        public void Complete(int index) => _held[index].SetResult(true);

        public Task SetPresentationAsync(
            MapPresentationState presentation,
            CancellationToken cancellationToken = default)
        {
            Presentations.Add(presentation);
            return Task.CompletedTask;
        }
    }

    internal sealed class StubMarinerSettingsProvider : IMarinerSettingsProvider
    {
        public MarinerSettings Current { get; private set; } = MarinerSettings.Default;

        public event Action<MarinerSettings>? Changed;

        public void Set(MarinerSettings settings)
        {
            Current = settings;
            Changed?.Invoke(settings);
        }
    }
}
