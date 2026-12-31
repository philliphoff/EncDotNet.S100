using EncDotNet.S100.Addins.Host.HostServices;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Voyages;
using EncDotNet.S100.Viewer.Services.Watch;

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
    public void Read_populates_member_live_ukc_and_maps_ukc_and_grounding_alert_categories()
    {
        var now = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeClock(now);
        using var fleets = new FleetState(new ViewerSettings(), clock, static a => a());
        var fleet = fleets.CreateFleet("Tankers", "TNK");

        const uint mmsi = 257123456;
        var key = VesselKey.ForMmsi(mmsi);
        fleets.AddOrUpdateVessel(fleet.Id, new VesselProfile
        {
            Key = key,
            BoundMmsi = mmsi,
            Name = "MV Aurora",
            Draft = Depth.FromMetres(10.0),
        });

        var assessment = new LiveUkcAssessment
        {
            VesselId = TargetId.ForMmsi(mmsi).Value,
            EvaluatedAt = now,
            Draft = Depth.FromMetres(10.0),
            EffectiveRequiredUkc = Depth.FromMetres(1.0),
            AppliedSquat = new AppliedSquat(Depth.Zero, SquatSource.Fixed),
            UnderHull = new LiveUkcSample
            {
                Position = new GeoPosition(58.97, 5.73),
                WaterDepth = Depth.FromMetres(10.6),
                AppliedSquat = new AppliedSquat(Depth.Zero, SquatSource.Fixed),
                Clearance = Length.FromMetres(0.6),
                RequiredUkc = Depth.FromMetres(1.0),
                Band = ClearanceBand.Below,
                Basis = LiveUkcBasis.Adjusted,
            },
            MinimumCorridorClearance = Length.FromMetres(0.2),
            Findings =
            [
                new LiveUkcFinding
                {
                    Kind = LiveUkcFindingKind.LookAheadLand,
                    Severity = LiveUkcSeverity.Critical,
                    Position = new GeoPosition(58.98, 5.73),
                    TimeToReach = TimeSpan.FromSeconds(90),
                    Basis = LiveUkcBasis.ChartedOnly,
                    Summary = "Land ahead at 300 m (1m 30s)",
                },
                new LiveUkcFinding
                {
                    Kind = LiveUkcFindingKind.UnderHullUkcBreach,
                    Severity = LiveUkcSeverity.Critical,
                    Position = new GeoPosition(58.97, 5.73),
                    WaterDepth = Depth.FromMetres(10.6),
                    Clearance = Length.FromMetres(0.6),
                    RequiredUkc = Depth.FromMetres(1.0),
                    Basis = LiveUkcBasis.Adjusted,
                    Summary = "Under-hull UKC breach: 0.6 m (req 1.0 m)",
                },
            ],
            WorstSeverity = LiveUkcSeverity.Critical,
        };

        var fakeCompliance = new FakeWatchCompliance(TargetId.ForMmsi(mmsi), assessment);
        var alerts = new FleetAlert[]
        {
            new()
            {
                AlertId = "ukc-1",
                VesselKey = key,
                VesselName = "MV Aurora",
                FleetIds = [fleet.Id],
                Kind = FleetAlertKind.UkcBreach,
                Severity = FleetAlertSeverity.Critical,
                State = FleetAlertState.New,
                Title = "UKC breach",
                Summary = "MV Aurora: UKC 0.6 m (req 1.0 m)",
                RaisedAt = now,
                UpdatedAt = now,
            },
            new()
            {
                AlertId = "gnd-1",
                VesselKey = key,
                VesselName = "MV Aurora",
                FleetIds = [fleet.Id],
                Kind = FleetAlertKind.GroundingAhead,
                Severity = FleetAlertSeverity.Critical,
                State = FleetAlertState.New,
                Title = "Grounding ahead",
                Summary = "MV Aurora: grounding hazard ahead in 1m 30s",
                RaisedAt = now,
                UpdatedAt = now,
            },
        };

        var source = new ViewerFleetHostSource(
            fleets,
            voyages: null,
            risks: null,
            tracker: static () => null,
            alerts: () => alerts,
            compliance: fakeCompliance);

        var snapshot = source.Read();
        var member = Assert.Single(snapshot.Members);
        Assert.NotNull(member.LiveUkc);
        Assert.Equal(0.6, member.LiveUkc.UnderHullUkcMetres!.Value, 3);
        Assert.Equal(0.2, member.LiveUkc.MinimumLookAheadUkcMetres!.Value, 3);
        Assert.Equal(1.0, member.LiveUkc.RequiredUkcMetres!.Value, 3);
        Assert.True(member.LiveUkc.IsUkcBreach);
        Assert.True(member.LiveUkc.IsGroundingAhead);
        Assert.Equal(TimeSpan.FromSeconds(90), member.LiveUkc.TimeToReach);
        Assert.Equal("Land ahead at 300 m (1m 30s)", member.LiveUkc.HazardSummary);

        Assert.Contains(snapshot.Alerts, a => a.AlertId == "ukc-1" && a.Kind == HostFleetAlertCategory.UkcBreach);
        Assert.Contains(snapshot.Alerts, a => a.AlertId == "gnd-1" && a.Kind == HostFleetAlertCategory.GroundingAhead);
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

    private sealed class FakeWatchCompliance(TargetId vesselId, LiveUkcAssessment assessment) : IWatchCompliance
    {
        public IReadOnlyList<ComplianceViolation> Current => [];

        public ComplianceZoneSet Zones => ComplianceZoneSet.Empty;

        public ComplianceOptions Options => ComplianceOptions.Default;

        public bool IsEnabled => true;

        public bool HasZones => false;

        public bool HasLiveUkcSources => true;

        public IReadOnlyList<LiveUkcAssessment> LiveUkcAssessments => [assessment];

        public IReadOnlyList<LiveUkcAlert> LiveUkcAlerts => [];

        public event EventHandler? Changed { add { } remove { } }

        public LiveUkcAssessment? GetLiveUkc(TargetId id) => id == vesselId ? assessment : null;

        public void UpdateOptions(ComplianceOptions options) { }

        public void UpdateSettings(ComplianceSettings settings) { }

        public void EvaluateNow() { }

        public bool RecordAcknowledged(ComplianceViolation violation) => false;
    }
}
