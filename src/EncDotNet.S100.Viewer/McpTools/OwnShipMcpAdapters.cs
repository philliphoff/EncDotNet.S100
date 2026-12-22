using System.ComponentModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Mcp.Tools;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Viewer.McpTools;

/// <summary>
/// Wraps the own-ship tools (<see cref="GetOwnShipTool"/>,
/// <see cref="SetOwnShipTool"/>, <see cref="ShowOwnShipTool"/>,
/// <see cref="HelmVesselTool"/>, <see cref="ReleaseVesselTool"/>) as MCP
/// server tools (own-ship UX design P10).
/// </summary>
internal static class OwnShipMcpAdapters
{
    /// <summary>Creates <c>get_own_ship</c>.</summary>
    public static McpServerTool Create(GetOwnShipTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(ct));
        return Tool(del, GetOwnShipTool.Name,
            "Reads own ship as the Own ship panel shows it: visible (on/off), source ('simulated', 'ais' while it "
            + "shadows an AIS vessel, or 'position_input' when driven by live position inputs), isSimulated, steerBy "
            + "('heading' or 'track'), position, actual cog/heading/sog (m/s and knots), ordered cog and sog, the "
            + "engine order and trim, held (and the order Resume returns to), turn rate (deg/min) and its preset, "
            + "rate of turn now, the route followed by Track (id, name, leg, next waypoint, XTE and its limit, "
            + "distance and time to go), the AIS vessel started from or shadowed (mmsi, name, mode, last report, "
            + "waiting, lost), and live positionInput metadata (providerId, providerName, connectionState, isStale, "
            + "quality, horizontalAccuracyMetres, satellitesInUse, hdop, timestampUtc, receivedAtUtc). Read-only; "
            + "viewer-injected tool.");
    }

    /// <summary>Creates <c>set_own_ship</c>.</summary>
    public static McpServerTool Create(SetOwnShipTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("WGS-84 latitude in decimal degrees [-90, 90]. Must be paired with longitude.")] double? latitude = null,
            [Description("WGS-84 longitude in decimal degrees [-180, 180]. Must be paired with latitude.")] double? longitude = null,
            [Description("Course over ground in degrees true. With a position it applies at once; without, it's an ordered course own ship turns toward at its turn rate.")] double? cog = null,
            [Description("Ordered speed over ground in metres per second (non-negative). Not with sogKnots or order.")] double? sog = null,
            [Description("Gyro heading in degrees true; only applied together with a position.")] double? heading = null,
            [Description("true holds the vessel (STOP, remembering its order); false resumes it.")] bool? hold = null,
            [Description("Ordered speed over ground in knots (non-negative). Not with sog or order.")] double? sogKnots = null,
            [Description("Engine order: 'stop', 'dead_slow', 'slow', 'half' or 'full' (no trim). Not with sog or sogKnots.")] string? order = null,
            [Description("'heading' steers by the ordered course and speed again (ends Track); 'track' follows routeId (or the active route).")] string? steerBy = null,
            [Description("The route to follow by Track, an id from list_routes; implies steerBy 'track'. Omit with steerBy 'track' for the active route.")] string? routeId = null,
            [Description("Where to join the route: 'nearest' (the nearest point ahead) or 'first_waypoint' (put own ship at WP 1 on the first leg's course). Required when own ship is outside the route's cross-track limit.")] string? join = null,
            [Description("Turn rate preset: 'gentle', 'standard' or 'hard' (the rates set in Settings).")] string? turn = null,
            [Description("Alias of latitude (older name).")] double? lat = null,
            [Description("Alias of longitude (older name).")] double? lon = null,
            CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => PositionArguments.Resolve(latitude, longitude, lat, lon, ("latitude", "longitude", "lat", "lon"), out var position) is { } bad
                ? Task.FromResult(ToolResult<SetOwnShipResult>.Err(bad))
                : inner.InvokeAsync(new SetOwnShipRequest(position?.Latitude, position?.Longitude, cog, sog, heading, hold, sogKnots, order, steerBy, routeId, join, turn), ct));
        return Tool(del, SetOwnShipTool.Name,
            "Steers the simulated own ship as the Own ship panel and the map do. All fields optional, at least one "
            + "required: latitude AND longitude reposition it (cog/sog/heading then apply at once); cog orders a course; "
            + "sog (m/s) or sogKnots orders a speed, or order sets the engine telegraph; hold=true stops it, false "
            + "resumes; turn picks a turn rate preset. Any course, speed, order or hold hands own ship back to steering "
            + "by heading. steerBy 'track' (or a routeId) follows a route and turns own ship on; when own ship is "
            + "outside the route's cross-track limit pass join ('nearest' or 'first_waypoint'), else it fails with "
            + "join_required (the panel would ask). Fails with own_ship_shadowing while it shadows an AIS vessel "
            + "(release_vessel first), route_not_found, route_has_no_leg, invalid_argument. Returns what was applied "
            + "and the state (see get_own_ship). Works while own ship is hidden. Mutating; viewer-injected tool.");
    }

    /// <summary>Creates <c>show_own_ship</c>.</summary>
    public static McpServerTool Create(ShowOwnShipTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("true turns own ship on, false turns it off.")] bool visible,
            [Description("true places own ship at the centre of the active map's view, held, before turning it on.")] bool? atCentre = null,
            [Description("true centres the active map on own ship, at the same scale.")] bool? centreMap = null,
            CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(new ShowOwnShipRequest(visible, atCentre, centreMap), ct));
        return Tool(del, ShowOwnShipTool.Name,
            "Turns own ship on or off, as the right rail's Own ship button does. Turned on off-screen, the viewer "
            + "places it at the centre of the view, held (and says so in a notification); atCentre does that "
            + "explicitly. centreMap centres the map on it, as the context menu's Centre does. Returns the state (see "
            + "get_own_ship). Fails with map_not_ready when atCentre has no map view, own_ship_shadowing for atCentre "
            + "while shadowing. Mutating; viewer-injected tool.");
    }

    /// <summary>Creates <c>helm_vessel</c>.</summary>
    public static McpServerTool Create(HelmVesselTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("The AIS vessel's MMSI, as pick_features or the Vessels panel report it.")] long mmsi,
            [Description("'start_from' copies its position, course, speed and size once, then own ship sails on its own; 'shadow' sits on it and takes each of its reports until release_vessel.")] string mode,
            CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(new HelmVesselRequest(mmsi, mode), ct));
        return Tool(del, HelmVesselTool.Name,
            "Starts own ship from an AIS vessel or shadows it, as the Vessels panel's Start from and Shadow buttons do, "
            + "and turns own ship on. When the vessel isn't in the AIS picture yet, 'waiting' is true and own ship jumps "
            + "to it on its next report. While shadowing, set_own_ship can't steer (own_ship_shadowing); a shadowed "
            + "vessel that stops reporting is 'lost' and own ship dead-reckons. Returns waiting and the state (see "
            + "get_own_ship). Mutating; viewer-injected tool.");
    }

    /// <summary>Creates <c>release_vessel</c>.</summary>
    public static McpServerTool Create(ReleaseVesselTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(ct));
        return Tool(del, ReleaseVesselTool.Name,
            "Lets go of the AIS vessel own ship started from or shadows, as the Own ship panel's Release does: own "
            + "ship stays simulated at its position, course and speed, at the size set in Settings, and the vessel "
            + "shows again. A no-op when no vessel is linked. Returns the state (see get_own_ship). Mutating; "
            + "viewer-injected tool.");
    }

    private static McpServerTool Tool(Delegate del, string name, string description) =>
        McpServerTool.Create(del, new McpServerToolCreateOptions
        {
            Name = name,
            Description = description,
            SerializerOptions = McpAdapterShared.Options,
        });
}
