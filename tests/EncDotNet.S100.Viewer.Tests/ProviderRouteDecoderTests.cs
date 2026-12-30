using System.Text;
using EncDotNet.S100.Addins.Fleet;
using EncDotNet.S100.Addins.Routes;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S421;
using EncDotNet.S100.Routes.Rtz;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Routing.Persistence;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Voyages;

namespace EncDotNet.S100.Viewer.Tests;

public sealed class ProviderRouteDecoderTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Decode_structured_route_maps_waypoints_legs_defaults_and_metadata()
    {
        var contributed = new AddinContributedRoute(
            routeId: "ps-north",
            name: "Puget Sound Northbound",
            edition: 3,
            group: "Standard Passages",
            category: AddinRouteCategory.Standard,
            tags: ["ferry", "night-approved"],
            fleetIds: ["fleet-puget"],
            isBidirectional: true,
            author: "Marine Ops",
            description: "Primary northbound passage.",
            departurePortId: "USSEA",
            arrivalPortId: "USPAE",
            updatedAt: Now.AddHours(-2),
            defaults: new AddinRoutePassageDefaults(
                PlannedSpeedKnots: 12.0,
                PortCrossTrackMetres: 185,
                StarboardCrossTrackMetres: 185,
                DraftMetres: 6.5,
                RequiredUkcMetres: 1.5),
            waypoints:
            [
                new AddinRouteWaypoint(new GeoPosition(47.60, -122.35), Number: 1, Name: "Elliott Bay", Fixed: true, TurnRadiusNm: 0.3),
                new AddinRouteWaypoint(new GeoPosition(47.70, -122.42), Number: 2, Name: "West Point", TurnRadiusNm: 0.4),
                new AddinRouteWaypoint(new GeoPosition(47.82, -122.40), Number: 3, Name: "Point Wells"),
            ],
            legs:
            [
                new AddinRouteLeg(Geometry: AddinRouteLegGeometry.Loxodrome, PlannedSpeedKnots: 12.0, Note: "Harbor transit"),
                new AddinRouteLeg(Geometry: AddinRouteLegGeometry.Geodesic, PlannedSpeedKnots: 14.5, SafetyContourMetres: 15.0),
            ]);

        var route = ProviderRouteDecoder.Decode("src-1", "Ops Catalog", contributed, Now);

        Assert.NotNull(route);
        Assert.Equal("provider:src-1:ps-north", route.Id);
        Assert.True(route.IsReadOnly);
        Assert.Equal(RouteDisplayMode.Planning, route.DisplayMode);
        Assert.Equal("Puget Sound Northbound", route.Name);
        Assert.Equal("Marine Ops", route.Info.Author);
        Assert.Equal("USSEA", route.Info.DeparturePortId);
        Assert.Equal("USPAE", route.Info.ArrivalPortId);

        Assert.NotNull(route.Source);
        Assert.Equal(RouteSourceKind.Provider, route.Source.Kind);
        Assert.Equal(RouteSourceFormats.Provider, route.Source.Format);
        Assert.Equal("src-1", route.Source.ProviderId);
        Assert.Equal("Ops Catalog", route.Source.ProviderName);
        Assert.Equal("ps-north", route.Source.RouteId);
        Assert.Equal(3, route.Source.Edition);
        Assert.Equal("Standard Passages", route.Source.Group);
        Assert.Equal("Standard", route.Source.Category);
        Assert.Equal(["ferry", "night-approved"], route.Source.Tags);
        Assert.Equal(["fleet-puget"], route.Source.FleetIds);
        Assert.True(route.Source.IsBidirectional);
        Assert.False(route.Source.IsStale);
        Assert.Equal("provider|src-1|ps-north", route.Source.CheckSettingsKey);

        Assert.Equal(3, route.Waypoints.Count);
        Assert.Equal("Elliott Bay", route.Waypoints[0].Name);
        Assert.True(route.Waypoints[0].Fixed);
        Assert.Equal(0.3, route.Waypoints[0].TurnRadiusNm);

        Assert.Equal(12.0, route.Passage.SpeedKnots);
        Assert.Equal(6.5, route.Passage.DraftMeters);
        Assert.Equal(1.5, route.Passage.RequiredUkcMeters);
        // Leg 0 speed equals passage speed -> not stored as redundant override.
        Assert.Null(route.Legs[0].PlannedSpeedKnots);
        Assert.Equal("Harbor transit", route.Legs[0].Note);
        // Leg 1 speed differs -> stored as leg override.
        Assert.Equal(14.5, route.Legs[1].PlannedSpeedKnots);
        Assert.Equal(RouteLegGeometryType.Geodesic, route.Legs[1].GeometryType);
        Assert.Equal(15.0, route.Legs[1].SafetyContourMeters);
    }

    [Fact]
    public void Decode_rtz_xml_overlays_catalog_metadata_and_preserves_rtz()
    {
        var sourceRoute = new Route(null, "Internal RTZ Name");
        sourceRoute.AppendWaypoint(new GeoPosition(47.60, -122.35));
        sourceRoute.AppendWaypoint(new GeoPosition(47.72, -122.42));
        var rtz = RouteRtzMapping.ToRtz(sourceRoute);
        using var ms = new MemoryStream();
        RtzWriter.Write(rtz, ms);
        var xml = Encoding.UTF8.GetString(ms.ToArray());

        var contributed = new AddinContributedRoute(
            routeId: "rtz-1",
            name: "Catalog RTZ Passage",
            edition: 2,
            group: "RTZ Catalog",
            rtzXml: xml);

        var decoded = ProviderRouteDecoder.Decode("src-rtz", "RTZ Source", contributed, Now);

        Assert.NotNull(decoded);
        Assert.Equal("provider:src-rtz:rtz-1", decoded.Id);
        Assert.Equal("Catalog RTZ Passage", decoded.Name);
        Assert.Equal(RouteSourceKind.Provider, decoded.Source!.Kind);
        Assert.Equal(RouteSourceFormats.Rtz, decoded.Source.Format);
        Assert.Equal(RouteDisplayMode.Planning, decoded.DisplayMode);
        Assert.Equal(2, decoded.Waypoints.Count);
        Assert.NotNull(decoded.Preserved);
    }

    [Fact]
    public void Decode_s421_payload_decodes_route_in_planning_mode_and_preserves_s421()
    {
        var sourceRoute = new Route("orig-s421", "S-421 Passage");
        sourceRoute.AppendWaypoint(new GeoPosition(47.60, -122.35));
        sourceRoute.AppendWaypoint(new GeoPosition(47.72, -122.42));
        var s421 = RouteS421Mapping.ToS421(sourceRoute);
        var bytes = S421DatasetWriter.ToBytes(s421);

        var contributed = new AddinContributedRoute(
            routeId: "s421-1",
            name: "Catalog S-421 Passage",
            edition: 5,
            s421Payload: bytes);

        var decoded = ProviderRouteDecoder.Decode("src-s421", "S-421 Source", contributed, Now);

        Assert.NotNull(decoded);
        Assert.Equal("provider:src-s421:s421-1", decoded.Id);
        Assert.Equal("Catalog S-421 Passage", decoded.Name);
        Assert.Equal(RouteSourceKind.Provider, decoded.Source!.Kind);
        Assert.Equal(RouteSourceFormats.S421, decoded.Source.Format);
        Assert.Equal(5, decoded.Source.Edition);
        Assert.Equal(RouteDisplayMode.Planning, decoded.DisplayMode);
        Assert.Equal(2, decoded.Waypoints.Count);
        Assert.NotNull(decoded.Preserved);
    }

    [Fact]
    public void VoyageBindingService_decodes_s421_payload_on_fleet_provider_voyage()
    {
        var routes = new RoutesService(new StaticViewTime(Now));
        using var fleets = new FleetState(new ViewerSettings { IsReadOnly = true }, new FixedTimeProvider(Now), lastKnownSaveDelayMs: 0);
        var fleet = fleets.CreateFleet("Puget Fleet", "PF");
        var key = VesselKey.ForMmsi(366123456);
        fleets.AddOrUpdateVessel(fleet.Id, new VesselProfile { Key = key, Name = "MV Sounder" });

        var sample = new Route("voy-s421", "Sounder Voyage");
        sample.AppendWaypoint(new GeoPosition(47.60, -122.35));
        sample.AppendWaypoint(new GeoPosition(47.70, -122.40));
        var s421Bytes = S421DatasetWriter.ToBytes(RouteS421Mapping.ToS421(sample));

        using var voyages = new VoyageBindingService(
            routes,
            fleets,
            tracker: () => null,
            saved: null,
            persist: static _ => { },
            time: new FixedTimeProvider(Now),
            post: static a => a(),
            start: false);

        var addinVoyage = new AddinFleetVoyage(
            key,
            routeId: "voy-1",
            routeName: "Sounder S-421",
            waypoints: null,
            rtzXml: null,
            s421Payload: s421Bytes);

        voyages.SyncProviderVoyages("fleet-src-1", [addinVoyage]);

        var resolved = voyages.RouteOf(key);
        Assert.NotNull(resolved);
        Assert.Equal(2, resolved.Waypoints.Count);
        Assert.Equal("Sounder Voyage", resolved.Name);
    }

    [Fact]
    public void VoyageBindingService_manual_assignment_to_provider_route_resolves_across_restart()
    {
        var routes = new RoutesService(new StaticViewTime(Now));
        using var fleets = new FleetState(new ViewerSettings { IsReadOnly = true }, new FixedTimeProvider(Now), lastKnownSaveDelayMs: 0);
        var fleet = fleets.CreateFleet("Puget Fleet", "PF");
        var key = VesselKey.ForMmsi(366123456);
        fleets.AddOrUpdateVessel(fleet.Id, new VesselProfile { Key = key, Name = "MV Sounder" });

        var providerRoute = ProviderRouteDecoder.Decode(
            "src-1",
            "Catalog",
            new AddinContributedRoute(
                "ferry-1",
                "Seattle – Bainbridge",
                waypoints:
                [
                    new AddinRouteWaypoint(new GeoPosition(47.60, -122.34)),
                    new AddinRouteWaypoint(new GeoPosition(47.62, -122.51)),
                ]),
            Now)!;
        routes.Routes.SyncProviderRoutes("src-1", [providerRoute]);

        VoyageSettings? persisted = null;
        using (var first = new VoyageBindingService(
            routes,
            fleets,
            tracker: () => null,
            saved: null,
            persist: s => persisted = s,
            time: new FixedTimeProvider(Now),
            post: static a => a(),
            start: false))
        {
            first.Assign(key, providerRoute);
        }

        Assert.NotNull(persisted);
        Assert.Single(persisted!.Voyages);
        Assert.Null(persisted.Voyages[0].RouteFilePath);
        Assert.Equal(providerRoute.Id, persisted.Voyages[0].RouteId);

        // Simulate restart: new RoutesService, load saved voyages before provider routes arrive, then sync provider routes.
        var restartedRoutes = new RoutesService(new StaticViewTime(Now));
        using var second = new VoyageBindingService(
            restartedRoutes,
            fleets,
            tracker: () => null,
            saved: persisted,
            persist: static _ => { },
            time: new FixedTimeProvider(Now),
            post: static a => a(),
            start: false);

        Assert.Null(second.RouteOf(key));

        var rehydrated = ProviderRouteDecoder.Decode(
            "src-1",
            "Catalog",
            new AddinContributedRoute(
                "ferry-1",
                "Seattle – Bainbridge",
                waypoints:
                [
                    new AddinRouteWaypoint(new GeoPosition(47.60, -122.34)),
                    new AddinRouteWaypoint(new GeoPosition(47.62, -122.51)),
                ]),
            Now)!;
        restartedRoutes.Routes.SyncProviderRoutes("src-1", [rehydrated]);

        Assert.Same(rehydrated, second.RouteOf(key));
    }

    [Fact]
    public void RouteStore_excludes_provider_routes_and_roundtrips_copied_provider_origin()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "s100-route-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var path = Path.Combine(tempDir, "routes.json");
            var collection = new RouteCollection();

            var providerRoute = ProviderRouteDecoder.Decode(
                "src-1",
                "Ops Catalog",
                new AddinContributedRoute(
                    "ps-1",
                    "Standard Run",
                    edition: 4,
                    group: "Puget Sound",
                    waypoints:
                    [
                        new AddinRouteWaypoint(new GeoPosition(47.60, -122.34)),
                        new AddinRouteWaypoint(new GeoPosition(47.70, -122.40)),
                    ]),
                Now)!;
            collection.SyncProviderRoutes("src-1", [providerRoute]);

            var copy = collection.CreateRoute("Standard Run (copy)");
            copy.AppendWaypoint(new GeoPosition(47.60, -122.34));
            copy.AppendWaypoint(new GeoPosition(47.70, -122.40));
            copy.Origin = providerRoute.Source;

            RouteStore.Save(collection, path);

            var reloaded = new RouteCollection();
            Assert.True(RouteStore.Load(reloaded, path));
            Assert.Single(reloaded.Routes);
            var loadedCopy = reloaded.Routes[0];
            Assert.False(loadedCopy.IsReadOnly);
            Assert.NotNull(loadedCopy.Origin);
            Assert.Equal(RouteSourceKind.Provider, loadedCopy.Origin.Kind);
            Assert.Equal("src-1", loadedCopy.Origin.ProviderId);
            Assert.Equal("Ops Catalog", loadedCopy.Origin.ProviderName);
            Assert.Equal("ps-1", loadedCopy.Origin.RouteId);
            Assert.Equal(4, loadedCopy.Origin.Edition);
            Assert.Equal("Puget Sound", loadedCopy.Origin.Group);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class StaticViewTime(DateTimeOffset current) : IViewTime
    {
        public DateTime? Time => current.UtcDateTime;
        public DateTimeOffset Current => current;
        public event EventHandler? Changed { add { } remove { } }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
