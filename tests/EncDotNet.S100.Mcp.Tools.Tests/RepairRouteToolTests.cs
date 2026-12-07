using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Mcp.Tools.Tests.Fakes;
using EncDotNet.S100.Navigation;

namespace EncDotNet.S100.Mcp.Tools.Tests;

/// <summary>
/// <c>repair_route</c> (#1984) over synthetic S-101 cells, verifying surgical
/// detouring around prohibited areas, land spits and caller avoidZones while
/// preserving unaffected legs, plus host-route defaults and route creation.
/// </summary>
public sealed class RepairRouteToolTests
{
    private static readonly VesselArguments Vessel = new(DraftMeters: 1.5, SafetyContourMeters: 2, SafetyDepthMeters: 2, SpeedKnots: 6);
    private static readonly DateTimeOffset ReferenceTime = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Clean_polyline_returns_unchanged_with_zero_findings()
    {
        var ct = TestContext.Current.CancellationToken;
        var tool = Tool();
        var polyline = new GeoPolyline([
            new GeoPoint(0.010, 0.004),
            new GeoPoint(0.025, 0.008),
            new GeoPoint(0.040, 0.012),
        ]);

        var result = Ok(await tool.InvokeAsync(
            new RepairRouteRequest(Polyline: polyline, Vessel: Vessel, Departure: ReferenceTime),
            ct));

        Assert.False(result.Changed);
        Assert.Equal(0, result.DeltaDistanceNm);
        Assert.Equal(0, result.InitialFindingCount);
        Assert.Equal(0, result.RemainingFindingCount);
        Assert.Equal(2, result.Legs.Count);
        Assert.All(result.Legs, l =>
        {
            Assert.False(l.Changed);
            Assert.Equal(0, l.InitialFindings);
            Assert.Equal(0, l.RemainingFindings);
            Assert.True(l.RunningMinutes > 0);
        });
        Assert.Equal(3, result.Waypoints.Count);
        Assert.Equal("from", result.Waypoints[0].Name);
        Assert.Null(result.Waypoints[1].Name);
        Assert.Equal("to", result.Waypoints[2].Name);
        Assert.NotNull(result.Check);
        Assert.Equal(0, result.Check!.MustReviewAwayFromStops);
        Assert.Contains("Not for navigation", result.Caveat, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Polyline_crossing_prohibited_area_and_land_spit_repairs_only_affected_leg()
    {
        var ct = TestContext.Current.CancellationToken;
        var prohibited = new S101AreaSynth.AreaFeature(
            "RestrictedAreaNavigational",
            S101AreaSynth.Box(0.021, 0.012, 0.025, 0.016),
            new Dictionary<string, string> { ["restriction"] = "7" });
        var landSpit = new S101AreaSynth.AreaFeature(
            "LandArea",
            S101AreaSynth.Box(0.026, 0.0125, 0.029, 0.0155),
            new Dictionary<string, string>());
        var tool = Tool(extraAreas: [prohibited, landSpit]);

        // 3 legs heading north along lon 0.014:
        // Leg 0 (0.004 -> 0.014): clean
        // Leg 1 (0.014 -> 0.036): cuts straight through the prohibited area and land spit
        // Leg 2 (0.036 -> 0.046): clean
        var polyline = new GeoPolyline([
            new GeoPoint(0.004, 0.014),
            new GeoPoint(0.014, 0.014),
            new GeoPoint(0.036, 0.014),
            new GeoPoint(0.046, 0.014),
        ]);

        var result = Ok(await tool.InvokeAsync(
            new RepairRouteRequest(
                Polyline: polyline,
                Vessel: Vessel,
                Departure: ReferenceTime,
                Limits: new PlanRouteLimits(CellMeters: 20)),
            ct));

        Assert.True(result.Changed);
        Assert.True(result.InitialFindingCount >= 2);
        Assert.Equal(0, result.RemainingFindingCount);
        Assert.True(result.DeltaDistanceNm >= 0);
        Assert.Equal(3, result.Legs.Count);

        // Unaffected legs 0 and 2 remain unchanged.
        Assert.False(result.Legs[0].Changed);
        Assert.Equal(0, result.Legs[0].FirstWaypoint);
        Assert.Equal(1, result.Legs[0].LastWaypoint);
        Assert.Equal(0.004, result.Waypoints[0].Lat);
        Assert.Equal(0.014, result.Waypoints[0].Lon);
        Assert.Equal(0.014, result.Waypoints[1].Lat);
        Assert.Equal(0.014, result.Waypoints[1].Lon);

        Assert.True(result.Legs[1].Changed);
        Assert.True(result.Legs[1].InitialFindings >= 2);
        Assert.Equal(0, result.Legs[1].RemainingFindings);

        Assert.False(result.Legs[2].Changed);
        var leg2First = result.Legs[2].FirstWaypoint;
        var leg2Last = result.Legs[2].LastWaypoint;
        Assert.Equal(leg2First + 1, leg2Last);
        Assert.Equal(0.036, result.Waypoints[leg2First].Lat);
        Assert.Equal(0.014, result.Waypoints[leg2First].Lon);
        Assert.Equal(0.046, result.Waypoints[leg2Last].Lat);
        Assert.Equal(0.014, result.Waypoints[leg2Last].Lon);

        Assert.NotNull(result.Check);
        Assert.Equal(0, result.Check!.MustReviewAwayFromStops);
    }

    [Fact]
    public async Task Polyline_crossing_avoid_zone_detours_around_zone_and_preserves_clean_legs()
    {
        var ct = TestContext.Current.CancellationToken;
        var tool = Tool();

        var polyline = new GeoPolyline([
            new GeoPoint(0.004, 0.014),
            new GeoPoint(0.014, 0.014),
            new GeoPoint(0.034, 0.014),
            new GeoPoint(0.044, 0.014),
        ]);
        var avoidZone = new PlanRouteAvoidZone(
            Center: new GeoPoint(0.024, 0.014),
            RadiusMeters: 250,
            Mode: "hard");

        var result = Ok(await tool.InvokeAsync(
            new RepairRouteRequest(
                Polyline: polyline,
                Vessel: Vessel,
                AvoidZones: [avoidZone],
                Departure: ReferenceTime,
                Limits: new PlanRouteLimits(CellMeters: 20)),
            ct));

        Assert.True(result.Changed);
        Assert.Equal(1, result.InitialFindingCount);
        Assert.Equal(0, result.RemainingFindingCount);
        Assert.False(result.Legs[0].Changed);
        Assert.True(result.Legs[1].Changed);
        Assert.False(result.Legs[2].Changed);
        Assert.NotNull(result.Check);
        Assert.Equal(0, result.Check!.MustReviewAwayFromStops);
    }

    [Fact]
    public async Task Host_route_inherits_vessel_defaults_and_routeName_writes_repaired_route()
    {
        var ct = TestContext.Current.CancellationToken;
        var prohibited = new S101AreaSynth.AreaFeature(
            "RestrictedAreaNavigational",
            S101AreaSynth.Box(0.022, 0.012, 0.026, 0.016),
            new Dictionary<string, string> { ["restriction"] = "7" });

        var hostRoute = new PassageRouteSnapshot(
            RouteId: "host-route-42",
            Name: "Original passage",
            Legs:
            [
                new PassageRouteLeg([new GeoPosition(0.004, 0.014), new GeoPosition(0.014, 0.014)], LegGeometry.Rhumb, DraftMeters: 2.0, SpeedKnots: 8.0, SquatMeters: 0.2, RequiredUkcMeters: 0.5, Name: "Leg 1"),
                new PassageRouteLeg([new GeoPosition(0.014, 0.014), new GeoPosition(0.036, 0.014)], LegGeometry.Rhumb, DraftMeters: 2.0, SpeedKnots: 8.0, SquatMeters: 0.2, RequiredUkcMeters: 0.5, Name: "Leg 2"),
                new PassageRouteLeg([new GeoPosition(0.036, 0.014), new GeoPosition(0.046, 0.014)], LegGeometry.Rhumb, DraftMeters: 2.0, SpeedKnots: 8.0, SquatMeters: 0.2, RequiredUkcMeters: 0.5, Name: "Leg 3"),
            ],
            DefaultDeparture: ReferenceTime);

        var provider = new FakeRouteHost(hostRoute);
        var tool = Tool(routes: provider, writer: provider, extraAreas: [prohibited]);

        // Omit Vessel and Departure to verify inheritance from host route; pass RouteName to persist repaired route.
        var result = Ok(await tool.InvokeAsync(
            new RepairRouteRequest(
                RouteId: "host-route-42",
                RouteName: "Repaired passage",
                Limits: new PlanRouteLimits(CellMeters: 20)),
            ct));

        Assert.Equal("host-route-42", provider.RequestedRouteId);
        Assert.True(result.Changed);
        Assert.Equal(2.7, result.MinimumDepthMeters);
        Assert.Equal(2.2, result.BerthDepthMeters);
        Assert.Equal(0, result.RemainingFindingCount);
        Assert.False(result.Legs[0].Changed);
        Assert.True(result.Legs[1].Changed);
        Assert.False(result.Legs[2].Changed);
        Assert.Equal("route-repaired-1", result.RouteId);
        Assert.Equal("Repaired passage", provider.CreatedName);
        Assert.Equal(result.Waypoints, provider.CreatedWaypoints);
        Assert.NotNull(result.Check);
        Assert.Equal(0, result.Check!.MustReviewAwayFromStops);
    }

    [Fact]
    public async Task Validation_rejects_missing_route_invalid_avoid_zones_and_writerless_routeName()
    {
        var ct = TestContext.Current.CancellationToken;
        var tool = Tool();

        // Missing polyline on a host with no route provider.
        var noRoute = await tool.InvokeAsync(new RepairRouteRequest(Vessel: Vessel), ct);
        Assert.True(noRoute.TryGetError(out var noRouteErr));
        Assert.Equal("polyline", Assert.IsType<InvalidArgument>(noRouteErr).Parameter);

        // Missing vessel depth on polyline request.
        var validPolyline = new GeoPolyline([new GeoPoint(0.01, 0.01), new GeoPoint(0.03, 0.01)]);
        var noVessel = await tool.InvokeAsync(new RepairRouteRequest(Polyline: validPolyline), ct);
        Assert.True(noVessel.TryGetError(out var noVesselErr));
        Assert.Equal("vessel", Assert.IsType<InvalidArgument>(noVesselErr).Parameter);

        // Invalid avoidZones (negative radius).
        var badZone = await tool.InvokeAsync(
            new RepairRouteRequest(
                Polyline: validPolyline,
                Vessel: Vessel,
                AvoidZones: [new PlanRouteAvoidZone(Center: new GeoPoint(0.02, 0.01), RadiusMeters: -50)]),
            ct);
        Assert.True(badZone.TryGetError(out var badZoneErr));
        Assert.Equal("avoidZones[0].radiusMeters", Assert.IsType<InvalidArgument>(badZoneErr).Parameter);

        // routeName without a host writer.
        var noWriter = await tool.InvokeAsync(
            new RepairRouteRequest(Polyline: validPolyline, Vessel: Vessel, RouteName: "Saved"),
            ct);
        Assert.True(noWriter.TryGetError(out var noWriterErr));
        Assert.Equal("routeName", Assert.IsType<InvalidArgument>(noWriterErr).Parameter);
    }

    private static T Ok<T>(ToolResult<T> result)
    {
        if (result.TryGetValue(out var value))
        {
            return value;
        }

        result.TryGetError(out var error);
        Assert.Fail($"Expected success, got {error?.Code}: {error?.Message}");
        return default!;
    }

    private static RepairRouteTool Tool(
        IPassageRouteProvider? routes = null,
        IPassageRouteWriter? writer = null,
        IReadOnlyList<S101AreaSynth.AreaFeature>? extraAreas = null)
    {
        var catalog = new FakeDatasetCatalog();
        var features = new List<S101AreaSynth.AreaFeature>
        {
            S101AreaSynth.DataCoverage(22_000, S101AreaSynth.Box(0, 0, 0.05, 0.05)),
            S101AreaSynth.DepthArea(10, S101AreaSynth.Box(0, 0, 0.05, 0.05)),
        };
        if (extraAreas is not null)
        {
            features.AddRange(extraAreas);
        }

        catalog.Add(LoadedDatasetFactory.S101(
            "101REPAIR",
            S101AreaSynth.Cell(features),
            LoadedDatasetFactory.Box(0, 0, 0.05, 0.05)));

        var sources = new RouteCheckSourceCache(new ProjNetCrsTransformFactory());
        var check = new CheckRouteTool(catalog, routes, sources, TimeProvider.System);
        return new RepairRouteTool(catalog, routes, sources, check, writer, TimeProvider.System);
    }

    private sealed class FakeRouteHost(PassageRouteSnapshot snapshot) : IPassageRouteProvider, IPassageRouteWriter
    {
        public string? RequestedRouteId { get; private set; }

        public string? CreatedName { get; private set; }

        public IReadOnlyList<PlanRouteWaypoint>? CreatedWaypoints { get; private set; }

        public Task<ToolResult<PassageRouteSnapshot>> GetRouteAsync(string? routeId, CancellationToken cancellationToken)
        {
            RequestedRouteId = routeId;
            return Task.FromResult(ToolResult<PassageRouteSnapshot>.Ok(snapshot));
        }

        public Task<ToolResult<string>> CreateRouteAsync(string name, IReadOnlyList<PlanRouteWaypoint> waypoints, CancellationToken cancellationToken)
        {
            CreatedName = name;
            CreatedWaypoints = waypoints;
            return Task.FromResult(ToolResult<string>.Ok("route-repaired-1"));
        }
    }
}
