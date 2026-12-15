using System.ComponentModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer.McpTools;

/// <summary>
/// Request payload for <see cref="SetOwnShipTool"/>.
/// </summary>
/// <remarks>
/// Every field is optional; the tool applies whichever components are
/// supplied, and at least one must be. A position change requires
/// <see cref="Lat"/> and <see cref="Lon"/> together. <see cref="Heading"/>
/// (a gyro heading distinct from course) is only honoured alongside a
/// position because the helm sets heading as part of an absolute state
/// correction.
/// </remarks>
/// <param name="Lat">WGS-84 latitude, with <paramref name="Lon"/>.</param>
/// <param name="Lon">WGS-84 longitude, with <paramref name="Lat"/>.</param>
/// <param name="Cog">Ordered course, degrees true.</param>
/// <param name="Sog">Ordered speed, metres per second.</param>
/// <param name="Heading">Gyro heading, degrees true; only with a position.</param>
/// <param name="Hold">True holds, false resumes.</param>
/// <param name="SogKnots">Ordered speed, knots; not with <paramref name="Sog"/>.</param>
/// <param name="Order">Engine order: stop, dead_slow, slow, half or full.</param>
/// <param name="SteerBy">heading or track.</param>
/// <param name="RouteId">The route to follow by Track; implies <c>steerBy: track</c>.</param>
/// <param name="Join">Where to join the route: nearest or first_waypoint.</param>
/// <param name="Turn">Turn rate preset: gentle, standard or hard.</param>
internal sealed record SetOwnShipRequest(
    [property: Description("WGS-84 latitude in decimal degrees [-90, 90]. Must be paired with lon.")] double? Lat = null,
    [property: Description("WGS-84 longitude in decimal degrees [-180, 180]. Must be paired with lat.")] double? Lon = null,
    [property: Description("Course over ground in degrees true.")] double? Cog = null,
    [property: Description("Ordered speed over ground in metres per second.")] double? Sog = null,
    [property: Description("Gyro heading in degrees true; only applied together with lat/lon.")] double? Heading = null,
    [property: Description("true holds the vessel; false resumes it.")] bool? Hold = null,
    [property: Description("Ordered speed over ground in knots.")] double? SogKnots = null,
    [property: Description("Engine order: stop, dead_slow, slow, half or full.")] string? Order = null,
    [property: Description("heading or track.")] string? SteerBy = null,
    [property: Description("The route to follow by Track.")] string? RouteId = null,
    [property: Description("Where to join the route: nearest or first_waypoint.")] string? Join = null,
    [property: Description("Turn rate preset: gentle, standard or hard.")] string? Turn = null);

/// <summary>Result of <see cref="SetOwnShipTool"/>: what was applied, and own ship's state after it.</summary>
[Description("Result of set_own_ship: echoes the components that were applied to the helm, and own ship's state after them.")]
internal sealed record SetOwnShipResult(
    [property: Description("Applied latitude in decimal degrees, or null when position was not changed.")] double? Lat,
    [property: Description("Applied longitude in decimal degrees, or null when position was not changed.")] double? Lon,
    [property: Description("Applied course over ground in degrees true, or null when unchanged.")] double? Cog,
    [property: Description("Applied speed over ground in metres per second, or null when unchanged.")] double? Sog,
    [property: Description("Applied gyro heading in degrees true, or null when unchanged.")] double? Heading,
    [property: Description("\"hold\" when the vessel was stopped, \"resume\" when restarted, or null when neither was requested.")] string? HoldAction,
    [property: Description("Applied engine order, or null when unchanged.")] string? Order,
    [property: Description("'heading' or 'track' when the steer-by mode was set, else null.")] string? SteerBy,
    [property: Description("The route now followed by Track, or null.")] string? RouteId,
    [property: Description("How own ship joined the route ('nearest' or 'first_waypoint'), or null.")] string? Join,
    [property: Description("Applied turn rate preset, or null when unchanged.")] string? Turn,
    [property: Description("Own ship's state after the change (see get_own_ship).")] OwnShipStateDto OwnShip);

/// <summary>
/// <c>set_own_ship</c>: steers the simulated own ship as the Own ship panel
/// and the map do (own-ship UX design P10) — position, ordered course and
/// speed (m/s or knots), engine order, hold/resume, turn rate preset, and
/// steering by Heading or along a route by Track.
/// </summary>
/// <remarks>
/// <para>
/// The helm is a DI singleton that exists whether or not own ship is shown,
/// so the tool works while it is hidden: the state surfaces when it is
/// turned on. Following a route turns own ship on, as the panel does.
/// </para>
/// <para>
/// Validation:
/// <list type="bullet">
/// <item><description>Latitude in [-90, 90]; longitude in [-180, 180]; both required together for a reposition.</description></item>
/// <item><description>Course / heading must be finite; speed must be finite and non-negative; sog, sogKnots and order are mutually exclusive.</description></item>
/// <item><description>Heading without a position is rejected (the helm sets heading only as part of an absolute correction).</description></item>
/// <item><description>Track can't be combined with a position, course, speed, order or hold (each hands own ship back to Heading).</description></item>
/// <item><description>Own ship outside the route's cross-track limit needs <c>join</c> (the panel asks; MCP can't): <see cref="OwnShipJoinRequired"/>.</description></item>
/// <item><description>Steering while shadowing an AIS vessel is rejected: <see cref="OwnShipShadowing"/>.</description></item>
/// </list>
/// </para>
/// </remarks>
internal sealed class SetOwnShipTool
{
    /// <summary>Public tool name as exposed over MCP.</summary>
    public const string Name = "set_own_ship";

    internal const double MinLat = -90.0;
    internal const double MaxLat = 90.0;
    internal const double MinLon = -180.0;
    internal const double MaxLon = 180.0;

    private readonly OwnShipMcpServices _services;

    /// <summary>Creates a new <see cref="SetOwnShipTool"/>.</summary>
    public SetOwnShipTool(OwnShipMcpServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>Executes the tool.</summary>
    public async Task<ToolResult<SetOwnShipResult>> InvokeAsync(
        SetOwnShipRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (Validate(request, out var plan) is { } invalid)
            return ToolResult<SetOwnShipResult>.Err(invalid);

        ToolError? error = null;
        SetOwnShipResult? result = null;
        await _services.Dispatch(() =>
        {
            error = Apply(request, plan, out result);
        }).ConfigureAwait(false);

        return error is not null
            ? ToolResult<SetOwnShipResult>.Err(error)
            : ToolResult<SetOwnShipResult>.Ok(result!);
    }

    private readonly record struct Plan(
        bool HasPosition,
        double? SpeedMs,
        EngineOrder? Order,
        OwnShipSteerBy? SteerBy,
        OwnShipTrackJoin? Join,
        double? TurnDegPerMin,
        string? Turn);

    private ToolError? Validate(SetOwnShipRequest request, out Plan plan)
    {
        plan = default;
        var hasLat = request.Lat.HasValue;
        var hasLon = request.Lon.HasValue;
        if (hasLat ^ hasLon)
        {
            return new InvalidArgument(
                hasLat ? "lon" : "lat",
                "lat and lon must be supplied together to reposition own-ship");
        }
        var hasPosition = hasLat && hasLon;

        if (request.Join is not null && request.SteerBy is null && request.RouteId is null)
            return new InvalidArgument("join", "join applies only with steerBy: 'track' or a routeId");

        var anyAction = hasPosition
            || request.Cog.HasValue || request.Sog.HasValue || request.SogKnots.HasValue
            || request.Heading.HasValue || request.Hold.HasValue || request.Order is not null
            || request.SteerBy is not null || request.RouteId is not null || request.Turn is not null;
        if (!anyAction)
        {
            return new InvalidArgument(
                "request",
                "supply at least one of lat+lon, cog, sog, sogKnots, order, heading, hold, steerBy, routeId or turn");
        }

        if (request.Heading.HasValue && !hasPosition)
            return new InvalidArgument("heading", "heading can only be set together with a lat/lon position");

        if (hasPosition)
        {
            if (ValidateRange(request.Lat!.Value, "lat", MinLat, MaxLat) is { } e1) return e1;
            if (ValidateRange(request.Lon!.Value, "lon", MinLon, MaxLon) is { } e2) return e2;
        }
        if (request.Cog is { } cog && NotFinite(cog))
            return new InvalidArgument("cog", $"value {cog} is not a finite number");
        if (request.Heading is { } hdg && NotFinite(hdg))
            return new InvalidArgument("heading", $"value {hdg} is not a finite number");

        if (request.Sog.HasValue && request.SogKnots.HasValue)
            return new InvalidArgument("sogKnots", "give sog (m/s) or sogKnots, not both");
        double? speedMs = null;
        if (request.Sog is { } sog)
        {
            if (ValidateSpeed(sog, "sog") is { } e) return e;
            speedMs = sog;
        }
        if (request.SogKnots is { } knots)
        {
            if (ValidateSpeed(knots, "sogKnots") is { } e) return e;
            speedMs = knots * Quantities.Speed.MetresPerSecondPerKnot;
        }

        EngineOrder? order = null;
        if (request.Order is { } orderName)
        {
            if (speedMs.HasValue)
                return new InvalidArgument("order", "give an engine order or a speed, not both");
            order = OwnShipMcpNames.ParseOrder(orderName);
            if (order is null)
                return new InvalidArgument("order", $"'{orderName}' is not one of stop, dead_slow, slow, half, full");
        }

        OwnShipSteerBy? steerBy = request.SteerBy?.Trim().ToLowerInvariant() switch
        {
            null => request.RouteId is null ? null : OwnShipSteerBy.Track,
            "heading" => OwnShipSteerBy.Heading,
            "track" => OwnShipSteerBy.Track,
            _ => null,
        };
        if (request.SteerBy is not null && steerBy is null)
            return new InvalidArgument("steerBy", $"'{request.SteerBy}' is not one of heading, track");
        if (steerBy == OwnShipSteerBy.Heading && request.RouteId is not null)
            return new InvalidArgument("routeId", "routeId applies only with steerBy: 'track'");
        if (steerBy == OwnShipSteerBy.Heading && request.Join is not null)
            return new InvalidArgument("join", "join applies only with steerBy: 'track'");

        OwnShipTrackJoin? join = null;
        if (request.Join is { } joinName)
        {
            join = joinName.Trim().ToLowerInvariant() switch
            {
                "nearest" => OwnShipTrackJoin.NearestPoint,
                "first_waypoint" => OwnShipTrackJoin.FirstWaypoint,
                _ => null,
            };
            if (join is null)
                return new InvalidArgument("join", $"'{joinName}' is not one of nearest, first_waypoint");
        }

        if (steerBy == OwnShipSteerBy.Track)
        {
            string? conflict = hasPosition ? "lat"
                : request.Cog.HasValue ? "cog"
                : request.Sog.HasValue ? "sog"
                : request.SogKnots.HasValue ? "sogKnots"
                : request.Order is not null ? "order"
                : request.Hold.HasValue ? "hold"
                : null;
            if (conflict is not null)
            {
                return new InvalidArgument(
                    conflict,
                    "a position, course, speed, order or hold hands own ship back to steering by heading, so it can't be combined with steerBy: 'track' (use join: 'first_waypoint' to start at WP 1)");
            }
        }

        double? turnDegPerMin = null;
        string? turn = null;
        if (request.Turn is { } turnName)
        {
            var handling = _services.Handling();
            turn = turnName.Trim().ToLowerInvariant();
            turnDegPerMin = turn switch
            {
                "gentle" => handling.GentleTurnDegPerMin,
                "standard" => handling.StandardTurnDegPerMin,
                "hard" => handling.HardTurnDegPerMin,
                _ => null,
            };
            if (turnDegPerMin is null)
                return new InvalidArgument("turn", $"'{turnName}' is not one of gentle, standard, hard");
        }

        plan = new Plan(hasPosition, speedMs, order, steerBy, join, turnDegPerMin, turn);
        return null;
    }

    private ToolError? Apply(SetOwnShipRequest request, Plan plan, out SetOwnShipResult? result)
    {
        result = null;
        var helm = _services.Helm;

        var steers = plan.HasPosition || request.Cog.HasValue || plan.SpeedMs.HasValue
            || plan.Order.HasValue || request.Hold.HasValue || plan.SteerBy.HasValue;
        if (steers && _services.SourceController is { IsPositionInput: true })
            return new OwnShipPositionInputActive();
        if (steers && _services.VesselLink.Status is { Mode: HelmVesselMode.Shadow } shadowed)
            return new OwnShipShadowing(shadowed.Mmsi);

        string? routeId = null;
        string? joined = null;
        if (plan.SteerBy == OwnShipSteerBy.Track)
        {
            if (_services.FindRoute(request.RouteId) is not { } route)
                return new RouteNotFound(request.RouteId ?? "(active)");
            if (OwnShipTrack.From(route) is not { } track)
                return new OwnShipRouteHasNoLeg(route.Id);
            var join = plan.Join;
            if (join is null)
            {
                if (_services.Follower.JoinPromptFor(track) is { } prompt)
                    return new OwnShipJoinRequired(route.Id, prompt.OffTrackMetres);
                join = OwnShipTrackJoin.NearestPoint;
            }
            _services.Follower.Follow(route, join.Value);
            routeId = route.Id;
            joined = join == OwnShipTrackJoin.FirstWaypoint ? "first_waypoint" : "nearest";
        }
        else if (plan.SteerBy == OwnShipSteerBy.Heading)
        {
            _services.Follower.SteerByHeading();
        }

        if (plan.TurnDegPerMin is { } rate)
            helm.SetTurnRate(rate / 60.0);

        // Hold/resume first so a combined call (e.g. resume + new course)
        // leaves the requested course/speed authoritative.
        string? holdAction = null;
        if (request.Hold is { } hold)
        {
            if (hold) { helm.Hold(); holdAction = "hold"; }
            else { helm.Resume(); holdAction = "resume"; }
        }

        if (plan.HasPosition)
        {
            helm.SetState(
                request.Lat!.Value, request.Lon!.Value,
                request.Cog, plan.SpeedMs, request.Heading);
        }
        else
        {
            if (request.Cog is { } c) helm.SetCourse(c);
            if (plan.SpeedMs is { } s) helm.SetSpeed(s);
        }
        if (plan.Order is { } order)
            helm.SetEngineOrder(order);

        result = new SetOwnShipResult(
            request.Lat, request.Lon, request.Cog, plan.SpeedMs,
            plan.HasPosition ? request.Heading : null,
            holdAction,
            plan.Order is { } o ? OwnShipMcpNames.Order(o) : null,
            plan.SteerBy switch
            {
                OwnShipSteerBy.Track => "track",
                OwnShipSteerBy.Heading => "heading",
                _ => null,
            },
            routeId,
            joined,
            plan.Turn,
            _services.Snapshot());
        return null;
    }

    private static bool NotFinite(double v) => double.IsNaN(v) || double.IsInfinity(v);

    private static InvalidArgument? ValidateSpeed(double value, string name)
    {
        if (NotFinite(value))
            return new InvalidArgument(name, $"value {value} is not a finite number");
        if (value < 0.0)
            return new InvalidArgument(name, $"value {value} must be non-negative");
        return null;
    }

    private static InvalidArgument? ValidateRange(double value, string name, double min, double max)
    {
        if (NotFinite(value))
            return new InvalidArgument(name, $"value {value} is not a finite number");
        if (value < min || value > max)
            return new InvalidArgument(name, $"value {value} is outside the WGS-84 range [{min}, {max}]");
        return null;
    }
}
