using EncDotNet.S100.Addins.Host.HostServices;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Voyages;

namespace EncDotNet.S100.Viewer.Tests.Addins;

/// <summary>
/// SoundCharts' source for <c>host.fleet.v1</c> (<see cref="ViewerFleetHostSource"/>)
/// and <see cref="AddinCapabilityLabels"/> host-service descriptions (#2224).
/// </summary>
public sealed class ViewerFleetHostSourceTests
{
    [Fact]
    public void Read_maps_fleets_deduplicated_members_kinematics_voyages_and_alerts()
    {
        var now = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeClock(now);
        var settings = new ViewerSettings();
        using var fleets = new FleetState(settings, clock, static a => a());
        var tracker = new TargetTracker(TargetTrackerOptions.Default, clock);

        var fleetA = fleets.CreateFleet("North Sea", "NS");
        var fleetB = fleets.CreateFleet("Chartered", "CH");

        var auroraImo = new ImoNumber(9074729);
        var auroraKey = VesselKey.ForImo(auroraImo);
        var aurora = new VesselProfile
        {
            Key = auroraKey,
            Imo = auroraImo,
            BoundMmsi = 257123456,
            Name = "MV Aurora",
            CallSign = "LA1234",
            Draft = Depth.FromMetres(8.0),
        };
        fleets.AddOrUpdateVessel(fleetA.Id, aurora);
        fleets.AddOrUpdateVessel(fleetB.Id, aurora);

        var borealisKey = VesselKey.ForMmsi(366999111);
        fleets.AddOrUpdateVessel(fleetA.Id, new VesselProfile
        {
            Key = borealisKey,
            BoundMmsi = 366999111,
            Name = "MV Borealis",
        });

        tracker.Ingest(new TargetObservation
        {
            Id = TargetId.ForMmsi(257123456),
            SourceId = "ais-sim",
            Timestamp = now.AddSeconds(-10),
            Position = new GeoPosition(58.97, 5.73),
            CourseOverGround = Angle.FromDegrees(90),
            SpeedOverGround = Speed.FromKnots(12),
            Heading = Angle.FromDegrees(89),
        });
        fleets.Monitor.IngestStaticMetadata(new VesselStaticMetadata
        {
            Mmsi = 257123456,
            Imo = auroraImo,
            Draught = Depth.FromMetres(9.1),
            ObservedAt = now.AddSeconds(-10),
        });

        var routes = new RoutesService(new ClockViewTime(clock));
        var route = routes.Routes.CreateRoute("North Passage");
        route.AppendWaypoint(new GeoPosition(58.97, 5.70));
        route.AppendWaypoint(new GeoPosition(58.97, 5.90));

        using var voyages = new VoyageBindingService(
            routes,
            fleets,
            () => tracker,
            saved: null,
            persist: static _ => { },
            time: clock,
            post: static a => a(),
            start: false);
        voyages.Assign(auroraKey, route);
        voyages.EvaluateNow();

        var sampleAlert = new FleetAlert
        {
            AlertId = "alert-1",
            VesselKey = auroraKey,
            VesselName = "MV Aurora",
            FleetIds = [fleetA.Id, fleetB.Id],
            Kind = FleetAlertKind.DraftDiscrepancy,
            Severity = FleetAlertSeverity.Warning,
            State = FleetAlertState.New,
            Title = "Draft discrepancy",
            Summary = "Reported 9.1 m vs configured 8.0 m.",
            Position = new GeoPosition(58.97, 5.73),
            RouteId = route.Id,
            RouteName = route.Name,
            RaisedAt = now.AddMinutes(-1),
            UpdatedAt = now,
        };

        var source = new ViewerFleetHostSource(
            fleets,
            voyages,
            risks: null,
            () => tracker,
            alerts: () => [sampleAlert]);

        var snapshot = source.Read();

        Assert.Equal(2, snapshot.Fleets.Count);
        Assert.Equal("North Sea", snapshot.Fleets[0].Name);
        Assert.Equal(2, snapshot.Fleets[0].VesselCount);
        Assert.Equal(1, snapshot.Fleets[0].LiveCount);
        Assert.Equal(1, snapshot.Fleets[0].UnheardCount);

        // MV Aurora appears in both fleets but is deduplicated in Members with both FleetIds.
        Assert.Equal(2, snapshot.Members.Count);
        var auroraMember = snapshot.Members.Single(m => m.VesselKey == auroraKey.Value);
        Assert.Equal([fleetA.Id, fleetB.Id], auroraMember.FleetIds);
        Assert.Equal(9074729, auroraMember.Imo);
        Assert.Equal(257123456u, auroraMember.Mmsi);
        Assert.Equal("MV Aurora", auroraMember.Name);
        Assert.Equal(HostFleetPresence.Live, auroraMember.Presence);
        Assert.Equal(58.97, auroraMember.Latitude);
        Assert.Equal(5.73, auroraMember.Longitude);
        Assert.Equal(90, auroraMember.CourseOverGroundDegrees);
        Assert.Equal(12, auroraMember.SpeedOverGroundKnots);
        Assert.True(auroraMember.HasDraftDiscrepancy);
        Assert.Equal(1.1, auroraMember.DraftDiscrepancyMetres ?? 0, 3);

        var voyage = Assert.Single(snapshot.Voyages);
        Assert.Equal(auroraKey.Value, voyage.VesselKey);
        Assert.Equal(route.Id, voyage.RouteId);
        Assert.Equal("North Passage", voyage.RouteName);
        Assert.Equal(HostFleetVoyagePhase.OnTrack, voyage.Status);
        Assert.NotNull(voyage.DistanceToGoMetres);

        var alert = Assert.Single(snapshot.Alerts);
        Assert.Equal("alert-1", alert.AlertId);
        Assert.Equal(HostFleetAlertCategory.DraftDiscrepancy, alert.Kind);
        Assert.Equal(HostFleetAlertUrgency.Warning, alert.Severity);
        Assert.Equal(HostFleetAlertLifecycle.New, alert.State);
    }

    [Fact]
    public void Changed_fires_on_fleet_or_alert_updates_and_ignores_unchanged_refreshes()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero));
        using var fleets = new FleetState(new ViewerSettings(), clock, static a => a());
        IReadOnlyList<FleetAlert> activeAlerts = [];
        EventHandler? alertChanged = null;
        var source = new ViewerFleetHostSource(
            fleets,
            voyages: null,
            risks: null,
            tracker: static () => null,
            alerts: () => activeAlerts,
            subscribeAlerts: h => alertChanged += h);

        var notifications = 0;
        source.Changed += (_, _) => notifications++;

        Assert.Empty(source.Read().Fleets);
        Assert.Equal(0, notifications);

        // No-op refresh shouldn't fire Changed.
        source.Refresh();
        Assert.Equal(0, notifications);

        fleets.CreateFleet("Coastal");
        Assert.Equal(1, notifications);
        Assert.Single(source.Read().Fleets);

        activeAlerts =
        [
            new FleetAlert
            {
                AlertId = "a1",
                VesselKey = VesselKey.ForMmsi(123456789),
                Kind = FleetAlertKind.VesselSilent,
                Severity = FleetAlertSeverity.Info,
                State = FleetAlertState.New,
                Title = "Silent",
                Summary = "Vessel became silent.",
                RaisedAt = clock.GetUtcNow(),
                UpdatedAt = clock.GetUtcNow(),
            },
        ];
        alertChanged?.Invoke(this, EventArgs.Empty);
        Assert.Equal(2, notifications);
        Assert.Single(source.Read().Alerts);
    }

    [Fact]
    public void AddinCapabilityLabels_describes_host_fleet_v1()
    {
        var label = AddinCapabilityLabels.DescribeHostService(AddinHostServices.FleetV1);

        Assert.Equal($"{Strings.Addins_HostService_FleetV1} ({AddinHostServices.FleetV1})", label);
        Assert.False(string.IsNullOrWhiteSpace(Strings.Addins_HostService_FleetV1));
    }

    private sealed class FakeClock(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }
}
