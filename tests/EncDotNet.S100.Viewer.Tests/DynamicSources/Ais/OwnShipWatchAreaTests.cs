using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Sources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.Ais;

/// <summary>The AIS layer asks for the water around own ship wherever the maps are.</summary>
public sealed class OwnShipWatchAreaTests : IDisposable
{
    private static readonly MapViewportSnapshot Boston =
        new() { MinLatitude = 42.0, MinLongitude = -71.0, MaxLatitude = 42.5, MaxLongitude = -70.5 };

    private static readonly MapViewportSnapshot Ocean =
        new() { MinLatitude = 0, MinLongitude = -80, MaxLatitude = 60, MaxLongitude = 0 };

    private readonly FakeProcessor _processor = new();
    private readonly FakeOwnShip _ownShip = new();
    private readonly FakeViewportSet _views = new() { View = Boston };
    private readonly VesselTrafficState _traffic = TestSettings.Traffic();
    private readonly OwnShipWatchAreaExtension _extension;
    private readonly IDisposable _watch;
    private readonly HostedSourceActivator _activator;
    private bool _shown = true;
    private bool _ownShipOn = true;
    private bool _hasRoute;

    public OwnShipWatchAreaTests()
    {
        _extension = new OwnShipWatchAreaExtension(_ownShip, () => _ownShipOn, _traffic, () => _hasRoute);
        _watch = _extension.Attach(DatasetEntry.ForSource(S100Sources.NdbcObservations), _processor);
        _activator = new HostedSourceActivator(
            _processor,
            SourceActivation.BelowViewportSpan(5),
            _views,
            _ => _shown,
            debounce: TimeSpan.Zero,
            watches: [(ISourceWatchArea)_watch]);
    }

    public void Dispose()
    {
        _activator.Dispose();
        _watch.Dispose();
    }

    [Fact]
    public void Without_a_fix_only_the_view_is_asked_for()
    {
        Assert.Equal([HostedSourceActivator.ToBounds(Boston)], _processor.Areas);
        Assert.Equal(SourceRunState.Running, _activator.State);
    }

    [Fact]
    public void A_distant_own_ship_and_view_stay_separate_areas()
    {
        _ownShip.Emit(50.7, -1.3);

        Assert.Equal(2, _processor.Areas.Count);
        Assert.Equal(HostedSourceActivator.ToBounds(Boston), _processor.Areas[0]);
        AssertCovers(_processor.Areas[1], 50.7, -1.3, 25);
    }

    [Fact]
    public void Zoomed_out_the_watch_area_stays_and_panning_doesnt_ask_again()
    {
        _ownShip.Emit(50.7, -1.3);
        _views.Publish(Ocean);

        AssertCovers(Assert.Single(_processor.Areas), 50.7, -1.3, 25);
        Assert.Equal(SourceRunState.WatchOnly, _activator.State);
        Assert.True(_activator.IsRunning && _processor.IsActive);

        var requests = _processor.Requests;
        _views.Publish(new MapViewportSnapshot { MinLatitude = 0, MinLongitude = -70, MaxLatitude = 60, MaxLongitude = 10 });
        Assert.Equal(requests, _processor.Requests);
    }

    [Fact]
    public void Hidden_it_still_watches_until_alerts_or_own_ship_are_turned_off()
    {
        _ownShip.Emit(50.7, -1.3);
        _shown = false;
        _activator.Refresh();
        Assert.Equal(SourceRunState.WatchOnly, _activator.State);

        _traffic.Update(s => s with { AlertsEnabled = false });
        Assert.Equal(SourceRunState.Hidden, _activator.State);
        Assert.False(_processor.IsActive);

        _traffic.Update(s => s with { AlertsEnabled = true });
        Assert.Equal(SourceRunState.WatchOnly, _activator.State);

        _ownShipOn = false;
        _extension.Refresh();
        Assert.Equal(SourceRunState.Hidden, _activator.State);
    }

    [Fact]
    public void With_alerts_off_an_active_route_is_enough()
    {
        _traffic.Update(s => s with { AlertsEnabled = false });
        _ownShip.Emit(50.7, -1.3);
        Assert.Single(_processor.Areas);

        _hasRoute = true;
        _extension.Refresh();
        Assert.Equal(2, _processor.Areas.Count);
        AssertCovers(_processor.Areas[1], 50.7, -1.3, 25);

        _hasRoute = false;
        _extension.Refresh();
        Assert.Single(_processor.Areas);
    }

    [Fact]
    public void After_a_pause_the_same_watch_area_is_asked_for_again()
    {
        _ownShip.Emit(50.7, -1.3);
        _views.Publish(Ocean);
        _ownShipOn = false;
        _extension.Refresh();
        var requests = _processor.Requests;

        _ownShipOn = true;
        _extension.Refresh();

        Assert.Equal(requests + 1, _processor.Requests);
        AssertCovers(Assert.Single(_processor.Areas), 50.7, -1.3, 25);
    }

    [Fact]
    public void When_the_watch_ends_zoomed_out_the_world_isnt_asked_for()
    {
        _ownShip.Emit(50.7, -1.3);
        _views.Publish(Ocean);
        var requests = _processor.Requests;

        _ownShipOn = false;
        _extension.Refresh();

        Assert.Equal(requests, _processor.Requests);
        Assert.Equal(SourceRunState.WaitingForZoom, _activator.State);
    }

    [Fact]
    public void Own_ship_must_move_before_its_area_is_asked_for_again()
    {
        _ownShip.Emit(50.7, -1.3);
        var requests = _processor.Requests;

        for (var i = 1; i <= 24; i++)
            _ownShip.Emit(50.7 + (i * 0.1 / 60), -1.3);
        Assert.Equal(requests, _processor.Requests);
        // 2.4 NM on, the area still holds the 25 NM encounters are assessed in.
        AssertCovers(_processor.Areas[1], 50.74, -1.3, 25);

        _ownShip.Emit(50.7 + (2.6 / 60), -1.3);
        Assert.Equal(requests + 1, _processor.Requests);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(70, 20)]
    [InlineData(-70, 20)]
    public void The_box_holds_25_miles_all_round(double latitude, double longitude) =>
        AssertCovers(OwnShipWatchBox.Around(latitude, longitude), latitude, longitude, 25);

    [Fact]
    public void Near_a_pole_the_box_goes_all_round() =>
        Assert.Equal(new GeographicBounds(-180, 89.8 - (27.5 / 60), 180, 90), OwnShipWatchBox.Around(89.8, 20));

    [Fact]
    public void Crossing_the_antimeridian_isnt_a_long_way()
    {
        var fix = new OwnShipPosition(10, -179.99, null, null, DateTimeOffset.UnixEpoch, null);

        Assert.True(OwnShipWatchBox.StillCovers((10, 179.99), fix));
        Assert.True(OwnShipWatchBox.Around(10, 179.99).MaxLongitude > 180);
    }

    [Fact]
    public void The_row_says_its_only_around_own_ship()
    {
        var now = DateTimeOffset.UnixEpoch;

        Assert.Equal("Around own ship only", SourceStatus.Evaluate(SourceRunState.WatchOnly, null, now, null, now).Text);
        Assert.Equal(SourceStatusKind.Starting, SourceStatus.Evaluate(SourceRunState.WatchOnly, null, null, null, now).Kind);
    }

    private static void AssertCovers(GeographicBounds area, double latitude, double longitude, double nauticalMiles)
    {
        for (var bearing = 0; bearing < 360; bearing += 5)
        {
            var edge = Wgs84Geodesy.GeodesicDestination(
                new GeoPosition(latitude, longitude), bearing, Length.FromNauticalMiles(nauticalMiles).TotalMetres);
            Assert.InRange(edge.Latitude, area.MinLatitude, area.MaxLatitude);
            Assert.InRange(edge.Longitude, area.MinLongitude, area.MaxLongitude);
        }
    }

    private sealed class FakeOwnShip : IOwnShipPositionProvider
    {
        public OwnShipPosition? Current { get; private set; }

        public event EventHandler<OwnShipPosition>? Updated;

        public void Emit(double latitude, double longitude)
        {
            var fix = new OwnShipPosition(latitude, longitude, null, null, DateTimeOffset.UnixEpoch, null);
            Current = fix;
            Updated?.Invoke(this, fix);
        }
    }

    private sealed class FakeProcessor : IHostedDatasetProcessor
    {
        public DateTimeOffset? LastUpdated => null;

        public Exception? LastError => null;

        public IReadOnlyList<GeographicBounds> Areas { get; private set; } = [];

        public int Requests { get; private set; }

        public bool IsActive { get; set; }

        public SpecRef Spec => new(SpecName.Ais, default);

        public void Start()
        {
        }

        public void UpdateArea(GeographicBounds? area) => UpdateAreas(area is { } a ? [a] : []);

        public void UpdateAreas(IReadOnlyList<GeographicBounds> areas)
        {
            Areas = areas;
            Requests++;
        }

        public FeatureInfo? GetFeatureInfo(string featureRef) => null;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public void Dispose()
        {
        }
    }
}
