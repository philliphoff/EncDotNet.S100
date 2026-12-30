using System.Text.Json.Nodes;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Position;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.McpTools;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Tests.DynamicSources;
using EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;
using ModelContextProtocol.Protocol;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The own-ship MCP tools (own-ship UX design P10) against the real helm,
/// route follower and a vessel link: <c>get_own_ship</c>,
/// <c>set_own_ship</c>, <c>show_own_ship</c>, <c>helm_vessel</c> and
/// <c>release_vessel</c>.
/// </summary>
public sealed class OwnShipMcpToolsTests : IDisposable
{
    private readonly RoutesService _routes = new(new ClockViewTime(TimeProvider.System));
    private readonly SteerableOwnShipPositionProvider _ship = SteerableOwnShipPositionProvider.CreateManual(new OwnShipPosition(
        50.8, -1.3, Angle.FromDegrees(90.0), Speed.FromKnots(6.0), DateTimeOffset.UnixEpoch));
    private readonly FakeVesselLink _vessel = new();
    private readonly OwnShipRouteFollower _follower;
    private readonly OwnShipMcpServices _services;
    private bool _shown = true;
    private int _centred;
    private int _panelOpened;
    private MapViewportSnapshot? _view = new()
    {
        MinLatitude = 50.0,
        MinLongitude = -2.0,
        MaxLatitude = 51.0,
        MaxLongitude = -1.0,
    };

    public OwnShipMcpToolsTests()
    {
        _follower = new OwnShipRouteFollower(
            _routes, _ship, _ship, _ship, () => _shown, shown => _shown = shown, () => _panelOpened++);
        _services = new OwnShipMcpServices(
            _ship, _ship, _ship, _routes, _follower, _vessel,
            () => _shown,
            shown => _shown = shown,
            () => _view,
            () => _centred++,
            () => OwnShipHandling.Default,
            action =>
            {
                action();
                return Task.CompletedTask;
            });
    }

    public void Dispose()
    {
        _follower.Dispose();
        _ship.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Route AddRoute(string name, params GeoPosition[] waypoints)
    {
        var route = _routes.Routes.CreateRoute(name);
        foreach (var waypoint in waypoints)
            route.AppendWaypoint(waypoint);
        return route;
    }

    private async Task<SetOwnShipResult> SetOk(SetOwnShipRequest request)
    {
        var result = await new SetOwnShipTool(_services).InvokeAsync(request, Ct);
        Assert.True(result.TryGetValue(out var ok), result.TryGetError(out var e) ? e.Message : null);
        return ok!;
    }

    private async Task<ToolError> SetErr(SetOwnShipRequest request)
    {
        var result = await new SetOwnShipTool(_services).InvokeAsync(request, Ct);
        Assert.True(result.TryGetError(out var error));
        return error!;
    }

    // ---- get_own_ship ------------------------------------------------------

    [Fact]
    public async Task Get_reports_position_course_speed_and_order()
    {
        var result = await new GetOwnShipTool(_services).InvokeAsync(Ct);

        Assert.True(result.TryGetValue(out var state));
        Assert.True(state!.Visible);
        Assert.Equal("simulated", state.Source);
        Assert.Equal("heading", state.SteerBy);
        Assert.Equal(50.8, state.Latitude!.Value, 6);
        Assert.Equal(-1.3, state.Longitude!.Value, 6);
        Assert.Equal(90.0, state.Cog!.Value, 6);
        Assert.Equal(6.0, state.SogKnots!.Value, 6);
        Assert.Equal(Speed.FromKnots(6.0).TotalMetresPerSecond, state.Sog!.Value, 6);
        Assert.Equal(90.0, state.OrderedCog, 6);
        Assert.Equal(6.0, state.OrderedSogKnots, 6);
        Assert.Equal("slow", state.Order);
        Assert.False(state.Held);
        Assert.Null(state.Route);
        Assert.Null(state.Vessel);
    }

    [Fact]
    public async Task Get_reports_a_restored_track_held_and_resume_sets_off_along_it()
    {
        var route = AddRoute("Approach", new GeoPosition(50.801, -1.35), new GeoPosition(50.801, -1.2));
        _ship.Hold();
        Assert.True(_follower.RestoreTrack(route.Id));

        var result = await new GetOwnShipTool(_services).InvokeAsync(Ct);

        Assert.True(result.TryGetValue(out var state));
        Assert.Equal("track", state!.SteerBy);
        Assert.True(state.Held);
        Assert.Equal(route.Id, state.Route!.RouteId);

        var resumed = await SetOk(new SetOwnShipRequest(Hold: false));
        Assert.False(resumed.OwnShip.Held);
        Assert.Equal("track", resumed.OwnShip.SteerBy);
    }

    [Fact]
    public async Task Get_reports_the_turn_preset()
    {
        await SetOk(new SetOwnShipRequest(Turn: "hard"));

        var result = await new GetOwnShipTool(_services).InvokeAsync(Ct);

        Assert.True(result.TryGetValue(out var state));
        Assert.Equal("hard", state!.TurnPreset);
        Assert.Equal(OwnShipHandling.Default.HardTurnDegPerMin, state.TurnRateDegPerMin, 6);
    }

    [Fact]
    public async Task Get_reports_a_shadowed_vessel_as_ais()
    {
        _vessel.Status = new HelmVesselStatus(235_000_001, "FERRY", HelmVesselMode.Shadow, null, null);

        var result = await new GetOwnShipTool(_services).InvokeAsync(Ct);

        Assert.True(result.TryGetValue(out var state));
        Assert.Equal("ais", state!.Source);
        Assert.Equal(235_000_001u, state.Vessel!.Mmsi);
        Assert.Equal("FERRY", state.Vessel.Name);
        Assert.Equal("shadow", state.Vessel.Mode);
        Assert.True(state.Vessel.Waiting);
        Assert.False(state.Vessel.Lost);
    }

    [Fact]
    public async Task Get_serializes_through_the_viewer_json_context()
    {
        var wire = McpAdapterShared.Translate(await new GetOwnShipTool(_services).InvokeAsync(Ct));

        Assert.False(wire.IsError);
        var json = JsonNode.Parse(Assert.IsType<TextContentBlock>(wire.Content[0]).Text)!;
        Assert.Equal("heading", (string?)json["steerBy"]);
        Assert.Equal("slow", (string?)json["order"]);
    }

    // ---- set_own_ship ------------------------------------------------------

    [Fact]
    public async Task Position_with_kinematics_places_own_ship()
    {
        var ok = await SetOk(new SetOwnShipRequest(Lat: 47.6, Lon: -122.3, Cog: 180.0, Sog: 4.0, Heading: 175.0));

        Assert.Equal(47.6, _ship.Current!.Latitude, 9);
        Assert.Equal(-122.3, _ship.Current.Longitude, 9);
        Assert.Equal(180.0, _ship.Current.CourseOverGround!.Value.TotalDegrees, 6);
        Assert.Equal(175.0, _ship.Current.Heading!.Value.TotalDegrees, 6);
        Assert.Equal(175.0, ok.Heading);
        Assert.Equal(47.6, ok.OwnShip.Latitude!.Value, 9);
    }

    [Fact]
    public async Task Course_only_orders_a_course()
    {
        await SetOk(new SetOwnShipRequest(Cog: 45.0));

        Assert.Equal(45.0, _ship.OrderedCourseDeg, 6);
        Assert.Equal(50.8, _ship.Current!.Latitude, 9);
    }

    [Fact]
    public async Task SogKnots_orders_a_speed_in_knots()
    {
        var ok = await SetOk(new SetOwnShipRequest(SogKnots: 9.0));

        Assert.Equal(9.0, ok.OwnShip.OrderedSogKnots, 6);
        Assert.Equal(Speed.FromKnots(9.0).TotalMetresPerSecond, ok.Sog!.Value, 6);
        Assert.Equal("half", ok.OwnShip.Order);
    }

    [Fact]
    public async Task Sog_and_sogKnots_together_are_rejected()
    {
        var error = Assert.IsType<InvalidArgument>(await SetErr(new SetOwnShipRequest(Sog: 3.0, SogKnots: 6.0)));
        Assert.Equal("sogKnots", error.Parameter);
    }

    [Fact]
    public async Task Order_sets_the_engine_telegraph()
    {
        var ok = await SetOk(new SetOwnShipRequest(Order: "full"));

        Assert.Equal(EngineOrder.Full, _ship.EngineOrder);
        Assert.Equal("full", ok.Order);
        Assert.Equal(OwnShipHandling.Default.FullKnots, ok.OwnShip.OrderedSogKnots, 6);
    }

    [Fact]
    public async Task Order_with_a_speed_or_unknown_order_is_rejected()
    {
        Assert.Equal("order", Assert.IsType<InvalidArgument>(await SetErr(new SetOwnShipRequest(SogKnots: 3.0, Order: "half"))).Parameter);
        Assert.Equal("order", Assert.IsType<InvalidArgument>(await SetErr(new SetOwnShipRequest(Order: "flank"))).Parameter);
    }

    [Fact]
    public async Task Hold_then_resume()
    {
        var held = await SetOk(new SetOwnShipRequest(Hold: true));
        Assert.True(held.OwnShip.Held);
        Assert.Equal("stop", held.OwnShip.Order);
        Assert.Equal("slow", held.OwnShip.ResumeOrder);
        Assert.Equal("hold", held.HoldAction);

        var resumed = await SetOk(new SetOwnShipRequest(Hold: false));
        Assert.False(resumed.OwnShip.Held);
        Assert.Equal("slow", resumed.OwnShip.Order);
        Assert.Equal("resume", resumed.HoldAction);
    }

    [Fact]
    public async Task Invalid_basic_requests_are_rejected()
    {
        Assert.Equal("lon", Assert.IsType<InvalidArgument>(await SetErr(new SetOwnShipRequest(Lat: 47.0))).Parameter);
        Assert.Equal("heading", Assert.IsType<InvalidArgument>(await SetErr(new SetOwnShipRequest(Heading: 10.0))).Parameter);
        Assert.Equal("request", Assert.IsType<InvalidArgument>(await SetErr(new SetOwnShipRequest())).Parameter);
        Assert.Equal("lat", Assert.IsType<InvalidArgument>(await SetErr(new SetOwnShipRequest(Lat: 91.0, Lon: 0.0))).Parameter);
        Assert.Equal("sog", Assert.IsType<InvalidArgument>(await SetErr(new SetOwnShipRequest(Sog: -1.0))).Parameter);
        Assert.Equal("cog", Assert.IsType<InvalidArgument>(await SetErr(new SetOwnShipRequest(Cog: double.NaN))).Parameter);
        Assert.Equal("steerBy", Assert.IsType<InvalidArgument>(await SetErr(new SetOwnShipRequest(SteerBy: "wind"))).Parameter);
        Assert.Equal("turn", Assert.IsType<InvalidArgument>(await SetErr(new SetOwnShipRequest(Turn: "snappy"))).Parameter);
        Assert.Equal("join", Assert.IsType<InvalidArgument>(await SetErr(new SetOwnShipRequest(Join: "nearest"))).Parameter);
    }

    [Fact]
    public async Task Track_inside_the_limit_follows_the_route()
    {
        var route = AddRoute("Approach", new GeoPosition(50.801, -1.35), new GeoPosition(50.801, -1.2));

        var ok = await SetOk(new SetOwnShipRequest(SteerBy: "track", RouteId: route.Id));

        Assert.Equal(OwnShipSteerBy.Track, _ship.SteerBy);
        Assert.Same(route, _routes.Routes.ActiveRoute);
        Assert.Equal("track", ok.SteerBy);
        Assert.Equal("nearest", ok.Join);
        Assert.Equal(route.Id, ok.OwnShip.Route!.RouteId);
        Assert.Equal("Approach", ok.OwnShip.Route.Name);
        Assert.Equal(0, ok.OwnShip.Route.Leg);
        Assert.Equal(0, _panelOpened);
    }

    [Fact]
    public async Task Track_defaults_to_the_active_route_and_turns_own_ship_on()
    {
        _shown = false;
        var route = AddRoute("Approach", new GeoPosition(50.801, -1.35), new GeoPosition(50.801, -1.2));
        _routes.Routes.SetActiveRoute(route);

        var ok = await SetOk(new SetOwnShipRequest(SteerBy: "track"));

        Assert.True(_shown);
        Assert.True(ok.OwnShip.Visible);
        Assert.Equal(route.Id, ok.RouteId);
    }

    [Fact]
    public async Task Track_outside_the_limit_needs_join()
    {
        var route = AddRoute("Approach", new GeoPosition(50.5, -1.5), new GeoPosition(50.5, -1.1));

        var error = Assert.IsType<OwnShipJoinRequired>(await SetErr(new SetOwnShipRequest(RouteId: route.Id)));

        Assert.Equal("join_required", error.Code);
        Assert.Equal(route.Id, error.RouteId);
        Assert.Equal(OwnShipSteerBy.Heading, _ship.SteerBy);
        Assert.Null(_follower.Pending);
        Assert.Equal(0, _panelOpened);

        var ok = await SetOk(new SetOwnShipRequest(RouteId: route.Id, Join: "first_waypoint"));

        Assert.Equal("first_waypoint", ok.Join);
        Assert.Equal(OwnShipSteerBy.Track, _ship.SteerBy);
        Assert.Equal(50.5, _ship.Current!.Latitude, 9);
        Assert.Equal(-1.5, _ship.Current.Longitude, 9);
    }

    [Fact]
    public async Task Track_with_unknown_or_legless_route_fails()
    {
        Assert.IsType<RouteNotFound>(await SetErr(new SetOwnShipRequest(RouteId: "nope")));
        Assert.IsType<RouteNotFound>(await SetErr(new SetOwnShipRequest(SteerBy: "track")));

        var route = AddRoute("One", new GeoPosition(50.5, -1.5));
        Assert.IsType<OwnShipRouteHasNoLeg>(await SetErr(new SetOwnShipRequest(RouteId: route.Id)));
    }

    [Fact]
    public async Task Track_with_a_course_or_speed_is_rejected()
    {
        var route = AddRoute("Approach", new GeoPosition(50.801, -1.35), new GeoPosition(50.801, -1.2));

        Assert.Equal("cog", Assert.IsType<InvalidArgument>(await SetErr(new SetOwnShipRequest(RouteId: route.Id, Cog: 10.0))).Parameter);
        Assert.Equal("order", Assert.IsType<InvalidArgument>(await SetErr(new SetOwnShipRequest(SteerBy: "track", Order: "half"))).Parameter);
        Assert.Equal("routeId", Assert.IsType<InvalidArgument>(await SetErr(new SetOwnShipRequest(SteerBy: "heading", RouteId: route.Id))).Parameter);
    }

    [Fact]
    public async Task SteerBy_heading_ends_track()
    {
        var route = AddRoute("Approach", new GeoPosition(50.801, -1.35), new GeoPosition(50.801, -1.2));
        await SetOk(new SetOwnShipRequest(RouteId: route.Id));

        var ok = await SetOk(new SetOwnShipRequest(SteerBy: "heading"));

        Assert.Equal(OwnShipSteerBy.Heading, _ship.SteerBy);
        Assert.Equal("heading", ok.OwnShip.SteerBy);
        Assert.Null(ok.OwnShip.Route);
    }

    [Fact]
    public async Task Steering_while_shadowing_is_rejected()
    {
        _vessel.Status = new HelmVesselStatus(235_000_001, null, HelmVesselMode.Shadow, DateTimeOffset.UnixEpoch, null);

        var error = Assert.IsType<OwnShipShadowing>(await SetErr(new SetOwnShipRequest(Cog: 10.0)));

        Assert.Equal("own_ship_shadowing", error.Code);
        Assert.Equal(90.0, _ship.OrderedCourseDeg, 6);
    }

    [Fact]
    public async Task Steering_after_start_from_is_allowed()
    {
        _vessel.Status = new HelmVesselStatus(235_000_001, null, HelmVesselMode.StartFrom, DateTimeOffset.UnixEpoch, null);

        await SetOk(new SetOwnShipRequest(Cog: 10.0));

        Assert.Equal(10.0, _ship.OrderedCourseDeg, 6);
    }

    [Fact]
    public async Task Join_required_is_a_structured_tool_error()
    {
        var route = AddRoute("Approach", new GeoPosition(50.5, -1.5), new GeoPosition(50.5, -1.1));

        var wire = McpAdapterShared.Translate(await new SetOwnShipTool(_services).InvokeAsync(new SetOwnShipRequest(RouteId: route.Id), Ct));

        Assert.True(wire.IsError);
        Assert.Contains("join_required", Assert.IsType<TextContentBlock>(wire.Content[0]).Text, StringComparison.Ordinal);
    }

    // ---- show_own_ship -----------------------------------------------------

    [Fact]
    public async Task Show_turns_own_ship_off_and_on()
    {
        var off = await new ShowOwnShipTool(_services).InvokeAsync(new ShowOwnShipRequest(false), Ct);
        Assert.True(off.TryGetValue(out var offState));
        Assert.False(offState!.Visible);
        Assert.False(_shown);

        var on = await new ShowOwnShipTool(_services).InvokeAsync(new ShowOwnShipRequest(true, CentreMap: true), Ct);
        Assert.True(on.TryGetValue(out var onState));
        Assert.True(onState!.Visible);
        Assert.Equal(1, _centred);
    }

    [Fact]
    public async Task Show_at_centre_places_own_ship_held_in_the_middle_of_the_view()
    {
        _shown = false;

        var result = await new ShowOwnShipTool(_services).InvokeAsync(new ShowOwnShipRequest(true, AtCentre: true), Ct);

        Assert.True(result.TryGetValue(out var state));
        Assert.True(_shown);
        Assert.Equal(50.5, state!.Latitude!.Value, 9);
        Assert.Equal(-1.5, state.Longitude!.Value, 9);
        Assert.True(state.Held);
    }

    [Fact]
    public async Task Show_at_centre_without_a_view_or_hidden_fails()
    {
        Assert.True((await new ShowOwnShipTool(_services).InvokeAsync(new ShowOwnShipRequest(false, AtCentre: true), Ct)).TryGetError(out var hidden));
        Assert.IsType<InvalidArgument>(hidden);

        _view = null;
        Assert.True((await new ShowOwnShipTool(_services).InvokeAsync(new ShowOwnShipRequest(true, AtCentre: true), Ct)).TryGetError(out var noView));
        Assert.IsType<MapNotReady>(noView);
    }

    // ---- helm_vessel / release_vessel --------------------------------------

    [Fact]
    public async Task Helm_vessel_shadows_and_release_lets_go()
    {
        var helm = await new HelmVesselTool(_services).InvokeAsync(new HelmVesselRequest(235_000_001, "shadow"), Ct);

        Assert.True(helm.TryGetValue(out var engaged));
        Assert.Equal((235_000_001u, HelmVesselMode.Shadow), Assert.Single(_vessel.Engaged));
        Assert.False(engaged!.Waiting);
        Assert.Equal("ais", engaged.OwnShip.Source);
        Assert.Equal("shadow", engaged.OwnShip.Vessel!.Mode);

        var release = await new ReleaseVesselTool(_services).InvokeAsync(Ct);

        Assert.True(release.TryGetValue(out var released));
        Assert.Equal(1, _vessel.Releases);
        Assert.Equal("simulated", released!.Source);
        Assert.Null(released.Vessel);
    }

    [Fact]
    public async Task Helm_vessel_start_from()
    {
        var helm = await new HelmVesselTool(_services).InvokeAsync(new HelmVesselRequest(235_000_001, "start_from"), Ct);

        Assert.True(helm.TryGetValue(out var engaged));
        Assert.Equal(HelmVesselMode.StartFrom, Assert.Single(_vessel.Engaged).Mode);
        Assert.Equal("simulated", engaged!.OwnShip.Source);
        Assert.Equal("start_from", engaged.OwnShip.Vessel!.Mode);
    }

    [Theory]
    [InlineData(0L, "shadow", "mmsi")]
    [InlineData(1_000_000_000L, "shadow", "mmsi")]
    [InlineData(235_000_001L, "follow", "mode")]
    public async Task Helm_vessel_rejects_bad_arguments(long mmsi, string mode, string parameter)
    {
        var result = await new HelmVesselTool(_services).InvokeAsync(new HelmVesselRequest(mmsi, mode), Ct);

        Assert.True(result.TryGetError(out var error));
        Assert.Equal(parameter, Assert.IsType<InvalidArgument>(error).Parameter);
        Assert.Empty(_vessel.Engaged);
    }

    // ---- Live PositionInput metadata & guards (#2065) ----------------------

    [Fact]
    public async Task Get_reports_live_position_input_metadata_and_set_own_ship_is_rejected()
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var controller = new FakeMcpSourceController
        {
            IsPositionInput = true,
            HasConfiguredProviders = true,
            ActiveProviderId = "gpsd",
            ActiveProviderName = "Pi gpsd",
            LiveFixKind = DynamicSourceKind.Replayed,
            ConnectionState = PositionConnectionState.Connected,
            IsLiveFixStale = false,
            LastLiveFix = new PositionFix
            {
                Latitude = 47.6062,
                Longitude = -122.3321,
                CourseOverGround = Angle.FromDegrees(185),
                SpeedOverGround = Speed.FromKnots(8.5),
                Quality = PositionFixQuality.RtkFixed,
                HorizontalAccuracy = Length.FromMetres(0.5),
                SatellitesInUse = 15,
                Hdop = 0.6,
                Timestamp = now.AddSeconds(-1),
                ReceivedAt = now,
                ProviderId = "gpsd",
            },
            LastLiveFixReceivedAt = now,
        };
        var position = new StubOwnShipPositionProvider { Kind = DynamicSourceKind.Replayed };
        var services = new OwnShipMcpServices(
            position, _ship, _ship, _routes, _follower, _vessel,
            () => _shown,
            shown => _shown = shown,
            () => _view,
            () => _centred++,
            () => OwnShipHandling.Default,
            action =>
            {
                action();
                return Task.CompletedTask;
            },
            controller);

        var result = await new GetOwnShipTool(services).InvokeAsync(Ct);
        Assert.True(result.TryGetValue(out var state));
        Assert.Equal("position_input", state!.Source);
        Assert.False(state.IsSimulated);
        Assert.NotNull(state.PositionInput);
        Assert.Equal("gpsd", state.PositionInput!.ProviderId);
        Assert.Equal("Pi gpsd", state.PositionInput.ProviderName);
        Assert.Equal("replayed", state.PositionInput.Kind);
        Assert.Equal("connected", state.PositionInput.ConnectionState);
        Assert.False(state.PositionInput.IsStale);
        Assert.Equal("rtk_fixed", state.PositionInput.Quality);
        Assert.Equal(0.5, state.PositionInput.HorizontalAccuracyMetres!.Value, 6);
        Assert.Equal(15, state.PositionInput.SatellitesInUse);
        Assert.Equal(0.6, state.PositionInput.Hdop!.Value, 6);
        Assert.Equal(now, state.PositionInput.ReceivedAtUtc);

        // Wire JSON preserves existing fields and adds isSimulated + positionInput cleanly.
        var wire = McpAdapterShared.Translate(result);
        Assert.False(wire.IsError);
        var json = JsonNode.Parse(Assert.IsType<TextContentBlock>(wire.Content[0]).Text)!;
        Assert.Equal("position_input", (string?)json["source"]);
        Assert.Equal(false, (bool?)json["isSimulated"]);
        Assert.Equal("rtk_fixed", (string?)json["positionInput"]!["quality"]);
        Assert.Equal("Pi gpsd", (string?)json["positionInput"]!["providerName"]);
        Assert.Equal("slow", (string?)json["order"]);

        // A simulated input is no more real than the helm.
        position.Kind = DynamicSourceKind.Simulated;
        Assert.True((await new GetOwnShipTool(services).InvokeAsync(Ct)).TryGetValue(out var made));
        Assert.True(made!.IsSimulated);

        // Steering / moving while live position input is active returns a structured error.
        var setResult = await new SetOwnShipTool(services).InvokeAsync(new SetOwnShipRequest(Cog: 45.0), Ct);
        Assert.True(setResult.TryGetError(out var setError));
        var activeErr = Assert.IsType<OwnShipPositionInputActive>(setError);
        Assert.Equal("own_ship_position_input_active", activeErr.Code);

        var setWire = McpAdapterShared.Translate(setResult);
        Assert.True(setWire.IsError);
        Assert.Contains("own_ship_position_input_active", Assert.IsType<TextContentBlock>(setWire.Content[0]).Text, StringComparison.Ordinal);
    }

    private sealed class FakeMcpSourceController : IOwnShipSourceController
    {
        public bool IsPositionInput { get; set; }
        public bool IsLiveFixStale { get; set; }
        public bool HasConfiguredProviders { get; set; }
        public PositionConnectionState ConnectionState { get; set; }
        public string? ActiveProviderId { get; set; }
        public string? ActiveProviderName { get; set; }

        public DynamicSourceKind? LiveFixKind { get; set; }
        public PositionFix? LastLiveFix { get; set; }
        public string? LastLiveFixProviderName => ActiveProviderName;
        public DateTimeOffset? LastLiveFixReceivedAt { get; set; }
        public event EventHandler? SourceChanged { add { } remove { } }
        public void UseSimulated() => IsPositionInput = false;
        public void UsePositionInput(bool persist = true) => IsPositionInput = true;
        public bool RestoreFromSettings() => false;
        public void OnOverlayEnabledChanged(bool enabled) { }
        public Task<PositionFix?> GetCurrentPositionAsync(CancellationToken cancellationToken = default) => Task.FromResult(LastLiveFix);
    }
}
