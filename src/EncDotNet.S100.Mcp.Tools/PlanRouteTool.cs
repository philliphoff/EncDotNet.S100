using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Features;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Mcp.Tools;

/// <summary>A <c>plan_route</c> request.</summary>
/// <param name="From">The departure.</param>
/// <param name="To">The arrival.</param>
/// <param name="Via">Stops in between, in order: with them the route runs through every stop.</param>
/// <param name="Vessel">The vessel and its safety settings, as <c>check_route</c> takes them.</param>
/// <param name="ClearanceMeters">The least room the route keeps from land, shoal water, dangers and structures away from the stops.</param>
/// <param name="Prefer">Charted water to prefer: <c>fairways</c>, <c>dredged_areas</c>, <c>recommended_tracks</c>.</param>
/// <param name="Avoid">Regulated areas and warnings to steer around: <c>warnings</c>, <c>caution_areas</c>, <c>restricted_areas</c>, <c>anchorages</c>, <c>protected_areas</c>. Defaults to <c>["warnings"]</c>.</param>
/// <param name="Check">Whether to check the planned route and summarise the check.</param>
/// <param name="RouteName">In SoundCharts, create a route of this name from the plan.</param>
/// <param name="Departure">The departure time regulated areas, S-124 warnings, optional water-level planning and the check judge at, and the ETAs count from.</param>
/// <param name="Limits">The planner's distances, grid and area-kind settings.</param>
/// <param name="UseWaterLevel">Whether to apply loaded water-level data (S-104 or tide predictions) to charted depths when planning.</param>
/// <param name="AvoidZones">Caller-supplied polygons and circles to avoid (hard block or soft penalty).</param>
/// <param name="Alternatives">How many topologically distinct routes to plan, in 1..3 (default 1).</param>
/// <param name="Window">With a value (requires <paramref name="Check"/> to be <c>true</c>), sweep departures on the primary route and every alternative, summarising clearance, timing and weather windows in <c>check.window</c>.</param>
/// <param name="Weather">Forecast wind/wave limits and tropical cyclone settings to avoid during planning and evaluate in the trailing check.</param>
public sealed record PlanRouteRequest(
    [property: Description("The departure, {\"latitude\":…,\"longitude\":…}. Moved to navigable water when it isn't (the result says how far).")] GeoPoint From,
    [property: Description("The arrival, {\"latitude\":…,\"longitude\":…}.")] GeoPoint To,
    [property: Description("Stops in between, in order. With them the route runs through every stop: a whole itinerary in one call, with each leg's distance.")] IReadOnlyList<GeoPoint>? Via = null,
    [property: Description("The vessel and its safety settings, the same object check_route takes. The route keeps to water at least the larger of draft + squat + required UKC and the safety contour deep; near the stops, down to draft + squat. Give a draft, a safety contour, or both; airDraftMeters (+ requiredAirGapMeters) blocks low bridge spans; speedKnots adds running times.")] VesselArguments? Vessel = null,
    [property: Description("The least room in metres the route keeps from land, shoal water, dangers, structures and uncharted water, away from the stops (default 0: any navigable water; the route still prefers open water).")] double? ClearanceMeters = null,
    [property: Description("Charted water to prefer where it goes the right way: \"fairways\", \"dredged_areas\" and \"recommended_tracks\" (S-101 Fairway, DredgedArea and RecommendedTrack). Default: none.")] IReadOnlyList<string>? Prefer = null,
    [property: Description("Regulated areas and warnings to detour around when a navigable way exists: \"warnings\" (active S-124 navigational warnings), \"caution_areas\", \"restricted_areas\", \"anchorages\" and \"protected_areas\" (S-122). Default: [\"warnings\"] (pass [] to turn warning avoidance off). In-force S-101 entry-prohibited areas, areas to be avoided and traffic separation zones are always blocked away from the stops unless turned off in limits.areaKindsOff.")] IReadOnlyList<string>? Avoid = null,
    [property: Description("Check the planned route with check_route (same vessel, departure, weather, window and areaKindsOff) and return a short summary: the verdict, counts by group, the must-review findings away from the stops and the worst findings. Default true. Run check_route on 'polyline' for the full report.")] bool Check = true,
    [property: Description("SoundCharts only: create a route of this name from the plan, make it active, and return its routeId. Without it, 'waypoints' are in the shape append_waypoint takes.")] string? RouteName = null,
    [property: Description("ISO 8601 departure: regulated areas' date ranges and seasons, active S-124 warnings, optional water-level/weather planning and the check's ETAs are judged from it. Default now.")] DateTimeOffset? Departure = null,
    [property: Description("The planner's distances, grid and area-kind settings.")] PlanRouteLimits? Limits = null,
    [property: Description("Apply loaded water-level data (S-104 or tide predictions) to charted depths when planning. With vessel.speedKnots, uses the lowest water level over the estimated passage window from departure; without a speed, uses the water level at departure. Dangers and structures remain at static chart datum. Default false (plan on static charted depths).")] bool UseWaterLevel = false,
    [property: Description("Caller-supplied polygons (vertices) or circles (center + radiusMeters) to avoid. Each has mode \"hard\" (default: blocked away from stops) or \"soft\" (high penalty).")] IReadOnlyList<PlanRouteAvoidZone>? AvoidZones = null,
    [property: Description("How many topologically distinct routes to plan, 1..3 (default 1). When greater than 1, distinct alternatives (ranked 2, 3) are returned in 'alternatives' with distance deltas and check summaries; fewer may be returned when no distinct passage exists.")] int Alternatives = 1,
    [property: Description("Sweep departures on the planned route and every alternative using check_route's departure window (from, to, stepMinutes, constraints); {} sweeps the S-104 range over the route. Requires check: true. Summarised in check.window (and alternatives[].check.window).")] DepartureWindowArguments? Window = null,
    [property: Description("Forecast wind/wave limits and tropical cyclone settings, the same object check_route takes. Penalises forecast wind/wave exceedances, cyclone cones and weaker tested cyclone radii, hard-blocks must-review cyclone wind radii away from stops (over the estimated passage window when vessel.speedKnots is set, else at departure), and forwards weather into the trailing check_route.")] WeatherCheckArguments? Weather = null);

/// <summary>A caller-supplied area to avoid in a <see cref="PlanRouteRequest"/>: either a polygon (<see cref="Vertices"/>) or a circle (<see cref="Center"/> and <see cref="RadiusMeters"/>).</summary>
/// <param name="Vertices">Polygon ring vertices (at least 3 positions, each <c>{"latitude":…,"longitude":…}</c> or <c>[lat, lon]</c>); omit for a circular zone.</param>
/// <param name="Center">Centre of a circular zone (<c>{"latitude":…,"longitude":…}</c> or <c>[lat, lon]</c>); give with <paramref name="RadiusMeters"/>, omit for a polygon zone.</param>
/// <param name="RadiusMeters">Radius of a circular zone in metres (positive); give with <paramref name="Center"/>, omit for a polygon zone.</param>
/// <param name="Mode"><c>"hard"</c> (default: impassable away from stops) or <c>"soft"</c> (high penalty: detoured around where a navigable way exists).</param>
public sealed record PlanRouteAvoidZone(
    [property: Description("Polygon exterior ring: at least 3 positions, each {\"latitude\":…,\"longitude\":…} or [lat, lon]. Give either vertices or center + radiusMeters, not both.")] IReadOnlyList<GeoPoint>? Vertices = null,
    [property: Description("Centre of a circular avoid zone, {\"latitude\":…,\"longitude\":…} or [lat, lon]. Give with radiusMeters instead of vertices.")] GeoPoint? Center = null,
    [property: Description("Radius of a circular avoid zone in metres (positive). Give with center instead of vertices.")] double? RadiusMeters = null,
    [property: Description("How to treat the zone: \"hard\" (default: blocked away from stops; downgraded to a penalty inside berth radius) or \"soft\" (high penalty: detoured around when a navigable way exists).")] string? Mode = null);

/// <summary>The planner's distances, grid and area-kind settings in a <see cref="PlanRouteRequest"/>.</summary>
/// <param name="BerthRadiusMeters">Within this of a stop, water down to draft + squat is allowed and blocked regulated areas are downgraded to a penalty.</param>
/// <param name="SnapRadiusMeters">How far a stop may move to navigable water.</param>
/// <param name="ComfortMeters">Closer than this to anything not navigable costs more.</param>
/// <param name="CellMeters">The grid's cell size.</param>
/// <param name="AreaKindsOff">Kinds of prohibited area and area with special conditions to ignore, by name, matching <see cref="RouteCheckLimits.AreaKindsOff"/>.</param>
public sealed record PlanRouteLimits(
    [property: Description("Within this many metres of a stop, water down to draft + squat is allowed, clearance isn't required, and blocked regulated areas are downgraded to a penalty so the route can reach a berth or anchorage (default 300).")] double? BerthRadiusMeters = null,
    [property: Description("How far in metres a stop that isn't navigable may move to navigable water (default 5000, at most 20000).")] double? SnapRadiusMeters = null,
    [property: Description("Closer than this many metres to anything not navigable costs more, so the route keeps to open water where there's room (default 200).")] double? ComfortMeters = null,
    [property: Description("The grid's cell size in metres (default 20, coarser for a long leg so its grid stays under 3,000,000 cells).")] double? CellMeters = null,
    [property: Description("Kinds of prohibited area and area with special conditions to turn off during planning and the trailing check (S-101 alert catalogue ProhAre kinds, same names as check_route's limits.areaKindsOff): traffic_separation_zone, inshore_traffic_zone, restricted_area, area_to_be_avoided, particularly_sensitive_sea_area, caution_area, offshore_production_area, user_area_to_be_avoided, military_practice_area, seaplane_landing_area, submarine_transit_lane, anchorage_area, marine_farm. Default: every kind on.")] IReadOnlyList<string>? AreaKindsOff = null);

/// <summary>A stop of a <see cref="PlanRouteResult"/>.</summary>
public sealed record PlanRouteStop(
    [property: Description("The stop's index: 0 is 'from', then the via points, then 'to'.")] int Index,
    [property: Description("\"from\", \"via\" or \"to\".")] string Role,
    [property: Description("The position asked for, [latitude, longitude].")] double[] Requested,
    [property: Description("The position the route uses.")] double Latitude,
    [property: Description("The position the route uses.")] double Longitude,
    [property: Description("Whether the stop moved to navigable water.")] bool Moved,
    [property: Description("Why it moved: land, uncharted, shoal, hazard, no_depth or too_close; null when it didn't.")] string? Reason = null,
    [property: Description("How far it moved, in metres.")] double? MovedMeters = null,
    [property: Description("The bearing it moved on, degrees true.")] double? BearingDegrees = null,
    [property: Description("The least depth round the position used, in metres (water-level-adjusted when waterLevel is present).")] double? DepthMeters = null);

/// <summary>A leg of a <see cref="PlanRouteResult"/>.</summary>
public sealed record PlanRouteLegResult(
    [property: Description("The stop it starts at.")] int From,
    [property: Description("The stop it ends at.")] int To,
    [property: Description("Its length in nautical miles.")] double DistanceNm,
    [property: Description("Its running time in minutes at vessel.speedKnots, with no current; null without a speed.")] double? RunningMinutes,
    [property: Description("Index of its first waypoint in 'waypoints'.")] int FirstWaypoint,
    [property: Description("Index of its last waypoint in 'waypoints'.")] int LastWaypoint,
    [property: Description("The least depth along it away from the stops, in metres (water-level-adjusted when waterLevel is present).")] double? LeastDepthMeters,
    [property: Description("The least room along it away from the stops, in metres.")] double? LeastClearanceMeters,
    [property: Description("The grid cell size it was planned on, in metres.")] double CellMeters);

/// <summary>A waypoint, in the shape <c>append_waypoint</c> takes.</summary>
public sealed record PlanRouteWaypoint(
    [property: Description("Latitude, decimal degrees WGS-84.")] double Lat,
    [property: Description("Longitude, decimal degrees WGS-84.")] double Lon,
    [property: Description("The stop's name (\"from\", \"via 1\", \"to\") when the waypoint is a stop; null otherwise.")] string? Name = null);

/// <summary>A finding in a <see cref="PlanRouteCheck"/>.</summary>
public sealed record PlanRouteFinding(
    [property: Description("The finding's code, as check_route gives it.")] string Code,
    [property: Description("must_review, check or info.")] string Group,
    [property: Description("Its title.")] string Title,
    [property: Description("Where and what.")] string Meta,
    [property: Description("Distance from departure, nautical miles.")] double? DistanceNm);

/// <summary>The short summary of <c>check_route</c> on a planned route.</summary>
public sealed record PlanRouteCheck(
    [property: Description("The verdict kind: must_review, water_level_ends_before_arrival, check or clear.")] string Verdict,
    [property: Description("The verdict in the UI's words.")] string Title,
    [property: Description("Number of must_review findings.")] int MustReview,
    [property: Description("Number of must_review findings farther than the berth radius from every stop: the ones the plan itself is answerable for.")] int MustReviewAwayFromStops,
    [property: Description("Number of check findings.")] int Check,
    [property: Description("Number of info findings.")] int Info,
    [property: Description("Up to 5 findings, worst first (must_review away from the stops first).")] IReadOnlyList<PlanRouteFinding> Worst,
    [property: Description("Checks that didn't fully run, as name: reason.")] IReadOnlyList<string> Partial,
    [property: Description("Compact summary of the departure-window sweep when window was requested and at least one sweep (clearance, timing or weather) ran; omitted otherwise.")] PlanRouteWindowSummary? Window = null);

/// <summary>Compact summary of the departure-window sweep (<c>window</c>) on a planned route (#1982).</summary>
/// <param name="From">First swept departure, UTC, from whichever sweep ran.</param>
/// <param name="To">Last swept departure, UTC, from whichever sweep ran.</param>
/// <param name="StepMinutes">Minutes between swept departures.</param>
/// <param name="ClearanceWindows">Runs of departures meeting UKC clearance settings, or <c>null</c> when no clearance sweep ran.</param>
/// <param name="NearestClearDeparture">The clearance-meeting departure nearest the requested departure, or <c>null</c>.</param>
/// <param name="ClearanceConfidence">Lower-confidence reasons among clearance-meeting departures, or <c>null</c> when no clearance sweep ran.</param>
/// <param name="TimingWindows">Runs of departures meeting all timing constraints, each with its best departure and running time, or <c>null</c> when no timing sweep ran.</param>
/// <param name="CurrentsApplied">Whether currents were applied to timing ETAs, or <c>null</c> when no timing sweep ran.</param>
/// <param name="PlannedRunningMinutes">Planned departure running time in minutes from the timing check, or <c>null</c> when no timing sweep ran.</param>
/// <param name="WeatherWindows">Runs of departures within all weather limits, or <c>null</c> when no weather sweep ran.</param>
/// <param name="CombinedWindows">Exact time-range intersection of all departure sweeps that ran; empty when no sweep ran or no departure satisfies all of them.</param>
/// <param name="BestDeparture">Recommended departure inside <paramref name="CombinedWindows"/>, or <c>null</c> when <paramref name="CombinedWindows"/> is empty.</param>
public sealed record PlanRouteWindowSummary(
    [property: Description("First swept departure, UTC, from whichever sweep ran (clearance, timing or weather).")] DateTimeOffset? From,
    [property: Description("Last swept departure, UTC, from whichever sweep ran (clearance, timing or weather).")] DateTimeOffset? To,
    [property: Description("Minutes between swept departures.")] double? StepMinutes,
    [property: Description("Runs of departures that meet UKC clearance settings (clearance.window.windows); null when no clearance sweep ran.")] IReadOnlyList<CheckRouteWindowRange>? ClearanceWindows,
    [property: Description("The clearance-meeting departure nearest the requested departure (clearance.window.nearestMeetingDeparture); null when none meets or no clearance sweep ran.")] DateTimeOffset? NearestClearDeparture,
    [property: Description("Lower-confidence reasons among the clearance-meeting departures (clearance.window.windowConfidence); null when no clearance sweep ran.")] IReadOnlyList<string>? ClearanceConfidence,
    [property: Description("Runs of departures that meet every timing constraint (timing.windows), each with its best departure and running time; null when no timing sweep ran.")] IReadOnlyList<CheckRouteTimingWindow>? TimingWindows,
    [property: Description("Whether currents were applied to the timing ETAs (timing.currentsApplied); null when no timing sweep ran.")] bool? CurrentsApplied,
    [property: Description("Planned departure running time in minutes from the timing check (timing.planned.runningMinutes); null when no timing sweep ran.")] double? PlannedRunningMinutes,
    [property: Description("Runs of departures within every weather limit (weather.window.windows); null when no weather sweep ran.")] IReadOnlyList<CheckRouteWindowRange>? WeatherWindows,
    [property: Description("Exact time-range intersection of all departure sweeps that ran (clearance, timing, weather); empty when no sweep ran or no departure satisfies all of them.")] IReadOnlyList<CheckRouteWindowRange> CombinedWindows,
    [property: Description("Recommended departure inside combinedWindows: prefers the fastest timing window's best departure inside combinedWindows (earliest on tie), else nearestClearDeparture inside combinedWindows, else the start of the combined window closest to the requested departure (or the earliest combined window's start); null when combinedWindows is empty.")] DateTimeOffset? BestDeparture);

/// <summary>The water-level field applied when planning a route with <see cref="PlanRouteRequest.UseWaterLevel"/>.</summary>
public sealed record PlanRouteWaterLevel(
    [property: Description("\"at_time\" (snapshot at departure, when no vessel speed is set) or \"lowest_over_period\" (minimum over the estimated passage window, S-98 Appendix D-2.5).")] string Basis,
    [property: Description("Start of the water-level window (UTC), or the snapshot instant.")] DateTimeOffset From,
    [property: Description("End of the water-level window (UTC), or the snapshot instant again.")] DateTimeOffset To,
    [property: Description("S-104 datasets and/or tide prediction sources available to the water-level field.")] IReadOnlyList<CheckRouteWaterLevelSource> Sources);

/// <summary>A topologically distinct alternative route in a <see cref="PlanRouteResult"/>.</summary>
public sealed record PlanRouteAlternative(
    [property: Description("The alternative's rank among returned routes (2, 3, …).")] int Rank,
    [property: Description("The alternative route's length in nautical miles.")] double DistanceNm,
    [property: Description("Difference in nautical miles relative to the primary route (positive when longer).")] double DeltaDistanceNm,
    [property: Description("The legs between consecutive stops.")] IReadOnlyList<PlanRouteLegResult> Legs,
    [property: Description("The route's waypoints in order, in the shape append_waypoint takes.")] IReadOnlyList<PlanRouteWaypoint> Waypoints,
    [property: Description("The route as check_route's polyline argument: JSON text {\"vertices\":[[lat,lon],...]}.")] string Polyline,
    [property: Description("The check's summary; null with check: false.")] PlanRouteCheck? Check);

/// <summary>A <c>plan_route</c> result.</summary>
public sealed record PlanRouteResult(
    [property: Description("The route's length in nautical miles.")] double DistanceNm,
    [property: Description("The least depth the route keeps to away from the stops, in metres.")] double MinimumDepthMeters,
    [property: Description("The least depth allowed near the stops, in metres.")] double BerthDepthMeters,
    [property: Description("The stops, and where the route uses them.")] IReadOnlyList<PlanRouteStop> Stops,
    [property: Description("The legs between consecutive stops.")] IReadOnlyList<PlanRouteLegResult> Legs,
    [property: Description("The route's waypoints in order, in the shape append_waypoint takes.")] IReadOnlyList<PlanRouteWaypoint> Waypoints,
    [property: Description("The route as check_route's polyline argument: JSON text {\"vertices\":[[lat,lon],...]}.")] string Polyline,
    [property: Description("The check's summary; null with check: false.")] PlanRouteCheck? Check,
    [property: Description("With routeName, the id of the route created in SoundCharts.")] string? RouteId,
    [property: Description("What the plan is and isn't.")] string Caveat,
    [property: Description("The water-level field applied during planning when useWaterLevel is true and water-level data is loaded; null otherwise.")] PlanRouteWaterLevel? WaterLevel = null,
    [property: Description("Topologically distinct alternative routes when alternatives > 1; omitted when only one route was requested or no distinct alternative exists.")] IReadOnlyList<PlanRouteAlternative>? Alternatives = null);

/// <summary>Structured bottleneck diagnostic on <see cref="NoRoutePlanned"/> when <c>reason</c> is <c>no_navigable_way</c>.</summary>
/// <param name="Kind">What blocks the crossing: <c>land_barrier</c>, <c>shoal_bar</c>, <c>uncharted_gap</c>, <c>hazard_or_structure</c>, <c>bridge_clearance</c>, <c>prohibited_area</c>, <c>avoid_zone</c>, <c>weather_or_cyclone</c>, <c>clearance_too_wide</c> or <c>mixed</c>.</param>
/// <param name="Location">Representative position on the blocking barrier between the two reachable sides.</param>
/// <param name="ClosestFrom">Closest reachable navigable position on the departure side of the failed leg, or <c>null</c>.</param>
/// <param name="ClosestTo">Closest reachable navigable position on the arrival side of the failed leg, or <c>null</c>.</param>
/// <param name="ControllingDepthMeters">For <c>shoal_bar</c> (or a <c>mixed</c> blockage involving a shoal), the controlling charted depth across the shoal barrier in metres.</param>
/// <param name="GapExtent">For <c>uncharted_gap</c> (or a <c>mixed</c> blockage involving uncharted water), the bounding box of the uncharted cells blocking the crossing.</param>
public sealed record PlanRouteBlockage(
    [property: Description("What blocks the crossing: land_barrier, shoal_bar, uncharted_gap, hazard_or_structure, bridge_clearance, prohibited_area, avoid_zone, weather_or_cyclone, clearance_too_wide or mixed.")] string Kind,
    [property: Description("Representative position on the blocking barrier between the two reachable sides.")] GeoPoint Location,
    [property: Description("Closest reachable navigable position on the departure side of the failed leg, or null.")] GeoPoint? ClosestFrom = null,
    [property: Description("Closest reachable navigable position on the arrival side of the failed leg, or null.")] GeoPoint? ClosestTo = null,
    [property: Description("For shoal_bar (or a mixed blockage involving a shoal), the controlling charted depth across the shoal barrier in metres.")] double? ControllingDepthMeters = null,
    [property: Description("For uncharted_gap (or a mixed blockage involving uncharted water), the bounding box of the uncharted cells blocking the crossing.")] BoundingBox? GapExtent = null);

/// <summary>No route could be planned.</summary>
[Description("Raised when plan_route can't plan: a stop has no navigable water near it (stop_not_navigable), or no way through navigable water joins two stops (no_navigable_way).")]
public sealed record NoRoutePlanned(
    [property: Description("stop_not_navigable or no_navigable_way.")] string Reason,
    [property: Description("The stop, for stop_not_navigable.")] int? StopIndex,
    [property: Description("The leg, for no_navigable_way.")] int? LegIndex,
    [property: Description("What to try.")] string Detail,
    [property: Description("Structured bottleneck diagnostic when reason is no_navigable_way: kind, location, closest reachable positions, and shoal controlling depth or uncharted gap extent.")] PlanRouteBlockage? Blockage = null) : ToolError("no_route_planned", Detail);

/// <summary>Creates a route in the host, for <c>plan_route</c>'s <c>routeName</c>.</summary>
public interface IPassageRouteWriter
{
    /// <summary>Creates a route from waypoints and makes it active.</summary>
    /// <param name="name">The route's name.</param>
    /// <param name="waypoints">The waypoints, with a name for each stop.</param>
    /// <param name="cancellationToken">Cancels the creation.</param>
    /// <returns>The new route's id, or the host's error.</returns>
    Task<ToolResult<string>> CreateRouteAsync(string name, IReadOnlyList<PlanRouteWaypoint> waypoints, CancellationToken cancellationToken);
}

/// <summary>
/// <c>plan_route</c> (#1560): a suggested route through a list of stops for a
/// vessel, planned on the navigability grid (<see cref="RoutePlanner"/>) and
/// checked with <c>check_route</c>.
/// </summary>
public sealed class PlanRouteTool
{
    /// <summary>The tool's name.</summary>
    public const string Name = "plan_route";

    // Conservative coastal detour factor and upper cap when estimating passage
    // duration for WaterLevelPeriodMinimum before the route has been planned.
    private const double CoastalDurationFactor = 1.3;
    private const double MaxEstimatedPassageHours = 168.0;

    private const string Caveat =
        "A suggestion from the charted depths (S-102, else the finest S-101/S-57 cell) with no water level applied, kept to water at least " +
        "minimumDepthMeters deep away from the stops. Check it, look at it on the chart, and plan it yourself before using it. Not for navigation.";

    private const string WaterLevelCaveat =
        "A suggestion from the charted depths (S-102, else the finest S-101/S-57 cell) adjusted by the applied water level " +
        "(charted dangers and structures remain at static chart datum; cells without water-level coverage or with a mismatched vertical datum stay at chart datum), " +
        "kept to water at least minimumDepthMeters deep away from the stops. Check it, look at it on the chart, and plan it yourself before using it. Not for navigation.";

    private static readonly ConditionalWeakTable<S101Dataset, ChartRoutingFeatures> RoutingFeatures = new();

    private readonly IDatasetCatalog _catalog;
    private readonly RouteCheckSourceCache _sources;
    private readonly CheckRouteTool _check;
    private readonly IPassageRouteWriter? _writer;
    private readonly TimeProvider _time;

    /// <summary>Creates the tool.</summary>
    /// <param name="catalog">The loaded datasets.</param>
    /// <param name="sources">The route-check sources, shared with <c>check_route</c>.</param>
    /// <param name="check">The route check, for the summary.</param>
    /// <param name="writer">Creates routes in the host, or <c>null</c> when the host has none.</param>
    /// <param name="time">The clock for "now" when <see cref="PlanRouteRequest.Departure"/> is omitted; <c>null</c> uses <see cref="TimeProvider.System"/>.</param>
    public PlanRouteTool(IDatasetCatalog catalog, RouteCheckSourceCache sources, CheckRouteTool check, IPassageRouteWriter? writer, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(check);
        _catalog = catalog;
        _sources = sources;
        _check = check;
        _writer = writer;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Plans, checks and optionally creates the route.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Cancels the planning.</param>
    /// <returns>The plan, or the error.</returns>
    public async Task<ToolResult<PlanRouteResult>> InvokeAsync(PlanRouteRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Validate(request) is { } invalid)
        {
            return ToolResult<PlanRouteResult>.Err(invalid);
        }

        var vessel = request.Vessel!;
        var keel = (vessel.DraftMeters ?? 0) + (vessel.SquatMeters ?? 0);
        var minimum = Math.Max(keel + (vessel.RequiredUkcMeters ?? 0), vessel.SafetyContourMeters ?? double.NegativeInfinity);
        var berthDepth = vessel.DraftMeters is null ? minimum : Math.Min(minimum, keel);
        double? safetyHeight = vessel.AirDraftMeters is { } air ? air + (vessel.RequiredAirGapMeters ?? 0) : null;
        var stops = new List<GeoPoint> { request.From };
        stops.AddRange(request.Via ?? []);
        stops.Add(request.To);
        var positions = stops.Select(p => new GeoPosition(p.Latitude, p.Longitude)).ToList();

        var datasets = _catalog.Datasets;
        var sources = _sources.Get(datasets);
        var at = request.Departure ?? _time.GetUtcNow();
        DateTimeOffset? resolvedDeparture = request.Departure;
        IWaterLevelField? waterLevelField = null;
        if (request.UseWaterLevel && sources.WaterLevel is { } waterLevelSource)
        {
            resolvedDeparture = at;
            waterLevelField = BuildWaterLevelField(waterLevelSource, positions, vessel.SpeedKnots, at);
        }

        RoutePlanWeather? planWeather = null;
        if (request.Weather is { } weather)
        {
            resolvedDeparture = at;
            planWeather = BuildWeatherPlan(weather, positions, vessel.SpeedKnots, at);
        }

        var (areas, lines, directedLanes) = ChartWater(datasets, request.Prefer ?? [], positions);
        var limits = request.Limits ?? new PlanRouteLimits();
        var avoid = request.Avoid is null ? RoutePlanAvoidance.Warnings : ParseAvoid(request.Avoid);
        var areaKindsOff = limits.AreaKindsOff is { } off
            ? off.Select(name => RouteAreaKinds.Parse(name)!.Value).ToList()
            : [];
        var avoidZones = ToAvoidZones(request.AvoidZones);
        var planRequest = new RoutePlanRequest(positions, minimum)
        {
            ClearanceMeters = request.ClearanceMeters ?? 0,
            ComfortMeters = limits.ComfortMeters ?? RoutePlanRequest.DefaultComfortMeters,
            BerthRadiusMeters = limits.BerthRadiusMeters ?? RoutePlanRequest.DefaultBerthRadiusMeters,
            BerthDepthMeters = berthDepth,
            SafetyHeightMeters = safetyHeight,
            SnapRadiusMeters = limits.SnapRadiusMeters ?? NavigableSnap.DefaultSearchRadiusMeters,
            CellMeters = limits.CellMeters,
            PreferredAreas = areas,
            PreferredLines = lines,
            DirectedLanes = directedLanes,
            At = at,
            Avoid = avoid,
            AreaKindsOff = areaKindsOff,
            RepairFindings = true,
            WaterLevel = waterLevelField,
            AvoidZones = avoidZones,
            Alternatives = request.Alternatives,
            Weather = planWeather,
        };

        var planned = await Task.Run(() => RoutePlanner.Plan(sources, planRequest, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (planned.Plan is not { } plan)
        {
            var failure = planned.Failure!;
            return ToolResult<PlanRouteResult>.Err(new NoRoutePlanned(
                failure.Reason,
                failure.StopIndex,
                failure.LegIndex,
                failure.Message,
                ToBlockage(failure.Blockage)));
        }

        var primaryNm = Nm(plan.DistanceMeters);
        var waypoints = Waypoints(plan);
        var polyline = PolylineJson(plan.Waypoints);
        var checkLimits = limits.AreaKindsOff is { Count: > 0 } ? new RouteCheckLimits(AreaKindsOff: limits.AreaKindsOff) : null;
        PlanRouteCheck? check = null;
        if (request.Check)
        {
            var checkResult = await CheckPlanAsync(plan, vessel, resolvedDeparture, planRequest.BerthRadiusMeters, checkLimits, request.Window, request.Weather, cancellationToken).ConfigureAwait(false);
            if (checkResult.TryGetError(out var checkError))
            {
                return ToolResult<PlanRouteResult>.Err(checkError);
            }

            checkResult.TryGetValue(out check);
        }

        IReadOnlyList<PlanRouteAlternative>? alternatives = null;
        if (request.Alternatives > 1 && planned.Alternatives.Count > 0)
        {
            var built = new List<PlanRouteAlternative>(planned.Alternatives.Count);
            for (var i = 0; i < planned.Alternatives.Count; i++)
            {
                var alt = planned.Alternatives[i];
                var altNm = Nm(alt.DistanceMeters);
                PlanRouteCheck? altCheck = null;
                if (request.Check)
                {
                    var altCheckResult = await CheckPlanAsync(alt, vessel, resolvedDeparture, planRequest.BerthRadiusMeters, checkLimits, request.Window, request.Weather, cancellationToken).ConfigureAwait(false);
                    if (altCheckResult.TryGetError(out var altCheckError))
                    {
                        return ToolResult<PlanRouteResult>.Err(altCheckError);
                    }

                    altCheckResult.TryGetValue(out altCheck);
                }

                built.Add(new PlanRouteAlternative(
                    i + 2,
                    altNm,
                    Math.Round(altNm - primaryNm, 2),
                    Legs(alt, vessel.SpeedKnots),
                    Waypoints(alt),
                    PolylineJson(alt.Waypoints),
                    altCheck));
            }

            alternatives = built;
        }

        string? routeId = null;
        if (request.RouteName is { } name)
        {
            var created = await _writer!.CreateRouteAsync(name, waypoints, cancellationToken).ConfigureAwait(false);
            if (!created.TryGetValue(out routeId))
            {
                created.TryGetError(out var error);
                return ToolResult<PlanRouteResult>.Err(error!);
            }
        }

        var waterLevelSummary = waterLevelField is null ? null : DescribeWaterLevel(waterLevelField);
        var caveat = waterLevelField is null
            ? Caveat
            : waterLevelField.Basis.Sources.Any(s => s.IsPredicted)
                ? $"{WaterLevelCaveat} {CheckRouteResult.PredictionCaveat}"
                : WaterLevelCaveat;

        return ToolResult<PlanRouteResult>.Ok(new PlanRouteResult(
            primaryNm,
            Math.Round(minimum, 2),
            Math.Round(berthDepth, 2),
            [.. plan.Stops.Select(s => Stop(s, plan.Stops.Count))],
            Legs(plan, vessel.SpeedKnots),
            waypoints,
            polyline,
            check,
            routeId,
            caveat,
            waterLevelSummary,
            alternatives));
    }

    private static TimeSpan? EstimatePassageDuration(IReadOnlyList<GeoPosition> positions, double? speedKnots)
    {
        if (speedKnots is not { } knots || knots <= 0)
        {
            return null;
        }

        var straightMeters = 0.0;
        for (var i = 1; i < positions.Count; i++)
        {
            straightMeters += PassageGeodesy.RhumbDistanceMeters(positions[i - 1], positions[i]);
        }

        var estimatedHours = (straightMeters * CoastalDurationFactor) / PassageGeodesy.MetersPerNauticalMile / knots;
        return TimeSpan.FromHours(Math.Clamp(estimatedHours, 0, MaxEstimatedPassageHours));
    }

    private static IWaterLevelField BuildWaterLevelField(
        IWaterLevelSource waterLevelSource,
        IReadOnlyList<GeoPosition> positions,
        double? speedKnots,
        DateTimeOffset departure)
    {
        if (EstimatePassageDuration(positions, speedKnots) is { } estimatedDuration)
        {
            return new WaterLevelPeriodMinimum(
                waterLevelSource,
                departure.UtcDateTime,
                (departure + estimatedDuration).UtcDateTime);
        }

        return new WaterLevelSnapshot(waterLevelSource, departure.UtcDateTime);
    }

    private static RoutePlanWeather BuildWeatherPlan(
        WeatherCheckArguments weather,
        IReadOnlyList<GeoPosition> positions,
        double? speedKnots,
        DateTimeOffset departure) =>
        new()
        {
            MaxWindKnots = weather.MaxWindKnots,
            MaxWaveHeightMeters = weather.MaxWaveHeightMeters,
            Cyclones = CheckRouteTool.BuildCycloneSettings(weather.Cyclones),
            ForecastEnd = EstimatePassageDuration(positions, speedKnots) is { } duration
                ? departure + duration
                : null,
        };

    private static PlanRouteWaterLevel DescribeWaterLevel(IWaterLevelField field)
    {
        var basis = field.Basis;
        var kind = basis.Kind == WaterLevelBasisKind.LowestOverPeriod ? "lowest_over_period" : "at_time";
        var sources = basis.Sources.Select(w => new CheckRouteWaterLevelSource(
            w.DatasetId,
            w.Kind switch
            {
                WaterLevelSourceKind.Grid => "grid",
                WaterLevelSourceKind.Prediction => "prediction",
                _ => "station",
            },
            w.StationId,
            w.StationName,
            w.ReferenceStationId,
            w.IsPredicted ? CheckRouteResult.PredictionCaveat : null)).ToList();
        return new PlanRouteWaterLevel(
            kind,
            new DateTimeOffset(basis.Start, TimeSpan.Zero),
            new DateTimeOffset(basis.End, TimeSpan.Zero),
            sources);
    }

    private async Task<ToolResult<PlanRouteCheck?>> CheckPlanAsync(
        RoutePlan plan,
        VesselArguments vessel,
        DateTimeOffset? departure,
        double berthRadiusMeters,
        RouteCheckLimits? checkLimits,
        DepartureWindowArguments? window,
        WeatherCheckArguments? weather,
        CancellationToken cancellationToken)
    {
        var report = await _check.InvokeAsync(
            new CheckRouteRequest(
                Polyline: new GeoPolyline([.. plan.Waypoints.Select(p => new GeoPoint(p.Latitude, p.Longitude))]),
                Departure: departure,
                Vessel: vessel,
                Window: window,
                Weather: weather,
                Limits: checkLimits),
            cancellationToken).ConfigureAwait(false);
        if (report.TryGetValue(out var value) && value is not null)
        {
            return ToolResult<PlanRouteCheck?>.Ok(Summarise(value, plan, berthRadiusMeters, window, departure));
        }

        if (window is not null && report.TryGetError(out var error) && error is InvalidArgument)
        {
            return ToolResult<PlanRouteCheck?>.Err(error);
        }

        return ToolResult<PlanRouteCheck?>.Ok(null);
    }

    private ToolError? Validate(PlanRouteRequest request)
    {
        static bool Bad(GeoPoint? p) => p is null || !double.IsFinite(p.Latitude) || !double.IsFinite(p.Longitude)
            || p.Latitude < -90 || p.Latitude > 90 || p.Longitude < -180 || p.Longitude > 180;

        if (Bad(request.From))
        {
            return new InvalidArgument("from", "give {\"latitude\":…,\"longitude\":…} in WGS-84 range");
        }

        if (Bad(request.To))
        {
            return new InvalidArgument("to", "give {\"latitude\":…,\"longitude\":…} in WGS-84 range");
        }

        if (request.Via is { } via && via.Any(Bad))
        {
            return new InvalidArgument("via", "each via point is {\"latitude\":…,\"longitude\":…} in WGS-84 range");
        }

        if (request.Via is { Count: > 48 })
        {
            return new InvalidArgument("via", "at most 48 via points");
        }

        if (request.Vessel is not { } vessel || (vessel.DraftMeters is null && vessel.SafetyContourMeters is null))
        {
            return new InvalidArgument("vessel", "give vessel.draftMeters, vessel.safetyContourMeters, or both: the route keeps to water at least that deep");
        }

        if (vessel.Validate() is var (name, problem))
        {
            return new InvalidArgument($"vessel.{name}", problem);
        }

        if (Arguments.Negative(request.ClearanceMeters))
        {
            return new InvalidArgument("clearanceMeters", "must be zero or more metres");
        }

        foreach (var prefer in request.Prefer ?? [])
        {
            if (prefer is null || PreferredType(prefer) is null)
            {
                return new InvalidArgument("prefer", $"'{prefer}' isn't one of fairways, dredged_areas or recommended_tracks");
            }
        }

        foreach (var avoid in request.Avoid ?? [])
        {
            if (avoid is null || AvoidKind(avoid) is null)
            {
                return new InvalidArgument("avoid", $"'{avoid}' isn't one of warnings, caution_areas, restricted_areas, anchorages or protected_areas");
            }
        }

        if (request.AvoidZones is { } avoidZones)
        {
            for (var i = 0; i < avoidZones.Count; i++)
            {
                var zone = avoidZones[i];
                if (zone is null)
                {
                    return new InvalidArgument($"avoidZones[{i}]", "give either vertices (polygon) or center + radiusMeters (circle)");
                }

                var hasVertices = zone.Vertices is not null;
                var hasCircle = zone.Center is not null || zone.RadiusMeters is not null;
                if (hasVertices == hasCircle)
                {
                    return new InvalidArgument($"avoidZones[{i}]", hasVertices
                        ? "give either vertices or center + radiusMeters, not both"
                        : "give either vertices (at least 3 positions) or center + radiusMeters");
                }

                if (hasVertices)
                {
                    var verts = zone.Vertices!;
                    var uniqueCount = verts.Count > 1 && verts[0] == verts[^1] ? verts.Count - 1 : verts.Count;
                    if (uniqueCount < 3)
                    {
                        return new InvalidArgument($"avoidZones[{i}].vertices", "give at least 3 positions");
                    }

                    if (verts.Any(Bad))
                    {
                        return new InvalidArgument($"avoidZones[{i}].vertices", "each vertex must be {\"latitude\":…,\"longitude\":…} or [lat, lon] in WGS-84 range");
                    }
                }
                else
                {
                    if (Bad(zone.Center))
                    {
                        return new InvalidArgument($"avoidZones[{i}].center", "give {\"latitude\":…,\"longitude\":…} or [lat, lon] in WGS-84 range");
                    }

                    if (zone.RadiusMeters is not { } radius || !double.IsFinite(radius) || !(radius > 0))
                    {
                        return new InvalidArgument($"avoidZones[{i}].radiusMeters", "must be a positive number of metres");
                    }
                }

                if (zone.Mode is not null && ParseAvoidZoneMode(zone.Mode) is null)
                {
                    return new InvalidArgument($"avoidZones[{i}].mode", $"'{zone.Mode}' isn't one of hard or soft");
                }
            }
        }

        if (request.Limits is { } limits)
        {
            if (Arguments.Negative(limits.BerthRadiusMeters))
            {
                return new InvalidArgument("limits.berthRadiusMeters", "must be zero or more metres");
            }

            if (Arguments.NotPositive(limits.SnapRadiusMeters) || limits.SnapRadiusMeters > NavigableSnap.MaxSearchRadiusMeters)
            {
                return new InvalidArgument("limits.snapRadiusMeters", $"must be more than 0 and at most {NavigableSnap.MaxSearchRadiusMeters:0} m");
            }

            if (Arguments.Negative(limits.ComfortMeters))
            {
                return new InvalidArgument("limits.comfortMeters", "must be zero or more metres");
            }

            if (limits.CellMeters is { } cell && !(cell >= 1 && double.IsFinite(cell)))
            {
                return new InvalidArgument("limits.cellMeters", "must be at least 1 m");
            }

            if (limits.AreaKindsOff is { } kindsOff)
            {
                foreach (var kind in kindsOff)
                {
                    if (kind is null || RouteAreaKinds.Parse(kind) is null)
                    {
                        return new InvalidArgument("limits.areaKindsOff", $"'{kind}' isn't a kind: {string.Join(", ", RouteAreaKinds.Names.Values)}");
                    }
                }
            }
        }

        if (request.Alternatives < 1 || request.Alternatives > RoutePlanRequest.MaxAlternatives)
        {
            return new InvalidArgument("alternatives", $"must be between 1 and {RoutePlanRequest.MaxAlternatives}");
        }

        if (request.Window is { } window)
        {
            if (!request.Check)
            {
                return new InvalidArgument("window", "window requires check: true");
            }

            if (CheckRouteTool.ValidateWindow(window) is { } windowError)
            {
                return windowError;
            }
        }

        if (request.Weather is { } weather && CheckRouteTool.ValidateWeather(weather) is { } weatherProblem)
        {
            return weatherProblem;
        }

        if (request.RouteName is not null)
        {
            if (string.IsNullOrWhiteSpace(request.RouteName))
            {
                return new InvalidArgument("routeName", "give a name, or leave it out");
            }

            if (_writer is null)
            {
                return new InvalidArgument("routeName", "this host has no routes to create (SoundCharts only); pass 'polyline' to check_route, or the waypoints to create_route and append_waypoint");
            }
        }

        return null;
    }

    private static string? PreferredType(string value) =>
        value.Trim().Replace("-", "_", StringComparison.Ordinal).Replace(" ", "_", StringComparison.Ordinal).ToLowerInvariant() switch
        {
            "fairways" or "fairway" => "Fairway",
            "dredged_areas" or "dredged_area" => "DredgedArea",
            "recommended_tracks" or "recommended_track" => "RecommendedTrack",
            _ => null,
        };

    private static RoutePlanAvoidance? AvoidKind(string value) =>
        value.Trim().Replace("-", "_", StringComparison.Ordinal).Replace(" ", "_", StringComparison.Ordinal).ToLowerInvariant() switch
        {
            "warnings" or "warning" => RoutePlanAvoidance.Warnings,
            "caution_areas" or "caution_area" => RoutePlanAvoidance.CautionAreas,
            "restricted_areas" or "restricted_area" => RoutePlanAvoidance.RestrictedAreas,
            "anchorages" or "anchorage" or "anchorage_areas" or "anchorage_area" => RoutePlanAvoidance.Anchorages,
            "protected_areas" or "protected_area" => RoutePlanAvoidance.ProtectedAreas,
            _ => null,
        };

    private static RoutePlanAvoidance ParseAvoid(IReadOnlyList<string> values)
    {
        var result = RoutePlanAvoidance.None;
        foreach (var value in values)
        {
            if (AvoidKind(value) is { } flag)
            {
                result |= flag;
            }
        }

        return result;
    }

    private static RouteAvoidZoneMode? ParseAvoidZoneMode(string? value) =>
        value is null ? RouteAvoidZoneMode.Hard
        : value.Trim().ToLowerInvariant() switch
        {
            "" or "hard" => RouteAvoidZoneMode.Hard,
            "soft" => RouteAvoidZoneMode.Soft,
            _ => null,
        };

    private static IReadOnlyList<RouteAvoidZone> ToAvoidZones(IReadOnlyList<PlanRouteAvoidZone>? zones)
    {
        if (zones is not { Count: > 0 })
        {
            return [];
        }

        var result = new List<RouteAvoidZone>(zones.Count);
        foreach (var zone in zones)
        {
            var mode = ParseAvoidZoneMode(zone.Mode) ?? RouteAvoidZoneMode.Hard;
            if (zone.Vertices is { } verts)
            {
                var ring = verts.Select(p => new GeoPosition(p.Latitude, p.Longitude)).ToList();
                if (!ring[0].Equals(ring[^1]))
                {
                    ring.Add(ring[0]);
                }

                result.Add(RouteAvoidZone.FromSurface(new SurfacePart(ring, []), mode));
            }
            else if (zone.Center is { } center && zone.RadiusMeters is { } radius)
            {
                result.Add(RouteAvoidZone.FromCircle(new GeoPosition(center.Latitude, center.Longitude), radius, mode));
            }
        }

        return result;
    }

    private static PlanRouteBlockage? ToBlockage(RoutePlanBlockage? blockage)
    {
        if (blockage is null)
        {
            return null;
        }

        static GeoPoint Round(GeoPosition p) => new(Math.Round(p.Latitude, 6), Math.Round(p.Longitude, 6));

        return new PlanRouteBlockage(
            blockage.Kind,
            Round(blockage.Location),
            blockage.ClosestFrom is { } from ? Round(from) : null,
            blockage.ClosestTo is { } to ? Round(to) : null,
            blockage.ControllingDepthMeters,
            blockage.GapExtent is { } gap
                ? new BoundingBox(
                    Math.Round(gap.SouthLatitude, 6),
                    Math.Round(gap.WestLongitude, 6),
                    Math.Round(gap.NorthLatitude, 6),
                    Math.Round(gap.EastLongitude, 6))
                : null);
    }

    // The preferred areas/lines and directed traffic lanes of the loaded S-101 (and translated S-57) cells round the stops.
    private static (
        IReadOnlyList<SurfacePart> Areas,
        IReadOnlyList<IReadOnlyList<GeoPosition>> Lines,
        IReadOnlyList<RouteDirectedLane> DirectedLanes) ChartWater(
        IReadOnlyList<LoadedDataset> datasets,
        IReadOnlyList<string> prefer,
        IReadOnlyList<GeoPosition> stops)
    {
        var types = prefer.Select(PreferredType).OfType<string>().ToHashSet(StringComparer.Ordinal);

        // The stops' box, padded as far as the planner may look.
        var pad = 0.5;
        var box = new BoundingBox(
            stops.Min(p => p.Latitude) - pad,
            stops.Min(p => p.Longitude) - pad,
            stops.Max(p => p.Latitude) + pad,
            stops.Max(p => p.Longitude) + pad);
        var areas = new List<SurfacePart>();
        var lines = new List<IReadOnlyList<GeoPosition>>();
        var directedLanes = new List<RouteDirectedLane>();
        foreach (var dataset in datasets)
        {
            if (dataset.Data is not S101DatasetData s101 || !Overlaps(dataset.Bounds, box))
            {
                continue;
            }

            var features = RoutingFeatures.GetValue(s101.Dataset, d => new ChartRoutingFeatures(d));
            if (types.Count > 0)
            {
                foreach (var (type, surfaces, curves) in features.Preferred)
                {
                    if (types.Contains(type))
                    {
                        areas.AddRange(surfaces);
                        lines.AddRange(curves);
                    }
                }
            }

            directedLanes.AddRange(features.DirectedLanes);
        }

        return (areas, lines, directedLanes);
    }

    private static bool Overlaps(BoundingBox a, BoundingBox b) =>
        a.SouthLatitude <= b.NorthLatitude && a.NorthLatitude >= b.SouthLatitude
        && a.WestLongitude <= b.EastLongitude && a.EastLongitude >= b.WestLongitude;

    private static PlanRouteStop Stop(RoutePlanStop stop, int count) => new(
        stop.Index,
        stop.Index == 0 ? "from" : stop.Index == count - 1 ? "to" : "via",
        [stop.Requested.Latitude, stop.Requested.Longitude],
        Math.Round(stop.Position.Latitude, 6),
        Math.Round(stop.Position.Longitude, 6),
        stop.Moved,
        stop.Moved ? stop.Reason : null,
        stop.Moved ? stop.DistanceMeters : null,
        stop.Moved ? stop.BearingDegrees : null,
        stop.DepthMeters);

    private static List<PlanRouteWaypoint> Waypoints(RoutePlan plan)
    {
        var result = new List<PlanRouteWaypoint>(plan.Waypoints.Count);
        var count = plan.Stops.Count;
        foreach (var leg in plan.Legs)
        {
            for (var k = result.Count == 0 ? 0 : 1; k < leg.Points.Count; k++)
            {
                string? name = k == 0 ? StopName(leg.From, count) : k == leg.Points.Count - 1 ? StopName(leg.To, count) : null;
                var p = leg.Points[k];
                result.Add(new PlanRouteWaypoint(Math.Round(p.Latitude, 6), Math.Round(p.Longitude, 6), name));
            }
        }

        return result;
    }

    private static string StopName(int index, int count) =>
        index == 0 ? "from" : index == count - 1 ? "to" : string.Create(CultureInfo.InvariantCulture, $"via {index}");

    private static List<PlanRouteLegResult> Legs(RoutePlan plan, double? speedKnots)
    {
        var result = new List<PlanRouteLegResult>(plan.Legs.Count);
        var first = 0;
        foreach (var leg in plan.Legs)
        {
            var last = first + leg.Points.Count - 1;
            var nm = Nm(leg.DistanceMeters);
            result.Add(new PlanRouteLegResult(
                leg.From,
                leg.To,
                nm,
                speedKnots is { } knots ? Math.Round(leg.DistanceMeters / 1852 / knots * 60, 1) : null,
                first,
                last,
                leg.LeastDepthMeters,
                leg.LeastClearanceMeters,
                leg.CellMeters));
            first = last;
        }

        return result;
    }

    private static PlanRouteCheck Summarise(
        CheckRouteResult report,
        RoutePlan plan,
        double berthRadiusMeters,
        DepartureWindowArguments? requestWindow,
        DateTimeOffset? resolvedDeparture)
    {
        // Where each stop is along the route, in nautical miles.
        var at = new List<double> { 0 };
        foreach (var leg in plan.Legs)
        {
            at.Add(at[^1] + (leg.DistanceMeters / 1852));
        }

        var berthNm = berthRadiusMeters / 1852;
        bool Away(CheckRouteFinding f) =>
            f.Location is { } location
                ? at.All(s => location.EndNm < s - berthNm || location.StartNm > s + berthNm)
                : f.DistanceNm is not { } d || at.All(s => Math.Abs(d - s) > berthNm);

        var must = report.Findings.Where(f => f.Group == "must_review").ToList();
        var away = must.Where(Away).ToList();
        var worst = away
            .Concat(must.Except(away))
            .Concat(report.Findings.Where(f => f.Group == "check"))
            .Take(5)
            .Select(f => new PlanRouteFinding(f.Code, f.Group, f.Title, f.Meta, f.DistanceNm))
            .ToList();
        return new PlanRouteCheck(
            report.Verdict.Kind,
            report.Verdict.Title,
            report.Summary.MustReview,
            away.Count,
            report.Summary.Check,
            report.Summary.Info,
            worst,
            [.. report.Checks.Where(c => c.State != "ran").Select(c => $"{c.Name}: {c.Reason ?? c.State}")],
            requestWindow is null ? null : SummariseWindow(report, requestWindow, resolvedDeparture));
    }

    internal static PlanRouteWindowSummary? SummariseWindow(
        CheckRouteResult report,
        DepartureWindowArguments requestWindow,
        DateTimeOffset? resolvedDeparture)
    {
        var clearanceWindow = report.Clearance?.Window;
        var timingSweep = report.Timing is { } timing && (timing.StepMinutes is not null || timing.Departures is { Count: > 0 })
            ? timing
            : null;
        var weatherWindow = report.Weather?.Window;
        if (clearanceWindow is null && timingSweep is null && weatherWindow is null)
        {
            return null;
        }

        var from = clearanceWindow?.From
            ?? (timingSweep?.Departures is { Count: > 0 } tdStart ? tdStart[0].Departure : (DateTimeOffset?)null)
            ?? (weatherWindow?.Departures is { Count: > 0 } wdStart ? wdStart[0].Departure : (DateTimeOffset?)null)
            ?? requestWindow.From;
        var to = clearanceWindow?.To
            ?? (timingSweep?.Departures is { Count: > 0 } tdEnd ? tdEnd[^1].Departure : (DateTimeOffset?)null)
            ?? (weatherWindow?.Departures is { Count: > 0 } wdEnd ? wdEnd[^1].Departure : (DateTimeOffset?)null)
            ?? requestWindow.To;
        double? stepMinutes = clearanceWindow is not null ? clearanceWindow.StepMinutes
            : timingSweep?.StepMinutes is { } timingStep ? timingStep
            : weatherWindow is not null ? weatherWindow.StepMinutes
            : null;

        var activeRanges = new List<IReadOnlyList<CheckRouteWindowRange>>(3);
        if (clearanceWindow is not null)
        {
            activeRanges.Add(clearanceWindow.Windows);
        }

        if (timingSweep is not null)
        {
            activeRanges.Add([.. timingSweep.Windows.Select(w => new CheckRouteWindowRange(w.From, w.To))]);
        }

        if (weatherWindow is not null)
        {
            activeRanges.Add(weatherWindow.Windows);
        }

        var combined = IntersectAll(activeRanges);
        var best = SelectBestDeparture(combined, timingSweep?.Windows, clearanceWindow?.NearestMeetingDeparture, resolvedDeparture);

        return new PlanRouteWindowSummary(
            from,
            to,
            stepMinutes,
            clearanceWindow?.Windows,
            clearanceWindow?.NearestMeetingDeparture,
            clearanceWindow?.WindowConfidence,
            timingSweep?.Windows,
            timingSweep?.CurrentsApplied,
            timingSweep?.Planned.RunningMinutes,
            weatherWindow?.Windows,
            combined,
            best);
    }

    private static List<CheckRouteWindowRange> IntersectAll(IReadOnlyList<IReadOnlyList<CheckRouteWindowRange>> lists)
    {
        if (lists.Count == 0)
        {
            return [];
        }

        var current = NormalizeRanges(lists[0]);
        for (var k = 1; k < lists.Count && current.Count > 0; k++)
        {
            current = IntersectRanges(current, NormalizeRanges(lists[k]));
        }

        return current;
    }

    private static List<CheckRouteWindowRange> NormalizeRanges(IReadOnlyList<CheckRouteWindowRange> ranges)
    {
        if (ranges.Count == 0)
        {
            return [];
        }

        var sorted = ranges
            .Where(r => r.First <= r.Last)
            .OrderBy(r => r.First)
            .ThenBy(r => r.Last)
            .ToList();
        if (sorted.Count == 0)
        {
            return [];
        }

        var merged = new List<CheckRouteWindowRange>(sorted.Count) { sorted[0] };
        for (var i = 1; i < sorted.Count; i++)
        {
            var next = sorted[i];
            var prev = merged[^1];
            if (next.First <= prev.Last)
            {
                if (next.Last > prev.Last)
                {
                    merged[^1] = new CheckRouteWindowRange(prev.First, next.Last);
                }
            }
            else
            {
                merged.Add(next);
            }
        }

        return merged;
    }

    private static List<CheckRouteWindowRange> IntersectRanges(
        IReadOnlyList<CheckRouteWindowRange> left,
        IReadOnlyList<CheckRouteWindowRange> right)
    {
        var result = new List<CheckRouteWindowRange>();
        var i = 0;
        var j = 0;
        while (i < left.Count && j < right.Count)
        {
            var start = left[i].First > right[j].First ? left[i].First : right[j].First;
            var end = left[i].Last < right[j].Last ? left[i].Last : right[j].Last;
            if (start <= end)
            {
                result.Add(new CheckRouteWindowRange(start, end));
            }

            if (left[i].Last < right[j].Last)
            {
                i++;
            }
            else
            {
                j++;
            }
        }

        return result;
    }

    private static DateTimeOffset? SelectBestDeparture(
        IReadOnlyList<CheckRouteWindowRange> combined,
        IReadOnlyList<CheckRouteTimingWindow>? timingWindows,
        DateTimeOffset? nearestClearDeparture,
        DateTimeOffset? resolvedDeparture)
    {
        if (combined.Count == 0)
        {
            return null;
        }

        bool InCombined(DateTimeOffset t) => combined.Any(w => t >= w.First && t <= w.Last);

        if (timingWindows is { Count: > 0 })
        {
            var bestTiming = timingWindows
                .Where(w => InCombined(w.Best))
                .OrderBy(w => w.BestRunningMinutes)
                .ThenBy(w => w.Best)
                .FirstOrDefault();
            if (bestTiming is not null)
            {
                return bestTiming.Best;
            }
        }

        if (nearestClearDeparture is { } clear && InCombined(clear))
        {
            return clear;
        }

        if (resolvedDeparture is { } target)
        {
            var closest = combined
                .OrderBy(w => target < w.First ? (w.First - target).Ticks : target > w.Last ? (target - w.Last).Ticks : 0L)
                .ThenBy(w => w.First)
                .First();
            return closest.First;
        }

        return combined[0].First;
    }

    private static string PolylineJson(IReadOnlyList<GeoPosition> points)
    {
        var text = new StringBuilder("{\"vertices\":[");
        for (var k = 0; k < points.Count; k++)
        {
            if (k > 0)
            {
                text.Append(',');
            }

            text.Append(CultureInfo.InvariantCulture, $"[{Math.Round(points[k].Latitude, 6)},{Math.Round(points[k].Longitude, 6)}]");
        }

        return text.Append("]}").ToString();
    }

    private static double Nm(double meters) => Math.Round(meters / 1852, 2);

    // A cell's Fairway, DredgedArea, RecommendedTrack and directed traffic lane geometry, read once.
    // S-101 Ed 2.0.0/2.1.0 TrafficSeparationSchemeLanePart (S-57 TSSLPT) and
    // RecommendedTrafficLanePart (S-57 RCTLPT) carry traffic flow in orientationValue (S-57 ORIENT).
    private sealed class ChartRoutingFeatures(S101Dataset dataset)
    {
        private readonly Lazy<(
            List<(string Type, IReadOnlyList<SurfacePart> Surfaces, IReadOnlyList<IReadOnlyList<GeoPosition>> Curves)> Preferred,
            List<RouteDirectedLane> DirectedLanes)> _items = new(() =>
        {
            var preferred = new List<(string, IReadOnlyList<SurfacePart>, IReadOnlyList<IReadOnlyList<GeoPosition>>)>();
            var lanes = new List<RouteDirectedLane>();
            foreach (var feature in new S101VectorSource(dataset).GetFeatures())
            {
                if (feature is not IS100Feature s100)
                {
                    continue;
                }

                if (feature.FeatureType is "Fairway" or "DredgedArea" or "RecommendedTrack")
                {
                    preferred.Add((feature.FeatureType, s100.Surfaces, s100.Curves));
                }
                else if (feature.FeatureType is "TrafficSeparationSchemeLanePart" or "RecommendedTrafficLanePart" or "TSSLPT" or "RCTLPT"
                    && TryReadOrientation(feature.Attributes, out var orientation))
                {
                    foreach (var surface in s100.Surfaces)
                    {
                        lanes.Add(new RouteDirectedLane(surface, orientation));
                    }
                }
            }

            return (preferred, lanes);
        });

        public List<(string Type, IReadOnlyList<SurfacePart> Surfaces, IReadOnlyList<IReadOnlyList<GeoPosition>> Curves)> Preferred => _items.Value.Preferred;

        public List<RouteDirectedLane> DirectedLanes => _items.Value.DirectedLanes;

        private static bool TryReadOrientation(IReadOnlyDictionary<string, object?> attributes, out double degrees)
        {
            if ((attributes.TryGetValue("orientationValue", out var raw) || attributes.TryGetValue("ORIENT", out raw))
                && raw is not null)
            {
                switch (raw)
                {
                    case double d when double.IsFinite(d):
                        degrees = d;
                        return true;
                    case float f when float.IsFinite(f):
                        degrees = f;
                        return true;
                    case string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed):
                        degrees = parsed;
                        return true;
                    case IConvertible c:
                        var converted = c.ToDouble(CultureInfo.InvariantCulture);
                        if (double.IsFinite(converted))
                        {
                            degrees = converted;
                            return true;
                        }

                        break;
                }
            }

            degrees = 0;
            return false;
        }
    }
}
