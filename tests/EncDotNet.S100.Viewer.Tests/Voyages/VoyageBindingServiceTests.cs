using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services.Voyages;
using EncDotNet.S100.Viewer.Tests.RouteTraffic;

namespace EncDotNet.S100.Viewer.Tests.Voyages;

/// <summary>
/// <see cref="VoyageBindingService"/> (#2151): assigning routes to fleet vessels,
/// keeping them across restarts, dropping them with their route or vessel,
/// offering a received route to the vessel it names, and following the voyages.
/// </summary>
public sealed class VoyageBindingServiceTests
{
    [Fact]
    public async Task An_assignment_is_saved_and_finds_its_planned_route_by_id_after_a_restart()
    {
        await using var rig = new VoyageRig();
        var changes = 0;
        rig.Service.BindingsChanged += (_, _) => changes++;

        rig.Service.Assign(VoyageRig.Aurora, rig.Route);

        Assert.Equal(1, changes);
        Assert.Same(rig.Route, rig.Service.RouteOf(VoyageRig.Aurora));
        Assert.Equal([VoyageRig.Aurora], rig.Service.VesselsOn(rig.Route));
        var saved = Assert.Single(Assert.IsType<VoyageSettings>(rig.Saved).Voyages);
        Assert.Equal(VoyageRig.Aurora.Value, saved.VesselKey);
        Assert.Equal(rig.Route.Id, saved.RouteId);
        Assert.Null(saved.RouteFilePath);
        Assert.Equal("Outer passage", saved.RouteName);

        using var restarted = rig.Create(rig.Saved);
        Assert.Same(rig.Route, restarted.RouteOf(VoyageRig.Aurora));
    }

    [Fact]
    public async Task A_received_route_is_found_by_its_file_and_waits_until_it_opens()
    {
        await using var rig = new VoyageRig();
        var path = Path.Combine(Path.GetTempPath(), "voyage-rtz", "outer.rtz");
        var received = Received(path);
        rig.Traffic.Routes.Routes.Add(received);
        rig.Service.Assign(VoyageRig.Aurora, received);
        Assert.Equal(path, Assert.Single(rig.Saved!.Voyages).RouteFilePath);

        // After a restart the route file opens later, as a new route with another id.
        rig.Service.Dispose();
        rig.Traffic.Routes.Routes.Remove(received);
        using var restarted = rig.Create(rig.Saved);
        Assert.Null(restarted.RouteOf(VoyageRig.Aurora));
        Assert.NotNull(restarted.BindingOf(VoyageRig.Aurora));

        var reopened = Received(path, id: "another-id");
        rig.Traffic.Routes.Routes.Add(reopened);

        Assert.Same(reopened, restarted.RouteOf(VoyageRig.Aurora));
    }

    [Fact]
    public async Task Closing_or_deleting_the_route_drops_the_assignment()
    {
        await using var rig = new VoyageRig();
        rig.Service.Assign(VoyageRig.Aurora, rig.Route);

        rig.Traffic.Routes.Routes.Remove(rig.Route);

        Assert.Null(rig.Service.BindingOf(VoyageRig.Aurora));
        Assert.Empty(rig.Saved!.Voyages);
    }

    [Fact]
    public async Task A_vessel_that_leaves_every_fleet_loses_its_route()
    {
        await using var rig = new VoyageRig();
        rig.Service.Assign(VoyageRig.Aurora, rig.Route);

        rig.Fleets.RemoveVessel(rig.Fleet.Id, VoyageRig.Aurora);

        Assert.Null(rig.Service.BindingOf(VoyageRig.Aurora));
        Assert.Empty(rig.Saved!.Voyages);
    }

    [Fact]
    public async Task Only_a_fleet_vessel_can_be_assigned_an_open_route_with_a_leg()
    {
        await using var rig = new VoyageRig();
        Assert.Throws<ArgumentException>(() => rig.Service.Assign(VesselKey.ForMmsi(999), rig.Route));
        Assert.Throws<ArgumentException>(() => rig.Service.Assign(VoyageRig.Aurora, new Route(name: "Not open")));
        var empty = rig.Traffic.Routes.Routes.CreateRoute("Empty");
        Assert.Throws<ArgumentException>(() => rig.Service.Assign(VoyageRig.Aurora, empty));
    }

    [Fact]
    public async Task A_vessel_on_its_route_is_on_track_and_one_that_leaves_it_goes_off_track()
    {
        await using var rig = new VoyageRig();
        rig.Service.Assign(VoyageRig.Aurora, rig.Route);
        var onRoute = RouteTrafficFixture.At(RouteTrafficFixture.Start, 0, 2);

        rig.Report(onRoute, 0);

        var assessment = Assert.IsType<VoyageAssessment>(rig.Service.AssessmentOf(VoyageRig.Aurora));
        Assert.Equal(VoyageStatus.OnTrack, assessment.Status);
        Assert.Equal(13, assessment.DistanceToGo.TotalNauticalMiles, 1);
        Assert.NotNull(rig.Service.PositionOf(VoyageRig.Aurora));

        // 0.5 NM to starboard, past the default limit, for longer than it must stay.
        // Reached in time at 12 kn, so the tracker takes the fix.
        rig.Traffic.Clock.Advance(TimeSpan.FromMinutes(4));
        var off = RouteTrafficFixture.At(RouteTrafficFixture.At(RouteTrafficFixture.Start, 0, 2.6), 90, 0.5);
        rig.Report(off, 0);
        rig.Traffic.Clock.Advance(VoyageThresholds.Default.OffTrackDwell + TimeSpan.FromSeconds(1));
        rig.Report(RouteTrafficFixture.At(off, 0, 0.1), 0);

        assessment = Assert.IsType<VoyageAssessment>(rig.Service.AssessmentOf(VoyageRig.Aurora));
        Assert.Equal(VoyageStatus.OffTrack, assessment.Status);
        Assert.InRange(assessment.CrossTrack.TotalNauticalMiles, 0.45, 0.55);
    }

    [Fact]
    public async Task Unassigning_ends_the_voyage()
    {
        await using var rig = new VoyageRig();
        rig.Service.Assign(VoyageRig.Aurora, rig.Route);
        rig.Report(RouteTrafficFixture.At(RouteTrafficFixture.Start, 0, 2), 0);
        Assert.NotNull(rig.Service.AssessmentOf(VoyageRig.Aurora));

        Assert.True(rig.Service.Unassign(VoyageRig.Aurora));

        Assert.Null(rig.Service.AssessmentOf(VoyageRig.Aurora));
        Assert.Empty(rig.Service.Monitor.Assignments);
        Assert.False(rig.Service.Unassign(VoyageRig.Aurora));
    }

    [Theory]
    [InlineData("9074729", null)]
    [InlineData("IMO 9074729", null)]
    [InlineData(null, "5")]
    public async Task Opening_a_received_route_that_names_a_fleet_vessel_offers_to_assign_it(string? imo, string? mmsi)
    {
        await using var rig = new VoyageRig();
        var received = Received(Path.Combine(Path.GetTempPath(), "voyage-rtz", "named.rtz"));
        received.Info.Vessel = new RouteVesselInfo { Imo = imo, Mmsi = mmsi };

        rig.Traffic.Routes.Routes.Add(received);

        var offer = Assert.Single(rig.Notifications.Active);
        Assert.Contains("MV AURORA", offer.Message, StringComparison.Ordinal);
        Assert.Null(rig.Service.BindingOf(VoyageRig.Aurora));
        offer.Actions[0].Command.Execute(null);
        Assert.Same(received, rig.Service.RouteOf(VoyageRig.Aurora));
    }

    [Fact]
    public async Task A_received_route_naming_no_fleet_vessel_or_already_assigned_is_not_offered()
    {
        await using var rig = new VoyageRig();
        var stranger = Received(Path.Combine(Path.GetTempPath(), "voyage-rtz", "stranger.rtz"));
        stranger.Info.Vessel = new RouteVesselInfo { Imo = "9305582" };
        rig.Traffic.Routes.Routes.Add(stranger);
        Assert.Empty(rig.Notifications.Active);

        // A planned route isn't offered: it wasn't received for a vessel.
        var planned = rig.Traffic.Routes.Routes.CreateRoute("Planned");
        planned.AppendWaypoint(RouteTrafficFixture.Start);
        planned.AppendWaypoint(RouteTrafficFixture.Turn);
        planned.Info.Vessel = new RouteVesselInfo { Mmsi = "5" };
        Assert.Empty(rig.Notifications.Active);
    }

    [Fact]
    public async Task A_received_route_is_matched_by_imo_before_mmsi()
    {
        await using var rig = new VoyageRig();
        rig.Fleets.AddOrUpdateVessel(rig.Fleet.Id, new VesselProfile
        {
            Key = VesselKey.ForMmsi(7),
            BoundMmsi = 7,
            Name = "HARBOUR HAWK",
        });

        Assert.Null(VoyageBindingService.MatchFleetVessel(null, rig.Fleets));
        Assert.Equal("MV AURORA", VoyageBindingService.MatchFleetVessel(new RouteVesselInfo { Imo = "9074729", Mmsi = "7" }, rig.Fleets)?.Name);
        Assert.Equal("HARBOUR HAWK", VoyageBindingService.MatchFleetVessel(new RouteVesselInfo { Imo = "9305582", Mmsi = "7" }, rig.Fleets)?.Name);
        Assert.Null(VoyageBindingService.MatchFleetVessel(new RouteVesselInfo { Imo = "not a number", Mmsi = "8" }, rig.Fleets));
    }

    private static Route Received(string path, string id = "received-route")
    {
        var route = new Route(id, "Received passage");
        route.AppendWaypoint(RouteTrafficFixture.Start);
        route.AppendWaypoint(RouteTrafficFixture.Turn);
        route.MarkReceived(new RouteSource(RouteSourceFormats.Rtz, "1.2", path, null, null, null), RouteDisplayMode.Planning);
        return route;
    }
}
