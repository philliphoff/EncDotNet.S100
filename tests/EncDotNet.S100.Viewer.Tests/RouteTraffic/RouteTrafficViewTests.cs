using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using EncDotNet.S100.Viewer.Services.PassageCheck;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;
using Mapsui.Projections;

namespace EncDotNet.S100.Viewer.Tests.RouteTraffic;

/// <summary>Traffic ahead in the Routes panel: its text in each state, and selecting a vessel.</summary>
public sealed class RouteTrafficViewTests : IDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public RouteTrafficViewTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    [AvaloniaFact]
    public async Task Vessels_are_listed_with_leg_side_distance_and_time()
    {
        await using var f = new RouteTrafficFixture();
        f.ReportCrossing();
        f.ReportLaterCrossing(name: null);
        f.Next();
        using var host = Show(f, f.ViewModel());

        var rows = host.FindAll<Button>("Routes.Traffic.Vessel");
        Assert.Equal(2, rows.Count);
        Assert.Matches(@"^GREY LANTERN, Leg 2 → 3 · from port, 0\.0\d NM, 14:(09|10)Z$", AutomationProperties.GetName(rows[0]));
        Assert.Matches(@"^MMSI 000000003, Leg 2 → 3 · from starboard, 0\.\d\d NM, 14:(19|20)Z$", AutomationProperties.GetName(rows[1]));
        Assert.Equal("next 30 min", Text(host, "Routes.Traffic.Status"));
        Assert.True(host.IsShown("Routes.Traffic.Live"));
        Assert.Equal("On leg 1 → 2", Text(host, "Routes.Active.OnLeg"));
        Assert.Equal(
            "If own ship follows the route at 12.0 kn and these vessels hold course and speed. Not part of the route check. Own ship is simulated.",
            Text(host, "Routes.Traffic.Detail"));
        Assert.False(host.IsShown("Routes.Traffic.Headline"));
    }

    [AvaloniaFact]
    public async Task Selecting_a_vessel_shows_it_and_the_passing_point_on_the_map()
    {
        await using var f = new RouteTrafficFixture();
        f.ReportCrossing();
        f.ReportLaterCrossing();
        f.Next();
        var map = new RouteFindingsTests.RecordingViewport();
        using var host = Show(f, f.ViewModel(map));

        host.Click(host.FindAll<Button>("Routes.Traffic.Vessel")[1]);

        Assert.Equal(3u, f.Service.SelectedMmsi);
        var extent = Assert.Single(map.Zooms);
        var vessel = f.Current.Vessels[1];
        foreach (var position in new[] { vessel.Position, vessel.Approach.RoutePositionAtCpa, vessel.Approach.TargetPositionAtCpa })
        {
            var (x, y) = SphericalMercator.FromLonLat(position.Longitude, position.Latitude);
            Assert.InRange(x, extent.MinX, extent.MaxX);
            Assert.InRange(y, extent.MinY, extent.MaxY);
        }

        var row = host.FindAll<Button>("Routes.Traffic.Vessel")[1];
        Assert.Contains("selected", row.Classes);

        // The next prediction keeps the row, so it keeps the focus.
        f.Next();
        host.Settle();
        Assert.Same(row, host.FindAll<Button>("Routes.Traffic.Vessel")[1]);
    }

    [AvaloniaFact]
    public async Task Nothing_found_says_how_much_was_checked()
    {
        await using var f = new RouteTrafficFixture(simulated: false);
        // Near, but going away.
        f.Report(2, RouteTrafficFixture.At(RouteTrafficFixture.Start, 270, 3), 270, 12);
        f.Next();
        using var host = Show(f, f.ViewModel());

        Assert.Equal("No vessel predicted within 0.5 NM", Text(host, "Routes.Traffic.Headline"));
        Assert.Equal(
            "1 vessel checked along the next 6.0 NM. Only vessels that send AIS are included.",
            Text(host, "Routes.Traffic.Detail"));

        f.Traffic.Update(s => s with { Preset = CloseApproachPreset.Custom, CustomDistanceNauticalMiles = 0.25 });
        f.Next();
        host.Settle();
        Assert.Equal("No vessel predicted within 0.25 NM", Text(host, "Routes.Traffic.Headline"));
    }

    [AvaloniaFact]
    public async Task Not_under_way_shows_no_vessels_and_names_a_later_departure()
    {
        await using var f = new RouteTrafficFixture();
        f.ReportCrossing();
        f.Sail(RouteTrafficFixture.Start, 0, knots: 0);
        f.Route.SetDeparture(RouteTrafficFixture.T0.AddHours(16));
        f.Next();
        using var host = Show(f, f.ViewModel());

        Assert.Equal("Not under way", Text(host, "Routes.Traffic.Status"));
        Assert.Equal(
            "Shown once own ship is on this route and moving. Today’s traffic says nothing about a departure at Tue 06:00Z.",
            Text(host, "Routes.Traffic.Detail"));
        Assert.Empty(host.FindAll<Button>("Routes.Traffic.Vessel"));
        Assert.False(host.IsShown("Routes.Active.OnLeg"));
    }

    [AvaloniaFact]
    public async Task Own_ship_off_offers_to_show_it()
    {
        await using var f = new RouteTrafficFixture();
        f.OwnShipLayer.IsEnabled = false;
        f.Next();
        using var host = Show(f, f.ViewModel(showOwnShip: () => f.OwnShipLayer.IsEnabled = true));

        Assert.Equal("Own ship is off.", Text(host, "Routes.Traffic.Headline"));
        Assert.Equal("Not available", Text(host, "Routes.Traffic.Status"));
        host.Click(host.Find<Button>("Routes.Traffic.ShowOwnShip"));
        f.Next();
        host.Settle();
        Assert.False(host.IsShown("Routes.Traffic.ShowOwnShip"));
        Assert.True(host.IsShown("Routes.Traffic.Live"));
    }

    [AvaloniaFact]
    public async Task No_input_receiving_is_never_shown_as_nothing_found()
    {
        await using var f = new RouteTrafficFixture();
        f.Inputs.Silence(f.Clock.GetUtcNow() - TimeSpan.FromMinutes(12));
        f.Next();
        var shown = false;
        using var host = Show(f, f.ViewModel(showInputs: () => shown = true));

        Assert.Equal("No AIS input is receiving.", Text(host, "Routes.Traffic.Headline"));
        Assert.Equal("The last vessel report was 12 min ago.", Text(host, "Routes.Traffic.Detail"));
        host.Click(host.Find<Button>("Routes.Traffic.ShowInputs"));
        Assert.True(shown);
    }

    [AvaloniaFact]
    public async Task Off_the_route_says_so()
    {
        await using var f = new RouteTrafficFixture();
        f.Sail(RouteTrafficFixture.At(RouteTrafficFixture.Start, 270, 2), 0);
        f.Next();
        using var host = Show(f, f.ViewModel());

        Assert.Equal("Own ship isn’t on this route.", Text(host, "Routes.Traffic.Headline"));
    }

    [AvaloniaFact]
    public async Task Without_ais_targets_the_section_is_hidden()
    {
        await using var f = new RouteTrafficFixture(layerAdded: false);
        f.Next();
        using var host = Show(f, f.ViewModel());

        Assert.False(host.IsShown("Routes.Traffic"));
    }

    [AvaloniaFact]
    public async Task Traffic_leaves_the_route_check_alone_and_sits_above_its_findings()
    {
        await using var f = new RouteTrafficFixture();
        var traffic = f.ViewModel();
        var check = new PassageCheckService(
            f.Routes,
            new PassageCheckFixture.FixedCatalog([]),
            action => Avalonia.Threading.Dispatcher.UIThread.Post(action),
            new FixedWeatherLimits(),
            PassageCheckFixture.NewSources(),
            checks: () => [],
            warnings: null,
            mariner: null,
            options: null,
            debounce: TimeSpan.Zero);
        var panel = TestRoutesPanel.Create(f.Routes, check: check, traffic: traffic);
        using var host = ViewHost.Show(new RoutesView { DataContext = panel }, width: 420, height: 900);
        panel.IsCheckingPassage = true;
        // The check runs off the UI thread; read its title once it's done.
        SettleCheck(host, check);
        var (title, findings) = (panel.Check.Title, panel.Check.FindingsCount);

        f.ReportCrossing();
        f.Next();
        SettleCheck(host, check);

        Assert.True(host.IsShown("Routes.Traffic.Vessel"));
        Assert.Equal((title, findings), (panel.Check.Title, panel.Check.FindingsCount));
    }

    // Runs the UI thread until the check has finished and its result is shown.
    // A change posts the check's start to the UI thread, so that runs first.
    private static void SettleCheck(ViewHost host, PassageCheckService check)
    {
        host.Settle();
        var idle = check.WhenIdle();
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!idle.IsCompleted && DateTime.UtcNow < deadline)
        {
            host.Settle();
            Thread.Sleep(10);
        }

        Assert.True(idle.IsCompleted, "The route check didn't finish.");
        host.Settle();
    }

    private static string? Text(ViewHost host, string id) => host.Find<TextBlock>(id).Text;

    private static ViewHost Show(RouteTrafficFixture f, RouteTrafficViewModel traffic) => ViewHost.Show(
        new RoutesView { DataContext = TestRoutesPanel.Create(f.Routes, traffic: traffic) }, width: 420, height: 900);
}
