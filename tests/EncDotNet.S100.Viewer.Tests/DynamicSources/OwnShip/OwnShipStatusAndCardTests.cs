using System.Globalization;
using Avalonia.Controls;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;

/// <summary>
/// Own ship's status cell (own-ship UX design P5, Q5), its pick card (P8)
/// and the vessel's engine orders and turn rates in Settings › Vessels (Q7).
/// </summary>
public sealed class OwnShipStatusAndCardTests : IDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("s100-own-ship-status-");
    private readonly SteerableOwnShipPositionProvider _provider;
    private readonly ViewerSettings _viewerSettings;
    private readonly ViewerSettingsService _settings;
    private readonly FakeVesselLink _link = new();
    private int _opened;

    public OwnShipStatusAndCardTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        _provider = SteerableOwnShipPositionProvider.CreateManual(new OwnShipPosition(
            50.8, -1.3, Angle.FromDegrees(57.0), Speed.FromKnots(9.0), DateTimeOffset.UnixEpoch));
        _viewerSettings = new ViewerSettings
        {
            SettingsFilePath = Path.Combine(_directory.FullName, "settings.json"),
            OwnShipOverlayEnabled = true,
        };
        _settings = new ViewerSettingsService(_viewerSettings);
    }

    public void Dispose()
    {
        _provider.Dispose();
        CultureInfo.CurrentCulture = _culture;
        _directory.Delete(recursive: true);
    }

    private OwnShipStatusViewModel Status() => new(_provider, _provider, _settings, _link, () => _opened++);

    [AvaloniaFact]
    public void The_status_cell_shows_course_and_speed_and_opens_the_panel()
    {
        using var vm = Status();
        using var host = ViewHost.Show(new OwnShipStatusView { DataContext = vm }, width: 200, height: 40);

        Assert.True(host.IsShown("Map.OwnShip"));
        Assert.Equal("SIM", host.Find<TextBlock>("Map.OwnShip.Tag").Text);
        Assert.Equal("057° 9.0 kn", host.Find<TextBlock>("Map.OwnShip.Text").Text);

        host.Click(host.Find<Button>("Map.OwnShip"));
        Assert.Equal(1, _opened);
    }

    [AvaloniaFact]
    public void Stopped_the_status_cell_shows_STOP_and_the_set_heading()
    {
        using var vm = Status();
        using var host = ViewHost.Show(new OwnShipStatusView { DataContext = vm }, width: 200, height: 40);

        _provider.SetCourse(45.0);
        _provider.Hold();
        _provider.Tick(TimeSpan.FromMinutes(2));
        vm.Refresh();
        host.Settle();

        Assert.Equal("STOP 045°", host.Find<TextBlock>("Map.OwnShip.Text").Text);
    }

    [AvaloniaFact]
    public void The_status_cell_shows_AIS_only_while_shadowing_and_only_the_tag_when_narrow()
    {
        using var vm = Status();
        using var host = ViewHost.Show(new OwnShipStatusView { DataContext = vm }, width: 200, height: 40);

        // Started from a vessel, own ship is steered here: still SIM.
        _link.Status = new HelmVesselStatus(123, "NORTHERN PETREL", HelmVesselMode.StartFrom, DateTimeOffset.UnixEpoch, null);
        vm.Refresh();
        host.Settle();
        Assert.Equal("SIM", host.Find<TextBlock>("Map.OwnShip.Tag").Text);
        Assert.Contains("started from NORTHERN PETREL", vm.Tooltip);

        _link.Status = new HelmVesselStatus(123, "NORTHERN PETREL", HelmVesselMode.Shadow, DateTimeOffset.UnixEpoch, null);
        vm.ShowsValues = false;
        vm.Refresh();
        host.Settle();

        Assert.Equal("AIS", host.Find<TextBlock>("Map.OwnShip.Tag").Text);
        Assert.False(host.IsShown("Map.OwnShip.Text"));
        Assert.Contains("shadowing NORTHERN PETREL", vm.Tooltip);

        _link.Status = new HelmVesselStatus(123, "NORTHERN PETREL", HelmVesselMode.Shadow, DateTimeOffset.UnixEpoch, TimeSpan.FromMinutes(2));
        vm.Refresh();
        host.Settle();
        Assert.Contains("Lost 2 min ago, dead-reckoning", vm.Tooltip);
    }

    [AvaloniaFact]
    public void The_status_cell_is_hidden_while_own_ship_is_off()
    {
        using var vm = Status();
        using var host = ViewHost.Show(new OwnShipStatusView { DataContext = vm }, width: 200, height: 40);

        _settings.OwnShipOverlayEnabled = false;
        host.Settle();

        Assert.False(host.IsShown("Map.OwnShip"));
    }

    [AvaloniaFact]
    public void Own_ships_pick_card_says_simulated_and_opens_or_centres_own_ship()
    {
        var section = OwnShipSection.From(new VesselSection("OWN SHIP", null, 57.0, 57.0, 9.0, 120.0, 20.0), isSimulated: true);
        var centred = 0;
        var vm = new OwnShipPickCardViewModel(section, () => _opened++, () => centred++, _link);
        using var host = ViewHost.Show(new OwnShipPickCardView { DataContext = vm }, width: 320, height: 400);

        Assert.True(host.IsShown("PickReport.OwnShip.Simulated"));
        Assert.Contains("Simulated position", host.Find<TextBlock>("PickReport.OwnShip.Sentence").Text);

        host.Click(host.Find<Button>("PickReport.OwnShip.Open"));
        host.Click(host.Find<Button>("PickReport.OwnShip.Centre"));

        Assert.Equal(1, _opened);
        Assert.Equal(1, centred);
        Assert.False(host.IsShown("PickReport.OwnShip.Release"));
    }

    [AvaloniaFact]
    public void Own_ships_pick_card_names_the_shadowed_vessel_and_releases_it()
    {
        _link.Status = new HelmVesselStatus(123, "NORTHERN PETREL", HelmVesselMode.Shadow, DateTimeOffset.UnixEpoch, null);
        var section = OwnShipSection.From(new VesselSection("OWN SHIP", null, 57.0, 57.0, 9.0, 120.0, 20.0), isSimulated: true);
        var vm = new OwnShipPickCardViewModel(section, () => { }, () => { }, _link);
        using var host = ViewHost.Show(new OwnShipPickCardView { DataContext = vm }, width: 320, height: 400);

        Assert.Equal("Shadowing NORTHERN PETREL", host.Find<TextBlock>("PickReport.OwnShip.Vessel").Text);
        host.Click(host.Find<Button>("PickReport.OwnShip.Release"));

        Assert.Equal(1, _link.Releases);
        Assert.Null(_link.Status);
        Assert.False(host.IsShown("PickReport.OwnShip.Release"));
    }

    [Fact]
    public void Own_ships_section_is_registered_for_MCP()
    {
        var registry = PickSectionKindRegistry.CreateDefault();

        OwnShipSection.Register(registry);
        OwnShipSection.Register(registry); // once

        var kind = Assert.Single(registry.Kinds, k => k.Kind == OwnShipSection.KindName);
        Assert.NotNull(kind);
    }

    [Fact]
    public void Engine_order_speeds_and_turn_rates_round_trip_through_settings()
    {
        var page = new VesselsSettingsPageViewModel(_settings, new VesselTrafficState(_viewerSettings));
        var changes = 0;
        _settings.OwnShipHandlingChanged += () => changes++;

        Assert.Equal(3m, page.DeadSlowKnots);
        Assert.Equal(12m, page.FullKnots);
        page.HalfKnots = 10m;
        page.HardTurnDegPerMin = 400m;

        Assert.Equal(2, changes);
        var reloaded = ViewerSettings.Load(_viewerSettings.SettingsFilePath!);
        var handling = OwnShipHandling.From(reloaded.OwnShip ?? new OwnShipSettings());
        Assert.Equal(10.0, handling.HalfKnots);
        Assert.Equal(400.0, handling.HardTurnDegPerMin);
        Assert.Equal(new EngineOrderSpeeds(3.0, 6.0, 10.0, 12.0), handling.Speeds);
    }

    [Fact]
    public void Order_speeds_are_clamped_to_what_a_vessel_can_do()
    {
        var page = new VesselsSettingsPageViewModel(_settings, new VesselTrafficState(_viewerSettings));

        page.FullKnots = 500m;
        page.GentleTurnDegPerMin = 1m;

        Assert.Equal((decimal)OwnShipHandling.MaxKnots, page.FullKnots);
        Assert.Equal((decimal)OwnShipHandling.MinTurnDegPerMin, page.GentleTurnDegPerMin);
    }

    [AvaloniaFact]
    public void In_Track_the_cell_shows_TRK_and_the_cross_track_error()
    {
        // An eastbound leg about 0.03 NM south of own ship: it is to port of the leg.
        var south = EncDotNet.S100.Geodesy.Wgs84Geodesy.GeodesicDestination(new DataModel.GeoPosition(50.8, -1.3), 180.0, 56.0);
        _provider.FollowTrack(
            new OwnShipTrack(
                "route-1",
                "Approach",
                [new OwnShipTrackLeg(
                    new DataModel.GeoPosition(south.Latitude, -1.4),
                    new DataModel.GeoPosition(south.Latitude, -1.1),
                    IsGreatCircle: false,
                    463.0,
                    463.0,
                    9.0)],
                ["WP 1", "Fairway"]),
            OwnShipTrackJoin.NearestPoint);
        using var status = Status();

        Assert.Equal("TRK", status.Tag);
        Assert.Equal("XTE 0.03 P", status.Text);
        Assert.Contains("Following Approach · next Fairway, ", status.Tooltip);

        _provider.SteerByHeading();
        status.Refresh();
        Assert.Equal("SIM", status.Tag);
    }
}
