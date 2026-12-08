using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services.RouteTraffic;

namespace EncDotNet.S100.Viewer.Tests.RouteTraffic;

/// <summary><see cref="RouteTrafficService"/>: which vessels it lists, and when it can't say.</summary>
public sealed class RouteTrafficServiceTests
{
    [Fact]
    public async Task Vessels_are_listed_soonest_first_with_their_leg()
    {
        await using var f = new RouteTrafficFixture();
        f.ReportLaterCrossing();
        f.ReportCrossing();

        var traffic = f.Next();

        Assert.Equal(RouteTrafficState.Live, traffic.State);
        Assert.Equal(0, traffic.LegIndex);
        Assert.Equal(["GREY LANTERN", "HOLM PASSAGE"], traffic.Vessels.Select(v => v.Name));
        Assert.All(traffic.Vessels, v => Assert.Equal(1, v.Approach.LegIndex));
        Assert.InRange(traffic.Vessels[0].Approach.Tcpa.TotalMinutes, 9.5, 10.5);
        Assert.Equal(AisShipTypeClass.Cargo, traffic.Vessels[0].ShipTypeClass);
        Assert.Equal(2, traffic.VesselsChecked);
        Assert.Equal(6, traffic.DistanceChecked.TotalNauticalMiles, 3);
        Assert.True(traffic.IsOwnShipSimulated);
    }

    [Fact]
    public async Task It_updates_every_few_seconds_not_with_each_report()
    {
        await using var f = new RouteTrafficFixture();
        f.Next();
        var changes = 0;
        f.Service.Changed += (_, _) => changes++;

        f.ReportCrossing();
        f.ReportLaterCrossing();
        f.Clock.Advance(RouteTrafficService.Interval - TimeSpan.FromMilliseconds(1));
        Assert.Equal(0, changes);

        f.Clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, changes);
        Assert.Equal(2, f.Current.Vessels.Count);
    }

    [Fact]
    public async Task The_limit_is_the_close_approach_limit_at_any_time_in_the_next_30_minutes()
    {
        await using var f = new RouteTrafficFixture();
        // 0.35 NM behind own ship on the second leg, in 20 minutes: beyond Harbour's 0.2 NM and 6 minutes.
        f.Report(2, RouteTrafficFixture.At(RouteTrafficFixture.At(RouteTrafficFixture.Turn, 90, 2.5), 180, 4), 0, 12);
        Assert.Single(f.Next().Vessels);

        f.Traffic.Update(s => s with { Preset = CloseApproachPreset.Harbour });
        var harbour = f.Next();
        Assert.Empty(harbour.Vessels);
        Assert.Equal(1, harbour.VesselsChecked);
        Assert.Equal(0.2, harbour.Limit.TotalNauticalMiles, 6);

        f.ReportCrossing(mmsi: 4);
        Assert.Equal(4u, Assert.Single(f.Next().Vessels).Mmsi);
    }

    [Fact]
    public async Task Alerts_being_off_doesnt_matter()
    {
        await using var f = new RouteTrafficFixture();
        f.Traffic.Update(s => s with { AlertsEnabled = false });
        f.ReportCrossing();

        Assert.Single(f.Next().Vessels);
    }

    [Fact]
    public async Task Stationary_vessels_follow_the_setting()
    {
        await using var f = new RouteTrafficFixture();
        f.Report(2, RouteTrafficFixture.At(RouteTrafficFixture.Turn, 90, 2), 0, 0, status: AisNavigationStatus.AtAnchor);
        Assert.Empty(f.Next().Vessels);

        f.Traffic.Update(s => s with { IncludeStationary = true });
        Assert.True(Assert.Single(f.Next().Vessels).IsStationary);
    }

    [Fact]
    public async Task Own_ships_transponder_and_the_followed_vessel_are_left_out()
    {
        await using var f = new RouteTrafficFixture();
        f.ReportCrossing(mmsi: 2, isOwnVessel: true);
        f.ReportCrossing(mmsi: 3);
        f.Followed = 3;

        var traffic = f.Next();
        Assert.Empty(traffic.Vessels);
        Assert.Equal(0, traffic.VesselsChecked);

        f.Followed = null;
        Assert.Equal(3u, Assert.Single(f.Next().Vessels).Mmsi);
    }

    [Fact]
    public async Task Without_ais_targets_or_a_leg_there_is_nothing_to_say()
    {
        await using var noLayer = new RouteTrafficFixture(layerAdded: false);
        Assert.Equal(RouteTrafficState.None, noLayer.Next().State);
        noLayer.Session.Attach(noLayer.Layer);
        Assert.Equal(RouteTrafficState.Live, noLayer.Next().State);

        noLayer.Routes.Routes.CreateRoute("Empty");
        Assert.Equal(RouteTrafficState.None, noLayer.Next().State);
    }

    [Fact]
    public async Task Each_missing_input_has_its_state()
    {
        await using var f = new RouteTrafficFixture(simulated: false);
        f.ReportCrossing();
        f.OwnShipLayer.IsEnabled = false;
        Assert.Equal(RouteTrafficState.OwnShipOff, f.Next().State);

        f.OwnShipLayer.IsEnabled = true;
        f.Inputs.Silence(f.Clock.GetUtcNow() - TimeSpan.FromMinutes(12));
        var silent = f.Next();
        Assert.Equal(RouteTrafficState.NotReceiving, silent.State);
        Assert.Empty(silent.Vessels);
        Assert.NotNull(silent.LastReceivedAt);

        f.Inputs.ReceivingCount = 1;
        f.Sail(RouteTrafficFixture.At(RouteTrafficFixture.Turn, 180, 1), 0, knots: 0.2);
        Assert.Equal(RouteTrafficState.NotUnderWay, f.Next().State);

        // 0.3 NM off the leg, beyond the 0.25 NM it has without a limit of its own.
        f.Sail(RouteTrafficFixture.At(RouteTrafficFixture.At(RouteTrafficFixture.Turn, 180, 1), 90, 0.3), 0);
        Assert.Equal(RouteTrafficState.NotOnRoute, f.Next().State);
        Assert.False(f.Current.IsOwnShipSimulated);
    }

    [Fact]
    public async Task The_legs_own_cross_track_limit_counts()
    {
        await using var f = new RouteTrafficFixture();
        f.Sail(RouteTrafficFixture.At(RouteTrafficFixture.At(RouteTrafficFixture.Turn, 180, 1), 90, 0.3), 0);
        f.Route.SetPassageValue(RoutePassageField.StarboardCrossTrack, 0.4 * 1852);
        Assert.Equal(RouteTrafficState.Live, f.Next().State);

        f.Route.SetPassageValue(RoutePassageField.StarboardCrossTrack, 0.1 * 1852);
        Assert.Equal(RouteTrafficState.NotOnRoute, f.Next().State);
    }

    [Fact]
    public async Task Switching_routes_clears_the_other_routes_vessels_at_once()
    {
        await using var f = new RouteTrafficFixture();
        f.ReportCrossing();
        f.Next();
        f.Service.Select(2);
        var seen = new List<RouteTrafficState>();
        f.Service.Changed += (_, _) => seen.Add(f.Current.State);

        var other = f.Routes.Routes.CreateRoute("Other");

        Assert.Empty(f.Current.Vessels);
        Assert.Null(f.Service.SelectedMmsi);
        Assert.Equal(RouteTrafficState.None, Assert.Single(seen));

        f.Routes.Routes.SetActiveRoute(f.Route);
        f.Clock.Advance(TimeSpan.Zero);
        Assert.Single(f.Current.Vessels);
        Assert.NotSame(other, f.Routes.Routes.ActiveRoute);
    }

    [Fact]
    public async Task A_lost_vessel_is_left_out()
    {
        await using var f = new RouteTrafficFixture();
        f.ReportCrossing();
        Assert.Single(f.Next().Vessels);

        f.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Empty(f.Current.Vessels);
    }
}
