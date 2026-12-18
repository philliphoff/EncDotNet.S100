using System.Globalization;
using Avalonia.Controls;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tests.RouteTraffic;
using EncDotNet.S100.Viewer.ViewModels.Watch;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>Close approaches between two vessels in a watch area: alerts, the Encounters tab and the map (#2045).</summary>
public sealed class WatchEncounterTests : IAsyncDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly WatchRig _rig;

    public WatchEncounterTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        _rig = new WatchRig();
    }

    public ValueTask DisposeAsync()
    {
        CultureInfo.CurrentCulture = _culture;
        return _rig.DisposeAsync();
    }

    [Fact]
    public void A_pair_in_my_sector_alerts_with_own_ship_off_and_its_alerts_turned_off()
    {
        _rig.Fixture.Traffic.Update(s => s with { AlertsEnabled = false });
        Assert.Equal(AreaWatchState.None, _rig.Alerts.AreaWatch);
        _rig.PutHarbour("west");
        Assert.Equal(AreaWatchState.Watching, _rig.Alerts.AreaWatch);

        _rig.ReportCrossing();
        _rig.Run(3);
        Assert.Empty(_rig.Alerts.Alerts);
        _rig.Run(5);

        var alert = Assert.Single(_rig.Alerts.Alerts);
        Assert.Null(alert.Mmsi);
        Assert.Equal(WatchRig.Pair, alert.Subject.Pair);
        Assert.Equal(TrafficAlertResponse.New, alert.Response);
        Assert.Equal("West", alert.Watch?.Encounter.Sector?.Name);
        Assert.Empty(_rig.Alerts.OtherSectorAlerts);
    }

    [Fact]
    public void A_pair_in_another_sector_isnt_counted_and_keeps_its_response_when_the_sector_becomes_mine()
    {
        Alert("east");
        Assert.Empty(_rig.Alerts.Alerts);
        Assert.Single(_rig.Alerts.OtherSectorAlerts);

        _rig.Areas.SetMine(new WatchSectorKey("harbour", "west"), true);
        Assert.Single(_rig.Alerts.Alerts);
        _rig.Alerts.Acknowledge(WatchRig.Pair);
        _rig.Areas.SetMine(new WatchSectorKey("harbour", "west"), false);
        _rig.Areas.SetMine(new WatchSectorKey("harbour", "west"), true);

        Assert.Equal(TrafficAlertResponse.Acknowledged, Assert.Single(_rig.Alerts.Alerts).Response);
    }

    [Fact]
    public void A_pair_is_acknowledged_and_muted_as_one_and_its_vessels_arent()
    {
        Alert("west");
        _rig.Alerts.Mute(WatchRig.Pair, TimeSpan.FromMinutes(1));
        Assert.Equal(TrafficAlertResponse.Muted, Assert.Single(_rig.Alerts.Alerts).Response);
        Assert.Null(_rig.Alerts.MutedUntil(WatchRig.Sprite));

        _rig.Run(61);
        Assert.Equal(TrafficAlertResponse.New, Assert.Single(_rig.Alerts.Alerts).Response);
        _rig.Alerts.AcknowledgeAll();
        Assert.Equal(TrafficAlertResponse.Acknowledged, Assert.Single(_rig.Alerts.Alerts).Response);
    }

    [Fact]
    public void An_acknowledged_pair_is_new_again_when_the_predicted_distance_halves()
    {
        Alert("west");
        _rig.Alerts.Acknowledge(WatchRig.Pair);

        // Starts level with the other vessel's time to the crossing point, so they'd meet.
        var ahead = RouteTrafficFixture.At(WatchRig.Middle, 270, 0.2);
        _rig.Fixture.Report(WatchRig.Sprite, RouteTrafficFixture.At(ahead, 270, 0.85), 90, 12);
        _rig.Fixture.Report(WatchRig.Star, RouteTrafficFixture.At(ahead, 180, 0.85), 0, 12);
        _rig.Run(8);

        var alert = Assert.Single(_rig.Alerts.Alerts);
        Assert.Equal(TrafficAlertResponse.New, alert.Response);
        Assert.True(alert.IsCloserThanAcknowledged);
    }

    [Fact]
    public void Removing_the_area_ends_its_alerts_at_once()
    {
        Alert("west");
        _rig.Areas.Remove("harbour");

        Assert.Empty(_rig.Alerts.Alerts);
        Assert.Equal(AreaWatchState.None, _rig.Alerts.AreaWatch);
    }

    [Fact]
    public void A_pair_whose_vessel_goes_silent_stays_as_lost()
    {
        Alert("west");
        for (var i = 0; i < 400 && _rig.Alerts.Alerts is [{ IsSignalLost: false }]; i++)
        {
            _rig.Run(1);
            _rig.Fixture.Layer.Sweep();
        }

        Assert.True(Assert.Single(_rig.Alerts.Alerts).IsSignalLost);
    }

    [Fact]
    public void A_pilot_boat_is_quiet_until_the_setting_is_off()
    {
        _rig.PutHarbour();
        _rig.ReportCrossing(AisShipType.PilotVessel);
        _rig.Run(8);
        Assert.Empty(_rig.Alerts.Alerts);
        var quiet = Assert.Single(_rig.Encounters.Quiet);
        Assert.Equal("NORDIC STAR ↔ SEA SPRITE", quiet.Title);
        Assert.Equal("Tug, pilot or tow", quiet.Reason);
        Assert.False(quiet.IsIgnored);

        _rig.Areas.SetQuietServicePairs(false);
        _rig.Run(8);
        Assert.Single(_rig.Alerts.Alerts);
        Assert.False(_rig.Encounters.HasQuiet);
    }

    [Fact]
    public void The_vessel_in_my_sector_is_named_first()
    {
        // NORDIC STAR comes first by name, but is east of the line.
        _rig.PutHarbour("west");
        _rig.Fixture.Report(WatchRig.Sprite, RouteTrafficFixture.At(WatchRig.Middle, 270, 1.3), 90, 12, "SEA SPRITE");
        _rig.Fixture.Report(WatchRig.Star, RouteTrafficFixture.At(WatchRig.Middle, 90, 0.9), 270, 12, "NORDIC STAR");
        _rig.Run(8);

        Assert.Equal("SEA SPRITE ↔ NORDIC STAR", Assert.Single(_rig.Alerts.Alerts).Name);
    }

    [Fact]
    public void The_tab_says_what_it_checks_while_clear()
    {
        _rig.PutHarbour();
        _rig.Fixture.Report(WatchRig.Sprite, WatchRig.Middle, 90, 12, "SEA SPRITE");
        _rig.Run(2);

        Assert.Equal("No close approaches in your sectors", _rig.Encounters.ClearTitle);
        Assert.StartsWith("Checking 1 moving vessel in Harbour against Standard", _rig.Encounters.ClearBody, StringComparison.Ordinal);

        _rig.Fixture.Inputs.ReceivingCount = 0;
        _rig.Run(1);
        Assert.Equal("Not watching", _rig.Encounters.ClearTitle);
    }

    [AvaloniaFact]
    public void The_tab_lists_the_pair_and_its_detail_acknowledges_and_ignores_it()
    {
        var panel = new WatchPanelViewModel(
            _rig.Areas, _rig.Encounters, _rig.Reports, _rig.Anchored, new WatchPanelActions { Editor = new WatchAreaEditor(_rig.Areas) });
        Alert("west");
        Assert.Equal(1, panel.Encounters.Count);
        panel.SelectedTab = WatchPanelViewModel.EncountersTab;
        using var host = ViewHost.Show(new WatchPanelView { DataContext = panel }, width: 420, height: 900);
        var row = Assert.Single(_rig.Encounters.Mine);
        Assert.Equal("Crossing · West", row.Detail);
        Assert.False(host.IsShown("Watch.Encounter"));
        Assert.False(host.IsShown("Watch.Encounters.Empty"));

        host.Click(host.Find<ListBoxItem>(i => ReferenceEquals(i.DataContext, row)));
        Assert.Equal(WatchRig.Pair, _rig.Selection.Pair);
        Assert.True(host.IsShown("Watch.Encounter"));
        Assert.Equal("Possible close approach · new", host.Find<TextBlock>("Watch.Encounter.Status").Text);
        Assert.Equal("West · Harbour", host.Find<TextBlock>("Watch.Encounter.Where").Text);
        Assert.Equal("Crossing", host.Find<TextBlock>("Watch.Encounter.Geometry").Text);

        host.Click(host.Find<Button>("Watch.Encounter.ShowOnChart"));
        Assert.Single(_rig.Centred);
        host.Click(host.Find<Button>("Watch.Encounter.Acknowledge"));
        Assert.Equal(0, panel.Encounters.Count);
        Assert.False(host.IsShown("Watch.Encounter.Acknowledge"));

        // The row and its selection stay while the values change.
        _rig.Run(3);
        host.Settle();
        Assert.Same(row, Assert.Single(_rig.Encounters.Mine));
        Assert.Equal(WatchRig.Pair, _rig.Selection.Pair);

        _rig.Encounters.IgnoreCommand.Execute(0);
        host.Settle();
        Assert.True(host.IsShown("Watch.Encounters.Empty"));
        Assert.Null(_rig.Selection.Pair);
        Assert.Equal("1 quiet pair", host.Find<TextBlock>("Watch.Encounters.QuietCount").Text);

        host.Click(host.Find<Button>("Watch.Encounters.ToggleQuiet"));
        host.Click(host.Find<Button>("Watch.Encounters.StopIgnoring"));
        _rig.Run(8);
        Assert.Equal(TrafficAlertResponse.New, Assert.Single(_rig.Alerts.Alerts).Response);
    }

    [AvaloniaFact]
    public void Another_sectors_pair_is_listed_apart_and_cant_be_acknowledged()
    {
        Alert("east");
        using var host = ViewHost.Show(new WatchEncountersView { DataContext = _rig.Encounters }, width: 420, height: 900);
        Assert.True(host.IsShown("Watch.Encounters.Others"));
        Assert.False(host.IsShown("Watch.Encounters.Mine"));

        host.Click(host.Find<ListBoxItem>(i => i.DataContext is WatchEncounterRow));
        Assert.Equal("Possible close approach · not your sector", host.Find<TextBlock>("Watch.Encounter.Status").Text);
        Assert.False(host.IsShown("Watch.Encounter.Acknowledge"));
        Assert.False(host.IsShown("Watch.Encounter.Mute"));
    }

    [AvaloniaFact]
    public void The_areas_tab_turns_quiet_service_craft_off()
    {
        _rig.PutHarbour();
        var panel = new WatchPanelViewModel(
            _rig.Areas, _rig.Encounters, _rig.Reports, _rig.Anchored, new WatchPanelActions { Editor = new WatchAreaEditor(_rig.Areas) })
        {
            SelectedTab = WatchPanelViewModel.AreasTab,
        };
        using var host = ViewHost.Show(new WatchPanelView { DataContext = panel }, width: 420, height: 900);

        host.Click(host.Find<CheckBox>("Watch.Areas.QuietServicePairs"));

        Assert.False(_rig.Areas.Current.QuietServicePairs);
    }

    [Fact]
    public void The_map_gets_the_pair_once_and_again_only_when_it_changes()
    {
        using var drawing = new WatchEncounterDrawing(_rig.Alerts, _rig.Selection, new RouteTrafficFixture.Utc());
        Assert.Null(drawing.Provider);
        var changes = 0;
        drawing.Changed += (_, _) => changes++;
        Alert("west");
        Assert.NotNull(drawing.Provider);
        Assert.Equal(1, changes);
        _rig.Run(5);
        Assert.Equal(1, changes);

        var approaches = _rig.Fixture.Layer.CurrentFeatures
            .Where(f => f.Id is "ais:11" or "ais:12")
            .Select(f => Assert.Single(drawing.Provider(f)))
            .ToList();
        Assert.Equal(2, approaches.Count);
        var label = Assert.Single(approaches, a => a.LinkLabel is not null).LinkLabel;
        Assert.Matches(@"^0\.\d\d NM · 14:0\d", label);
        Assert.All(approaches, a => Assert.False(a.IsSubdued || a.IsSelected));

        _rig.Selection.Select(WatchRig.Pair);
        Assert.Equal(2, changes);
        _rig.Areas.Remove("harbour");
        Assert.Null(drawing.Provider);
    }

    private void Alert(params string[] mySectors)
    {
        _rig.PutHarbour(mySectors);
        _rig.ReportCrossing();
        _rig.Run(8);
        Assert.NotEmpty(_rig.Alerts.Alerts.Concat(_rig.Alerts.OtherSectorAlerts));
    }
}
