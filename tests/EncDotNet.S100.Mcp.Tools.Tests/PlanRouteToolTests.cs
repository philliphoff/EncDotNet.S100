using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Features;
using EncDotNet.S100.Mcp.Tools.Tests.Fakes;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Mcp.Tools.Tests;

/// <summary>
/// <c>plan_route</c> (#1560) over a synthetic S-101 cell: 10 m of water west
/// of 0.025°, 1 m east of it.
/// </summary>
public sealed class PlanRouteToolTests
{
    private static readonly VesselArguments Vessel = new(DraftMeters: 1.1, SafetyContourMeters: 2, SafetyDepthMeters: 2, SpeedKnots: 6);

    [Fact]
    public async Task A_route_across_deep_water_is_planned_and_checked()
    {
        var result = Ok(await Tool().InvokeAsync(new PlanRouteRequest(new GeoPoint(0.005, 0.005), new GeoPoint(0.045, 0.02), Vessel: Vessel), TestContext.Current.CancellationToken));

        Assert.Equal(2, result.MinimumDepthMeters);
        Assert.Equal(1.1, result.BerthDepthMeters);
        Assert.InRange(result.DistanceNm, 2.3, 2.6);
        Assert.Equal("from", result.Waypoints[0].Name);
        Assert.Equal("to", result.Waypoints[^1].Name);
        Assert.StartsWith("{\"vertices\":[[0.005,0.005]", result.Polyline, StringComparison.Ordinal);
        var leg = Assert.Single(result.Legs);
        Assert.Equal(result.Waypoints.Count - 1, leg.LastWaypoint);
        Assert.InRange(leg.RunningMinutes!.Value, 23, 26);
        Assert.Equal(10, leg.LeastDepthMeters);
        Assert.NotNull(result.Check);
        Assert.Equal(0, result.Check!.MustReviewAwayFromStops);
        Assert.Null(result.RouteId);
        Assert.Contains("Not for navigation", result.Caveat, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stop_on_the_shoal_moves_west_and_via_points_add_legs()
    {
        var request = new PlanRouteRequest(
            new GeoPoint(0.005, 0.005),
            new GeoPoint(0.045, 0.04),
            Via: [new GeoPoint(0.025, 0.01)],
            Vessel: Vessel,
            Check: false);

        var result = Ok(await Tool().InvokeAsync(request, TestContext.Current.CancellationToken));

        Assert.Equal(2, result.Legs.Count);
        Assert.Equal("via 1", result.Waypoints[result.Legs[0].LastWaypoint].Name);
        var to = result.Stops[^1];
        Assert.Equal("to", to.Role);
        Assert.True(to.Moved);
        Assert.Equal("shoal", to.Reason);
        Assert.True(to.Longitude < 0.025);
        Assert.InRange(to.BearingDegrees!.Value, 260, 280);
        Assert.Null(result.Check);
    }

    [Fact]
    public async Task A_stop_with_no_water_near_is_reported()
    {
        var request = new PlanRouteRequest(new GeoPoint(0.005, 0.005), new GeoPoint(0.025, 0.045), Vessel: Vessel, Limits: new PlanRouteLimits(SnapRadiusMeters: 500));

        var result = await Tool().InvokeAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.TryGetError(out var error));
        var none = Assert.IsType<NoRoutePlanned>(error);
        Assert.Equal("no_route_planned", none.Code);
        Assert.Equal("stop_not_navigable", none.Reason);
        Assert.Equal(1, none.StopIndex);
    }

    [Fact]
    public async Task RouteName_creates_the_route_where_the_host_has_routes()
    {
        var writer = new FakeWriter();
        var request = new PlanRouteRequest(new GeoPoint(0.005, 0.005), new GeoPoint(0.045, 0.02), Vessel: Vessel, Check: false, RouteName: "Day 1");

        var result = Ok(await Tool(writer).InvokeAsync(request, TestContext.Current.CancellationToken));

        Assert.Equal("route-1", result.RouteId);
        Assert.Equal("Day 1", writer.Name);
        Assert.Equal(result.Waypoints, writer.Waypoints);

        var refused = await Tool().InvokeAsync(request, TestContext.Current.CancellationToken);
        Assert.True(refused.TryGetError(out var error));
        Assert.Equal("routeName", Assert.IsType<InvalidArgument>(error).Parameter);
    }

    [Fact]
    public async Task Air_draft_plus_air_gap_routes_around_a_low_bridge_and_avoids_must_review_overhead_findings()
    {
        var ct = TestContext.Current.CancellationToken;
        var dataset = S101AreaSynth.Cell(
            [
                S101AreaSynth.DataCoverage(22_000, S101AreaSynth.Box(0, 0, 0.05, 0.05)),
                S101AreaSynth.DepthArea(10, S101AreaSynth.Box(0, 0, 0.05, 0.05)),
            ],
            identification: new S101DatasetIdentification
            {
                DatasetName = "101BRIDGE",
                ProductSpecification = "INT.IHO.S-101.2.0",
                ProductSpecificationEdition = "2.1.0",
            },
            spans: [S101AreaSynth.SpanFixed([(0.015, 0.025), (0.05, 0.025)], 15)]);
        using var alerts = await CreateAlertPortrayalAsync(dataset, ct);
        var catalog = new FakeDatasetCatalog();
        catalog.Add(LoadedDatasetFactory.S101("101BRIDGE", dataset, LoadedDatasetFactory.Box(0, 0, 0.05, 0.05), alerts: alerts));
        var sources = new RouteCheckSourceCache(new ProjNetCrsTransformFactory());
        var tool = new PlanRouteTool(catalog, sources, new CheckRouteTool(catalog, null, sources, TimeProvider.System), null);

        var from = new GeoPoint(0.03, 0.015);
        var to = new GeoPoint(0.03, 0.035);
        var limits = new PlanRouteLimits(CellMeters: 20);

        // Air draft 14 m + air gap 2 m = 16 m > 15 m clearance: detours south around the span and checks clean.
        var tall = Ok(await tool.InvokeAsync(
            new PlanRouteRequest(from, to, Vessel: Vessel with { AirDraftMeters = 14, RequiredAirGapMeters = 2 }, Limits: limits),
            ct));
        Assert.True(tall.Waypoints.Count >= 3);
        Assert.Contains(tall.Waypoints.Skip(1).SkipLast(1), w => w.Lat < 0.015);
        Assert.NotNull(tall.Check);
        Assert.Equal(0, tall.Check!.MustReview);
        Assert.Equal(0, tall.Check.MustReviewAwayFromStops);
        Assert.DoesNotContain(tall.Check.Worst, f => f.Code == "route_check.overhead_on_route" && f.Group == "must_review");

        // Air draft 10 m < 15 m clearance: passes straight underneath with no overhead finding.
        var low = Ok(await tool.InvokeAsync(
            new PlanRouteRequest(from, to, Vessel: Vessel with { AirDraftMeters = 10 }, Limits: limits),
            ct));
        Assert.Equal(2, low.Waypoints.Count);
        Assert.NotNull(low.Check);
        Assert.Equal(0, low.Check!.MustReview);
        Assert.DoesNotContain(low.Check.Worst, f => f.Code == "route_check.overhead_on_route");

        // Without an air draft, passes straight underneath (span listed to check, not must_review).
        var unset = Ok(await tool.InvokeAsync(
            new PlanRouteRequest(from, to, Vessel: Vessel, Limits: limits),
            ct));
        Assert.Equal(2, unset.Waypoints.Count);
        Assert.NotNull(unset.Check);
        Assert.Equal(0, unset.Check!.MustReview);
    }

    [Theory]
    [InlineData("vessel")]
    [InlineData("prefer")]
    [InlineData("limits.snapRadiusMeters")]
    [InlineData("vessel.speedKnots")]
    public async Task Bad_arguments_are_refused(string parameter)
    {
        var request = new PlanRouteRequest(new GeoPoint(0.005, 0.005), new GeoPoint(0.045, 0.02), Vessel: Vessel);
        request = parameter switch
        {
            "vessel" => request with { Vessel = new VesselArguments(SpeedKnots: 6) },
            "prefer" => request with { Prefer = ["anchorages"] },
            "limits.snapRadiusMeters" => request with { Limits = new PlanRouteLimits(SnapRadiusMeters: 50_000) },
            _ => request with { Vessel = Vessel with { SpeedKnots = -1 } },
        };

        var result = await Tool().InvokeAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.TryGetError(out var error));
        Assert.Equal(parameter, Assert.IsType<InvalidArgument>(error).Parameter);
    }

    [Fact]
    public async Task Traffic_separation_lanes_in_S101_cell_direct_the_planned_route()
    {
        var tool = ToolWithLanes("TrafficSeparationSchemeLanePart");

        // Start/end aligned with the southbound west lane (0.017°): going north must
        // swing east into the northbound east lane (lon >= 0.025).
        var northbound = Ok(await tool.InvokeAsync(
            new PlanRouteRequest(new GeoPoint(0.005, 0.017), new GeoPoint(0.045, 0.017), Vessel: Vessel),
            TestContext.Current.CancellationToken));
        Assert.NotNull(northbound.Check);
        Assert.Equal(0, northbound.Check!.MustReviewAwayFromStops);
        Assert.Contains(northbound.Waypoints, w => w.Lat > 0.010 && w.Lat < 0.040 && w.Lon >= 0.025);
        Assert.DoesNotContain(northbound.Waypoints, w => w.Lat > 0.015 && w.Lat < 0.035 && w.Lon < 0.024);

        // Start/end aligned with the northbound east lane (0.033°): going south must
        // swing west into the southbound west lane (lon <= 0.025).
        var southbound = Ok(await tool.InvokeAsync(
            new PlanRouteRequest(new GeoPoint(0.045, 0.033), new GeoPoint(0.005, 0.033), Vessel: Vessel),
            TestContext.Current.CancellationToken));
        Assert.NotNull(southbound.Check);
        Assert.Equal(0, southbound.Check!.MustReviewAwayFromStops);
        Assert.Contains(southbound.Waypoints, w => w.Lat > 0.010 && w.Lat < 0.040 && w.Lon <= 0.025);
        Assert.DoesNotContain(southbound.Waypoints, w => w.Lat > 0.015 && w.Lat < 0.035 && w.Lon > 0.026);
    }

    [Fact]
    public async Task Recommended_traffic_lanes_in_S101_cell_direct_the_planned_route()
    {
        var tool = ToolWithLanes("RecommendedTrafficLanePart");

        var northbound = Ok(await tool.InvokeAsync(
            new PlanRouteRequest(new GeoPoint(0.005, 0.017), new GeoPoint(0.045, 0.017), Vessel: Vessel, Check: false),
            TestContext.Current.CancellationToken));
        Assert.Contains(northbound.Waypoints, w => w.Lat > 0.010 && w.Lat < 0.040 && w.Lon >= 0.025);
        Assert.DoesNotContain(northbound.Waypoints, w => w.Lat > 0.015 && w.Lat < 0.035 && w.Lon < 0.024);
    }

    private static PlanRouteResult Ok(ToolResult<PlanRouteResult> result)
    {
        Assert.True(result.TryGetValue(out var value), result.TryGetError(out var e) ? e.Message : "");
        return value!;
    }

    private static async Task<S101AlertPortrayal> CreateAlertPortrayalAsync(S101Dataset dataset, CancellationToken cancellationToken)
    {
        using var stream = Specification.TryOpenFeatureCatalogue("S-101")!;
        var features = FeatureCatalogueReader.Read(stream);
        var provider = await PortrayalCatalogueProvider.OpenAsync(Specification.CreatePortrayalCatalogueSource("S-101"), cancellationToken: cancellationToken);
        var lua = TestLuaEngine.Create();
        return new S101AlertPortrayal(lua, dataset, new S101PortrayalCatalogue(provider, lua), features);
    }

    private static PlanRouteTool Tool(IPassageRouteWriter? writer = null)
    {
        var catalog = new FakeDatasetCatalog();
        catalog.Add(LoadedDatasetFactory.S101(
            "101PLAN",
            S101AreaSynth.Cell(
            [
                S101AreaSynth.DataCoverage(22_000, S101AreaSynth.Box(0, 0, 0.05, 0.05)),
                S101AreaSynth.DepthArea(10, S101AreaSynth.Box(0, 0, 0.05, 0.025)),
                S101AreaSynth.DepthArea(1, S101AreaSynth.Box(0, 0.025, 0.05, 0.05)),
            ]),
            LoadedDatasetFactory.Box(0, 0, 0.05, 0.05)));
        var sources = new RouteCheckSourceCache(new ProjNetCrsTransformFactory());
        return new PlanRouteTool(catalog, sources, new CheckRouteTool(catalog, null, sources, TimeProvider.System), writer);
    }

    private static PlanRouteTool ToolWithLanes(string laneFeatureType)
    {
        // Channel flanked by land on west (< 0.010) and east (> 0.040), split into
        // a southbound west lane (180°) and a northbound east lane (0°).
        var catalog = new FakeDatasetCatalog();
        catalog.Add(LoadedDatasetFactory.S101(
            "101TSS",
            S101AreaSynth.Cell(
            [
                S101AreaSynth.DataCoverage(22_000, S101AreaSynth.Box(0, 0, 0.05, 0.05)),
                new S101AreaSynth.AreaFeature("LandArea", S101AreaSynth.Box(0, 0, 0.05, 0.010), new Dictionary<string, string>()),
                S101AreaSynth.DepthArea(10, S101AreaSynth.Box(0, 0.010, 0.05, 0.040)),
                new S101AreaSynth.AreaFeature("LandArea", S101AreaSynth.Box(0, 0.040, 0.05, 0.050), new Dictionary<string, string>()),
                new S101AreaSynth.AreaFeature(
                    laneFeatureType,
                    S101AreaSynth.Box(0.010, 0.010, 0.040, 0.025),
                    new Dictionary<string, string> { ["orientationValue"] = "180" }),
                new S101AreaSynth.AreaFeature(
                    laneFeatureType,
                    S101AreaSynth.Box(0.010, 0.025, 0.040, 0.040),
                    new Dictionary<string, string> { ["orientationValue"] = "0" }),
            ]),
            LoadedDatasetFactory.Box(0, 0, 0.05, 0.05)));
        var sources = new RouteCheckSourceCache(new ProjNetCrsTransformFactory());
        return new PlanRouteTool(catalog, sources, new CheckRouteTool(catalog, null, sources, TimeProvider.System), null);
    }

    private sealed class FakeWriter : IPassageRouteWriter
    {
        public string? Name { get; private set; }

        public IReadOnlyList<PlanRouteWaypoint>? Waypoints { get; private set; }

        public Task<ToolResult<string>> CreateRouteAsync(string name, IReadOnlyList<PlanRouteWaypoint> waypoints, CancellationToken cancellationToken)
        {
            Name = name;
            Waypoints = waypoints;
            return Task.FromResult(ToolResult<string>.Ok("route-1"));
        }
    }
}
