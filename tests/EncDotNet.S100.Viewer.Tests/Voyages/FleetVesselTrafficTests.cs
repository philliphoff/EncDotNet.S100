using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.RouteTraffic;
using static EncDotNet.S100.Viewer.Tests.RouteTraffic.RouteTrafficFixture;

namespace EncDotNet.S100.Viewer.Tests.Voyages;

/// <summary>
/// Traffic ahead for a fleet vessel (#2151): with a fleet vessel selected whose
/// route is the active route, the prediction is made along that vessel's
/// remaining route instead of own ship's.
/// </summary>
public sealed class FleetVesselTrafficTests
{
    [Fact]
    public async Task A_selected_fleet_vessel_on_the_active_route_is_followed_instead_of_own_ship()
    {
        await using var rig = new VoyageRig();
        var selection = new SelectedVessel();
        using var traffic = new RouteTrafficService(
            rig.Traffic.Routes,
            rig.Traffic.Session,
            rig.Traffic.Inputs,
            rig.Traffic.Traffic,
            rig.Traffic.OwnShip,
            rig.Traffic.OwnShipLayer,
            () => null,
            rig.Traffic.Clock,
            static action => action(),
            rig.Service,
            selection);
        rig.Service.Assign(VoyageRig.Aurora, rig.Route);

        // MV AURORA 1 NM up the first leg; own ship is 4 NM up it, both northbound.
        rig.Traffic.Report(VoyageRig.AuroraMmsi, At(Start, 0, 1), 0, 12, "MV AURORA");
        // Southbound 3 NM up the leg: meets MV AURORA head-on, but is behind own ship.
        rig.Traffic.Report(2, At(Start, 0, 3), 180, 12, "GREY LANTERN");

        rig.Traffic.Clock.Advance(RouteTrafficService.Interval);
        Assert.Null(traffic.Current.SubjectName);
        Assert.DoesNotContain(traffic.Current.Vessels, v => v.Name == "GREY LANTERN");

        selection.Select(VoyageRig.AuroraMmsi);
        rig.Traffic.Clock.Advance(RouteTrafficService.Interval);

        Assert.Equal(RouteTrafficState.Live, traffic.Current.State);
        Assert.Equal("MV AURORA", traffic.Current.SubjectName);
        Assert.False(traffic.Current.IsOwnShipSimulated);
        var met = Assert.Single(traffic.Current.Vessels);
        Assert.Equal("GREY LANTERN", met.Name);
        Assert.InRange(met.Approach.Tcpa.TotalMinutes, 4.5, 5.5);

        // A vessel that isn't on the active route leaves Traffic ahead with own ship.
        rig.Service.Unassign(VoyageRig.Aurora);
        rig.Traffic.Clock.Advance(RouteTrafficService.Interval);
        Assert.Null(traffic.Current.SubjectName);
    }
}
