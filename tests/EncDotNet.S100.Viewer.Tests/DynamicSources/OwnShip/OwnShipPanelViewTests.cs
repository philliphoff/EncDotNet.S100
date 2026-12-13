using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tools;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;
using Mapsui;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;

/// <summary>
/// The Own ship panel as drawn (own-ship UX design P4, P5a), driven through
/// its automation ids: the heading dial, keypad, engine telegraph and trim,
/// turn presets, Pick on map, Move to and Centre/Follow.
/// </summary>
public sealed class OwnShipPanelViewTests : IDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("s100-own-ship-panel-");
    private readonly SteerableOwnShipPositionProvider _provider;
    private readonly ViewerSettingsService _settings;
    private readonly MapToolController _tools = new();
    private readonly RecordingViewport _viewport = new();
    private readonly OwnShipMapEditor _mapEditor;
    private GeoPosition? _viewCentre = new GeoPosition(51.0, -2.0);
    private int _settingsOpened;
    private readonly RoutesService _routes = new(new ClockViewTime(TimeProvider.System));
    private readonly OwnShipRouteFollower _follower;
    private int _panelOpened;

    public OwnShipPanelViewTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        _provider = SteerableOwnShipPositionProvider.CreateManual(new OwnShipPosition(
            50.8, -1.3, Angle.FromDegrees(90.0), Speed.FromKnots(6.0), DateTimeOffset.UnixEpoch));
        _settings = new ViewerSettingsService(new ViewerSettings
        {
            SettingsFilePath = Path.Combine(_directory.FullName, "settings.json"),
            OwnShipOverlayEnabled = true,
        });
        _follower = new OwnShipRouteFollower(
            _routes,
            _provider,
            _provider,
            _provider,
            () => _settings.OwnShipOverlayEnabled,
            shown => _settings.OwnShipOverlayEnabled = shown,
            () => _panelOpened++);
        _mapEditor = new OwnShipMapEditor(
            _provider,
            _provider,
            _provider,
            () => _settings.OwnShipOverlayEnabled,
            shown => _settings.OwnShipOverlayEnabled = shown,
            () => TimeSpan.FromMinutes(6),
            () => null,
            () => _viewport,
            () => { },
            () => _follower.CanFollowActiveRoute,
            () => _follower.FollowActiveRoute(),
            action => action());
    }

    public void Dispose()
    {
        _follower.Dispose();
        _mapEditor.Dispose();
        _provider.Dispose();
        CultureInfo.CurrentCulture = _culture;
        _directory.Delete(recursive: true);
    }

    private OwnShipPanelViewModel Panel() => new(_provider, _provider, _provider, _settings, new OwnShipPanelServices
    {
        Picker = new OwnShipMapPicker(_tools, _provider),
        MapEditor = _mapEditor,
        ViewCentre = () => _viewCentre,
        RouteStart = () => new GeoPosition(50.5, -1.5),
        SelectedWaypoint = () => null,
        SelectedVessel = () => null,
        FollowedVessel = () => null,
        RouteFollower = _follower,
        OpenVesselSettings = () => _settingsOpened++,
    });

    private static ViewHost Show(OwnShipPanelViewModel vm)
        => ViewHost.Show(new OwnShipPanelView { DataContext = vm }, width: 340, height: 1100);

    private static void Refresh(ViewHost host, OwnShipPanelViewModel vm)
    {
        vm.Refresh(); // the panel's 250 ms refresh timer, without waiting for it
        host.Settle();
    }

    [AvaloniaFact]
    public void Off_it_shows_one_line_and_Show_own_ship_turns_it_on()
    {
        _settings.OwnShipOverlayEnabled = false;
        using var vm = Panel();
        using var host = Show(vm);

        Assert.True(host.IsShown("OwnShip.Off"));
        Assert.False(host.IsShown("OwnShip.HeadingDial"));

        host.Click(host.Find<Button>("OwnShip.Show"));

        Assert.True(_settings.OwnShipOverlayEnabled);
        Assert.True(host.IsShown("OwnShip.HeadingDial"));
        Assert.True(host.IsShown("OwnShip.Simulated"));
    }

    [AvaloniaFact]
    public void The_keypad_changes_the_set_heading_port_and_starboard()
    {
        using var vm = Panel();
        using var host = Show(vm);

        host.Click(host.Find<Button>("OwnShip.Keypad.Port10"));
        Assert.Equal(80.0, _provider.OrderedCourseDeg, 6);
        host.Click(host.Find<Button>("OwnShip.Keypad.Starboard1"));
        Assert.Equal(81.0, _provider.OrderedCourseDeg, 6);
        host.Click(host.Find<Button>("OwnShip.Keypad.Starboard10"));
        host.Click(host.Find<Button>("OwnShip.Keypad.Port1"));
        Assert.Equal(90.0, _provider.OrderedCourseDeg, 6);

        Refresh(host, vm);
        Assert.Equal("090", host.Find<TextBox>("OwnShip.SetHeading").Text);
    }

    [AvaloniaFact]
    public void Dragging_the_bug_round_the_dial_orders_that_heading()
    {
        using var vm = Panel();
        using var host = Show(vm);
        var dial = host.Find<HeadingDial>("OwnShip.HeadingDial");
        var rim = new Point(dial.Bounds.Width / 2.0, dial.Bounds.Height * 0.06); // the top of the card
        var expected = dial.HeadingAt(rim);

        var from = dial.TranslatePoint(dial.BugPoint(), host.Window) ?? throw new InvalidOperationException();
        var to = dial.TranslatePoint(rim, host.Window) ?? throw new InvalidOperationException();
        host.Window.MouseMove(from);
        host.Window.MouseDown(from, MouseButton.Left);
        host.Window.MouseMove(new Point((from.X + to.X) / 2.0, (from.Y + to.Y) / 2.0));
        host.Window.MouseMove(to);
        host.Window.MouseUp(to, MouseButton.Left);
        host.Settle();

        Assert.Equal(expected, _provider.OrderedCourseDeg, 0);
        // Head-up: the top of the card is the heading the ship is on now.
        Assert.Equal(90.0, expected, 0);
    }

    [AvaloniaFact]
    public void A_heading_typed_in_the_dial_is_ordered_on_Enter_and_Esc_puts_it_back()
    {
        using var vm = Panel();
        using var host = Show(vm);
        var entry = host.Find<TextBox>("OwnShip.SetHeading");

        entry.Focus();
        entry.Text = "135";
        host.Press(PhysicalKey.Enter);
        Assert.Equal(135.0, _provider.OrderedCourseDeg, 6);

        entry.Focus();
        entry.Text = "200";
        host.Press(PhysicalKey.Escape);
        Assert.Equal(135.0, _provider.OrderedCourseDeg, 6);
        Assert.Equal("135", entry.Text);
    }

    [AvaloniaFact]
    public void The_telegraph_orders_detents_trims_and_STOP_offers_Resume()
    {
        using var vm = Panel();
        using var host = Show(vm);

        host.Click(host.Find<RadioButton>("OwnShip.Telegraph.Half"));
        Assert.Equal(EngineOrder.Half, _provider.EngineOrder);

        host.Click(host.Find<Button>("OwnShip.Trim.Up"));
        Assert.Equal(0.5, _provider.TrimKnots, 6);
        Refresh(host, vm);
        Assert.Equal("HALF 9.5 kn", host.Find<TextBlock>("OwnShip.Order").Text);
        Assert.True(host.Find<RadioButton>("OwnShip.Telegraph.Half").IsChecked);
        Assert.False(host.IsShown("OwnShip.Resume"));

        host.Click(host.Find<RadioButton>("OwnShip.Telegraph.Stop"));
        Refresh(host, vm);
        Assert.True(_provider.IsHeld);
        Assert.True(host.IsShown("OwnShip.Resume"));
        Assert.Equal("STOP", host.Find<TextBlock>("OwnShip.Order").Text);

        host.Click(host.Find<Button>("OwnShip.Resume"));
        Refresh(host, vm);
        Assert.Equal(EngineOrder.Half, _provider.EngineOrder);
        Assert.Equal(0.5, _provider.TrimKnots, 6);
        Assert.False(host.IsShown("OwnShip.Resume"));

        host.Click(host.Find<Button>("OwnShip.Trim.Down"));
        Assert.Equal(0.0, _provider.TrimKnots, 6);
    }

    [AvaloniaFact]
    public void A_turn_preset_sets_the_rate_of_turn_and_the_bar_shows_the_turn()
    {
        using var vm = Panel();
        using var host = Show(vm);

        host.Click(host.Find<RadioButton>("OwnShip.Turn.Hard"));
        Assert.Equal(_settings.OwnShipHandling.HardTurnDegPerMin / 60.0, _provider.TurnRateDegPerSec, 6);

        host.Click(host.Find<RadioButton>("OwnShip.Turn.Gentle"));
        Assert.Equal(_settings.OwnShipHandling.GentleTurnDegPerMin / 60.0, _provider.TurnRateDegPerSec, 6);

        host.Click(host.Find<Button>("OwnShip.Keypad.Starboard10"));
        Refresh(host, vm);
        Assert.Equal(_settings.OwnShipHandling.GentleTurnDegPerMin, vm.RateOfTurn, 6);
        Assert.Equal("60°/min S", host.Find<TextBlock>("OwnShip.RateOfTurn.Text").Text);
        Assert.True(host.Find<RadioButton>("OwnShip.Turn.Gentle").IsChecked);
    }

    [AvaloniaFact]
    public void Pick_on_map_waits_for_a_click_and_Esc_cancels_it()
    {
        using var vm = Panel();
        using var host = Show(vm);
        var pick = host.Find<ToggleButton>("OwnShip.PickOnMap");

        host.Click(pick);
        Assert.True(_tools.IsActive(OwnShipPlaceTool.ToolId));
        Assert.True(vm.IsPickingOnMap);

        _tools.Activate(null); // what Esc does (MapTools.ExitPickModeCommand)
        host.Settle();
        Assert.False(vm.IsPickingOnMap);
        Assert.False(pick.IsChecked);
    }

    [AvaloniaFact]
    public void Move_to_puts_own_ship_at_the_place_chosen()
    {
        using var vm = Panel();
        using var host = Show(vm);
        var moveTo = host.Find<Button>("OwnShip.MoveTo");

        host.Click(moveTo);
        var flyout = Assert.IsType<MenuFlyout>(moveTo.Flyout);
        Assert.True(flyout.IsOpen);
        var items = flyout.Items.OfType<MenuItem>().ToDictionary(i => AutomationProperties.GetAutomationId(i) ?? string.Empty);
        Assert.False(items["OwnShip.MoveTo.Waypoint"].IsEffectivelyEnabled);
        Assert.False(items["OwnShip.MoveTo.Vessel"].IsEffectivelyEnabled);

        host.Click(items["OwnShip.MoveTo.ViewCentre"]);

        Assert.Equal(51.0, _provider.Current!.Latitude, 9);
        Assert.Equal(-2.0, _provider.Current!.Longitude, 9);

        host.Click(moveTo);
        host.Click(items["OwnShip.MoveTo.RouteStart"]);
        Assert.Equal(50.5, _provider.Current!.Latitude, 9);
    }

    [AvaloniaFact]
    public void Centre_centres_the_chart_and_Follow_is_the_maps_Follow()
    {
        using var vm = Panel();
        using var host = Show(vm);

        host.Click(host.Find<Button>("OwnShip.Centre"));
        Assert.Single(_viewport.Centres);

        host.Click(host.Find<ToggleButton>("OwnShip.Follow"));
        Assert.True(_mapEditor.IsFollowing);
        Assert.Equal(2, _viewport.Centres.Count);

        // A pan stops following, on the map and in the panel alike.
        _mapEditor.NotifyUserPanned();
        host.Settle();
        Assert.False(host.Find<ToggleButton>("OwnShip.Follow").IsChecked);
    }

    [AvaloniaFact]
    public void The_more_menu_opens_vessel_settings_and_copies_the_position()
    {
        using var vm = Panel();
        string? copied = null;
        vm.CopyRequested += (_, text) => copied = text;
        using var host = Show(vm);
        var more = host.Find<Button>("OwnShip.More");

        host.Click(more);
        var items = Assert.IsType<MenuFlyout>(more.Flyout).Items.OfType<MenuItem>()
            .ToDictionary(i => AutomationProperties.GetAutomationId(i) ?? string.Empty);
        items["OwnShip.More.VesselDimensions"].Command?.Execute(null);
        items["OwnShip.More.CopyPosition"].Command?.Execute(null);

        Assert.Equal(1, _settingsOpened);
        Assert.NotNull(copied);
        Assert.Contains("50°", copied);
    }

    [AvaloniaFact]
    public void Position_input_and_steering_by_track_are_not_offered_yet()
    {
        using var vm = Panel();
        using var host = Show(vm);

        Assert.False(host.Find<RadioButton>("OwnShip.Source.Input").IsEffectivelyEnabled);
        Assert.False(host.Find<RadioButton>("OwnShip.SteerBy.Track").IsEffectivelyEnabled);
        Assert.True(host.Find<RadioButton>("OwnShip.Source.Simulated").IsChecked);
    }

    private sealed class RecordingViewport : IMapViewportController
    {
        public List<(double Latitude, double Longitude)> Centres { get; } = [];

        public void ZoomToExtent(MRect extent) { }

        public void SetViewportToExtent(MRect mercatorExtent) { }

        public void SetViewportToCenterAndResolution(MPoint mercatorCenter, double resolution) { }

        public void SetRotation(double degrees) { }

        public void CenterOn(double latitudeWgs84, double longitudeWgs84, long durationMs = 300)
            => Centres.Add((latitudeWgs84, longitudeWgs84));

        public GeoPosition? TryGetViewportCenterWgs84() => null;
    }

    // ---- Steer by Track (#2015) ---------------------------------------------

    private Routing.Route AddRoute(params GeoPosition[] waypoints)
    {
        var route = _routes.Routes.CreateRoute("Approach");
        foreach (var waypoint in waypoints)
            route.AppendWaypoint(waypoint);
        route.SetPassageValue(Routing.RoutePassageField.Speed, 9.0);
        return route;
    }

    [AvaloniaFact]
    public void Track_is_disabled_until_there_is_an_active_route()
    {
        using var vm = Panel();
        using var host = Show(vm);

        Assert.False(host.Find<RadioButton>("OwnShip.SteerBy.Track").IsEffectivelyEnabled);

        AddRoute(new GeoPosition(50.8, -1.35), new GeoPosition(50.8, -1.2));
        Refresh(host, vm);

        Assert.True(host.Find<RadioButton>("OwnShip.SteerBy.Track").IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public void Track_on_the_route_joins_at_once_locks_the_lever_and_Heading_takes_control()
    {
        // Own ship (50.8° N, 1.3° W, 090°) sits on this eastbound leg.
        AddRoute(new GeoPosition(50.8, -1.35), new GeoPosition(50.8, -1.2));
        using var vm = Panel();
        using var host = Show(vm);

        host.Click(host.Find<RadioButton>("OwnShip.SteerBy.Track"));
        Refresh(host, vm);

        Assert.Equal(OwnShipSteerBy.Track, _provider.SteerBy);
        Assert.False(host.IsShown("OwnShip.Join.Text"));
        Assert.True(host.Find<RadioButton>("OwnShip.SteerBy.Track").IsChecked);
        Assert.Equal("Following Approach", host.Find<TextBlock>("OwnShip.Track.Route").Text);
        Assert.StartsWith("XTE 0.00 NM", host.Find<TextBlock>("OwnShip.Track.Xte").Text);
        Assert.StartsWith("Next WP 2 · ", host.Find<TextBlock>("OwnShip.Track.Next").Text);
        Assert.True(host.IsShown("OwnShip.LeverLocked"));
        Assert.False(host.Find<Button>("OwnShip.Keypad.Port10").IsEffectivelyEnabled);
        Assert.False(host.Find<RadioButton>("OwnShip.Telegraph.Full").IsEffectivelyEnabled);
        Assert.False(host.Find<Button>("OwnShip.Trim.Up").IsEffectivelyEnabled);
        Assert.Equal("Cross-track error", AutomationProperties.GetName(host.Find<RateOfTurnBar>("OwnShip.RateOfTurn")));
        Assert.Equal(EngineOrder.Half, _provider.EngineOrder);

        host.Click(host.Find<RadioButton>("OwnShip.SteerBy.Heading"));
        Refresh(host, vm);

        Assert.Equal(OwnShipSteerBy.Heading, _provider.SteerBy);
        Assert.Equal(EngineOrder.Half, _provider.EngineOrder);
        Assert.True(host.Find<Button>("OwnShip.Keypad.Port10").IsEffectivelyEnabled);
        Assert.False(host.IsShown("OwnShip.Track.Route"));
    }

    [AvaloniaFact]
    public void Track_off_the_route_asks_how_to_join_and_Start_at_WP_1_puts_own_ship_there()
    {
        AddRoute(new GeoPosition(50.5, -1.5), new GeoPosition(50.5, -1.4), new GeoPosition(50.55, -1.4));
        using var vm = Panel();
        using var host = Show(vm);

        host.Click(host.Find<RadioButton>("OwnShip.SteerBy.Track"));
        Refresh(host, vm);

        Assert.True(host.IsShown("OwnShip.Join.Text"));
        Assert.StartsWith("Own ship is 1", host.Find<TextBlock>("OwnShip.Join.Text").Text);
        Assert.EndsWith("NM from Approach, outside its cross-track limit.", host.Find<TextBlock>("OwnShip.Join.Text").Text);
        Assert.Equal(OwnShipSteerBy.Heading, _provider.SteerBy);
        // Track stays chosen while the prompt waits.
        Assert.True(host.Find<RadioButton>("OwnShip.SteerBy.Track").IsChecked);

        host.Click(host.Find<Button>("OwnShip.Join.Start"));
        Refresh(host, vm);

        Assert.False(host.IsShown("OwnShip.Join.Text"));
        Assert.Equal(OwnShipSteerBy.Track, _provider.SteerBy);
        Assert.Equal(50.5, _provider.Current!.Latitude, 9);
        Assert.Equal(-1.5, _provider.Current.Longitude, 9);
        Assert.True(host.Find<RadioButton>("OwnShip.SteerBy.Track").IsChecked);
    }

    [AvaloniaFact]
    public void The_join_prompt_joins_at_the_nearest_point_or_cancels()
    {
        AddRoute(new GeoPosition(50.5, -1.5), new GeoPosition(50.5, -1.1));
        using var vm = Panel();
        using var host = Show(vm);

        host.Click(host.Find<RadioButton>("OwnShip.SteerBy.Track"));
        Refresh(host, vm);
        host.Click(host.Find<Button>("OwnShip.Join.Cancel"));
        Refresh(host, vm);

        Assert.False(host.IsShown("OwnShip.Join.Text"));
        Assert.Equal(OwnShipSteerBy.Heading, _provider.SteerBy);
        Assert.True(host.Find<RadioButton>("OwnShip.SteerBy.Heading").IsChecked);

        host.Click(host.Find<RadioButton>("OwnShip.SteerBy.Track"));
        Refresh(host, vm);
        host.Click(host.Find<Button>("OwnShip.Join.Nearest"));
        Refresh(host, vm);

        Assert.Equal(OwnShipSteerBy.Track, _provider.SteerBy);
        Assert.Equal(50.8, _provider.Current!.Latitude, 9);
        // It heads back toward the leg, at most 60° off it.
        Assert.InRange(_provider.OrderedCourseDeg, 150.0, 180.0);
    }
}
