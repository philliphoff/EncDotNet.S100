using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Depth;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Chart-wide water level adjustment's state (#1132 phase 3,
/// <c>docs/design/chart-wide-water-level-adjustment.md</c> §5–§7): what the
/// map is asked to draw, and what the indicator is told was drawn.
/// </summary>
public sealed class ChartWaterLevelAdjustmentServiceTests
{
    private const int Lat = 23;

    /// <summary>When the test water level starts: it is −0.5 m for a day from then.</summary>
    internal static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Nothing_is_requested_while_off()
    {
        var (service, settings, _, _) = Create();

        Assert.False(service.IsEnabled);
        Assert.Null(service.Requested(null));
        Assert.Null(service.Current);
        Assert.Equal(WaterLevelAdjustmentMode.Off, settings.WaterLevelAdjustment);
    }

    [Fact]
    public void Turning_it_on_requests_the_water_level_at_the_view_time()
    {
        var (service, settings, _, _) = Create();
        var requests = 0;
        service.RequestChanged += (_, map) => { Assert.Null(map); requests++; };

        settings.Set(WaterLevelAdjustmentMode.AtViewTime);

        Assert.Equal(1, requests);
        var requested = Assert.IsType<EncDotNet.S100.Datasets.Pipelines.Navigation.WaterLevelDepthAdjustment>(service.Requested(null));
        Assert.Equal(T0.AddHours(1), requested.Field.Basis.Start);
        Assert.Equal(-0.5, requested.At(0, 0, Lat)!.Value.HeightMeters, 6);

        // Not drawn yet: the indicator has nothing applied to report.
        Assert.Null(service.Current);
    }

    [Fact]
    public void Marking_a_request_applied_reports_its_time_and_never_goes_back()
    {
        var (service, settings, time, _) = Create();
        settings.Set(WaterLevelAdjustmentMode.AtViewTime);
        var first = service.Requested(null);
        Assert.True(service.IsUpdatingIn(null));

        time.MoveTo(T0.AddHours(2));
        var second = service.Requested(null);
        Assert.NotSame(first, second);

        // #1836: the first re-draw lands after the time moved on. It's what the
        // map shows, so it's reported, and the map is still updating.
        service.MarkApplied(null, first);
        Assert.Equal(T0.AddHours(1), service.Current!.AppliedTime);
        Assert.True(service.IsUpdatingIn(null));

        service.MarkApplied(null, second);
        Assert.Equal(T0.AddHours(2), service.Current!.AppliedTime);
        Assert.Single(service.Current.Footprint);
        Assert.False(service.IsUpdatingIn(null));

        // An older re-draw landing late doesn't move it back.
        service.MarkApplied(null, first);
        Assert.Equal(T0.AddHours(2), service.Current!.AppliedTime);
        Assert.False(service.IsUpdatingIn(null));
    }

    [Fact]
    public void A_request_changes_the_state_so_the_indicator_can_say_updating()
    {
        var (service, settings, time, _) = Create();
        settings.Set(WaterLevelAdjustmentMode.AtViewTime);
        service.MarkApplied(null, service.Requested(null));
        var raised = 0;
        service.Changed += (_, _) => raised++;

        time.MoveTo(T0.AddHours(2));

        Assert.Equal(1, raised);
        Assert.True(service.IsUpdatingIn(null));
        Assert.Equal(T0.AddHours(1), service.Current!.AppliedTime);

        settings.Set(WaterLevelAdjustmentMode.Off);
        Assert.False(service.IsUpdatingIn(null));
    }

    [Fact]
    public void Turning_it_off_clears_the_state_at_once_and_requests_charted_depths()
    {
        var (service, settings, _, _) = Create();
        settings.Set(WaterLevelAdjustmentMode.AtViewTime);
        service.MarkApplied(null, service.Requested(null));
        Assert.NotNull(service.Current);

        settings.Set(WaterLevelAdjustmentMode.Off);

        Assert.Null(service.Current);
        Assert.Null(service.Requested(null));
    }

    [Fact]
    public void The_override_and_the_catalog_change_the_request()
    {
        var (service, settings, _, catalog) = Create();
        settings.Set(WaterLevelAdjustmentMode.AtViewTime);
        var first = service.Requested(null)!;

        settings.SetUndeclared(true);
        var second = service.Requested(null)!;
        Assert.NotEqual(first.Key, second.Key);

        catalog.Change();
        Assert.NotEqual(second.Key, service.Requested(null)!.Key);

        catalog.Remove();
        Assert.Null(service.Requested(null));
    }

    [Fact]
    public void Each_map_requests_the_water_level_at_its_own_time_and_reports_what_it_drew()
    {
        var (service, settings, time, _) = Create();
        var one = new MapViewsTests.FakeMapView("map-1");
        var two = new MapViewsTests.FakeMapView("map-2");
        time.Views.Add(one);
        time.Views.Add(two);
        settings.Set(WaterLevelAdjustmentMode.AtViewTime);
        var changed = new List<MapViewId?>();
        service.RequestChanged += (_, map) => changed.Add(map);

        // Map 2 alone moves to 03:00; map 1 stays at 01:00.
        time.Times.SetLinked(false);
        time.Times.SetTime(two.Id, T0.AddHours(3));

        Assert.Equal([two.Id], changed);
        Assert.Equal(T0.AddHours(1), Basis(service.Requested(one.Id)));
        Assert.Equal(T0.AddHours(3), Basis(service.Requested(two.Id)));
        Assert.Equal(["map-1", "map-2"], service.Maps.Select(m => m.Value).Order().ToArray());

        // Each map reports its own applied time; DEPTHS reads the active one's.
        service.MarkApplied(one.Id, service.Requested(one.Id));
        service.MarkApplied(two.Id, service.Requested(two.Id));
        Assert.Equal(T0.AddHours(1), service.CurrentIn(one.Id)!.AppliedTime);
        Assert.Equal(T0.AddHours(3), service.CurrentIn(two.Id)!.AppliedTime);
        Assert.Equal(T0.AddHours(1), service.Current!.AppliedTime);

        var raised = 0;
        service.Changed += (_, _) => raised++;
        time.Views.Activate(two);
        Assert.Equal(1, raised);
        Assert.Equal(T0.AddHours(3), service.Current!.AppliedTime);

        // A request applied to the wrong map is ignored.
        time.Times.SetTime(one.Id, T0.AddHours(5));
        service.MarkApplied(one.Id, service.Requested(two.Id));
        Assert.Equal(T0.AddHours(1), service.CurrentIn(one.Id)!.AppliedTime);
    }

    [Fact]
    public void A_map_that_opens_starts_with_the_request_and_state_of_the_map_it_opens_from()
    {
        var (service, settings, time, _) = Create();
        var one = new MapViewsTests.FakeMapView("map-1");
        time.Views.Add(one);
        settings.Set(WaterLevelAdjustmentMode.AtViewTime);
        service.MarkApplied(one.Id, service.Requested(one.Id));
        var changed = new List<MapViewId?>();
        service.RequestChanged += (_, map) => changed.Add(map);

        var two = new MapViewsTests.FakeMapView("map-2");
        time.Views.Add(two);

        // Told before its session catches up, so it draws its own from the start.
        Assert.Equal([two.Id], changed);
        Assert.Same(service.Requested(one.Id), service.Requested(two.Id));
        Assert.Equal(service.CurrentIn(one.Id), service.CurrentIn(two.Id));

        time.Views.Remove(two);
        Assert.Equal([one.Id], service.Maps);
    }

    [Fact]
    public void Turning_it_off_clears_every_map_and_the_catalog_rebuilds_every_map()
    {
        var (service, settings, time, catalog) = Create();
        var one = new MapViewsTests.FakeMapView("map-1");
        var two = new MapViewsTests.FakeMapView("map-2");
        time.Views.Add(one);
        time.Views.Add(two);
        settings.Set(WaterLevelAdjustmentMode.AtViewTime);
        service.MarkApplied(one.Id, service.Requested(one.Id));
        service.MarkApplied(two.Id, service.Requested(two.Id));
        var changed = new List<MapViewId?>();
        service.RequestChanged += (_, map) => changed.Add(map);

        catalog.Change();
        Assert.Equal(2, changed.Count);
        Assert.Contains(one.Id, changed);
        Assert.Contains(two.Id, changed);

        settings.Set(WaterLevelAdjustmentMode.Off);
        Assert.Null(service.CurrentIn(one.Id));
        Assert.Null(service.CurrentIn(two.Id));
        Assert.Null(service.Requested(two.Id));
    }

    [Fact]
    public async Task Each_pane_draws_the_adjusted_area_edge_from_its_own_applied_adjustment()
    {
        // D27: the edge is drawn per pane, once that pane's depths are adjusted.
        var (service, settings, time, _) = Create();
        var one = new MapViewsTests.FakeMapView("map-1");
        var two = new MapViewsTests.FakeMapView("map-2");
        time.Views.Add(one);
        time.Views.Add(two);
        settings.Set(WaterLevelAdjustmentMode.AtViewTime);
        var firstLayers = new Layers();
        var secondLayers = new Layers();
        using var firstEdge = new AdjustedAreaBoundaryController(firstLayers, service, one.Id, action => action(), () => null);
        using var secondEdge = new AdjustedAreaBoundaryController(secondLayers, service, two.Id, action => action(), () => null);

        // Only map 1 has drawn its adjusted depths.
        service.MarkApplied(one.Id, service.Requested(one.Id));

        await firstLayers.WaitForFeaturesAsync();
        Assert.Empty(secondLayers.Features());

        service.MarkApplied(two.Id, service.Requested(two.Id));
        await secondLayers.WaitForFeaturesAsync();
    }

    private sealed class Layers : EncDotNet.S100.Viewer.Services.IMapLayerCollection
    {
        private readonly List<Mapsui.Layers.ILayer> _overlays = [];

        public IEnumerable<Mapsui.IFeature> Features() =>
            _overlays.OfType<Mapsui.Layers.MemoryLayer>().SelectMany(layer => layer.Features);

        // The edge's lines are built off the UI thread (Task.Run in Rebuild).
        public async Task WaitForFeaturesAsync()
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!Features().Any())
            {
                Assert.True(DateTime.UtcNow < deadline, "The adjusted-area edge was never drawn.");
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
        }

        public void SetBasemapLayer(Mapsui.Layers.ILayer? layer)
        {
        }

        public void AddOverlayLayer(Mapsui.Layers.ILayer layer) => _overlays.Add(layer);

        public void RemoveOverlayLayer(Mapsui.Layers.ILayer layer) => _overlays.Remove(layer);

        public void AddRouteLayer(Mapsui.Layers.ILayer layer)
        {
        }

        public void RemoveRouteLayer(Mapsui.Layers.ILayer layer)
        {
        }

        public void AddToolLayer(Mapsui.Layers.ILayer layer)
        {
        }

        public void RemoveToolLayer(Mapsui.Layers.ILayer layer)
        {
        }
    }

    private static DateTime? Basis(EncDotNet.S100.Datasets.Pipelines.IDepthAdjustment? adjustment) =>
        Assert.IsType<EncDotNet.S100.Datasets.Pipelines.Navigation.WaterLevelDepthAdjustment>(adjustment).Field.Basis.Start;

    [Fact]
    public void Boundary_rings_merge_overlapping_footprints()
    {
        CoverageArea Square(double west, double east) => new()
        {
            ExteriorRing = [new(0, west), new(0, east), new(1, east), new(1, west), new(0, west)],
        };

        var (edges, seams) = AdjustedAreaBoundaryController.Lines([Square(0, 2), Square(1, 3), Square(10, 11)], [], mask: null);

        Assert.Equal(2, edges.Count);
        Assert.Empty(seams);
    }

    [Fact]
    public void The_seam_marks_where_S104_hands_over_to_predictions()
    {
        CoverageArea Square(double west, double east) => new()
        {
            ExteriorRing = [new(0, west), new(0, east), new(1, east), new(1, west), new(0, west)],
        };

        var s104 = Square(0, 2);
        var predicted = Square(1, 3);
        var (edges, seams) = AdjustedAreaBoundaryController.Lines([s104, predicted], [predicted], mask: null);

        Assert.NotEmpty(edges);
        // S-104's east edge, at 2°E, inside the predicted square.
        var seam = Assert.Single(seams);
        var (x, _) = Mapsui.Projections.SphericalMercator.FromLonLat(2, 0.5);
        Assert.All(seam, c => Assert.Equal(x, c.X, 1e-3));
    }

    [Fact]
    public void The_edge_is_clipped_to_charted_water_and_left_alone_where_nothing_is_charted()
    {
        CoverageArea Square(double west, double east) => new()
        {
            ExteriorRing = [new(0, west), new(0, east), new(1, east), new(1, west), new(0, west)],
        };

        // Land west of 0.5°E; uncharted elsewhere.
        var mask = new HalfLand();
        var (clipped, _) = AdjustedAreaBoundaryController.Lines([Square(0, 1)], [], mask);
        var (unclipped, _) = AdjustedAreaBoundaryController.Lines([Square(0, 1)], [], mask: null);

        var (landX, _) = Mapsui.Projections.SphericalMercator.FromLonLat(0.45, 0.5);
        Assert.All(clipped.SelectMany(l => l), c => Assert.True(c.X > landX));
        Assert.Contains(unclipped.SelectMany(l => l), c => c.X < landX);
    }

    private sealed class HalfLand : IWaterMask
    {
        public WaterMaskClass Classify(GeoPosition position) =>
            position.Longitude < 0.5 ? WaterMaskClass.Land : WaterMaskClass.Uncharted;
    }

    private static (ChartWaterLevelAdjustmentService, Settings, TestTime, Catalog) Create()
    {
        var settings = new Settings();
        var time = TestTime.PinnedAt(T0.AddHours(1));
        var catalog = new Catalog();
        return (new ChartWaterLevelAdjustmentService(settings, time.Times, catalog), settings, time, catalog);
    }

    /// <summary>The mariner's setting, set by the test.</summary>
    internal sealed class Settings : IWaterLevelAdjustmentSettings
    {
        public WaterLevelAdjustmentMode WaterLevelAdjustment { get; private set; }

        public bool WaterLevelApplyUndeclaredDatum { get; private set; }

        public bool UseTidePredictions { get; set; }

        public event Action? WaterLevelAdjustmentChanged;

        public void Set(WaterLevelAdjustmentMode mode)
        {
            WaterLevelAdjustment = mode;
            WaterLevelAdjustmentChanged?.Invoke();
        }

        public void SetUndeclared(bool value)
        {
            WaterLevelApplyUndeclaredDatum = value;
            WaterLevelAdjustmentChanged?.Invoke();
        }
    }

    /// <summary>One S-104 grid over (−1…1, −1…1) at −0.5 m.</summary>
    internal sealed class Catalog : IWaterLevelCatalog
    {
        private int _generation;

        public IWaterLevelSource? WaterLevel { get; private set; } = new Water();

        public string Key => _generation.ToString(System.Globalization.CultureInfo.InvariantCulture);

        public event EventHandler? Changed;

        public void Change()
        {
            _generation++;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Remove()
        {
            WaterLevel = null;
            Change();
        }
    }

    private sealed class Water : IWaterLevelSource
    {
        private static readonly WaterLevelSourceInfo Info = new("104TEST", WaterLevelSourceKind.Grid, Lat);

        public IReadOnlyList<WaterLevelSourceInfo> Datasets { get; } = [Info];

        public IReadOnlyList<CoverageArea> Footprint { get; } =
        [
            new CoverageArea { ExteriorRing = [new(-1, -1), new(-1, 1), new(1, 1), new(1, -1), new(-1, -1)] },
        ];

        public IReadOnlyList<IWaterLevelSeries> Locate(GeoPosition position) => [new Series()];

        private sealed class Series : IWaterLevelSeries
        {
            public WaterLevelSourceInfo Source => Info;

            public DateTime Start => T0;

            public DateTime End => T0.AddDays(1);

            public WaterLevelReading? ValueAt(DateTime utc) => new WaterLevelReading(-0.5, utc);

            public IReadOnlyList<DateTime> StepsWithin(DateTime start, DateTime end) => [];
        }
    }
}
