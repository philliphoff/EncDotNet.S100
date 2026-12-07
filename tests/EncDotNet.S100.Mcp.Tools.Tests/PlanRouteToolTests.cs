using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S104;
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
        Assert.Null(result.WaterLevel);
        Assert.Null(result.Alternatives);
        Assert.Contains("no water level applied", result.Caveat, StringComparison.Ordinal);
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

    [Fact]
    public async Task Prohibited_area_is_detoured_and_checks_clean()
    {
        var prohibited = new S101AreaSynth.AreaFeature(
            "RestrictedArea",
            S101AreaSynth.Box(0.02, 0.008, 0.03, 0.017),
            new Dictionary<string, string> { ["restriction"] = "7" });
        var request = new PlanRouteRequest(new GeoPoint(0.005, 0.012), new GeoPoint(0.045, 0.012), Vessel: Vessel);

        var result = Ok(await Tool(extraAreas: [prohibited]).InvokeAsync(request, TestContext.Current.CancellationToken));

        Assert.True(result.Waypoints.Count >= 3);
        Assert.NotNull(result.Check);
        Assert.Equal(0, result.Check!.MustReviewAwayFromStops);
    }

    [Fact]
    public async Task AreaKindsOff_disables_area_avoidance_and_forwards_to_check()
    {
        var prohibited = new S101AreaSynth.AreaFeature(
            "RestrictedArea",
            S101AreaSynth.Box(0.02, 0.008, 0.03, 0.017),
            new Dictionary<string, string> { ["restriction"] = "7" });
        var request = new PlanRouteRequest(
            new GeoPoint(0.005, 0.012),
            new GeoPoint(0.045, 0.012),
            Vessel: Vessel,
            Limits: new PlanRouteLimits(AreaKindsOff: ["restricted_area"]));

        var result = Ok(await Tool(extraAreas: [prohibited]).InvokeAsync(request, TestContext.Current.CancellationToken));

        Assert.Equal(2, result.Waypoints.Count);
        Assert.NotNull(result.Check);
        Assert.Equal(0, result.Check!.MustReviewAwayFromStops);
    }

    [Fact]
    public async Task Avoid_caution_areas_detours_only_when_requested()
    {
        var caution = new S101AreaSynth.AreaFeature(
            "CautionArea",
            S101AreaSynth.Box(0.02, 0.008, 0.03, 0.017),
            new Dictionary<string, string>());
        var tool = Tool(extraAreas: [caution]);
        var baseRequest = new PlanRouteRequest(new GeoPoint(0.005, 0.012), new GeoPoint(0.045, 0.012), Vessel: Vessel, Check: false);

        var straight = Ok(await tool.InvokeAsync(baseRequest, TestContext.Current.CancellationToken));
        Assert.Equal(2, straight.Waypoints.Count);

        var detoured = Ok(await tool.InvokeAsync(baseRequest with { Avoid = ["caution_areas"] }, TestContext.Current.CancellationToken));
        Assert.True(detoured.Waypoints.Count >= 3);
    }

    [Fact]
    public async Task Active_s124_warning_is_detoured_at_departure_and_ignored_when_expired_or_avoid_empty()
    {
        var warning = S124Warning(
            "2026-03-01",
            "2026-03-02",
            S101AreaSynth.Box(0.02, 0.008, 0.03, 0.017));
        var tool = Tool(s124: warning);
        var inForceTime = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
        var expiredTime = new DateTimeOffset(2026, 3, 5, 12, 0, 0, TimeSpan.Zero);
        var baseRequest = new PlanRouteRequest(new GeoPoint(0.005, 0.012), new GeoPoint(0.045, 0.012), Vessel: Vessel);

        var detoured = Ok(await tool.InvokeAsync(baseRequest with { Departure = inForceTime }, TestContext.Current.CancellationToken));
        Assert.True(detoured.Waypoints.Count >= 3);
        Assert.NotNull(detoured.Check);
        Assert.Equal(0, detoured.Check!.MustReviewAwayFromStops);

        var expired = Ok(await tool.InvokeAsync(baseRequest with { Departure = expiredTime, Check = false }, TestContext.Current.CancellationToken));
        Assert.Equal(2, expired.Waypoints.Count);

        var avoidOff = Ok(await tool.InvokeAsync(baseRequest with { Departure = inForceTime, Avoid = [], Check = false }, TestContext.Current.CancellationToken));
        Assert.Equal(2, avoidOff.Waypoints.Count);
    }

    [Fact]
    public async Task UseWaterLevel_opens_a_tidal_bar_and_reports_metadata_and_caveat()
    {
        const int latDatum = 23;
        var departure = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var catalog = new FakeDatasetCatalog();
        catalog.Add(LoadedDatasetFactory.S101(
            "101BAR",
            S101AreaSynth.Cell(
            [
                S101AreaSynth.DataCoverage(22_000, S101AreaSynth.Box(0, 0, 0.05, 0.05)),
                S101AreaSynth.SoundingDatum(latDatum, S101AreaSynth.Box(0, 0, 0.05, 0.05)),
                S101AreaSynth.DepthArea(10, S101AreaSynth.Box(0, 0, 0.05, 0.02)),
                S101AreaSynth.DepthArea(1.5, S101AreaSynth.Box(0, 0.02, 0.05, 0.03)),
                S101AreaSynth.DepthArea(10, S101AreaSynth.Box(0, 0.03, 0.05, 0.05)),
            ]),
            LoadedDatasetFactory.Box(0, 0, 0.05, 0.05)));
        var s104 = S104Synth.Dataset(
            originLat: 0,
            originLon: 0,
            spacingLat: 0.01,
            spacingLon: 0.01,
            numRows: 6,
            numCols: 6,
            height: 1.0f);
        catalog.Add(LoadedDatasetFactory.S104(
            "104BAR",
            source: new S104CoverageSource(new S104Dataset
            {
                HorizontalCRS = 4326,
                DataCodingFormat = 2,
                VerticalDatum = latDatum,
                Coverages = s104.Coverages,
            })));

        var sources = new RouteCheckSourceCache(new ProjNetCrsTransformFactory());
        var tool = new PlanRouteTool(catalog, sources, new CheckRouteTool(catalog, null, sources, TimeProvider.System), null, TimeProvider.System);
        var from = new GeoPoint(0.025, 0.005);
        var to = new GeoPoint(0.025, 0.045);

        // Static chart datum (useWaterLevel: false) fails across the 1.5 m bar for a 2.0 m minimum depth.
        var staticResult = await tool.InvokeAsync(
            new PlanRouteRequest(from, to, Vessel: Vessel, Check: false, Departure: departure, UseWaterLevel: false),
            TestContext.Current.CancellationToken);
        Assert.True(staticResult.TryGetError(out var staticError));
        var noRoute = Assert.IsType<NoRoutePlanned>(staticError);
        Assert.Equal("no_navigable_way", noRoute.Reason);

        // With useWaterLevel: true and speedKnots set, lowest_over_period opens the bar (+1.0 m -> 2.5 m).
        var periodResult = Ok(await tool.InvokeAsync(
            new PlanRouteRequest(from, to, Vessel: Vessel, Check: false, Departure: departure, UseWaterLevel: true),
            TestContext.Current.CancellationToken));
        Assert.NotNull(periodResult.WaterLevel);
        Assert.Equal("lowest_over_period", periodResult.WaterLevel!.Basis);
        Assert.Equal(departure, periodResult.WaterLevel.From);
        Assert.True(periodResult.WaterLevel.To > periodResult.WaterLevel.From);
        var wlSource = Assert.Single(periodResult.WaterLevel.Sources);
        Assert.Equal("104BAR", wlSource.Dataset);
        Assert.Equal("grid", wlSource.Kind);
        Assert.True(periodResult.Legs[0].LeastDepthMeters >= 2.5);
        Assert.Contains("adjusted by the applied water level", periodResult.Caveat, StringComparison.Ordinal);
        Assert.DoesNotContain("no water level applied", periodResult.Caveat, StringComparison.Ordinal);
        Assert.Contains("Not for navigation", periodResult.Caveat, StringComparison.Ordinal);

        // Without vessel.speedKnots, useWaterLevel: true uses an at_time snapshot at departure.
        var snapshotVessel = Vessel with { SpeedKnots = null };
        var snapshotResult = Ok(await tool.InvokeAsync(
            new PlanRouteRequest(from, to, Vessel: snapshotVessel, Check: false, Departure: departure, UseWaterLevel: true),
            TestContext.Current.CancellationToken));
        Assert.NotNull(snapshotResult.WaterLevel);
        Assert.Equal("at_time", snapshotResult.WaterLevel!.Basis);
        Assert.Equal(departure, snapshotResult.WaterLevel.From);
        Assert.Equal(departure, snapshotResult.WaterLevel.To);
    }

    [Fact]
    public async Task Two_channel_cell_returns_checked_alternative_with_distance_delta()
    {
        // Deep water (10 m) across 0..0.05° with an island off-center at lat 0.017..0.023, lon 0.015..0.025:
        // north of the island is shorter than south of it from (0.021, 0.006) to (0.021, 0.034).
        var island = S101AreaSynth.Box(0.017, 0.015, 0.023, 0.025);
        var catalog = new FakeDatasetCatalog();
        catalog.Add(LoadedDatasetFactory.S101(
            "101ISLAND",
            S101AreaSynth.Cell(
            [
                S101AreaSynth.DataCoverage(22_000, S101AreaSynth.Box(0, 0, 0.05, 0.05)),
                S101AreaSynth.DepthArea(10, S101AreaSynth.Box(0, 0, 0.05, 0.05), hole: island),
                new S101AreaSynth.AreaFeature("LandArea", island, new Dictionary<string, string>()),
            ]),
            LoadedDatasetFactory.Box(0, 0, 0.05, 0.05)));
        var sources = new RouteCheckSourceCache(new ProjNetCrsTransformFactory());
        var tool = new PlanRouteTool(catalog, sources, new CheckRouteTool(catalog, null, sources, TimeProvider.System), null);

        var single = Ok(await tool.InvokeAsync(
            new PlanRouteRequest(new GeoPoint(0.021, 0.006), new GeoPoint(0.021, 0.034), Vessel: Vessel),
            TestContext.Current.CancellationToken));
        Assert.Null(single.Alternatives);

        var result = Ok(await tool.InvokeAsync(
            new PlanRouteRequest(new GeoPoint(0.021, 0.006), new GeoPoint(0.021, 0.034), Vessel: Vessel, Alternatives: 2),
            TestContext.Current.CancellationToken));

        Assert.Equal(single.DistanceNm, result.DistanceNm);
        Assert.NotNull(result.Alternatives);
        var alt = Assert.Single(result.Alternatives!);
        Assert.Equal(2, alt.Rank);
        Assert.True(alt.DistanceNm > result.DistanceNm);
        Assert.Equal(Math.Round(alt.DistanceNm - result.DistanceNm, 2), alt.DeltaDistanceNm);
        Assert.True(alt.DeltaDistanceNm > 0);
        Assert.Single(alt.Legs);
        Assert.Equal("from", alt.Waypoints[0].Name);
        Assert.Equal("to", alt.Waypoints[^1].Name);
        Assert.StartsWith("{\"vertices\":[[0.021,0.006]", alt.Polyline, StringComparison.Ordinal);
        Assert.NotNull(alt.Check);
        Assert.Equal(0, alt.Check!.MustReviewAwayFromStops);

        // Primary passes north of the island; alternative passes south.
        Assert.Contains(result.Waypoints, w => w.Lat > 0.023);
        Assert.Contains(alt.Waypoints, w => w.Lat < 0.017);
    }

    [Theory]
    [InlineData("vessel")]
    [InlineData("prefer")]
    [InlineData("avoid")]
    [InlineData("limits.snapRadiusMeters")]
    [InlineData("limits.areaKindsOff")]
    [InlineData("vessel.speedKnots")]
    [InlineData("alternatives:0")]
    [InlineData("alternatives:-1")]
    [InlineData("alternatives:4")]
    public async Task Bad_arguments_are_refused(string parameter)
    {
        var request = new PlanRouteRequest(new GeoPoint(0.005, 0.005), new GeoPoint(0.045, 0.02), Vessel: Vessel);
        var expectedParam = parameter;
        request = parameter switch
        {
            "vessel" => request with { Vessel = new VesselArguments(SpeedKnots: 6) },
            "prefer" => request with { Prefer = ["anchorages"] },
            "avoid" => request with { Avoid = ["fairways"] },
            "limits.snapRadiusMeters" => request with { Limits = new PlanRouteLimits(SnapRadiusMeters: 50_000) },
            "limits.areaKindsOff" => request with { Limits = new PlanRouteLimits(AreaKindsOff: ["not_a_kind"]) },
            "alternatives:0" => request with { Alternatives = 0 },
            "alternatives:-1" => request with { Alternatives = -1 },
            "alternatives:4" => request with { Alternatives = 4 },
            _ => request with { Vessel = Vessel with { SpeedKnots = -1 } },
        };
        if (parameter.StartsWith("alternatives:", StringComparison.Ordinal))
        {
            expectedParam = "alternatives";
        }

        var result = await Tool().InvokeAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.TryGetError(out var error));
        Assert.Equal(expectedParam, Assert.IsType<InvalidArgument>(error).Parameter);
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

    [Fact]
    public async Task Coarse_grid_sub_cell_land_spit_is_repaired_to_zero_must_review_away_from_stops()
    {
        // A ~11 km diagonal leg across 0..0.08 exceeds SingleGridCells at 5 m,
        // forcing the coarse 80 m grid. A 16 m thick LandArea spit lies between
        // 80 m cell centres and corners so the coarse raster misses it, while
        // the post-simplification vector repair pass catches CrossesLand and
        // detours cleanly around the spit on a local 5 m patch grid (#1967).
        const double cell = 80;
        var stepLat = cell / EncDotNet.S100.Navigation.PassageGeodesy.MetersPerDegreeLatitude;
        var stripMidLat = 50.25 * stepLat;
        var halfLat = 8.0 / EncDotNet.S100.Navigation.PassageGeodesy.MetersPerDegreeLatitude;
        var spit = S101AreaSynth.Box(stripMidLat - halfLat, 0.032, stripMidLat + halfLat, 0.044);

        var catalog = new FakeDatasetCatalog();
        catalog.Add(LoadedDatasetFactory.S101(
            "101SPIT",
            S101AreaSynth.Cell(
            [
                S101AreaSynth.DataCoverage(22_000, S101AreaSynth.Box(0, 0, 0.08, 0.08)),
                S101AreaSynth.DepthArea(10, S101AreaSynth.Box(0, 0, 0.08, 0.08), hole: spit),
                new S101AreaSynth.AreaFeature("LandArea", spit, new Dictionary<string, string>()),
            ]),
            LoadedDatasetFactory.Box(0, 0, 0.08, 0.08)));
        var sources = new RouteCheckSourceCache(new ProjNetCrsTransformFactory());
        var tool = new PlanRouteTool(catalog, sources, new CheckRouteTool(catalog, null, sources, TimeProvider.System), null, TimeProvider.System);

        var result = Ok(await tool.InvokeAsync(
            new PlanRouteRequest(
                new GeoPoint(0.005, 0.005),
                new GeoPoint(0.075, 0.075),
                Vessel: Vessel,
                Limits: new PlanRouteLimits(CellMeters: cell)),
            TestContext.Current.CancellationToken));

        Assert.True(result.Waypoints.Count >= 3);
        Assert.NotNull(result.Check);
        Assert.Equal(0, result.Check!.MustReview);
        Assert.Equal(0, result.Check.MustReviewAwayFromStops);
    }

    [Fact]
    public async Task AvoidZones_polygon_and_circle_hard_and_soft_deflect_route_in_one_call()
    {
        var tool = Tool();
        var from = new GeoPoint(0.005, 0.012);
        var to = new GeoPoint(0.045, 0.012);

        // Baseline without avoidZones is straight.
        var straight = Ok(await tool.InvokeAsync(new PlanRouteRequest(from, to, Vessel: Vessel, Check: false), TestContext.Current.CancellationToken));
        Assert.Equal(2, straight.Waypoints.Count);

        // Hard polygon deflects the route around [0.020..0.030, 0.009..0.015].
        var polyHard = Ok(await tool.InvokeAsync(
            new PlanRouteRequest(
                from,
                to,
                Vessel: Vessel,
                Check: false,
                AvoidZones:
                [
                    new PlanRouteAvoidZone(Vertices:
                    [
                        new GeoPoint(0.020, 0.009),
                        new GeoPoint(0.020, 0.015),
                        new GeoPoint(0.030, 0.015),
                        new GeoPoint(0.030, 0.009),
                    ]),
                ]),
            TestContext.Current.CancellationToken));
        Assert.True(polyHard.Waypoints.Count >= 3);
        Assert.Contains(polyHard.Waypoints, w => w.Lon < 0.009 || w.Lon > 0.015);

        // Soft circle deflects around (0.025, 0.012) radius 350 m.
        var circleSoft = Ok(await tool.InvokeAsync(
            new PlanRouteRequest(
                from,
                to,
                Vessel: Vessel,
                Check: false,
                AvoidZones: [new PlanRouteAvoidZone(Center: new GeoPoint(0.025, 0.012), RadiusMeters: 350, Mode: "soft")]),
            TestContext.Current.CancellationToken));
        Assert.True(circleSoft.Waypoints.Count >= 3);
        Assert.Contains(circleSoft.Waypoints, w => w.Lon < 0.009 || w.Lon > 0.015);

        // Hard circle also deflects cleanly.
        var circleHard = Ok(await tool.InvokeAsync(
            new PlanRouteRequest(
                from,
                to,
                Vessel: Vessel,
                Check: false,
                AvoidZones: [new PlanRouteAvoidZone(Center: new GeoPoint(0.025, 0.012), RadiusMeters: 350, Mode: "hard")]),
            TestContext.Current.CancellationToken));
        Assert.True(circleHard.Waypoints.Count >= 3);
        Assert.Contains(circleHard.Waypoints, w => w.Lon < 0.009 || w.Lon > 0.015);
    }

    [Theory]
    [InlineData("empty", "avoidZones[0]")]
    [InlineData("both", "avoidZones[0]")]
    [InlineData("few_vertices", "avoidZones[0].vertices")]
    [InlineData("bad_vertex", "avoidZones[0].vertices")]
    [InlineData("missing_center", "avoidZones[0].center")]
    [InlineData("bad_radius", "avoidZones[0].radiusMeters")]
    [InlineData("bad_mode", "avoidZones[0].mode")]
    public async Task Invalid_avoid_zones_are_refused(string kind, string expectedParam)
    {
        var zone = kind switch
        {
            "empty" => new PlanRouteAvoidZone(),
            "both" => new PlanRouteAvoidZone(
                Vertices: [new GeoPoint(0.01, 0.01), new GeoPoint(0.01, 0.02), new GeoPoint(0.02, 0.02)],
                Center: new GeoPoint(0.015, 0.015),
                RadiusMeters: 200),
            "few_vertices" => new PlanRouteAvoidZone(Vertices: [new GeoPoint(0.01, 0.01), new GeoPoint(0.02, 0.02)]),
            "bad_vertex" => new PlanRouteAvoidZone(Vertices: [new GeoPoint(99, 0.01), new GeoPoint(0.01, 0.02), new GeoPoint(0.02, 0.02)]),
            "missing_center" => new PlanRouteAvoidZone(RadiusMeters: 200),
            "bad_radius" => new PlanRouteAvoidZone(Center: new GeoPoint(0.015, 0.015), RadiusMeters: -10),
            _ => new PlanRouteAvoidZone(Center: new GeoPoint(0.015, 0.015), RadiusMeters: 200, Mode: "forbidden"),
        };

        var request = new PlanRouteRequest(new GeoPoint(0.005, 0.005), new GeoPoint(0.045, 0.02), Vessel: Vessel, AvoidZones: [zone]);
        var result = await Tool().InvokeAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.TryGetError(out var error));
        Assert.Equal(expectedParam, Assert.IsType<InvalidArgument>(error).Parameter);
    }

    [Fact]
    public async Task NoRoutePlanned_carries_structured_blockage_when_a_leg_fails()
    {
        // A hard avoid zone sealing the entire deep half (0..0.025° lon) across lat 0.020..0.030° blocks the leg.
        var wall = new PlanRouteAvoidZone(
            Vertices:
            [
                new GeoPoint(0.020, 0.000),
                new GeoPoint(0.020, 0.026),
                new GeoPoint(0.030, 0.026),
                new GeoPoint(0.030, 0.000),
            ],
            Mode: "hard");
        var request = new PlanRouteRequest(
            new GeoPoint(0.005, 0.012),
            new GeoPoint(0.045, 0.012),
            Vessel: Vessel,
            Check: false,
            Limits: new PlanRouteLimits(CellMeters: 20),
            AvoidZones: [wall]);

        var result = await Tool().InvokeAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.TryGetError(out var error));
        var none = Assert.IsType<NoRoutePlanned>(error);
        Assert.Equal("no_navigable_way", none.Reason);
        Assert.Equal(0, none.LegIndex);
        Assert.NotNull(none.Blockage);
        var blockage = none.Blockage!;
        Assert.Equal("avoid_zone", blockage.Kind);
        Assert.InRange(blockage.Location.Latitude, 0.019, 0.031);
        Assert.NotNull(blockage.ClosestFrom);
        Assert.NotNull(blockage.ClosestTo);
    }

    [Fact]
    public async Task NoRoutePlanned_reports_shoal_bar_with_controlling_depth()
    {
        // Synthetic S-101 cell with 10 m basins south (< 0.020) and north (> 0.030) separated by a 1.5 m shoal bar.
        var catalog = new FakeDatasetCatalog();
        catalog.Add(LoadedDatasetFactory.S101(
            "101BAR",
            S101AreaSynth.Cell(
            [
                S101AreaSynth.DataCoverage(22_000, S101AreaSynth.Box(0, 0, 0.05, 0.05)),
                S101AreaSynth.DepthArea(10, S101AreaSynth.Box(0, 0, 0.020, 0.05)),
                S101AreaSynth.DepthArea(1.5, S101AreaSynth.Box(0.020, 0, 0.030, 0.05)),
                S101AreaSynth.DepthArea(10, S101AreaSynth.Box(0.030, 0, 0.05, 0.05)),
            ]),
            LoadedDatasetFactory.Box(0, 0, 0.05, 0.05)));
        var sources = new RouteCheckSourceCache(new ProjNetCrsTransformFactory());
        var tool = new PlanRouteTool(catalog, sources, new CheckRouteTool(catalog, null, sources, TimeProvider.System), null);

        var result = await tool.InvokeAsync(
            new PlanRouteRequest(new GeoPoint(0.010, 0.025), new GeoPoint(0.040, 0.025), Vessel: Vessel, Check: false, Limits: new PlanRouteLimits(CellMeters: 20)),
            TestContext.Current.CancellationToken);

        Assert.True(result.TryGetError(out var error));
        var none = Assert.IsType<NoRoutePlanned>(error);
        Assert.Equal("no_navigable_way", none.Reason);
        Assert.NotNull(none.Blockage);
        var blockage = none.Blockage!;
        Assert.Equal("shoal_bar", blockage.Kind);
        Assert.Equal(1.5, blockage.ControllingDepthMeters);
        Assert.InRange(blockage.Location.Latitude, 0.019, 0.031);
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

    private static PlanRouteTool Tool(
        IPassageRouteWriter? writer = null,
        IReadOnlyList<S101AreaSynth.AreaFeature>? extraAreas = null,
        EncDotNet.S100.Datasets.S124.S124Dataset? s124 = null)
    {
        var catalog = new FakeDatasetCatalog();
        var features = new List<S101AreaSynth.AreaFeature>
        {
            S101AreaSynth.DataCoverage(22_000, S101AreaSynth.Box(0, 0, 0.05, 0.05)),
            S101AreaSynth.DepthArea(10, S101AreaSynth.Box(0, 0, 0.05, 0.025)),
            S101AreaSynth.DepthArea(1, S101AreaSynth.Box(0, 0.025, 0.05, 0.05)),
        };
        if (extraAreas is not null)
        {
            features.AddRange(extraAreas);
        }

        catalog.Add(LoadedDatasetFactory.S101(
            "101PLAN",
            S101AreaSynth.Cell(features),
            LoadedDatasetFactory.Box(0, 0, 0.05, 0.05)));
        if (s124 is not null)
        {
            catalog.Add(LoadedDatasetFactory.S124("124PLAN", s124, LoadedDatasetFactory.Box(0, 0, 0.05, 0.05)));
        }

        var sources = new RouteCheckSourceCache(new ProjNetCrsTransformFactory());
        return new PlanRouteTool(catalog, sources, new CheckRouteTool(catalog, null, sources, TimeProvider.System), writer, TimeProvider.System);
    }

    private static EncDotNet.S100.Datasets.S124.S124Dataset S124Warning(string dateStart, string dateEnd, (double Lat, double Lon)[] ring)
    {
        var preamble = new EncDotNet.S100.Datasets.S124.S124InformationType
        {
            Id = "pre.1",
            TypeCode = "NavwarnPreamble",
            Attributes = new Dictionary<string, string> { ["publicationTime"] = $"{dateStart}T00:00:00Z" },
            ComplexAttributes =
            [
                S124Synth.Complex("messageSeriesIdentifier", new Dictionary<string, string>
                {
                    ["agencyResponsibleForProduction"] = "TEST",
                    ["warningIdentifier"] = "TEST 001/26",
                    ["warningNumber"] = "1",
                    ["year"] = "2026",
                }),
            ],
        };
        var part = new EncDotNet.S100.Datasets.S124.S124Feature
        {
            Id = "part.1",
            FeatureType = "NavwarnPart",
            GeometryType = EncDotNet.S100.Features.S100GeometryType.Surface,
            ExteriorRing = [.. ring.Select(p => new EncDotNet.S100.DataModel.GeoPosition(p.Lat, p.Lon))],
            InteriorRings = [],
            Attributes = new Dictionary<string, string>(),
            ComplexAttributes =
            [
                S124Synth.Complex("fixedDateRange", new Dictionary<string, string>
                {
                    ["dateStart"] = dateStart,
                    ["dateEnd"] = dateEnd,
                }),
            ],
            References = [S124Synth.Ref("header", "#pre.1")],
        };
        return S124Synth.Dataset([part], [preamble]);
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
