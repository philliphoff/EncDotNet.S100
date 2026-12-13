using System.ComponentModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer.McpTools;

/// <summary>
/// What the own-ship MCP tools (<c>get_own_ship</c>, <c>set_own_ship</c>,
/// <c>show_own_ship</c>, <c>helm_vessel</c>, <c>release_vessel</c>) act
/// through: the same helm, route follower and vessel link the Own ship panel
/// and the map use (own-ship UX design P10), so automation follows the UI.
/// </summary>
internal sealed class OwnShipMcpServices
{
    /// <summary>Creates the services.</summary>
    /// <param name="provider">Own ship's live fix.</param>
    /// <param name="helm">Steers own ship.</param>
    /// <param name="state">The helm's ordered values, steer-by mode and Track progress.</param>
    /// <param name="routes">The routes, to resolve a <c>routeId</c>.</param>
    /// <param name="follower">Starts following a route by Track.</param>
    /// <param name="vesselLink">Starts from, shadows and releases an AIS vessel.</param>
    /// <param name="isShown">Whether own ship is on.</param>
    /// <param name="show">Turns own ship on or off.</param>
    /// <param name="view">The active map's view, or <see langword="null"/> before there is one.</param>
    /// <param name="centre">Centres the active map on own ship.</param>
    /// <param name="handling">The vessel's handling: the turn presets' rates.</param>
    /// <param name="dispatch">Runs an action on the UI thread.</param>
    public OwnShipMcpServices(
        IOwnShipPositionProvider provider,
        IOwnShipHelm helm,
        IOwnShipHelmState state,
        RoutesService routes,
        OwnShipRouteFollower follower,
        IOwnShipVesselLink vesselLink,
        Func<bool> isShown,
        Action<bool> show,
        Func<MapViewportSnapshot?> view,
        Action centre,
        Func<OwnShipHandling> handling,
        Func<Action, Task> dispatch)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(helm);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(follower);
        ArgumentNullException.ThrowIfNull(vesselLink);
        ArgumentNullException.ThrowIfNull(isShown);
        ArgumentNullException.ThrowIfNull(show);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(centre);
        ArgumentNullException.ThrowIfNull(handling);
        ArgumentNullException.ThrowIfNull(dispatch);
        Provider = provider;
        Helm = helm;
        State = state;
        Routes = routes;
        Follower = follower;
        VesselLink = vesselLink;
        IsShown = isShown;
        Show = show;
        View = view;
        Centre = centre;
        Handling = handling;
        Dispatch = dispatch;
    }

    /// <summary>Own ship's live fix.</summary>
    public IOwnShipPositionProvider Provider { get; }

    /// <summary>Steers own ship.</summary>
    public IOwnShipHelm Helm { get; }

    /// <summary>The helm's ordered values, steer-by mode and Track progress.</summary>
    public IOwnShipHelmState State { get; }

    /// <summary>The routes.</summary>
    public RoutesService Routes { get; }

    /// <summary>Starts following a route by Track.</summary>
    public OwnShipRouteFollower Follower { get; }

    /// <summary>Starts from, shadows and releases an AIS vessel.</summary>
    public IOwnShipVesselLink VesselLink { get; }

    /// <summary>Whether own ship is on.</summary>
    public Func<bool> IsShown { get; }

    /// <summary>Turns own ship on or off.</summary>
    public Action<bool> Show { get; }

    /// <summary>The active map's view.</summary>
    public Func<MapViewportSnapshot?> View { get; }

    /// <summary>Centres the active map on own ship.</summary>
    public Action Centre { get; }

    /// <summary>The vessel's handling.</summary>
    public Func<OwnShipHandling> Handling { get; }

    /// <summary>Runs an action on the UI thread.</summary>
    public Func<Action, Task> Dispatch { get; }

    /// <summary>Reads own ship's state as <c>get_own_ship</c> reports it. Call on the UI thread.</summary>
    public OwnShipStateDto Snapshot()
    {
        var fix = Provider.Current;
        var vessel = VesselLink.Status;
        var track = State.SteerBy == OwnShipSteerBy.Track ? State.Track : null;
        var turnRatePerMin = State.TurnRateDegPerSec * 60.0;
        var handling = Handling();
        string? preset = null;
        foreach (var (name, rate) in new[]
        {
            ("gentle", handling.GentleTurnDegPerMin),
            ("standard", handling.StandardTurnDegPerMin),
            ("hard", handling.HardTurnDegPerMin),
        })
        {
            if (Math.Abs(rate - turnRatePerMin) < 0.5)
            {
                preset = name;
                break;
            }
        }

        return new OwnShipStateDto(
            Visible: IsShown(),
            Source: vessel is { Mode: HelmVesselMode.Shadow } ? "ais" : "simulated",
            SteerBy: State.SteerBy == OwnShipSteerBy.Track ? "track" : "heading",
            Latitude: fix?.Latitude,
            Longitude: fix?.Longitude,
            Cog: fix?.CourseOverGround?.TotalDegrees,
            Heading: fix?.Heading?.TotalDegrees ?? fix?.CourseOverGround?.TotalDegrees,
            Sog: fix?.SpeedOverGround?.TotalMetresPerSecond,
            SogKnots: fix?.SpeedOverGround?.TotalKnots,
            OrderedCog: State.OrderedCourseDeg,
            OrderedSog: State.OrderedSpeedMs,
            OrderedSogKnots: State.OrderedSpeedMs / Quantities.Speed.MetresPerSecondPerKnot,
            Order: OwnShipMcpNames.Order(State.EngineOrder),
            TrimKnots: State.TrimKnots,
            Held: State.IsHeld,
            ResumeOrder: State.IsHeld ? OwnShipMcpNames.Order(State.ResumeEngineOrder) : null,
            TurnRateDegPerMin: turnRatePerMin,
            TurnPreset: preset,
            RateOfTurnDegPerMin: State.RateOfTurnDegPerMin,
            Route: track is null ? null : new OwnShipRouteDto(
                track.RouteId,
                track.RouteName,
                track.LegIndex,
                track.NextWaypointLabel,
                track.CrossTrackMetres,
                track.CrossTrackLimitMetres,
                track.DistanceToNextMetres,
                track.DistanceToNextMetres / Quantities.Length.MetresPerNauticalMile,
                track.TimeToNext?.TotalSeconds),
            Vessel: vessel is null ? null : new OwnShipVesselDto(
                vessel.Mmsi,
                vessel.Name,
                OwnShipMcpNames.Mode(vessel.Mode),
                vessel.LastReportUtc,
                vessel.IsWaiting,
                vessel.IsLost,
                vessel.LostFor?.TotalSeconds));
    }

    /// <summary>The route <paramref name="routeId"/>, or the active route when it is <see langword="null"/>.</summary>
    public Route? FindRoute(string? routeId) =>
        routeId is null ? Routes.Routes.ActiveRoute : Routes.Routes.FindById(routeId);
}

/// <summary>The wire names of own-ship enums.</summary>
internal static class OwnShipMcpNames
{
    /// <summary>The wire name of an engine order.</summary>
    public static string Order(EngineOrder order) => order switch
    {
        EngineOrder.Stop => "stop",
        EngineOrder.DeadSlow => "dead_slow",
        EngineOrder.Slow => "slow",
        EngineOrder.Half => "half",
        _ => "full",
    };

    /// <summary>Parses an engine order's wire name.</summary>
    public static EngineOrder? ParseOrder(string value) => value.Trim().ToLowerInvariant() switch
    {
        "stop" => EngineOrder.Stop,
        "dead_slow" => EngineOrder.DeadSlow,
        "slow" => EngineOrder.Slow,
        "half" => EngineOrder.Half,
        "full" => EngineOrder.Full,
        _ => null,
    };

    /// <summary>The wire name of how own ship uses a vessel.</summary>
    public static string Mode(HelmVesselMode mode) => mode == HelmVesselMode.Shadow ? "shadow" : "start_from";

    /// <summary>Parses how own ship uses a vessel.</summary>
    public static HelmVesselMode? ParseMode(string value) => value.Trim().ToLowerInvariant() switch
    {
        "start_from" => HelmVesselMode.StartFrom,
        "shadow" => HelmVesselMode.Shadow,
        _ => null,
    };
}

/// <summary>Own ship's state, as <c>get_own_ship</c> returns it (own-ship UX design P10).</summary>
[Description("Own ship's state: on/off, source, steer-by mode, position, actual and ordered course and speed, engine order, turn rate, and the followed route or vessel.")]
internal sealed record OwnShipStateDto(
    [property: Description("Whether own ship is shown on the map (the right rail's Own ship button).")] bool Visible,
    [property: Description("'simulated' (the helm sails it, including after starting from an AIS vessel) or 'ais' (it shadows an AIS vessel's reports).")] string Source,
    [property: Description("'heading' (the ordered course and engine order) or 'track' (along a route).")] string SteerBy,
    [property: Description("WGS-84 latitude in decimal degrees, or null before the first fix.")] double? Latitude,
    [property: Description("WGS-84 longitude in decimal degrees, or null before the first fix.")] double? Longitude,
    [property: Description("Actual course over ground, degrees true.")] double? Cog,
    [property: Description("Heading, degrees true (course when no separate heading is known).")] double? Heading,
    [property: Description("Actual speed over ground, metres per second.")] double? Sog,
    [property: Description("Actual speed over ground, knots.")] double? SogKnots,
    [property: Description("Ordered course, degrees true; the vessel turns toward it at its turn rate.")] double OrderedCog,
    [property: Description("Ordered speed, metres per second (zero while held); the vessel ramps toward it.")] double OrderedSog,
    [property: Description("Ordered speed, knots.")] double OrderedSogKnots,
    [property: Description("The engine telegraph: stop, dead_slow, slow, half or full.")] string Order,
    [property: Description("The trim on the engine order, knots (zero at a detent).")] double TrimKnots,
    [property: Description("Whether the vessel is held (stopped, remembering its order for Resume).")] bool Held,
    [property: Description("The order Resume returns to while held, else null.")] string? ResumeOrder,
    [property: Description("How fast the vessel turns toward the ordered course, degrees per minute.")] double TurnRateDegPerMin,
    [property: Description("'gentle', 'standard' or 'hard' when the turn rate is that preset's, else null.")] string? TurnPreset,
    [property: Description("Rate of turn now, degrees per minute; positive to starboard.")] double RateOfTurnDegPerMin,
    [property: Description("The route followed by Track, or null when steering by heading.")] OwnShipRouteDto? Route,
    [property: Description("The AIS vessel own ship started from or shadows, or null.")] OwnShipVesselDto? Vessel);

/// <summary>Own ship's progress along the route it follows by Track.</summary>
[Description("Own ship's progress along the route it follows by Track.")]
internal sealed record OwnShipRouteDto(
    [property: Description("The route's id, as list_routes reports it.")] string RouteId,
    [property: Description("The route's name, or null.")] string? Name,
    [property: Description("The leg own ship is on, from 0.")] int Leg,
    [property: Description("The next waypoint: 'WP 3' or its name.")] string NextWaypoint,
    [property: Description("Cross-track error, metres; positive to starboard of the leg.")] double XteMetres,
    [property: Description("The leg's cross-track limit on that side, metres.")] double XteLimitMetres,
    [property: Description("Distance to the next waypoint, metres.")] double DtgMetres,
    [property: Description("Distance to the next waypoint, nautical miles.")] double DtgNm,
    [property: Description("Time to the next waypoint at the speed over ground, seconds; null when stopped.")] double? TtgSeconds);

/// <summary>The AIS vessel own ship started from or shadows.</summary>
[Description("The AIS vessel own ship started from or shadows.")]
internal sealed record OwnShipVesselDto(
    [property: Description("The vessel's MMSI.")] uint Mmsi,
    [property: Description("The vessel's name, or null when not known.")] string? Name,
    [property: Description("'start_from' (copied once, then simulated) or 'shadow' (follows each report).")] string Mode,
    [property: Description("When the vessel last reported (UTC), or null while waiting for its first report.")] DateTimeOffset? LastReportUtc,
    [property: Description("Whether own ship is waiting for the vessel's first report.")] bool Waiting,
    [property: Description("Whether the shadowed vessel has stopped reporting (own ship dead-reckons).")] bool Lost,
    [property: Description("How long the vessel has been lost, seconds, or null.")] double? LostForSeconds);

/// <summary>Result of <c>helm_vessel</c>.</summary>
[Description("Result of helm_vessel: whether own ship took the vessel's report at once or waits for one, and own ship's state.")]
internal sealed record HelmVesselResultDto(
    [property: Description("True while own ship waits for the vessel's first report (it isn't in the AIS picture yet).")] bool Waiting,
    [property: Description("Own ship's state after the change.")] OwnShipStateDto OwnShip);

/// <summary>
/// Own ship shadows an AIS vessel, so it can't be steered: the vessel's next
/// report would move it back (own-ship UX design P7; the panel greys its
/// controls).
/// </summary>
/// <param name="Mmsi">The shadowed vessel.</param>
[Description("Raised when set_own_ship is asked to steer or move own ship while it shadows an AIS vessel; call release_vessel first.")]
internal sealed record OwnShipShadowing(
    [property: Description("The MMSI of the vessel own ship shadows.")] uint Mmsi)
    : ToolError("own_ship_shadowing", $"Own ship shadows vessel {Mmsi}; call release_vessel before steering it.");

/// <summary>
/// Own ship is outside the cross-track limit of the route it was asked to
/// follow. The Own ship panel would ask how to join; over MCP the caller
/// passes <c>join</c> instead (own-ship UX design P6).
/// </summary>
/// <param name="RouteId">The route.</param>
/// <param name="OffTrackMetres">How far own ship is from the route's nearest point, in metres.</param>
[Description("Raised when set_own_ship steerBy=track is asked to follow a route own ship is outside the cross-track limit of, without join. Pass join: 'nearest' or 'first_waypoint'.")]
internal sealed record OwnShipJoinRequired(
    [property: Description("The route's id.")] string RouteId,
    [property: Description("How far own ship is from the route's nearest point, metres.")] double OffTrackMetres)
    : ToolError(
        "join_required",
        $"Own ship is {OffTrackMetres / Quantities.Length.MetresPerNauticalMile:0.##} NM off route '{RouteId}', outside its cross-track limit; "
        + "pass join: 'nearest' (join at the nearest point) or 'first_waypoint' (start at WP 1).");

/// <summary>
/// The route has no leg to follow.
/// </summary>
/// <param name="RouteId">The route.</param>
[Description("Raised when set_own_ship steerBy=track names a route with fewer than two waypoints.")]
internal sealed record OwnShipRouteHasNoLeg(
    [property: Description("The route's id.")] string RouteId)
    : ToolError("route_has_no_leg", $"Route '{RouteId}' has no leg to follow; it needs at least two waypoints.");
