using System.ComponentModel;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Mcp.Tools;

/// <summary>A <c>repair_route</c> request (#1984).</summary>
/// <param name="RouteId">A host route to repair; omit (with no polyline) for the active route.</param>
/// <param name="Polyline">A route given directly: each pair of consecutive vertices is a leg. Takes precedence over <paramref name="RouteId"/>.</param>
/// <param name="Vessel">The vessel and its safety settings, as <c>check_route</c> and <c>plan_route</c> take them; falls back to the host route's defaults when using <paramref name="RouteId"/>.</param>
/// <param name="ClearanceMeters">The least room repaired stretches keep from land, shoal water, dangers and structures away from departure and arrival.</param>
/// <param name="Prefer">Charted water to prefer along repaired detours: <c>fairways</c>, <c>dredged_areas</c>, <c>recommended_tracks</c>.</param>
/// <param name="Avoid">Regulated areas and warnings to steer repaired detours around: <c>warnings</c>, <c>caution_areas</c>, <c>restricted_areas</c>, <c>anchorages</c>, <c>protected_areas</c>. Defaults to <c>["warnings"]</c>.</param>
/// <param name="AvoidZones">Caller-supplied polygons and circles to avoid (hard block or soft penalty); intersecting stretches are locally detoured around them.</param>
/// <param name="Check">Whether to check the repaired route with <c>check_route</c> and summarise the check. Default <c>true</c>.</param>
/// <param name="RouteName">In SoundCharts, create a route of this name from the repaired waypoints.</param>
/// <param name="Departure">The departure time regulated areas, S-124 warnings, optional water-level repair and the check judge at, and ETAs count from.</param>
/// <param name="Limits">The planner's distances, grid and area-kind settings.</param>
/// <param name="UseWaterLevel">Whether to apply loaded water-level data (S-104 or tide predictions) to charted depths when repairing detours.</param>
public sealed record RepairRouteRequest(
    [property: Description("Id of a host route to repair (SoundCharts only). Omit, with no polyline, for the active route.")] string? RouteId = null,
    [property: Description("A route given directly: each pair of consecutive vertices is a leg. Takes precedence over routeId.")] GeoPolyline? Polyline = null,
    [property: Description("The vessel and its safety settings, the same object check_route and plan_route take. When repairing a host route (routeId), any omitted draft, squat, required UKC, speed, air draft or air gap falls back to the host route's own values.")] VesselArguments? Vessel = null,
    [property: Description("The least room in metres repaired detours keep from land, shoal water, dangers, structures and uncharted water, away from departure and arrival (default 0: any navigable water; detours still prefer open water).")] double? ClearanceMeters = null,
    [property: Description("Charted water to prefer along repaired detours: \"fairways\", \"dredged_areas\" and \"recommended_tracks\" (S-101 Fairway, DredgedArea and RecommendedTrack). Default: none.")] IReadOnlyList<string>? Prefer = null,
    [property: Description("Regulated areas and warnings to avoid: \"warnings\" (active S-124 navigational warnings — also repaired around when crossed), \"caution_areas\", \"restricted_areas\", \"anchorages\" and \"protected_areas\" (S-122). Default: [\"warnings\"] (pass [] to turn warning avoidance off). In-force S-101 entry-prohibited areas, areas to be avoided and traffic separation zones are always repaired away from departure and arrival unless turned off in limits.areaKindsOff.")] IReadOnlyList<string>? Avoid = null,
    [property: Description("Caller-supplied polygons (vertices) or circles (center + radiusMeters) to avoid. Stretches crossing any zone away from departure and arrival are locally detoured around it. Each has mode \"hard\" (default) or \"soft\".")] IReadOnlyList<PlanRouteAvoidZone>? AvoidZones = null,
    [property: Description("Check the repaired route with check_route (same vessel, departure and areaKindsOff) and return a short summary: verdict, counts by group, must-review findings away from departure/arrival and the worst findings. Default true. Run check_route on 'polyline' for the full report.")] bool Check = true,
    [property: Description("SoundCharts only: create a route of this name from the repaired waypoints, make it active, and return its routeId. Without it, 'waypoints' are in the shape append_waypoint takes.")] string? RouteName = null,
    [property: Description("ISO 8601 departure: regulated areas' date ranges and seasons, active S-124 warnings, optional water-level repair and the check's ETAs are judged from it. Default: the host route's departure when using routeId, else now.")] DateTimeOffset? Departure = null,
    [property: Description("The planner's distances, grid and area-kind settings.")] PlanRouteLimits? Limits = null,
    [property: Description("Apply loaded water-level data (S-104 or tide predictions) to charted depths when building repair patch grids. With vessel.speedKnots, uses the lowest water level over the estimated passage window from departure; without a speed, uses the water level at departure. Dangers and structures remain at static chart datum. Default false.")] bool UseWaterLevel = false);

/// <summary>One leg of a <see cref="RepairRouteResult"/>.</summary>
/// <param name="Index">Zero-based index of the original leg.</param>
/// <param name="DistanceNm">Its length in nautical miles after repair.</param>
/// <param name="RunningMinutes">Its running time in minutes at <c>vessel.speedKnots</c>, with no current; <c>null</c> without a speed.</param>
/// <param name="FirstWaypoint">Index of its first waypoint in <c>waypoints</c>.</param>
/// <param name="LastWaypoint">Index of its last waypoint in <c>waypoints</c>.</param>
/// <param name="Changed">Whether this leg was modified by repair.</param>
/// <param name="InitialFindings">Number of repair targets intersecting this leg before repair.</param>
/// <param name="RemainingFindings">Number of repair targets still intersecting this leg after repair.</param>
public sealed record RepairRouteLegResult(
    [property: Description("Zero-based index of the original leg.")] int Index,
    [property: Description("Its length in nautical miles after repair.")] double DistanceNm,
    [property: Description("Its running time in minutes at vessel.speedKnots, with no current; null without a speed.")] double? RunningMinutes,
    [property: Description("Index of its first waypoint in 'waypoints'.")] int FirstWaypoint,
    [property: Description("Index of its last waypoint in 'waypoints'.")] int LastWaypoint,
    [property: Description("Whether this leg was modified by repair.")] bool Changed,
    [property: Description("Number of repair targets intersecting this leg before repair.")] int InitialFindings,
    [property: Description("Number of repair targets still intersecting this leg after repair.")] int RemainingFindings);

/// <summary>A <c>repair_route</c> result (#1984).</summary>
/// <param name="Changed">Whether any part of the route was modified by repair.</param>
/// <param name="DistanceNm">The repaired route's length in nautical miles.</param>
/// <param name="DeltaDistanceNm">Difference in nautical miles relative to the input route (positive when longer).</param>
/// <param name="InitialFindingCount">Total repair targets away from departure and arrival before repair.</param>
/// <param name="RemainingFindingCount">Total repair targets away from departure and arrival after repair.</param>
/// <param name="MinimumDepthMeters">The least depth repaired detours keep to away from departure and arrival, in metres.</param>
/// <param name="BerthDepthMeters">The least depth allowed near departure and arrival, in metres.</param>
/// <param name="Legs">One entry per original leg, showing whether it changed and its before/after finding counts.</param>
/// <param name="Waypoints">The repaired route's waypoints in order, in the shape <c>append_waypoint</c> takes.</param>
/// <param name="Polyline">The repaired route as <c>check_route</c>'s <c>polyline</c> argument.</param>
/// <param name="Check">The check's summary; <c>null</c> with <c>check: false</c>.</param>
/// <param name="RouteId">With <c>routeName</c>, the id of the route created in SoundCharts.</param>
/// <param name="Caveat">What the repair is and isn't.</param>
/// <param name="WaterLevel">The water-level field applied during repair when <c>useWaterLevel</c> is true and water-level data is loaded; <c>null</c> otherwise.</param>
public sealed record RepairRouteResult(
    [property: Description("Whether any part of the route was modified by repair.")] bool Changed,
    [property: Description("The repaired route's length in nautical miles.")] double DistanceNm,
    [property: Description("Difference in nautical miles relative to the input route (positive when longer).")] double DeltaDistanceNm,
    [property: Description("Total repair targets away from departure and arrival before repair.")] int InitialFindingCount,
    [property: Description("Total repair targets away from departure and arrival after repair.")] int RemainingFindingCount,
    [property: Description("The least depth repaired detours keep to away from departure and arrival, in metres.")] double MinimumDepthMeters,
    [property: Description("The least depth allowed near departure and arrival, in metres.")] double BerthDepthMeters,
    [property: Description("One entry per original leg, showing whether it changed and its before/after finding counts.")] IReadOnlyList<RepairRouteLegResult> Legs,
    [property: Description("The repaired route's waypoints in order, in the shape append_waypoint takes.")] IReadOnlyList<PlanRouteWaypoint> Waypoints,
    [property: Description("The repaired route as check_route's polyline argument: JSON text {\"vertices\":[[lat,lon],...]}.")] string Polyline,
    [property: Description("The check's summary; null with check: false.")] PlanRouteCheck? Check,
    [property: Description("With routeName, the id of the route created in SoundCharts.")] string? RouteId,
    [property: Description("What the repair is and isn't.")] string Caveat,
    [property: Description("The water-level field applied during repair when useWaterLevel is true and water-level data is loaded; null otherwise.")] PlanRouteWaterLevel? WaterLevel = null)
{
    /// <summary>The datasets along the route and its repairs that weren't read, so what they chart isn't repaired; <c>null</c> when there are none.</summary>
    [Description("Datasets along the route and its repairs that the host has open but couldn't read, so what they chart isn't repaired; null when there are none.")]
    public UnreadDatasets? DatasetsNotRead { get; init; }
}

/// <summary>
/// <c>repair_route</c> (#1984): surgically repairs an existing route (polyline or host route)
/// with <see cref="RoutePlanner.Repair"/> while keeping unaffected legs and waypoints untouched,
/// then checks the repaired route with <c>check_route</c>.
/// </summary>
public sealed class RepairRouteTool
{
    /// <summary>The tool's name.</summary>
    public const string Name = "repair_route";

    private const string Caveat =
        "A surgical repair suggestion from the charted depths (S-102, else the finest S-101/S-57 cell) with no water level applied, " +
        "locally detouring stretches that hit hazards, prohibited areas, active warnings or avoidZones while preserving unaffected legs. " +
        "Check it, look at it on the chart, and verify it yourself before using it. Not for navigation.";

    private const string WaterLevelCaveat =
        "A surgical repair suggestion from the charted depths (S-102, else the finest S-101/S-57 cell) adjusted by the applied water level " +
        "(charted dangers and structures remain at static chart datum; cells without water-level coverage or with a mismatched vertical datum stay at chart datum), " +
        "locally detouring stretches that hit hazards, prohibited areas, active warnings or avoidZones while preserving unaffected legs. " +
        "Check it, look at it on the chart, and verify it yourself before using it. Not for navigation.";

    private readonly IDatasetCatalog _catalog;
    private readonly IPassageRouteProvider? _routes;
    private readonly RouteCheckSourceCache _sources;
    private readonly CheckRouteTool _check;
    private readonly IPassageRouteWriter? _writer;
    private readonly TimeProvider _time;

    /// <summary>Creates the tool.</summary>
    /// <param name="catalog">The loaded datasets.</param>
    /// <param name="routes">The host's routes, or <c>null</c> when the host has none (polylines only).</param>
    /// <param name="sources">The route-check sources, shared with <c>check_route</c> and <c>plan_route</c>.</param>
    /// <param name="check">The route check, for the trailing summary.</param>
    /// <param name="writer">Creates routes in the host, or <c>null</c> when the host has none.</param>
    /// <param name="time">The clock for "now" when no departure is supplied; <c>null</c> uses <see cref="TimeProvider.System"/>.</param>
    public RepairRouteTool(
        IDatasetCatalog catalog,
        IPassageRouteProvider? routes,
        RouteCheckSourceCache sources,
        CheckRouteTool check,
        IPassageRouteWriter? writer,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(check);
        _catalog = catalog;
        _routes = routes;
        _sources = sources;
        _check = check;
        _writer = writer;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Repairs, checks and optionally creates a new route from the repaired waypoints.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Cancels the repair.</param>
    /// <returns>The repair result, or an error.</returns>
    public async Task<ToolResult<RepairRouteResult>> InvokeAsync(RepairRouteRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (ValidateCommon(request) is { } invalid)
        {
            return ToolResult<RepairRouteResult>.Err(invalid);
        }

        List<GeoPosition> positions;
        VesselArguments vessel;
        DateTimeOffset? resolvedDeparture;

        if (request.Polyline is { } polyline)
        {
            if (GeoQueryValidator.Validate(new GeoQuery.Polyline(polyline)) is { } geometryError)
            {
                return ToolResult<RepairRouteResult>.Err(geometryError);
            }

            positions = [.. polyline.Vertices.Select(v => new GeoPosition(v.Latitude, v.Longitude))];
            if (request.Vessel is not { } suppliedVessel || (suppliedVessel.DraftMeters is null && suppliedVessel.SafetyContourMeters is null))
            {
                return ToolResult<RepairRouteResult>.Err(new InvalidArgument(
                    "vessel",
                    "give vessel.draftMeters, vessel.safetyContourMeters, or both: the repair keeps detours to water at least that deep"));
            }

            vessel = suppliedVessel;
            resolvedDeparture = request.Departure;
        }
        else
        {
            if (_routes is null)
            {
                return ToolResult<RepairRouteResult>.Err(new InvalidArgument("polyline", "this host has no routes; pass a polyline"));
            }

            var lookup = await _routes.GetRouteAsync(request.RouteId, cancellationToken).ConfigureAwait(false);
            if (lookup.TryGetError(out var routeError))
            {
                return ToolResult<RepairRouteResult>.Err(routeError);
            }

            lookup.TryGetValue(out var route);
            if (route!.Legs.Count == 0)
            {
                return ToolResult<RepairRouteResult>.Err(new InvalidArgument("routeId", "the route needs at least two waypoints"));
            }

            positions = ExtractWaypoints(route);
            if (positions.Count < 2)
            {
                return ToolResult<RepairRouteResult>.Err(new InvalidArgument("routeId", "the route needs at least two waypoints"));
            }

            vessel = MergeVesselDefaults(request.Vessel, route);
            if (vessel.DraftMeters is null && vessel.SafetyContourMeters is null)
            {
                return ToolResult<RepairRouteResult>.Err(new InvalidArgument(
                    "vessel",
                    "give vessel.draftMeters, vessel.safetyContourMeters, or both (the host route has no draft set)"));
            }

            resolvedDeparture = request.Departure ?? route.DefaultDeparture;
        }

        var keel = (vessel.DraftMeters ?? 0) + (vessel.SquatMeters ?? 0);
        var minimum = Math.Max(keel + (vessel.RequiredUkcMeters ?? 0), vessel.SafetyContourMeters ?? double.NegativeInfinity);
        var berthDepth = vessel.DraftMeters is null ? minimum : Math.Min(minimum, keel);
        double? safetyHeight = vessel.AirDraftMeters is { } air ? air + (vessel.RequiredAirGapMeters ?? 0) : null;

        var at = resolvedDeparture ?? _time.GetUtcNow();
        var limits = request.Limits ?? new PlanRouteLimits();
        var avoid = request.Avoid is null ? RoutePlanAvoidance.Warnings : RoutePlanningHelpers.ParseAvoid(request.Avoid);
        var areaKindsOff = limits.AreaKindsOff is { } off
            ? off.Select(name => RouteAreaKinds.Parse(name)!.Value).ToList()
            : [];
        var avoidZones = RoutePlanningHelpers.ParseAvoidZones(request.AvoidZones);

        var repairRequest = new RouteRepairRequest(positions, minimum)
        {
            BerthDepthMeters = berthDepth,
            SafetyHeightMeters = safetyHeight,
            ClearanceMeters = request.ClearanceMeters ?? 0,
            ComfortMeters = limits.ComfortMeters ?? RoutePlanRequest.DefaultComfortMeters,
            BerthRadiusMeters = limits.BerthRadiusMeters ?? RoutePlanRequest.DefaultBerthRadiusMeters,
            CellMeters = limits.CellMeters,
            At = at,
            AreaKindsOff = areaKindsOff,
            Avoid = avoid,
            AvoidZones = avoidZones,
        };

        var initialDistanceMeters = TotalRhumbDistanceMeters(positions);

        // The route's own charts, then the box of each repair the planner asks
        // for: the host may not have read them yet.
        var searched = new RouteSearchArea(_catalog, _sources);
        await searched.AddAsync(
            [.. RouteReadArea.Of([new PassageLeg { Points = positions }]).Select(b => new BoundingBox(b.SouthLatitude, b.WestLongitude, b.NorthLatitude, b.EastLongitude))],
            cancellationToken).ConfigureAwait(false);
        IWaterLevelField? waterLevelField;
        RouteRepairResult repaired;
        while (true)
        {
            var datasets = _catalog.Datasets;
            (repaired, waterLevelField) = await Task.Run(
                () =>
                {
                    var sources = _sources.Get(datasets);
                    var (areas, lines, directedLanes) = RoutePlanningHelpers.ChartWater(datasets, request.Prefer ?? [], searched);
                    var field = request.UseWaterLevel && sources.WaterLevel is { } level
                        ? RoutePlanningHelpers.BuildWaterLevelField(level, positions, vessel.SpeedKnots, at)
                        : null;
                    var result = RoutePlanner.Repair(
                        sources,
                        repairRequest with { PreferredAreas = areas, PreferredLines = lines, DirectedLanes = directedLanes, WaterLevel = field, ReadArea = searched.Boxes },
                        cancellationToken);
                    return (result, field);
                },
                cancellationToken).ConfigureAwait(false);
            if (repaired.AreaToRead.Count == 0)
            {
                break;
            }

            await searched.AddAsync(repaired.AreaToRead, cancellationToken).ConfigureAwait(false);
        }

        if (waterLevelField is not null)
        {
            resolvedDeparture ??= at;
        }

        var initialNm = RoutePlanningHelpers.Nm(initialDistanceMeters);
        var repairedNm = RoutePlanningHelpers.Nm(repaired.DistanceMeters);
        var deltaNm = repaired.Changed ? Math.Round(repairedNm - initialNm, 2) : 0;
        var waypoints = Waypoints(repaired.Waypoints);
        var polylineJson = RoutePlanningHelpers.PolylineJson(repaired.Waypoints);
        var checkLimits = limits.AreaKindsOff is { Count: > 0 } ? new RouteCheckLimits(AreaKindsOff: limits.AreaKindsOff) : null;
        var check = request.Check
            ? await CheckRepairedAsync(repaired, vessel, resolvedDeparture, repairRequest.BerthRadiusMeters, checkLimits, cancellationToken).ConfigureAwait(false)
            : null;

        string? createdRouteId = null;
        if (request.RouteName is { } name)
        {
            var created = await _writer!.CreateRouteAsync(name, waypoints, cancellationToken).ConfigureAwait(false);
            if (!created.TryGetValue(out createdRouteId))
            {
                created.TryGetError(out var error);
                return ToolResult<RepairRouteResult>.Err(error!);
            }
        }

        var waterLevelSummary = waterLevelField is null ? null : RoutePlanningHelpers.DescribeWaterLevel(waterLevelField);
        var caveat = waterLevelField is null
            ? Caveat
            : waterLevelField.Basis.Sources.Any(s => s.IsPredicted)
                ? $"{WaterLevelCaveat} {CheckRouteResult.PredictionCaveat}"
                : WaterLevelCaveat;

        return ToolResult<RepairRouteResult>.Ok(new RepairRouteResult(
            repaired.Changed,
            repairedNm,
            deltaNm,
            repaired.InitialFindingCount,
            repaired.RemainingFindingCount,
            Math.Round(minimum, 2),
            Math.Round(berthDepth, 2),
            Legs(repaired, vessel.SpeedKnots),
            waypoints,
            polylineJson,
            check,
            createdRouteId,
            caveat,
            waterLevelSummary)
        { DatasetsNotRead = searched.Unread });
    }

    private ToolError? ValidateCommon(RepairRouteRequest request)
    {
        if (request.Vessel?.Validate() is var (name, problem))
        {
            return new InvalidArgument($"vessel.{name}", problem);
        }

        if (Arguments.Negative(request.ClearanceMeters))
        {
            return new InvalidArgument("clearanceMeters", "must be zero or more metres");
        }

        if (RoutePlanningHelpers.ValidatePrefer(request.Prefer) is { } preferError)
        {
            return preferError;
        }

        if (RoutePlanningHelpers.ValidateAvoid(request.Avoid) is { } avoidError)
        {
            return avoidError;
        }

        if (RoutePlanningHelpers.ValidateAvoidZones(request.AvoidZones) is { } avoidZonesError)
        {
            return avoidZonesError;
        }

        if (RoutePlanningHelpers.ValidateLimits(request.Limits) is { } limitsError)
        {
            return limitsError;
        }

        return RoutePlanningHelpers.ValidateRouteName(request.RouteName, _writer);
    }

    private async Task<PlanRouteCheck?> CheckRepairedAsync(
        RouteRepairResult repaired,
        VesselArguments vessel,
        DateTimeOffset? departure,
        double berthRadiusMeters,
        RouteCheckLimits? checkLimits,
        CancellationToken cancellationToken)
    {
        var report = await _check.InvokeAsync(
            new CheckRouteRequest(
                Polyline: new GeoPolyline([.. repaired.Waypoints.Select(p => new GeoPoint(p.Latitude, p.Longitude))]),
                Departure: departure,
                Vessel: vessel,
                Limits: checkLimits),
            cancellationToken).ConfigureAwait(false);
        return report.TryGetValue(out var value) && value is not null
            ? RoutePlanningHelpers.Summarise(value, [0, repaired.DistanceMeters / 1852], berthRadiusMeters)
            : null;
    }

    private static List<GeoPosition> ExtractWaypoints(PassageRouteSnapshot route)
    {
        var positions = new List<GeoPosition>();
        foreach (var leg in route.Legs)
        {
            if (leg.Points.Count == 0)
            {
                continue;
            }

            positions.AddRange(positions.Count == 0 ? leg.Points : leg.Points.Skip(1));
        }

        return positions;
    }

    private static VesselArguments MergeVesselDefaults(VesselArguments? supplied, PassageRouteSnapshot route)
    {
        static double? MaxOrNull(IEnumerable<double?> values)
        {
            double? max = null;
            foreach (var v in values)
            {
                if (v is { } value && (max is null || value > max.Value))
                {
                    max = value;
                }
            }

            return max;
        }

        return new VesselArguments(
            DraftMeters: supplied?.DraftMeters ?? MaxOrNull(route.Legs.Select(l => l.DraftMeters)),
            SquatMeters: supplied?.SquatMeters ?? MaxOrNull(route.Legs.Select(l => l.SquatMeters)),
            RequiredUkcMeters: supplied?.RequiredUkcMeters ?? MaxOrNull(route.Legs.Select(l => l.RequiredUkcMeters)),
            SpeedKnots: supplied?.SpeedKnots ?? route.Legs.Select(l => l.SpeedKnots).FirstOrDefault(s => s is not null),
            SafetyContourMeters: supplied?.SafetyContourMeters,
            SafetyDepthMeters: supplied?.SafetyDepthMeters,
            SpeedThroughWater: supplied?.SpeedThroughWater ?? false,
            AirDraftMeters: supplied?.AirDraftMeters ?? route.AirDraftMeters,
            RequiredAirGapMeters: supplied?.RequiredAirGapMeters ?? route.RequiredAirGapMeters,
            BlockCoefficient: supplied?.BlockCoefficient,
            ConfinedWater: supplied?.ConfinedWater);
    }

    private static List<PlanRouteWaypoint> Waypoints(IReadOnlyList<GeoPosition> points)
    {
        var result = new List<PlanRouteWaypoint>(points.Count);
        for (var k = 0; k < points.Count; k++)
        {
            string? name = k == 0 ? "from" : k == points.Count - 1 ? "to" : null;
            result.Add(new PlanRouteWaypoint(Math.Round(points[k].Latitude, 6), Math.Round(points[k].Longitude, 6), name));
        }

        return result;
    }

    private static List<RepairRouteLegResult> Legs(RouteRepairResult repaired, double? speedKnots)
    {
        var result = new List<RepairRouteLegResult>(repaired.Legs.Count);
        var first = 0;
        foreach (var leg in repaired.Legs)
        {
            var last = first + leg.Points.Count - 1;
            result.Add(new RepairRouteLegResult(
                leg.Index,
                RoutePlanningHelpers.Nm(leg.DistanceMeters),
                speedKnots is { } knots ? Math.Round(leg.DistanceMeters / 1852 / knots * 60, 1) : null,
                first,
                last,
                leg.Changed,
                leg.InitialFindings,
                leg.RemainingFindings));
            first = last;
        }

        return result;
    }

    private static double TotalRhumbDistanceMeters(IReadOnlyList<GeoPosition> points)
    {
        var total = 0.0;
        for (var k = 1; k < points.Count; k++)
        {
            total += PassageGeodesy.RhumbDistanceMeters(points[k - 1], points[k]);
        }

        return total;
    }
}
