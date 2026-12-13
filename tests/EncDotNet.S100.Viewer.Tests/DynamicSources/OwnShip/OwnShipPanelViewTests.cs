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
using EncDotNet.S100.Viewer.Services.DynamicSources;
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
    private readonly FakeVesselLink _link = new();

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
            action => action());
    }

    public void Dispose()
    {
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
        VesselLink = _link,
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

    // ── Source: Start from, Shadow, Lost and Release (own-ship UX design P7) ──

    [AvaloniaFact]
    public void Simulated_the_Source_block_offers_no_vessel()
    {
        using var vm = Panel();
        using var host = Show(vm);

        Assert.True(host.Find<RadioButton>("OwnShip.Source.Simulated").IsChecked);
        Assert.False(host.Find<RadioButton>("OwnShip.Source.Ais").IsEnabled);
        Assert.False(host.IsShown("OwnShip.Source.Vessel"));
        Assert.False(host.IsShown("OwnShip.Source.Release"));
        Assert.True(host.Find<Button>("OwnShip.Keypad.Port10").IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public void Started_from_a_vessel_the_Source_block_names_it_and_offers_Shadow_it()
    {
        _link.Status = new HelmVesselStatus(123, "NORTHERN PETREL", HelmVesselMode.StartFrom, DateTimeOffset.UnixEpoch, null);
        using var vm = Panel();
        using var host = Show(vm);

        Assert.True(host.Find<RadioButton>("OwnShip.Source.Ais").IsChecked);
        Assert.Equal("Started from NORTHERN PETREL", host.Find<TextBlock>("OwnShip.Source.Vessel").Text);
        Assert.False(host.IsShown("OwnShip.Source.VesselState"));
        Assert.False(host.IsShown("OwnShip.Source.StartFrom"));
        Assert.True(host.Find<Button>("OwnShip.Keypad.Port10").IsEffectivelyEnabled);

        host.Click(host.Find<Button>("OwnShip.Source.Shadow"));
        Refresh(host, vm);

        Assert.Equal([(123u, HelmVesselMode.Shadow)], _link.Engaged);
        Assert.Equal("Shadowing NORTHERN PETREL", host.Find<TextBlock>("OwnShip.Source.Vessel").Text);
    }

    [AvaloniaFact]
    public void Shadowing_the_Source_block_says_so_and_greys_the_helm()
    {
        _link.Status = new HelmVesselStatus(123, "NORTHERN PETREL", HelmVesselMode.Shadow, DateTimeOffset.UnixEpoch, null);
        using var vm = Panel();
        using var host = Show(vm);

        Assert.Equal("Shadowing NORTHERN PETREL", host.Find<TextBlock>("OwnShip.Source.Vessel").Text);
        Assert.False(host.IsShown("OwnShip.Source.VesselState"));
        Assert.False(host.IsShown("OwnShip.Source.Shadow"));
        Assert.True(host.IsShown("OwnShip.Source.StartFrom"));
        Assert.False(host.Find<Button>("OwnShip.Keypad.Port10").IsEffectivelyEnabled);

        host.Click(host.Find<Button>("OwnShip.Source.StartFrom"));
        Refresh(host, vm);

        Assert.Equal([(123u, HelmVesselMode.StartFrom)], _link.Engaged);
        Assert.True(host.Find<Button>("OwnShip.Keypad.Port10").IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public void Shadowing_a_lost_vessel_says_how_long_ago_and_that_own_ship_dead_reckons()
    {
        _link.Status = new HelmVesselStatus(123, "NORTHERN PETREL", HelmVesselMode.Shadow, DateTimeOffset.UnixEpoch, TimeSpan.FromMinutes(3.4));
        using var vm = Panel();
        using var host = Show(vm);

        Assert.Equal("Lost 3 min ago, dead-reckoning", host.Find<TextBlock>("OwnShip.Source.VesselState").Text);

        // The vessel reports again.
        _link.Status = new HelmVesselStatus(123, "NORTHERN PETREL", HelmVesselMode.Shadow, DateTimeOffset.UnixEpoch, null);
        Refresh(host, vm);
        Assert.False(host.IsShown("OwnShip.Source.VesselState"));
    }

    [AvaloniaFact]
    public void Shadowing_before_the_first_report_says_it_waits()
    {
        _link.Status = new HelmVesselStatus(123, null, HelmVesselMode.Shadow, null, null);
        using var vm = Panel();
        using var host = Show(vm);

        var vessel = host.Find<TextBlock>("OwnShip.Source.Vessel").Text ?? string.Empty;
        Assert.StartsWith("Shadowing ", vessel);
        Assert.Contains("000 000 123", vessel);
        Assert.Equal("Waiting for its first report", host.Find<TextBlock>("OwnShip.Source.VesselState").Text);
    }

    [AvaloniaFact]
    public void Release_and_choosing_Simulated_both_let_go_of_the_vessel()
    {
        _link.Status = new HelmVesselStatus(123, "NORTHERN PETREL", HelmVesselMode.Shadow, DateTimeOffset.UnixEpoch, null);
        using var vm = Panel();
        using var host = Show(vm);

        host.Click(host.Find<Button>("OwnShip.Source.Release"));
        Refresh(host, vm);
        Assert.Equal(1, _link.Releases);
        Assert.True(host.Find<RadioButton>("OwnShip.Source.Simulated").IsChecked);
        Assert.False(host.IsShown("OwnShip.Source.Vessel"));

        _link.Status = new HelmVesselStatus(123, "NORTHERN PETREL", HelmVesselMode.Shadow, DateTimeOffset.UnixEpoch, null);
        Refresh(host, vm);
        host.Click(host.Find<RadioButton>("OwnShip.Source.Simulated"));
        Assert.Equal(2, _link.Releases);
    }
}
