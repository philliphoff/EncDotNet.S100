using System.Collections.Concurrent;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// A directed traffic lane, such as an S-101 <c>TrafficSeparationSchemeLanePart</c>
/// (S-57 <c>TSSLPT</c>) or <c>RecommendedTrafficLanePart</c> (S-57 <c>RCTLPT</c>),
/// where traffic flows along <paramref name="OrientationDegrees"/> (COLREGs Rule 10).
/// </summary>
/// <param name="Surface">The lane's surface, with any holes.</param>
/// <param name="OrientationDegrees">The traffic flow direction in degrees clockwise from true north (S-101 <c>orientationValue</c>).</param>
public sealed record RouteDirectedLane(SurfacePart Surface, double OrientationDegrees);

/// <summary>
/// Regulated areas and navigational warnings that <see cref="RoutePlanner"/>
/// penalises so the route steers around them where a navigable detour exists.
/// </summary>
[Flags]
public enum RoutePlanAvoidance
{
    /// <summary>
    /// No additional soft avoidance; in-force S-101 entry-prohibited areas,
    /// areas to be avoided and traffic separation zones are still blocked
    /// unless turned off in <see cref="RoutePlanRequest.AreaKindsOff"/>.
    /// </summary>
    None = 0,

    /// <summary>Active S-124 navigational warning surfaces and curves (on by default).</summary>
    Warnings = 1,

    /// <summary>S-101 caution areas (<see cref="RouteAreaKind.CautionArea"/>).</summary>
    CautionAreas = 2,

    /// <summary>
    /// Other S-101 restricted, military practice, offshore production, seaplane
    /// landing and marine farm areas that aren't already hard-blocked.
    /// </summary>
    RestrictedAreas = 4,

    /// <summary>S-101 anchorage and mooring areas (<see cref="RouteAreaKind.AnchorageArea"/>).</summary>
    Anchorages = 8,

    /// <summary>S-122 marine protected and restricted areas (<see cref="RouteAreaProduct.S122"/>).</summary>
    ProtectedAreas = 16,
}

/// <summary>What a <see cref="RoutePlanner"/> plans.</summary>
/// <param name="Stops">The stops in order: the departure, any via points, and the arrival. At least two.</param>
/// <param name="MinimumDepthMeters">The least charted depth the route keeps to away from the stops: the larger of the draft (plus margin) and the safety contour.</param>
public sealed record RoutePlanRequest(IReadOnlyList<GeoPosition> Stops, double MinimumDepthMeters)
{
    /// <summary>The default berth radius: 300 m.</summary>
    public const double DefaultBerthRadiusMeters = 300;

    /// <summary>The default comfort distance: 200 m.</summary>
    public const double DefaultComfortMeters = 200;

    /// <summary>The most routes (primary plus alternatives) that can be requested: 3.</summary>
    public const int MaxAlternatives = 3;

    /// <summary>
    /// The least room the route keeps from anything that isn't navigable
    /// (land, shoal water, dangers, structures, uncharted water), in metres,
    /// away from the stops. 0 (the default) allows any navigable cell.
    /// </summary>
    public double ClearanceMeters { get; init; }

    /// <summary>
    /// Closer than this to anything that isn't navigable costs more, so the
    /// route keeps to open water where there's room; in metres.
    /// </summary>
    public double ComfortMeters { get; init; } = DefaultComfortMeters;

    /// <summary>Dangers at or shallower than this block their cells; <c>null</c> uses <see cref="MinimumDepthMeters"/>.</summary>
    public double? HazardDepthMeters { get; init; }

    /// <summary>
    /// The vessel's Safety Height (air draft plus required air gap), in metres:
    /// overhead features whose portrayal raises <see cref="RouteFindingAlert.NavHazard"/>
    /// and whose charted vertical clearance is at or below this block their
    /// cells; <c>null</c> does not block overhead features.
    /// </summary>
    public double? SafetyHeightMeters { get; init; }

    /// <summary>
    /// Within this distance of a stop, shallower water down to
    /// <see cref="BerthDepthMeters"/> is allowed, clearance isn't required,
    /// and blocked regulated areas are downgraded to a high penalty so a route
    /// can reach a berth or anchorage; in metres.
    /// </summary>
    public double BerthRadiusMeters { get; init; } = DefaultBerthRadiusMeters;

    /// <summary>The least charted depth allowed within the berth radius; <c>null</c> uses <see cref="MinimumDepthMeters"/>.</summary>
    public double? BerthDepthMeters { get; init; }

    /// <summary>How far a stop that isn't navigable may move to navigable water, in metres.</summary>
    public double SnapRadiusMeters { get; init; } = NavigableSnap.DefaultSearchRadiusMeters;

    /// <summary>The grid's cell size in metres; <c>null</c> picks one per leg (<see cref="RoutePlanner.DefaultCellMeters"/>, coarser when a leg's box would exceed <see cref="MaxCellsPerLeg"/>).</summary>
    public double? CellMeters { get; init; }

    /// <summary>The most cells one leg's grid may have.</summary>
    public int MaxCellsPerLeg { get; init; } = RoutePlanner.DefaultMaxCellsPerLeg;

    /// <summary>Areas the route prefers, such as charted fairways and dredged areas.</summary>
    public IReadOnlyList<SurfacePart> PreferredAreas { get; init; } = [];

    /// <summary>Lines the route prefers to follow, such as recommended tracks.</summary>
    public IReadOnlyList<IReadOnlyList<GeoPosition>> PreferredLines { get; init; } = [];

    /// <summary>The cost of a preferred cell relative to an ordinary one, in (0, 1].</summary>
    public double PreferredCostFactor { get; init; } = 0.5;

    /// <summary>
    /// Directed traffic lanes whose flow direction the route respects, such as
    /// S-101 <c>TrafficSeparationSchemeLanePart</c> and <c>RecommendedTrafficLanePart</c>.
    /// </summary>
    public IReadOnlyList<RouteDirectedLane> DirectedLanes { get; init; } = [];

    /// <summary>
    /// The time at which regulated areas' date ranges and seasons and S-124
    /// navigational warnings' validity and cancellations are judged;
    /// <c>null</c> uses <see cref="DateTimeOffset.UtcNow"/>.
    /// </summary>
    public DateTimeOffset? At { get; init; }

    /// <summary>
    /// The kinds of prohibited area and area with special conditions to ignore
    /// (<see cref="RouteAreaKinds"/>; S-164 UserSelectionProhibited Areas),
    /// matching <see cref="RouteCheckSettings.AreaKindsOff"/>. Empty by
    /// default: every kind is on.
    /// </summary>
    public IReadOnlyCollection<int> AreaKindsOff { get; init; } = [];

    /// <summary>
    /// Regulated areas and active S-124 navigational warnings to penalise so
    /// the route detours around them where a navigable way exists. Defaults to
    /// <see cref="RoutePlanAvoidance.Warnings"/>. In-force S-101
    /// entry-prohibited areas, areas to be avoided and traffic separation zones
    /// are always blocked away from the stops unless turned off in
    /// <see cref="AreaKindsOff"/>.
    /// </summary>
    public RoutePlanAvoidance Avoid { get; init; } = RoutePlanAvoidance.Warnings;

    /// <summary>
    /// Whether to run a post-simplification vector check (<see cref="ChartCheck"/>
    /// and <see cref="AreaCheck"/>) on each leg when <see cref="RouteCheckSources.Charts"/>
    /// or <see cref="RouteCheckSources.Areas"/> is present, and locally re-route
    /// affected sub-segments on a fine 5 m patch grid when any
    /// <see cref="RouteFindingGroup.MustReview"/> finding lies farther than
    /// <see cref="BerthRadiusMeters"/> from the stops (#1967). Defaults to <c>true</c>.
    /// </summary>
    public bool RepairFindings { get; init; } = true;

    /// <summary>
    /// Optional water-level field applied to charted depths when snapping stops
    /// and building navigability grids; <c>null</c> plans on static charted depths.
    /// Charted dangers and structures remain judged conservatively at static chart datum.
    /// </summary>
    public IWaterLevelField? WaterLevel { get; init; }

    /// <summary>
    /// Caller-supplied polygons and circles to avoid, applied either as hard
    /// blocks away from the stops or as high soft penalties.
    /// </summary>
    public IReadOnlyList<RouteAvoidZone> AvoidZones { get; init; } = [];

    /// <summary>
    /// How many topologically distinct routes to plan (including the primary),
    /// in <c>[1, <see cref="MaxAlternatives"/>]</c>. Default 1.
    /// </summary>
    public int Alternatives { get; init; } = 1;

    /// <summary>
    /// Optional forecast wind/wave limits and tropical cyclone avoidance settings
    /// applied against <see cref="RouteCheckSources.Weather"/> and
    /// <see cref="RouteCheckSources.Cyclones"/> (#1983); <c>null</c> ignores weather
    /// and cyclones during planning.
    /// </summary>
    public RoutePlanWeather? Weather { get; init; }

    /// <summary>
    /// The boxes whose charts the host has read, for a host that reads a chart
    /// only when it's asked to; <c>null</c>, the default, when every chart it has
    /// is in the sources. The planner doesn't search outside them: it returns
    /// <see cref="RoutePlanResult.AreaToRead"/> instead, for the host to read
    /// and plan again.
    /// </summary>
    public IReadOnlyList<BoundingBox>? ReadArea { get; init; }
}

/// <summary>
/// Forecast wind/wave limits and tropical cyclone avoidance settings for
/// <see cref="RoutePlanner"/> (#1983).
/// </summary>
public sealed record RoutePlanWeather
{
    /// <summary>
    /// Wind speed limit at 10 m, in knots. Cells where a loaded forecast in
    /// <see cref="RouteCheckSources.Weather"/> exceeds this limit over the
    /// planning window carry a soft routing penalty so the route detours around
    /// high winds when a navigable way exists; <c>null</c> does not penalise wind.
    /// </summary>
    public double? MaxWindKnots { get; init; }

    /// <summary>
    /// Significant wave height limit, in metres. Cells where a loaded forecast in
    /// <see cref="RouteCheckSources.Weather"/> exceeds this limit over the
    /// planning window carry a soft routing penalty; <c>null</c> does not penalise waves.
    /// </summary>
    public double? MaxWaveHeightMeters { get; init; }

    /// <summary>
    /// Tropical cyclone avoidance settings applied to loaded advisories in
    /// <see cref="RouteCheckSources.Cyclones"/>. Radii at or above
    /// <see cref="TropicalCycloneCheckSettings.EffectiveMustReviewInside"/> are
    /// hard-blocked away from the stops (downgraded to a high penalty within
    /// <see cref="RoutePlanRequest.BerthRadiusMeters"/>); weaker tested radii and
    /// the forecast cone carry soft routing penalties. <c>null</c> uses
    /// <see cref="TropicalCycloneCheckSettings.Default"/> when cyclones are loaded.
    /// </summary>
    public TropicalCycloneCheckSettings? Cyclones { get; init; }

    /// <summary>
    /// End of the forecast window evaluated from <see cref="RoutePlanRequest.At"/>
    /// (inclusive). When <c>null</c> or earlier than <see cref="RoutePlanRequest.At"/>,
    /// weather and cyclones are evaluated at <see cref="RoutePlanRequest.At"/> alone.
    /// </summary>
    public DateTimeOffset? ForecastEnd { get; init; }
}

/// <summary>How <see cref="RoutePlanner"/> treats a caller-supplied <see cref="RouteAvoidZone"/>.</summary>
public enum RouteAvoidZoneMode
{
    /// <summary>
    /// Cells inside the zone are impassable away from the stops (downgraded to a
    /// high penalty within <see cref="RoutePlanRequest.BerthRadiusMeters"/> so a
    /// stop inside or near the zone remains reachable).
    /// </summary>
    Hard = 0,

    /// <summary>
    /// Cells inside the zone carry a high routing penalty so the route detours
    /// around the zone whenever a navigable way exists, but may cross it when no
    /// detour is available.
    /// </summary>
    Soft = 1,
}

/// <summary>
/// A caller-supplied area for <see cref="RoutePlanner"/> to avoid: either a
/// polygon (<see cref="Surface"/>) or a circle (<see cref="Center"/> and
/// <see cref="RadiusMeters"/>), applied as a hard block or a soft penalty.
/// </summary>
public sealed record RouteAvoidZone
{
    /// <summary>The polygon surface to avoid (with optional interior holes), or <c>null</c> for a circular zone.</summary>
    public SurfacePart? Surface { get; init; }

    /// <summary>The centre of a circular zone to avoid, or <c>null</c> for a polygon zone.</summary>
    public GeoPosition? Center { get; init; }

    /// <summary>The radius of a circular zone in metres (positive and finite), or <c>null</c> for a polygon zone.</summary>
    public double? RadiusMeters { get; init; }

    /// <summary>Whether the zone is hard-blocked or softly penalised. Defaults to <see cref="RouteAvoidZoneMode.Hard"/>.</summary>
    public RouteAvoidZoneMode Mode { get; init; } = RouteAvoidZoneMode.Hard;

    /// <summary>Creates a polygon avoid zone.</summary>
    /// <param name="surface">The polygon surface to avoid.</param>
    /// <param name="mode">Whether the zone is hard-blocked or softly penalised.</param>
    /// <returns>The avoid zone.</returns>
    public static RouteAvoidZone FromSurface(SurfacePart surface, RouteAvoidZoneMode mode = RouteAvoidZoneMode.Hard)
    {
        ArgumentNullException.ThrowIfNull(surface);
        return new RouteAvoidZone { Surface = surface, Mode = mode };
    }

    /// <summary>Creates a circular avoid zone.</summary>
    /// <param name="center">The circle's centre.</param>
    /// <param name="radiusMeters">The circle's radius in metres.</param>
    /// <param name="mode">Whether the zone is hard-blocked or softly penalised.</param>
    /// <returns>The avoid zone.</returns>
    public static RouteAvoidZone FromCircle(GeoPosition center, double radiusMeters, RouteAvoidZoneMode mode = RouteAvoidZoneMode.Hard) =>
        new() { Center = center, RadiusMeters = radiusMeters, Mode = mode };
}

/// <summary>A stop of a <see cref="RoutePlan"/>: where it was asked for and where the route goes.</summary>
/// <param name="Index">The stop's index in <see cref="RoutePlanRequest.Stops"/>.</param>
/// <param name="Requested">The position asked for.</param>
/// <param name="Position">The position the route uses: the one asked for, or the nearest navigable.</param>
/// <param name="Moved">Whether the stop moved.</param>
/// <param name="Reason">Why it moved (<see cref="NavigableSnapResult.Reason"/>); <c>null</c> when it didn't.</param>
/// <param name="DistanceMeters">How far it moved, in metres.</param>
/// <param name="BearingDegrees">The bearing it moved on, degrees true.</param>
/// <param name="DepthMeters">The least charted depth round <paramref name="Position"/>, in metres.</param>
public sealed record RoutePlanStop(
    int Index,
    GeoPosition Requested,
    GeoPosition Position,
    bool Moved,
    string? Reason,
    double DistanceMeters,
    double BearingDegrees,
    double? DepthMeters);

/// <summary>A leg of a <see cref="RoutePlan"/>: the way from one stop to the next.</summary>
/// <param name="From">The index of the stop it starts at.</param>
/// <param name="To">The index of the stop it ends at.</param>
/// <param name="Points">The waypoints, from the one stop to the other.</param>
/// <param name="DistanceMeters">Its length along rhumb lines, in metres.</param>
/// <param name="LeastClearanceMeters">The least room along it, away from the stops, in metres.</param>
/// <param name="LeastDepthMeters">The least charted depth along it, away from the stops, in metres.</param>
/// <param name="CellMeters">The grid's cell size it was planned on, in metres.</param>
public sealed record RoutePlanLeg(
    int From,
    int To,
    IReadOnlyList<GeoPosition> Points,
    double DistanceMeters,
    double? LeastClearanceMeters,
    double? LeastDepthMeters,
    double CellMeters);

/// <summary>A planned route through a list of stops.</summary>
/// <param name="Stops">The stops, with where the route uses them.</param>
/// <param name="Legs">The legs between consecutive stops.</param>
/// <param name="Waypoints">The whole route's waypoints, the legs joined at the stops.</param>
/// <param name="DistanceMeters">The route's length, in metres.</param>
public sealed record RoutePlan(
    IReadOnlyList<RoutePlanStop> Stops,
    IReadOnlyList<RoutePlanLeg> Legs,
    IReadOnlyList<GeoPosition> Waypoints,
    double DistanceMeters);

/// <summary>
/// Structured bottleneck diagnostic describing what blocked a leg when
/// <see cref="RoutePlanner.Plan"/> fails with <c>no_navigable_way</c>.
/// </summary>
/// <param name="Kind">
/// What blocks the crossing: <c>land_barrier</c>, <c>shoal_bar</c>,
/// <c>uncharted_gap</c>, <c>hazard_or_structure</c>, <c>bridge_clearance</c>,
/// <c>prohibited_area</c>, <c>avoid_zone</c>, <c>weather_or_cyclone</c>,
/// <c>clearance_too_wide</c>, or <c>mixed</c>.
/// </param>
/// <param name="Location">A representative position on the blocking barrier between the two reachable sides.</param>
/// <param name="ClosestFrom">The closest reachable navigable position on the departure side of the failed leg, or <c>null</c>.</param>
/// <param name="ClosestTo">The closest reachable navigable position on the arrival side of the failed leg, or <c>null</c>.</param>
/// <param name="ControllingDepthMeters">
/// For <c>shoal_bar</c> (or a <c>mixed</c> blockage involving a shoal), the controlling charted depth across the shoal barrier in metres, or <c>null</c>.
/// </param>
/// <param name="GapExtent">
/// For <c>uncharted_gap</c> (or a <c>mixed</c> blockage involving uncharted water), the bounding box of the uncharted cells blocking the crossing, or <c>null</c>.
/// </param>
public sealed record RoutePlanBlockage(
    string Kind,
    GeoPosition Location,
    GeoPosition? ClosestFrom = null,
    GeoPosition? ClosestTo = null,
    double? ControllingDepthMeters = null,
    BoundingBox? GapExtent = null);

/// <summary>Why a <see cref="RoutePlanner"/> couldn't plan.</summary>
/// <param name="Reason">
/// <c>stop_not_navigable</c> (a stop has no navigable water within the snap
/// radius) or <c>no_navigable_way</c> (no way through navigable water joins
/// two stops).
/// </param>
/// <param name="StopIndex">The stop, for <c>stop_not_navigable</c>.</param>
/// <param name="LegIndex">The leg, for <c>no_navigable_way</c>.</param>
/// <param name="Message">What to try.</param>
/// <param name="Blockage">Structured bottleneck diagnostic, for <c>no_navigable_way</c>.</param>
public sealed record RoutePlanFailure(
    string Reason,
    int? StopIndex,
    int? LegIndex,
    string Message,
    RoutePlanBlockage? Blockage = null);

/// <summary>A <see cref="RoutePlan"/>, or why there's none.</summary>
/// <param name="Plan">The primary plan, or <c>null</c>.</param>
/// <param name="Failure">Why there's no plan, or <c>null</c>.</param>
public sealed record RoutePlanResult(RoutePlan? Plan, RoutePlanFailure? Failure)
{
    /// <summary>
    /// Additional topologically distinct routes when <see cref="RoutePlanRequest.Alternatives"/>
    /// is greater than 1; empty when only one route was requested, no distinct alternative
    /// exists, or planning failed.
    /// </summary>
    public IReadOnlyList<RoutePlan> Alternatives { get; init; } = [];

    /// <summary>
    /// The boxes the search needs beyond <see cref="RoutePlanRequest.ReadArea"/>.
    /// While there are any, planning stopped before it had an answer:
    /// <see cref="Plan"/> and <see cref="Failure"/> are both <c>null</c>. Read
    /// them, add them to the request's area and plan again. Empty when the
    /// request gives no area.
    /// </summary>
    public IReadOnlyList<BoundingBox> AreaToRead { get; init; } = [];
}

/// <summary>What <see cref="RoutePlanner.Repair"/> repairs on an existing route (#1984).</summary>
/// <param name="Waypoints">The existing route's waypoints in order. At least two valid WGS-84 positions.</param>
/// <param name="MinimumDepthMeters">The least charted depth repaired stretches keep to away from the route's departure and arrival: the larger of the draft (plus margin) and the safety contour.</param>
public sealed record RouteRepairRequest(IReadOnlyList<GeoPosition> Waypoints, double MinimumDepthMeters)
{
    /// <summary>The default maximum number of local repair passes: 2.</summary>
    public const int DefaultMaxIterations = 2;

    /// <summary>The maximum allowed value for <see cref="MaxIterations"/>: 5.</summary>
    public const int MaxAllowedIterations = 5;

    /// <summary>The least charted depth allowed within <see cref="BerthRadiusMeters"/> of the route's departure and arrival; <c>null</c> uses <see cref="MinimumDepthMeters"/>.</summary>
    public double? BerthDepthMeters { get; init; }

    /// <summary>Dangers at or shallower than this block their cells; <c>null</c> uses <see cref="MinimumDepthMeters"/>.</summary>
    public double? HazardDepthMeters { get; init; }

    /// <summary>
    /// The vessel's Safety Height (air draft plus required air gap), in metres:
    /// overhead features whose portrayal raises <see cref="RouteFindingAlert.NavHazard"/>
    /// and whose charted vertical clearance is at or below this trigger repair and
    /// block their cells; <c>null</c> does not block overhead features.
    /// </summary>
    public double? SafetyHeightMeters { get; init; }

    /// <summary>
    /// The least room repaired stretches keep from anything that isn't navigable
    /// (land, shoal water, dangers, structures, uncharted water), in metres,
    /// away from the route's departure and arrival. 0 (the default) allows any navigable cell.
    /// </summary>
    public double ClearanceMeters { get; init; }

    /// <summary>
    /// Closer than this to anything that isn't navigable costs more along repaired
    /// detours, so detours keep to open water where there's room; in metres.
    /// </summary>
    public double ComfortMeters { get; init; } = RoutePlanRequest.DefaultComfortMeters;

    /// <summary>
    /// Within this distance of the route's overall departure (<c>Waypoints[0]</c>)
    /// and arrival (<c>Waypoints[^1]</c>), findings are ignored, shallower water down
    /// to <see cref="BerthDepthMeters"/> is allowed, clearance isn't required, and
    /// blocked regulated areas and avoid zones are downgraded to a high penalty;
    /// in metres. Intermediate waypoints are not treated as berth ends.
    /// </summary>
    public double BerthRadiusMeters { get; init; } = RoutePlanRequest.DefaultBerthRadiusMeters;

    /// <summary>The patch grid's cell size in metres; <c>null</c> uses a 5 m local patch grid (coarser when a patch box would exceed the cell budget).</summary>
    public double? CellMeters { get; init; }

    /// <summary>Areas repaired detours prefer, such as charted fairways and dredged areas.</summary>
    public IReadOnlyList<SurfacePart> PreferredAreas { get; init; } = [];

    /// <summary>Lines repaired detours prefer to follow, such as recommended tracks.</summary>
    public IReadOnlyList<IReadOnlyList<GeoPosition>> PreferredLines { get; init; } = [];

    /// <summary>The cost of a preferred cell relative to an ordinary one, in (0, 1].</summary>
    public double PreferredCostFactor { get; init; } = 0.5;

    /// <summary>
    /// Directed traffic lanes whose flow direction repaired detours respect, such as
    /// S-101 <c>TrafficSeparationSchemeLanePart</c> and <c>RecommendedTrafficLanePart</c>.
    /// </summary>
    public IReadOnlyList<RouteDirectedLane> DirectedLanes { get; init; } = [];

    /// <summary>
    /// The time at which regulated areas' date ranges and seasons and S-124
    /// navigational warnings' validity and cancellations are judged;
    /// <c>null</c> uses <see cref="DateTimeOffset.UtcNow"/>.
    /// </summary>
    public DateTimeOffset? At { get; init; }

    /// <summary>
    /// The kinds of prohibited area and area with special conditions to ignore
    /// (<see cref="RouteAreaKinds"/>; S-164 UserSelectionProhibited Areas),
    /// matching <see cref="RouteCheckSettings.AreaKindsOff"/>. Empty by
    /// default: every kind is on.
    /// </summary>
    public IReadOnlyCollection<int> AreaKindsOff { get; init; } = [];

    /// <summary>
    /// Regulated areas and active S-124 navigational warnings to avoid. Defaults to
    /// <see cref="RoutePlanAvoidance.Warnings"/>, which treats active S-124 warning
    /// crossings away from the departure and arrival as repair targets and penalises
    /// warnings on repair patch grids.
    /// </summary>
    public RoutePlanAvoidance Avoid { get; init; } = RoutePlanAvoidance.Warnings;

    /// <summary>
    /// Optional water-level field applied to charted depths when building repair
    /// patch grids; <c>null</c> repairs on static charted depths. Charted dangers
    /// and structures remain judged conservatively at static chart datum.
    /// </summary>
    public IWaterLevelField? WaterLevel { get; init; }

    /// <summary>
    /// Caller-supplied polygons and circles to avoid. Any stretch intersecting a zone
    /// away from the route's departure and arrival triggers local repair around it.
    /// </summary>
    public IReadOnlyList<RouteAvoidZone> AvoidZones { get; init; } = [];

    /// <summary>Maximum number of local repair passes, in <c>[1, <see cref="MaxAllowedIterations"/>]</c>. Default 2.</summary>
    public int MaxIterations { get; init; } = DefaultMaxIterations;

    /// <summary>
    /// The boxes whose charts the host has read, as
    /// <see cref="RoutePlanRequest.ReadArea"/>: at least those along the route,
    /// which the repair checks first. <c>null</c>, the default, when every chart
    /// the host has is in the sources.
    /// </summary>
    public IReadOnlyList<BoundingBox>? ReadArea { get; init; }
}

/// <summary>One leg of a <see cref="RouteRepairResult"/>, corresponding to an original segment between consecutive input waypoints.</summary>
/// <param name="Index">The zero-based leg index in the original route.</param>
/// <param name="Points">The leg's waypoints in order (exact original endpoints when unchanged, or the repaired sub-polyline).</param>
/// <param name="DistanceMeters">The leg's length along rhumb lines, in metres.</param>
/// <param name="Changed">Whether this leg was modified by repair.</param>
/// <param name="InitialFindings">The number of repair targets originally intersecting this leg away from the route's departure and arrival.</param>
/// <param name="RemainingFindings">The number of repair targets still intersecting this leg after repair.</param>
public sealed record RouteRepairLeg(
    int Index,
    IReadOnlyList<GeoPosition> Points,
    double DistanceMeters,
    bool Changed,
    int InitialFindings,
    int RemainingFindings);

/// <summary>The result of <see cref="RoutePlanner.Repair"/>.</summary>
/// <param name="Waypoints">The repaired route's waypoints (the concatenation of <see cref="Legs"/> without duplicate joining points; identical to the input when <see cref="Changed"/> is <c>false</c>).</param>
/// <param name="Legs">One entry per original input leg, showing whether it changed and its before/after finding counts.</param>
/// <param name="DistanceMeters">The repaired route's total length along rhumb lines, in metres.</param>
/// <param name="Changed">Whether any part of the route was modified.</param>
/// <param name="InitialFindingCount">The total number of repair targets away from the route's departure and arrival before repair.</param>
/// <param name="RemainingFindingCount">The total number of repair targets away from the route's departure and arrival after repair.</param>
public sealed record RouteRepairResult(
    IReadOnlyList<GeoPosition> Waypoints,
    IReadOnlyList<RouteRepairLeg> Legs,
    double DistanceMeters,
    bool Changed,
    int InitialFindingCount,
    int RemainingFindingCount)
{
    /// <summary>
    /// The boxes the repair needs beyond <see cref="RouteRepairRequest.ReadArea"/>.
    /// While there are any, it stopped before it had an answer and the rest of
    /// this is the route unrepaired: read them, add them to the request's area
    /// and repair again. Empty when the request gives no area.
    /// </summary>
    public IReadOnlyList<BoundingBox> AreaToRead { get; init; } = [];
}


/// <summary>
/// Suggests a route through a list of stops (#1560): a least-cost way through
/// the navigable cells of a <see cref="NavigabilityGrid"/>, avoiding in-force
/// prohibited areas, areas to be avoided, traffic separation zones and active
/// S-124 navigational warnings (#1964), costing distance and closeness to
/// anything that isn't navigable, then cut to few waypoints by line of sight.
/// </summary>
/// <remarks>
/// <para>
/// Each stop is first moved to navigable water as <see cref="NavigableSnap"/>
/// moves a point, at the berth depth: a stop in a marina stays in it. Each
/// leg is then searched on its own grid over the two stops' box, padded so
/// the way can go round an island, and padded further when it can't.
/// Within <see cref="RoutePlanRequest.BerthRadiusMeters"/> of a stop, water
/// down to the berth depth is passable, clearance isn't required, and blocked
/// regulated areas are downgraded to a high penalty so the stop remains
/// reachable.
/// </para>
/// <para>
/// When <see cref="RouteCheckSources.Areas"/> is present, in-force S-101
/// entry-prohibited areas (<c>restriction</c> 7), areas to be avoided
/// (<c>restriction</c> 14) and traffic separation zones block their cells away
/// from the stops, respecting <see cref="RoutePlanRequest.AreaKindsOff"/>,
/// polygon holes and S-101 finest-cell precedence (<see cref="CellScaleRanking"/>).
/// Active S-124 warning surfaces and curves from
/// <see cref="RouteCheckSources.Warnings"/> are heavily penalised by default
/// (<see cref="RoutePlanAvoidance.Warnings"/>) so routes detour around them
/// wherever a navigable way exists without stranding a stop inside a broad
/// advisory; other area kinds can be softly avoided through
/// <see cref="RoutePlanRequest.Avoid"/>. Caller-supplied polygons and circles
/// in <see cref="RoutePlanRequest.AvoidZones"/> apply either as hard blocks
/// (downgraded to a high penalty inside the berth radius) or as high soft
/// penalties (#1971). When no navigable way joins two stops,
/// <see cref="RoutePlanFailure.Blockage"/> reports the structured bottleneck
/// (kind, location, closest reachable positions, and shoal controlling depth
/// or uncharted gap extent).
/// </para>
/// <para>
/// The search (A*, eight neighbours, no cutting a blocked corner) costs each
/// step its length, more within <see cref="RoutePlanRequest.ComfortMeters"/>
/// of the nearest cell that isn't navigable, more inside penalised areas or
/// warnings, and less in a preferred area. In
/// <see cref="RoutePlanRequest.DirectedLanes"/>, steps opposing the lane's flow
/// are forbidden (outside the berth radius), near-perpendicular crossings are
/// allowed (COLREGs Rule 10(c)), and aligned steps receive a mild preference
/// discount. The waypoints keep only the turns a straight line can't skip: a
/// shortcut must stay in passable cells, respect directed lane flow, keep at
/// least the room of the way it replaces, and not enter higher-penalty cells.
/// </para>
/// <para>
/// When <see cref="RoutePlanRequest.RepairFindings"/> is <c>true</c> (the
/// default) and <see cref="RouteCheckSources.Charts"/> or
/// <see cref="RouteCheckSources.Areas"/> is present, each simplified leg is
/// checked with <see cref="ChartCheck"/> and <see cref="AreaCheck"/>; any
/// <see cref="RouteFindingGroup.MustReview"/> finding farther than
/// <see cref="RoutePlanRequest.BerthRadiusMeters"/> from the stops triggers a
/// local re-route on a 5 m patch grid with an exclusion buffer around the
/// finding (at most two passes per leg, keeping only strict improvements)
/// (#1967).
/// </para>
/// <para>
/// When <see cref="RoutePlanRequest.Alternatives"/> is greater than 1 (#1969),
/// additional topologically distinct passages are searched on the same built
/// grids by inflating step costs in a corridor band along each previously
/// accepted candidate's interior (away from stop approaches). A candidate is
/// kept only when its interior has less than 60% spatial overlap with every
/// prior candidate and its distance stays within the detour cap. For multi-stop
/// itineraries, per-leg alternatives are combined into distinct full-itinerary
/// plans ordered by total distance.
/// </para>
/// <para>
/// For multi-stop itineraries, independent legs (and the fine stop approaches
/// needed by coarse legs) are planned in parallel across cores using the
/// thread-safe tile cache and single-flight approach deduplication, preserving
/// deterministic leg order and earliest-leg failure reporting (#1981).
/// </para>
/// <para>
/// Run the full plan through <see cref="RouteChecker"/> for UKC, warnings,
/// weather and timing checks. Not for navigation.
/// </para>
/// </remarks>
public static class RoutePlanner
{
    /// <summary>The default cell size: 20 m.</summary>
    public const double DefaultCellMeters = 20;

    /// <summary>The default most cells per leg's grid: 3,000,000.</summary>
    public const int DefaultMaxCellsPerLeg = 3_000_000;

    // How much more a step right beside an obstacle costs than one in open water.
    private const double ClosePenalty = 3;

    // Dot-product thresholds between a step and a directed lane's orientation:
    // at or below LaneOpposingDot (~110.5° off) goes against traffic and is forbidden;
    // at or above LaneAlignedDot (within ±60°) follows the lane with a mild discount;
    // in between is a near-perpendicular crossing (COLREGs Rule 10(c)).
    private const double LaneOpposingDot = -0.35;
    private const double LaneAlignedDot = 0.5;
    private const double LaneAlignedCostFactor = 0.85;
    private const double LaneCrossingCostFactor = 1.15;

    // Cost multipliers for soft-avoided areas, caller soft avoid zones,
    // forecast weather and tropical cyclone zones, active S-124 warnings (with a
    // soft margin wider than the 50 m default route-check corridor), and
    // hard-blocked areas/zones/cyclones downgraded inside a stop's berth radius.
    private const float SoftAvoidPenalty = 10f;
    private const float WeatherPenalty = 15f;
    private const float CycloneConePenalty = 15f;
    private const float SoftAvoidZonePenalty = 20f;
    private const float CycloneSoftRadiusPenalty = 35f;
    private const float WarningBufferPenalty = 4f;
    private const double WarningBufferMeters = 60;
    private const float WarningPenalty = 50f;
    private const float BerthBlockedPenalty = 100f;

    // How many shortcuts in a row may fail before the simplifier stops looking further along.
    private const int LookAhead = 256;

    // Step-cost multiplier applied inside a previously accepted candidate's interior corridor.
    private const double CorridorPenalty = 8;

    // Minimum half-width of the penalized corridor band around a prior candidate, in metres.
    private const double MinCorridorHalfWidthMeters = 250;

    // Maximum allowed interior spatial overlap with any prior candidate.
    private const double MaxAlternativeOverlap = 0.6;

    // Minimum distance tolerance for counting two interior route samples as overlapping, in metres.
    private const double MinOverlapToleranceMeters = 150;

    // Maximum alternative leg length relative to the primary leg.
    private const double MaxDetourRatio = 1.85;

    // Additive detour allowance for very short legs, in metres.
    private const double ShortLegDetourAllowanceMeters = 2_000;

    /// <summary>Plans a route (and optional topologically distinct alternatives) through the stops.</summary>
    /// <param name="sources">The route-check sources: water mask, charted depth, charts, regulated areas and warnings.</param>
    /// <param name="request">The stops, depths, timing and preferences.</param>
    /// <param name="cancellationToken">Cancels the planning.</param>
    /// <returns>The primary plan (and any distinct alternatives), or why there's none.</returns>
    /// <exception cref="ArgumentException">Fewer than two stops, or a value out of range.</exception>
    public static RoutePlanResult Plan(RouteCheckSources sources, RoutePlanRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(request);
        Validate(request);
        try
        {
            RequireRead(request, FirstArea(request));
            return PlanReadArea(sources, request, cancellationToken);
        }
        catch (AreaNotReadException missing)
        {
            return new RoutePlanResult(null, null) { AreaToRead = missing.Area };
        }
    }

    private static RoutePlanResult PlanReadArea(RouteCheckSources sources, RoutePlanRequest request, CancellationToken cancellationToken)
    {
        var berthDepth = Math.Min(request.BerthDepthMeters ?? request.MinimumDepthMeters, request.MinimumDepthMeters);
        var hazardDepth = request.HazardDepthMeters ?? request.MinimumDepthMeters;
        var at = request.At ?? DateTimeOffset.UtcNow;

        var stops = new List<RoutePlanStop>(request.Stops.Count);
        for (var i = 0; i < request.Stops.Count; i++)
        {
            var requested = request.Stops[i];
            var snap = NavigableSnap.Snap(
                sources,
                requested,
                new NavigableSnapRequest(berthDepth, 0, request.SnapRadiusMeters, hazardDepth, SafetyHeightMeters: request.SafetyHeightMeters, WaterLevel: request.WaterLevel),
                cancellationToken);
            if (snap.Position is not { } used)
            {
                return Fail(new RoutePlanFailure(
                    "stop_not_navigable",
                    i,
                    null,
                    FormattableString.Invariant($"Stop {i} ({requested.Latitude:0.#####}, {requested.Longitude:0.#####}) is {snap.Reason}, and nothing within {request.SnapRadiusMeters:0} m is charted water at least {berthDepth:0.##} m deep. Move it, or widen the snap radius.")));
            }

            stops.Add(new RoutePlanStop(
                i,
                requested,
                used,
                snap.Status == NavigableSnapStatus.Moved,
                snap.Reason,
                snap.DistanceMeters,
                snap.BearingDegrees,
                snap.DepthMeters));
        }

        var stopPositions = stops.Select(s => s.Position).ToArray();
        var fineCell = Math.Min(request.CellMeters ?? ApproachCellMeters, ApproachCellMeters);
        var approachHalf = request.BerthRadiusMeters + ApproachMarginMeters;
        var hasDirectedLanes = request.DirectedLanes is { Count: > 0 };
        var legCount = stops.Count - 1;

        List<List<RoutePlanLeg>> legOptions;
        if (legCount == 1)
        {
            var singleApproaches = new Dictionary<(GeoPosition Stop, bool Reverse), Approach?>();
            Approach? GetSingleApproach(GeoPosition stop, bool reverse)
            {
                var key = (stop, reverse && hasDirectedLanes);
                if (!singleApproaches.TryGetValue(key, out var built))
                {
                    built = BuildApproach(sources, request, stop, stopPositions, berthDepth, hazardDepth, fineCell, approachHalf, key.Item2, at, cancellationToken);
                    singleApproaches[key] = built;
                }

                return built;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var (candidates, blockage) = PlanLegAlternatives(sources, request, stops[0], stops[1], berthDepth, hazardDepth, fineCell, approachHalf, GetSingleApproach, at, cancellationToken);
            if (candidates.Count == 0)
            {
                return Fail(new RoutePlanFailure(
                    "no_navigable_way",
                    null,
                    0,
                    FormatNoWayMessage(request, 0, blockage),
                    blockage));
            }

            legOptions = [candidates];
        }
        else
        {
            var approaches = new ConcurrentDictionary<(GeoPosition Stop, bool Reverse), Lazy<Approach?>>();
            var approachState = (
                Sources: sources,
                Request: request,
                StopPositions: stopPositions,
                BerthDepth: berthDepth,
                HazardDepth: hazardDepth,
                FineCell: fineCell,
                ApproachHalf: approachHalf,
                At: at,
                CancellationToken: cancellationToken);

            Approach? GetApproach(GeoPosition stop, bool reverse)
            {
                var key = (stop, reverse && hasDirectedLanes);
                var lazy = approaches.GetOrAdd(
                    key,
                    static (k, state) => new Lazy<Approach?>(
                        () => BuildApproach(
                            state.Sources,
                            state.Request,
                            k.Stop,
                            state.StopPositions,
                            state.BerthDepth,
                            state.HazardDepth,
                            state.FineCell,
                            state.ApproachHalf,
                            k.Reverse,
                            state.At,
                            state.CancellationToken),
                        LazyThreadSafetyMode.ExecutionAndPublication),
                    approachState);
                return lazy.Value;
            }

            // Prebuild unique fine approaches needed by coarse legs in parallel so
            // multi-stop itineraries don't serialize on shared intermediate stops,
            // without building unused approaches for short single-grid legs.
            var approachKeys = new List<(GeoPosition Stop, bool Reverse)>();
            var approachKeySet = new HashSet<(GeoPosition Stop, bool Reverse)>();
            for (var i = 0; i < legCount; i++)
            {
                var a = stops[i].Position;
                var b = stops[i + 1].Position;
                var single = new NavigabilityGridRequest(Pad(a, b, approachHalf), fineCell, request.MinimumDepthMeters, hazardDepth, SafetyHeightMeters: request.SafetyHeightMeters, WaterLevel: request.WaterLevel);
                if (single.CellCount() > SingleGridCells)
                {
                    if (approachKeySet.Add((a, false)))
                    {
                        approachKeys.Add((a, false));
                    }

                    if (approachKeySet.Add((b, hasDirectedLanes)))
                    {
                        approachKeys.Add((b, hasDirectedLanes));
                    }
                }
            }

            var maxParallelism = Math.Max(1, Environment.ProcessorCount);
            if (approachKeys.Count > 1)
            {
                Parallel.ForEach(
                    approachKeys,
                    new ParallelOptions
                    {
                        MaxDegreeOfParallelism = Math.Min(approachKeys.Count, maxParallelism),
                        CancellationToken = cancellationToken,
                    },
                    key =>
                    {
                        try
                        {
                            _ = GetApproach(key.Stop, key.Reverse);
                        }
                        catch (AreaNotReadException)
                        {
                            // The leg that needs it asks for it.
                        }
                    });
            }

            // Plan legs in parallel. When leg i fails, cancel all later legs (> i)
            // while letting earlier legs (< i) finish so the reported Failure.LegIndex
            // is deterministically the earliest failing leg.
            var legResults = new (List<RoutePlanLeg> Legs, RoutePlanBlockage? Blockage)[legCount];
            var legCts = new CancellationTokenSource[legCount];
            var minFailedLeg = int.MaxValue;
            var unreadLegs = new ConcurrentDictionary<int, IReadOnlyList<BoundingBox>>();
            try
            {
                for (var i = 0; i < legCount; i++)
                {
                    legCts[i] = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                }

                void RecordFailure(int failedIndex)
                {
                    while (true)
                    {
                        var current = Volatile.Read(ref minFailedLeg);
                        if (failedIndex >= current)
                        {
                            return;
                        }

                        if (Interlocked.CompareExchange(ref minFailedLeg, failedIndex, current) == current)
                        {
                            var upper = Math.Min(current, legCount);
                            for (var j = failedIndex + 1; j < upper; j++)
                            {
                                legCts[j].Cancel();
                            }

                            return;
                        }
                    }
                }

                Parallel.For(
                    0,
                    legCount,
                    new ParallelOptions
                    {
                        MaxDegreeOfParallelism = Math.Min(legCount, maxParallelism),
                        CancellationToken = cancellationToken,
                    },
                    i =>
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var legToken = legCts[i].Token;
                        if (i >= Volatile.Read(ref minFailedLeg) || legToken.IsCancellationRequested)
                        {
                            return;
                        }

                        try
                        {
                            var result = PlanLegAlternatives(sources, request, stops[i], stops[i + 1], berthDepth, hazardDepth, fineCell, approachHalf, GetApproach, at, legToken);
                            legResults[i] = result;
                            if (result.Legs.Count == 0)
                            {
                                RecordFailure(i);
                            }
                        }
                        catch (AreaNotReadException missing)
                        {
                            unreadLegs[i] = missing.Area;
                        }
                        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                        {
                            // Cancelled because an earlier leg failed; this leg's outcome is superseded.
                        }
                    });
            }
            finally
            {
                foreach (var cts in legCts)
                {
                    cts?.Dispose();
                }
            }

            cancellationToken.ThrowIfCancellationRequested();

            // Every leg's at once, so that one more read serves them all. A leg
            // that failed settles it, unless one before it has yet to be planned.
            var toRead = unreadLegs.Where(l => l.Key < minFailedLeg).OrderBy(l => l.Key).SelectMany(l => l.Value).ToList();
            if (toRead.Count > 0)
            {
                throw new AreaNotReadException(toRead);
            }

            if (minFailedLeg < legCount)
            {
                return Fail(new RoutePlanFailure(
                    "no_navigable_way",
                    null,
                    minFailedLeg,
                    FormatNoWayMessage(request, minFailedLeg, legResults[minFailedLeg].Blockage),
                    legResults[minFailedLeg].Blockage));
            }

            legOptions = new List<List<RoutePlanLeg>>(legCount);
            for (var i = 0; i < legCount; i++)
            {
                legOptions.Add(legResults[i].Legs);
            }
        }

        var (primary, alternatives) = ComposeItineraries(stops, legOptions, request.Alternatives);
        return new RoutePlanResult(primary, null) { Alternatives = alternatives };

        static RoutePlanResult Fail(RoutePlanFailure failure) => new(null, failure);
    }

    /// <summary>
    /// Surgically repairs an existing route (#1984): checks the route away from
    /// its departure (<c>Waypoints[0]</c>) and arrival (<c>Waypoints[^1]</c>)
    /// against <see cref="ChartCheck"/>, <see cref="AreaCheck"/>, active S-124
    /// <see cref="WarningCheck"/> findings (when <see cref="RoutePlanAvoidance.Warnings"/>
    /// is enabled), and caller <see cref="RouteRepairRequest.AvoidZones"/>, and
    /// locally detours only affected stretches on a fine patch grid while
    /// preserving unaffected legs and waypoints untouched.
    /// </summary>
    /// <param name="sources">The route-check sources: water mask, charted depth, charts, regulated areas and warnings.</param>
    /// <param name="request">The existing route's waypoints, depths, avoid zones, timing and preferences.</param>
    /// <param name="cancellationToken">Cancels the repair.</param>
    /// <returns>The repaired route (or the exact original route when clean or when no improvement is found).</returns>
    /// <exception cref="ArgumentException">Fewer than two waypoints, an invalid coordinate, or a value out of range.</exception>
    public static RouteRepairResult Repair(RouteCheckSources sources, RouteRepairRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(request);
        Validate(request);
        try
        {
            return RepairReadArea(sources, request, cancellationToken);
        }
        catch (AreaNotReadException missing)
        {
            var waypoints = request.Waypoints.ToArray();
            return BuildUnchangedRepairResult(waypoints, CumulativeDistances(waypoints), new int[waypoints.Length - 1], 0) with { AreaToRead = missing.Area };
        }
    }

    private static RouteRepairResult RepairReadArea(RouteCheckSources sources, RouteRepairRequest request, CancellationToken cancellationToken)
    {
        var origWaypoints = request.Waypoints.ToArray();
        var origLegCount = origWaypoints.Length - 1;
        var origCumDist = CumulativeDistances(origWaypoints);

        var berthDepth = Math.Min(request.BerthDepthMeters ?? request.MinimumDepthMeters, request.MinimumDepthMeters);
        var hazardDepth = request.HazardDepthMeters ?? request.MinimumDepthMeters;
        var at = request.At ?? DateTimeOffset.UtcNow;
        var planRequest = ToPlanRequest(request, at);
        var corridorHalfWidth = RouteCheckOptions.Default.DefaultLimit.TotalMetres;
        var trackClearance = new RouteCheckSettings { At = at }.TrackClearanceMeters;

        var initialTargets = EvaluateRepairTargets(
            sources,
            planRequest,
            origWaypoints,
            origCumDist,
            hazardDepth,
            at,
            corridorHalfWidth,
            trackClearance,
            cancellationToken);
        var initialLegFindings = CountTargetsPerLeg(initialTargets, origCumDist);

        if (initialTargets.Count == 0)
        {
            return BuildUnchangedRepairResult(origWaypoints, origCumDist, initialLegFindings, 0);
        }

        IReadOnlyList<GeoPosition> bestPoints = origWaypoints;
        var bestTargets = initialTargets;
        var boundaryIndices = new int[origWaypoints.Length];
        for (var k = 0; k < boundaryIndices.Length; k++)
        {
            boundaryIndices[k] = k;
        }

        var hardExclusions = new List<RepairExclusion>();
        var softExclusions = new List<RepairExclusion>();
        AddTargetExclusions(hardExclusions, softExclusions, bestTargets);

        GeoPosition[] ends = [origWaypoints[0], origWaypoints[^1]];
        var patchCellMeters = request.CellMeters ?? ApproachCellMeters;

        for (var iteration = 0; iteration < request.MaxIterations && bestTargets.Count > 0; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var cumDist = CumulativeDistances(bestPoints);
            var totalLength = cumDist[^1];
            var intactBoundaryDists = CollectIntactBoundaryDists(boundaryIndices, cumDist);
            var windows = BuildSurgicalRepairWindows(bestTargets, cumDist, totalLength, intactBoundaryDists);
            if (windows.Count == 0)
            {
                break;
            }

            var iterExtraRadius = iteration * 10.0;
            var basePatchPad = Math.Max(RepairPatchPadMeters + (iteration * 500.0), request.ClearanceMeters + 250.0);
            var activeExclusions = iteration == 0 || softExclusions.Count == 0
                ? hardExclusions
                : [.. hardExclusions, .. softExclusions];

            var patches = new List<RepairPatch>(windows.Count);
            for (var m = 0; m < windows.Count; m++)
            {
                var window = windows[m];
                var minBound = patches.Count > 0 ? patches[^1].EndDist : 0.0;
                var maxBound = m + 1 < windows.Count ? windows[m + 1].StartDist : totalLength;
                var windowSpan = window.EndDist - window.StartDist;
                var effectivePad = Math.Max(basePatchPad, Math.Min(windowSpan * 0.75, 4_000.0));
                var patch = TryRepairWindow(
                    sources,
                    planRequest,
                    ends,
                    bestPoints,
                    cumDist,
                    window,
                    minBound,
                    maxBound,
                    activeExclusions,
                    iterExtraRadius,
                    effectivePad,
                    berthDepth,
                    hazardDepth,
                    at,
                    cancellationToken,
                    patchCellMeters);
                if (patch is { } built)
                {
                    patches.Add(built);
                }
            }

            if (patches.Count == 0)
            {
                break;
            }

            var (candidatePoints, candidateBoundaries) = SplicePatchesWithBoundaries(bestPoints, cumDist, patches, boundaryIndices);
            var candidateCumDist = CumulativeDistances(candidatePoints);
            var candidateTargets = EvaluateRepairTargets(
                sources,
                planRequest,
                candidatePoints,
                candidateCumDist,
                hazardDepth,
                at,
                corridorHalfWidth,
                trackClearance,
                cancellationToken);
            AddTargetExclusions(hardExclusions, softExclusions, candidateTargets);

            if (candidateTargets.Count < bestTargets.Count)
            {
                bestPoints = candidatePoints;
                bestTargets = candidateTargets;
                boundaryIndices = candidateBoundaries;
            }
        }

        if (ReferenceEquals(bestPoints, origWaypoints))
        {
            return BuildUnchangedRepairResult(origWaypoints, origCumDist, initialLegFindings, initialTargets.Count);
        }

        var (finalPoints, finalBounds) = ResolveFinalLegBoundaries(origWaypoints, bestPoints, boundaryIndices);
        var finalCumDist = CumulativeDistances(finalPoints);
        var finalLegCumDist = new double[origWaypoints.Length];
        for (var k = 0; k < origWaypoints.Length; k++)
        {
            finalLegCumDist[k] = finalCumDist[finalBounds[k]];
        }

        var remainingLegFindings = CountTargetsPerLeg(bestTargets, finalLegCumDist);
        var legs = new RouteRepairLeg[origLegCount];
        var anyChanged = false;
        for (var k = 0; k < origLegCount; k++)
        {
            var startIdx = finalBounds[k];
            var endIdx = finalBounds[k + 1];
            var count = endIdx - startIdx + 1;
            var legPoints = new GeoPosition[count];
            for (var j = 0; j < count; j++)
            {
                legPoints[j] = finalPoints[startIdx + j];
            }

            var legChanged = count != 2 || !legPoints[0].Equals(origWaypoints[k]) || !legPoints[1].Equals(origWaypoints[k + 1]);
            anyChanged |= legChanged;
            legs[k] = new RouteRepairLeg(
                k,
                legPoints,
                Math.Round(finalLegCumDist[k + 1] - finalLegCumDist[k], 1),
                legChanged,
                initialLegFindings[k],
                remainingLegFindings[k]);
        }

        return new RouteRepairResult(
            finalPoints,
            legs,
            Math.Round(legs.Sum(l => l.DistanceMeters), 1),
            anyChanged,
            initialTargets.Count,
            bestTargets.Count);
    }

    private static string FormatNoWayMessage(RoutePlanRequest request, int legIndex, RoutePlanBlockage? blockage)
    {
        var prefix = FormattableString.Invariant($"No way through water at least {request.MinimumDepthMeters:0.##} m deep{(request.ClearanceMeters > 0 ? FormattableString.Invariant($" with {request.ClearanceMeters:0} m of room") : string.Empty)}{(request.SafetyHeightMeters is { } height ? FormattableString.Invariant($" and more than {height:0.##} m of vertical clearance") : string.Empty)} joins stop {legIndex} and stop {legIndex + 1} on the loaded charts.");

        if (blockage is null)
        {
            return prefix + " Check the charts cover the way between them, add a via point, or lower the depth or clearance.";
        }

        var loc = FormattableString.Invariant($"({blockage.Location.Latitude:0.#####}, {blockage.Location.Longitude:0.#####})");
        var detail = blockage.Kind switch
        {
            "shoal_bar" when blockage.ControllingDepthMeters is { } depth =>
                FormattableString.Invariant($" Blocked by a shoal bar near {loc} with a controlling charted depth of {depth:0.##} m. Wait for tide, lower the depth, or add a via point."),
            "shoal_bar" =>
                $" Blocked by a shoal bar near {loc}. Wait for tide, lower the depth, or add a via point.",
            "land_barrier" =>
                $" Blocked by land near {loc}. Check the stops lie in connected waters or add a via point.",
            "uncharted_gap" when blockage.GapExtent is { } gap =>
                FormattableString.Invariant($" Blocked by an uncharted gap near {loc} ({gap.SouthLatitude:0.####}..{gap.NorthLatitude:0.####}°, {gap.WestLongitude:0.####}..{gap.EastLongitude:0.####}°). Load charts covering the gap."),
            "uncharted_gap" =>
                $" Blocked by an uncharted gap near {loc}. Load charts covering the gap.",
            "hazard_or_structure" =>
                $" Blocked by a charted hazard or structure near {loc}. Inspect the chart there or add a via point.",
            "bridge_clearance" =>
                FormattableString.Invariant($" Blocked by a low bridge or overhead clearance near {loc}{(request.SafetyHeightMeters is { } sh ? FormattableString.Invariant($" below the {sh:0.##} m safety height") : string.Empty)}. Check the bridge clearance or choose another route."),
            "prohibited_area" =>
                $" Blocked by a prohibited or traffic-separation area near {loc}. Turn off the area kind in areaKindsOff if appropriate, or choose another route.",
            "avoid_zone" =>
                $" Blocked by a caller avoid zone near {loc}. Relax the avoid zone or switch it to soft mode.",
            "weather_or_cyclone" =>
                $" Blocked by a tropical cyclone wind radius near {loc}. Delay departure, adjust cyclone settings, or choose another route.",
            "clearance_too_wide" =>
                FormattableString.Invariant($" Blocked by a narrow channel near {loc} with less than {request.ClearanceMeters:0.##} m of clearance. Lower clearanceMeters to pass through."),
            _ =>
                $" Blocked near {loc} by multiple obstacles. Inspect the chart there, adjust depth, clearance or avoid zones, or add a via point.",
        };
        return prefix + detail;
    }

    private static void Validate(RoutePlanRequest request)
    {
        if (request.Stops is null || request.Stops.Count < 2)
        {
            throw new ArgumentException("A route needs at least two stops.", nameof(request));
        }

        ValidateCommonParameters(
            request.MinimumDepthMeters,
            request.ClearanceMeters,
            request.ComfortMeters,
            request.BerthRadiusMeters,
            request.SafetyHeightMeters,
            request.CellMeters,
            request.PreferredCostFactor,
            request.DirectedLanes,
            request.AvoidZones,
            nameof(request));

        if (!(request.SnapRadiusMeters > 0) || request.SnapRadiusMeters > NavigableSnap.MaxSearchRadiusMeters)
        {
            throw new ArgumentException($"The snap radius must be more than 0 and at most {NavigableSnap.MaxSearchRadiusMeters} m.", nameof(request));
        }

        if (request.Alternatives < 1 || request.Alternatives > RoutePlanRequest.MaxAlternatives)
        {
            throw new ArgumentException($"The number of alternatives must be between 1 and {RoutePlanRequest.MaxAlternatives}.", nameof(request));
        }

        if (request.Weather is { } weather)
        {
            if (weather.MaxWindKnots is { } maxWind && (!(maxWind > 0) || !double.IsFinite(maxWind)))
            {
                throw new ArgumentException("The maximum wind speed must be a positive number of knots.", nameof(request));
            }

            if (weather.MaxWaveHeightMeters is { } maxWave && (!(maxWave > 0) || !double.IsFinite(maxWave)))
            {
                throw new ArgumentException("The maximum wave height must be a positive number of metres.", nameof(request));
            }
        }
    }

    private static void Validate(RouteRepairRequest request)
    {
        if (request.Waypoints is null || request.Waypoints.Count < 2)
        {
            throw new ArgumentException("A route needs at least two waypoints.", nameof(request));
        }

        foreach (var waypoint in request.Waypoints)
        {
            if (!IsValidPosition(waypoint))
            {
                throw new ArgumentException("Each route waypoint must be a valid WGS-84 position.", nameof(request));
            }
        }

        if (request.BerthDepthMeters is { } berthDepth && !double.IsFinite(berthDepth))
        {
            throw new ArgumentException("The berth depth must be a number.", nameof(request));
        }

        if (request.HazardDepthMeters is { } hazardDepth && !double.IsFinite(hazardDepth))
        {
            throw new ArgumentException("The hazard depth must be a number.", nameof(request));
        }

        ValidateCommonParameters(
            request.MinimumDepthMeters,
            request.ClearanceMeters,
            request.ComfortMeters,
            request.BerthRadiusMeters,
            request.SafetyHeightMeters,
            request.CellMeters,
            request.PreferredCostFactor,
            request.DirectedLanes,
            request.AvoidZones,
            nameof(request));

        if (request.MaxIterations < 1 || request.MaxIterations > RouteRepairRequest.MaxAllowedIterations)
        {
            throw new ArgumentException($"MaxIterations must be between 1 and {RouteRepairRequest.MaxAllowedIterations}.", nameof(request));
        }
    }

    private static void ValidateCommonParameters(
        double minimumDepthMeters,
        double clearanceMeters,
        double comfortMeters,
        double berthRadiusMeters,
        double? safetyHeightMeters,
        double? cellMeters,
        double preferredCostFactor,
        IReadOnlyList<RouteDirectedLane>? directedLanes,
        IReadOnlyList<RouteAvoidZone>? avoidZones,
        string paramName)
    {
        if (!double.IsFinite(minimumDepthMeters))
        {
            throw new ArgumentException("The minimum depth must be a number.", paramName);
        }

        if (!(clearanceMeters >= 0) || !double.IsFinite(clearanceMeters)
            || !(comfortMeters >= 0) || !double.IsFinite(comfortMeters)
            || !(berthRadiusMeters >= 0) || !double.IsFinite(berthRadiusMeters))
        {
            throw new ArgumentException("The clearance, comfort and berth radius must be zero or more.", paramName);
        }

        if (safetyHeightMeters is { } safetyHeight && (!(safetyHeight > 0) || !double.IsFinite(safetyHeight)))
        {
            throw new ArgumentException("The safety height must be a positive number of metres.", paramName);
        }

        if (cellMeters is { } cell && (!(cell >= 1) || !double.IsFinite(cell)))
        {
            throw new ArgumentException("The cell size must be at least 1 m.", paramName);
        }

        if (!(preferredCostFactor > 0) || preferredCostFactor > 1)
        {
            throw new ArgumentException("The preferred cost factor must be in (0, 1].", paramName);
        }

        if (directedLanes is { } lanes)
        {
            foreach (var lane in lanes)
            {
                if (lane is null || lane.Surface is null)
                {
                    throw new ArgumentException("Each directed lane must have a surface.", paramName);
                }

                if (!double.IsFinite(lane.OrientationDegrees))
                {
                    throw new ArgumentException("Each directed lane's orientation must be a finite number.", paramName);
                }
            }
        }

        if (avoidZones is { } zones)
        {
            foreach (var zone in zones)
            {
                if (zone is null)
                {
                    throw new ArgumentException("Each avoid zone must be non-null.", paramName);
                }

                if (zone.Mode is not (RouteAvoidZoneMode.Hard or RouteAvoidZoneMode.Soft))
                {
                    throw new ArgumentException("Each avoid zone mode must be Hard or Soft.", paramName);
                }

                var hasSurface = zone.Surface is not null;
                var hasCircle = zone.Center is not null || zone.RadiusMeters is not null;
                if (hasSurface == hasCircle)
                {
                    throw new ArgumentException("Each avoid zone must provide either a surface or a center and radius, not both.", paramName);
                }

                if (hasSurface)
                {
                    var ring = zone.Surface!.ExteriorRing;
                    var uniqueCount = ring is not null && ring.Count > 1 && ring[0].Equals(ring[^1]) ? ring.Count - 1 : ring?.Count ?? 0;
                    if (ring is null || uniqueCount < 3)
                    {
                        throw new ArgumentException("Each polygon avoid zone must have an exterior ring with at least 3 positions.", paramName);
                    }

                    foreach (var p in ring)
                    {
                        if (!IsValidPosition(p))
                        {
                            throw new ArgumentException("Each avoid zone polygon vertex must be a valid WGS-84 position.", paramName);
                        }
                    }

                    foreach (var hole in zone.Surface.InteriorRings)
                    {
                        foreach (var p in hole)
                        {
                            if (!IsValidPosition(p))
                            {
                                throw new ArgumentException("Each avoid zone hole vertex must be a valid WGS-84 position.", paramName);
                            }
                        }
                    }
                }
                else
                {
                    if (zone.Center is not { } center || !IsValidPosition(center))
                    {
                        throw new ArgumentException("Each circular avoid zone must have a valid WGS-84 center.", paramName);
                    }

                    if (zone.RadiusMeters is not { } radius || !double.IsFinite(radius) || !(radius > 0))
                    {
                        throw new ArgumentException("Each circular avoid zone must have a positive finite radius in metres.", paramName);
                    }
                }
            }
        }
    }

    private static bool IsValidPosition(GeoPosition p) =>
        double.IsFinite(p.Latitude) && double.IsFinite(p.Longitude)
        && p.Latitude >= -90 && p.Latitude <= 90
        && p.Longitude >= -180 && p.Longitude <= 180;

    // Composes the primary itinerary (optimal leg on every segment) plus up to
    // maxPlans - 1 distinct full-itinerary alternatives ordered by total distance.
    // For multi-stop itineraries, considers single-leg substitutions and pairwise
    // combinations of the top legs with alternatives so the shortest total detours win.
    private static (RoutePlan Primary, IReadOnlyList<RoutePlan> Alternatives) ComposeItineraries(
        IReadOnlyList<RoutePlanStop> stops,
        List<List<RoutePlanLeg>> legOptions,
        int maxPlans)
    {
        var legCount = legOptions.Count;
        var primaryLegs = new RoutePlanLeg[legCount];
        for (var i = 0; i < legCount; i++)
        {
            primaryLegs[i] = legOptions[i][0];
        }

        var primary = BuildPlan(stops, primaryLegs);
        if (maxPlans <= 1)
        {
            return (primary, []);
        }

        var candidates = new List<(int[] Indices, double DistanceMeters)>();
        var bestLegDeltas = new List<(int LegIndex, double DeltaMeters)>();

        for (var i = 0; i < legCount; i++)
        {
            var options = legOptions[i];
            if (options.Count <= 1)
            {
                continue;
            }

            var bestDelta = double.PositiveInfinity;
            for (var alt = 1; alt < options.Count; alt++)
            {
                var indices = new int[legCount];
                indices[i] = alt;
                var delta = options[alt].DistanceMeters - options[0].DistanceMeters;
                if (delta < bestDelta)
                {
                    bestDelta = delta;
                }

                candidates.Add((indices, primary.DistanceMeters + delta));
            }

            bestLegDeltas.Add((i, bestDelta));
        }

        if (candidates.Count == 0)
        {
            return (primary, []);
        }

        if (maxPlans > 2 && bestLegDeltas.Count >= 2)
        {
            bestLegDeltas.Sort((x, y) => x.DeltaMeters.CompareTo(y.DeltaMeters));
            var topCount = Math.Min(bestLegDeltas.Count, maxPlans);
            for (var a = 0; a < topCount; a++)
            {
                for (var b = a + 1; b < topCount; b++)
                {
                    var legA = bestLegDeltas[a].LegIndex;
                    var legB = bestLegDeltas[b].LegIndex;
                    var indices = new int[legCount];
                    indices[legA] = 1;
                    indices[legB] = 1;
                    var distance = primary.DistanceMeters
                        + (legOptions[legA][1].DistanceMeters - legOptions[legA][0].DistanceMeters)
                        + (legOptions[legB][1].DistanceMeters - legOptions[legB][0].DistanceMeters);
                    candidates.Add((indices, distance));
                }
            }
        }

        candidates.Sort((x, y) =>
        {
            var cmp = x.DistanceMeters.CompareTo(y.DistanceMeters);
            if (cmp != 0)
            {
                return cmp;
            }

            for (var k = 0; k < legCount; k++)
            {
                cmp = x.Indices[k].CompareTo(y.Indices[k]);
                if (cmp != 0)
                {
                    return cmp;
                }
            }

            return 0;
        });

        var altCount = Math.Min(maxPlans - 1, candidates.Count);
        var alternatives = new List<RoutePlan>(altCount);
        for (var c = 0; c < altCount; c++)
        {
            var indices = candidates[c].Indices;
            var legs = new RoutePlanLeg[legCount];
            for (var i = 0; i < legCount; i++)
            {
                legs[i] = legOptions[i][indices[i]];
            }

            alternatives.Add(BuildPlan(stops, legs));
        }

        return (primary, alternatives);
    }

    private static RoutePlan BuildPlan(IReadOnlyList<RoutePlanStop> stops, IReadOnlyList<RoutePlanLeg> legs)
    {
        var waypoints = new List<GeoPosition>();
        foreach (var leg in legs)
        {
            waypoints.AddRange(waypoints.Count == 0 ? leg.Points : leg.Points.Skip(1));
        }

        return new RoutePlan(stops, legs, waypoints, legs.Sum(l => l.DistanceMeters));
    }

    // The cell size round a stop, where berths and marina entrances are.
    private const double ApproachCellMeters = 5;

    // How far beyond the berth radius the fine grid round a stop reaches.
    private const double ApproachMarginMeters = 700;

    // The most cells a leg searched on one fine grid may have.
    private const int SingleGridCells = 1_500_000;

    // Snaps an adaptive cell size up to the next power-of-two tier from 5 m
    // (5, 10, 20, 40, 80, 160, ...) so consecutive legs of different lengths
    // share the same cached tile lattice.
    internal static double SnapToCanonicalCellMeters(double meters)
    {
        if (!double.IsFinite(meters) || meters <= ApproachCellMeters)
        {
            return ApproachCellMeters;
        }

        var tier = ApproachCellMeters;
        while (tier < meters)
        {
            tier *= 2;
        }

        return tier;
    }

    // Maximum local vector check-and-repair passes per leg (#1967).
    private const int MaxRepairIterations = 2;

    // Minimum distance before and after a finding when anchoring a local repair window.
    private const double RepairAnchorLeadMeters = 300;

    // Maximum distance to snap a local repair anchor to an existing waypoint.
    private const double RepairAnchorSnapMeters = 1_500;

    // Minimum padding around a repair window's bounding box.
    private const double RepairPatchPadMeters = 500;

    // Step and maximum reach when nudging an unpassable repair anchor along the leg.
    private const double RepairAnchorNudgeStepMeters = 25;
    private const double RepairAnchorNudgeMaxMeters = 250;

    private readonly record struct RepairExclusion(IReadOnlyList<GeoPosition> Path, double RadiusMeters);

    private readonly record struct RepairWindow(double StartDist, double EndDist);

    private readonly record struct RepairPatch(
        double StartDist,
        double EndDist,
        List<GeoPosition> Points,
        Field Field,
        List<int> Path);

    private sealed record AcceptedLeg(RoutePlanLeg Leg, List<(double X, double Y)> InteriorSamples);

    private enum CandidateOutcome
    {
        Accepted,
        NotDistinct,
        TooLong,
    }

    // Maximum penalized-search retries per requested alternative when a candidate
    // bows into open water on the same side of an obstacle rather than taking a
    // distinct passage.
    private const int MaxAlternativeRetries = 4;

    // Plans one leg (and up to request.Alternatives - 1 distinct alternatives),
    // followed by an optional vector check-and-repair pass (#1967).
    private static (List<RoutePlanLeg> Legs, RoutePlanBlockage? Blockage) PlanLegAlternatives(
        RouteCheckSources sources,
        RoutePlanRequest request,
        RoutePlanStop from,
        RoutePlanStop to,
        double berthDepth,
        double hazardDepth,
        double fineCell,
        double approach,
        Func<GeoPosition, bool, Approach?> getApproach,
        DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        var (legs, blockage) = PlanLegAlternativesRaw(sources, request, from, to, berthDepth, hazardDepth, fineCell, approach, getApproach, at, cancellationToken);
        if (legs.Count == 0 || !request.RepairFindings || (sources.Charts is null && sources.Areas is null))
        {
            return (legs, blockage);
        }

        for (var i = 0; i < legs.Count; i++)
        {
            legs[i] = RepairLeg(sources, request, from, to, legs[i], berthDepth, hazardDepth, at, cancellationToken);
        }

        return (legs, null);
    }

    // Plans one leg and, when request.Alternatives > 1, up to request.Alternatives - 1
    // topologically distinct alternative passages on the same built fields.
    private static (List<RoutePlanLeg> Legs, RoutePlanBlockage? Blockage) PlanLegAlternativesRaw(
        RouteCheckSources sources,
        RoutePlanRequest request,
        RoutePlanStop from,
        RoutePlanStop to,
        double berthDepth,
        double hazardDepth,
        double fineCell,
        double approach,
        Func<GeoPosition, bool, Approach?> getApproach,
        DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        GeoPosition a = from.Position, b = to.Position;
        GeoPosition[] ends = [a, b];
        var length = PassageGeodesy.GreatCircleDistanceMeters(a, b);
        var wantedCount = request.Alternatives;
        var stopExclusion = Math.Min(approach, length * 0.2);
        var stopExclusion2 = stopExclusion * stopExclusion;
        var midLat = (a.Latitude + b.Latitude) / 2;
        var metersPerDegLon = PassageGeodesy.MetersPerDegreeLatitude * Math.Max(0.01, Math.Cos(midLat * Math.PI / 180));
        var sampleStep = Math.Max(15.0, Math.Min(50.0, Math.Max(length, 1.0) / 200.0));
        var (bx, by) = Project(b);
        var accepted = new List<AcceptedLeg>(wantedCount);

        (double X, double Y) Project(GeoPosition p) => (
            ((((p.Longitude - a.Longitude) + 540) % 360) - 180) * metersPerDegLon,
            (p.Latitude - a.Latitude) * PassageGeodesy.MetersPerDegreeLatitude);

        List<(double X, double Y)> SampleInterior(IReadOnlyList<GeoPosition> points)
        {
            var samples = new List<(double, double)>();
            for (var k = 1; k < points.Count; k++)
            {
                var p0 = points[k - 1];
                var p1 = points[k];
                var segLen = PassageGeodesy.RhumbDistanceMeters(p0, p1);
                var steps = Math.Max(1, (int)Math.Ceiling(segLen / sampleStep));
                for (var s = k == 1 ? 0 : 1; s <= steps; s++)
                {
                    var pos = PassageGeodesy.RhumbInterpolate(p0, p1, (double)s / steps);
                    var (x, y) = Project(pos);
                    if ((x * x) + (y * y) > stopExclusion2
                        && ((x - bx) * (x - bx)) + ((y - by) * (y - by)) > stopExclusion2)
                    {
                        samples.Add((x, y));
                    }
                }
            }

            return samples;
        }

        CandidateOutcome TryAccept(RoutePlanLeg candidate, Field field)
        {
            if (accepted.Count == 0)
            {
                accepted.Add(new AcceptedLeg(candidate, wantedCount > 1 ? SampleInterior(candidate.Points) : []));
                return CandidateOutcome.Accepted;
            }

            var primary = accepted[0].Leg;
            var maxDistance = Math.Max(primary.DistanceMeters * MaxDetourRatio, primary.DistanceMeters + ShortLegDetourAllowanceMeters);
            if (candidate.DistanceMeters > maxDistance)
            {
                return CandidateOutcome.TooLong;
            }

            var samples = SampleInterior(candidate.Points);
            if (samples.Count == 0)
            {
                return CandidateOutcome.NotDistinct;
            }

            var overlapRadius = Math.Min(
                Math.Max(MinOverlapToleranceMeters, 3.0 * candidate.CellMeters),
                Math.Max(3.0 * candidate.CellMeters, length * 0.10));
            var overlapRadius2 = overlapRadius * overlapRadius;

            foreach (var prior in accepted)
            {
                if (OverlapFraction(samples, prior.InteriorSamples, overlapRadius2) >= MaxAlternativeOverlap
                    || OverlapFraction(prior.InteriorSamples, samples, overlapRadius2) >= MaxAlternativeOverlap
                    || !field.SeparatedByObstacle(prior.Leg.Points, candidate.Points))
                {
                    return CandidateOutcome.NotDistinct;
                }
            }

            accepted.Add(new AcceptedLeg(candidate, samples));
            return CandidateOutcome.Accepted;
        }

        void SearchAlternativesOnField(Field field, Func<bool[], (List<int> RawPath, RoutePlanLeg Leg)?> runSearch)
        {
            var acceptedMask = field.CreatePenaltyMask();
            var baseBand = CorridorHalfWidth(field.CellMeters, length);
            foreach (var existing in accepted)
            {
                field.MarkCorridor(acceptedMask, existing.Leg.Points, a, b, stopExclusion, baseBand);
            }

            while (accepted.Count < wantedCount)
            {
                var searchMask = acceptedMask;
                var foundNew = false;
                for (var retry = 0; retry < MaxAlternativeRetries; retry++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (runSearch(searchMask) is not var (rawPath, altLeg))
                    {
                        break;
                    }

                    var outcome = TryAccept(altLeg, field);
                    if (outcome == CandidateOutcome.Accepted)
                    {
                        if (accepted.Count < wantedCount)
                        {
                            field.MarkCorridor(acceptedMask, altLeg.Points, a, b, stopExclusion, baseBand);
                        }

                        foundNew = true;
                        break;
                    }

                    if (outcome == CandidateOutcome.TooLong || retry + 1 >= MaxAlternativeRetries)
                    {
                        break;
                    }

                    // The search bowed into open water on the same side of an obstacle rather
                    // than taking a different passage: widen the penalty over the rejected bow
                    // on a working copy of the mask and retry on the same field.
                    if (ReferenceEquals(searchMask, acceptedMask))
                    {
                        searchMask = (bool[])acceptedMask.Clone();
                    }

                    field.MarkCorridorCells(searchMask, rawPath, a, b, stopExclusion, baseBand * (retry + 2));
                }

                if (!foundNew)
                {
                    break;
                }
            }
        }

        RoutePlanLeg? fallback = null;
        Field? finestFailed = null;
        Field? widestFailed = null;
        var single = new NavigabilityGridRequest(Pad(a, b, approach), fineCell, request.MinimumDepthMeters, hazardDepth, SafetyHeightMeters: request.SafetyHeightMeters, WaterLevel: request.WaterLevel);
        if (single.CellCount() <= SingleGridCells)
        {
            var field = new Field(BuildGrid(sources, request, single, cancellationToken), sources, request, ends, berthDepth, at, cancellationToken);
            if (field.CellOf(a) is { } s && field.CellOf(b) is { } t)
            {
                if (field.Search([(s, 0)], i => i == t ? 0 : double.PositiveInfinity, t, cancellationToken) is { } path)
                {
                    var primaryLeg = Leg(from, to, field.Points(field.Simplify(path), a, b), [(field, path)]);
                    if (field.EntersPenaltyAwayFromBerth(path))
                    {
                        // A short grid may have cut through a warning or avoided area
                        // whose detour lies outside the approach box; keep it as a
                        // fallback and see whether a wider box goes cleanly round.
                        fallback = primaryLeg;
                    }
                    else
                    {
                        TryAccept(primaryLeg, field);
                        if (wantedCount == 1 || !field.HasObstacles)
                        {
                            return ([primaryLeg], null);
                        }

                        SearchAlternativesOnField(field, mask =>
                        {
                            var altPath = field.Search([(s, 0)], i => i == t ? 0 : double.PositiveInfinity, t, cancellationToken, mask);
                            if (altPath is null)
                            {
                                return null;
                            }

                            var altLeg = Leg(from, to, field.Points(field.Simplify(altPath, preserveHomotopy: true), a, b), [(field, altPath)]);
                            return (altPath, altLeg);
                        });

                        if (accepted.Count >= wantedCount || length < approach)
                        {
                            return (OrderLegCandidates(accepted), null);
                        }
                    }
                }
                else
                {
                    finestFailed = field;
                    widestFailed = field;
                    if (length < approach)
                    {
                        return ([], DiagnoseBest(finestFailed, widestFailed, a, b, sources, cancellationToken));
                    }
                }
            }
            else if (length < approach)
            {
                return ([], DiagnoseBest(finestFailed, widestFailed, a, b, sources, cancellationToken));
            }
        }

        if (getApproach(a, false) is not { } fineA || getApproach(b, true) is not { } fineB)
        {
            return accepted.Count > 0
                ? (OrderLegCandidates(accepted), null)
                : fallback is not null
                    ? ([fallback], null)
                    : ([], DiagnoseBest(finestFailed, widestFailed, a, b, sources, cancellationToken));
        }

        // First the usual cells over a box with room to round an island; then,
        // as a narrow channel can close on those, a tighter box on the finest
        // cells the budget allows; then wider boxes.
        var pad = FirstPadMeters(length);
        (double Pad, double? Cell)[] attempts =
        [
            (pad, request.CellMeters ?? DefaultCellMeters),
            (Math.Max(1_000, length * 0.1), request.CellMeters is null ? ApproachCellMeters : null),
            (pad * 2.5, request.CellMeters ?? DefaultCellMeters),
            (pad * 6, request.CellMeters ?? DefaultCellMeters),
        ];
        var tried = new HashSet<(double, double)>();
        var searchingAlternativesOnly = accepted.Count > 0;
        foreach (var (attemptPad, wanted) in attempts)
        {
            if (wanted is not { } wantedCell)
            {
                continue;
            }

            var box = Pad(a, b, attemptPad);
            var gridRequest = new NavigabilityGridRequest(box, 1, request.MinimumDepthMeters, hazardDepth, SafetyHeightMeters: request.SafetyHeightMeters, WaterLevel: request.WaterLevel);
            var needed = Math.Ceiling(gridRequest.CellMetersFor(Math.Min(request.MaxCellsPerLeg, NavigabilityGridRequest.MaxCells)));
            var cell = needed > wantedCell ? SnapToCanonicalCellMeters(needed) : wantedCell;
            if (!tried.Add((attemptPad, cell)))
            {
                continue;
            }

            var coarse = new Field(BuildGrid(sources, request, gridRequest with { CellMeters = cell }, cancellationToken), sources, request, ends, berthDepth, at, cancellationToken);
            if (coarse.CellOf(a) is not null && coarse.CellOf(b) is not null)
            {
                widestFailed = coarse;
                if (finestFailed is null || coarse.CellMeters < finestFailed.CellMeters)
                {
                    finestFailed = coarse;
                }
            }

            // The coarse cells the fine grids reach from (and to) the stops, at the fine cost.
            var seeds = fineA.Reached(coarse);
            var goals = fineB.Reached(coarse).ToDictionary(g => g.Cell, g => g.Cost);
            if (seeds.Count == 0 || goals.Count == 0 || coarse.CellOf(b) is not { } target)
            {
                if (searchingAlternativesOnly)
                {
                    break;
                }

                continue;
            }

            RoutePlanLeg BuildCoarseLeg(List<int> middle, bool preserveHomotopy)
            {
                var outbound = fineA.PathTo(coarse.Centre(middle[0]));
                var inbound = fineB.PathTo(coarse.Centre(middle[^1]));
                inbound.Reverse();

                var points = new List<GeoPosition>();
                points.AddRange(fineA.Field.Points(fineA.Field.Simplify(outbound, preserveHomotopy), a, coarse.Centre(middle[0])));
                points.AddRange(coarse.Points(coarse.Simplify(middle, preserveHomotopy), coarse.Centre(middle[0]), coarse.Centre(middle[^1])).Skip(1));
                points.AddRange(fineB.Field.Points(fineB.Field.Simplify(inbound, preserveHomotopy), coarse.Centre(middle[^1]), b).Skip(1));
                var fields = new[] { (fineA.Field, outbound), (coarse, middle), (fineB.Field, inbound) };
                return Leg(from, to, Smooth(points, fields, preserveHomotopy), fields);
            }

            if (!searchingAlternativesOnly)
            {
                var middle = coarse.Search(seeds, i => goals.TryGetValue(i, out var c) ? c : double.PositiveInfinity, target, cancellationToken);
                if (middle is null)
                {
                    continue;
                }

                var primaryLeg = fallback is not null && coarse.EntersPenaltyAwayFromBerth(middle)
                    ? fallback
                    : BuildCoarseLeg(middle, preserveHomotopy: false);
                TryAccept(primaryLeg, coarse);
                if (wantedCount == 1 || !coarse.HasObstacles)
                {
                    return ([primaryLeg], null);
                }
            }

            SearchAlternativesOnField(coarse, mask =>
            {
                var penalizedSeeds = PenalizeSeeds(seeds, mask);
                var altMiddle = coarse.Search(
                    penalizedSeeds,
                    i => goals.TryGetValue(i, out var c) ? (mask[i] ? c * CorridorPenalty : c) : double.PositiveInfinity,
                    target,
                    cancellationToken,
                    mask);
                if (altMiddle is null)
                {
                    return null;
                }

                return (altMiddle, BuildCoarseLeg(altMiddle, preserveHomotopy: true));
            });

            return (OrderLegCandidates(accepted), null);
        }

        return accepted.Count > 0
            ? (OrderLegCandidates(accepted), null)
            : fallback is not null
                ? ([fallback], null)
                : ([], DiagnoseBest(finestFailed, widestFailed, a, b, sources, cancellationToken));
    }

    private static RoutePlanBlockage? DiagnoseBest(
        Field? finest,
        Field? widest,
        GeoPosition a,
        GeoPosition b,
        RouteCheckSources sources,
        CancellationToken cancellationToken)
    {
        var blockage = widest?.DiagnoseBlockage(a, b, sources, cancellationToken);
        if (finest is not null
            && !ReferenceEquals(finest, widest)
            && (blockage is null || (blockage.Kind == "land_barrier" && finest.CellMeters < widest!.CellMeters)))
        {
            var fineBlockage = finest.DiagnoseBlockage(a, b, sources, cancellationToken);
            if (blockage is null || (fineBlockage is not null && fineBlockage.Kind != "land_barrier"))
            {
                return fineBlockage;
            }
        }

        return blockage;
    }

    // Checks a simplified leg against the vector ChartCheck and AreaCheck and,
    // when any MustReview finding lies away from the stops, locally re-routes
    // affected sub-segments on a 5 m patch grid with exclusion discs around
    // the offending findings (up to MaxRepairIterations passes, keeping only
    // strict improvements) (#1967).
    private static RoutePlanLeg RepairLeg(
        RouteCheckSources sources,
        RoutePlanRequest request,
        RoutePlanStop from,
        RoutePlanStop to,
        RoutePlanLeg leg,
        double berthDepth,
        double hazardDepth,
        DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        var bestFindings = CheckLegMustReviewAwayFromStops(sources, request, leg.Points, hazardDepth, at, cancellationToken);
        if (bestFindings.Count == 0)
        {
            return leg;
        }

        IReadOnlyList<GeoPosition> bestPoints = leg.Points;
        var bestLeastClearance = leg.LeastClearanceMeters;
        var bestLeastDepth = leg.LeastDepthMeters;
        var corridorHalfWidth = RouteCheckOptions.Default.DefaultLimit.TotalMetres;
        var trackClearance = new RouteCheckSettings { At = at }.TrackClearanceMeters;
        var exclusions = new List<RepairExclusion>();
        var ends = new[] { from.Position, to.Position };

        AddExclusions(exclusions, bestFindings, bestPoints, CumulativeDistances(bestPoints), request, corridorHalfWidth, trackClearance);

        for (var iteration = 0; iteration < MaxRepairIterations && bestFindings.Count > 0; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var cumDist = CumulativeDistances(bestPoints);
            var totalLength = cumDist[^1];
            var windows = BuildRepairWindows(bestFindings, cumDist, totalLength, request, corridorHalfWidth, trackClearance);
            if (windows.Count == 0)
            {
                break;
            }

            var iterExtraRadius = iteration * 10.0;
            var patchPad = Math.Max(RepairPatchPadMeters + (iteration * 500.0), request.ClearanceMeters + 250.0);
            var patches = new List<RepairPatch>(windows.Count);
            for (var m = 0; m < windows.Count; m++)
            {
                var window = windows[m];
                var minBound = patches.Count > 0 ? patches[^1].EndDist : 0.0;
                var maxBound = m + 1 < windows.Count ? windows[m + 1].StartDist : totalLength;
                var patch = TryRepairWindow(
                    sources,
                    request,
                    ends,
                    bestPoints,
                    cumDist,
                    window,
                    minBound,
                    maxBound,
                    exclusions,
                    iterExtraRadius,
                    patchPad,
                    berthDepth,
                    hazardDepth,
                    at,
                    cancellationToken);
                if (patch is { } built)
                {
                    patches.Add(built);
                }
            }

            if (patches.Count == 0)
            {
                break;
            }

            var candidatePoints = SplicePatches(bestPoints, cumDist, patches);
            var candidateFindings = CheckLegMustReviewAwayFromStops(sources, request, candidatePoints, hazardDepth, at, cancellationToken);
            AddExclusions(exclusions, candidateFindings, candidatePoints, CumulativeDistances(candidatePoints), request, corridorHalfWidth, trackClearance);

            if (candidateFindings.Count < bestFindings.Count)
            {
                bestPoints = candidatePoints;
                bestFindings = candidateFindings;
                foreach (var patch in patches)
                {
                    foreach (var cell in patch.Path)
                    {
                        if (patch.Field.IsBerth(cell))
                        {
                            continue;
                        }

                        bestLeastClearance = Math.Min(bestLeastClearance ?? double.MaxValue, patch.Field.Clearance(cell));
                        if (patch.Field.Depth(cell) is { } depth)
                        {
                            bestLeastDepth = Math.Min(bestLeastDepth ?? double.MaxValue, depth);
                        }
                    }
                }
            }
        }

        if (ReferenceEquals(bestPoints, leg.Points))
        {
            return leg;
        }

        return leg with
        {
            Points = bestPoints,
            DistanceMeters = Math.Round(TotalRhumbDistanceMeters(bestPoints), 1),
            LeastClearanceMeters = bestLeastClearance is { } lc ? Math.Round(lc, 1) : null,
            LeastDepthMeters = bestLeastDepth is { } ld ? Math.Round(ld, 2) : null,
        };
    }

    private static List<RouteFinding> CheckLegMustReviewAwayFromStops(
        RouteCheckSources sources,
        RoutePlanRequest request,
        IReadOnlyList<GeoPosition> points,
        double hazardDepth,
        DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        var legLength = TotalRhumbDistanceMeters(points);
        if (legLength <= 2 * request.BerthRadiusMeters)
        {
            return [];
        }

        var draft = hazardDepth > request.MinimumDepthMeters ? Depth.FromMetres(hazardDepth) : (Depth?)null;
        var segmentLegs = new PassageLeg[points.Count - 1];
        for (var k = 1; k < points.Count; k++)
        {
            segmentLegs[k - 1] = new PassageLeg
            {
                Points = [points[k - 1], points[k]],
                Draft = draft,
            };
        }

        var plan = new PassagePlan(segmentLegs, at)
        {
            AirDraft = request.SafetyHeightMeters is { } height ? Length.FromMetres(height) : null,
        };
        var settings = new RouteCheckSettings
        {
            At = at,
            SafetyContour = Depth.FromMetres(request.MinimumDepthMeters),
            SafetyDepth = Depth.FromMetres(request.MinimumDepthMeters),
            BerthRadius = Length.FromMetres(request.BerthRadiusMeters),
            AreaKindsOff = request.AreaKindsOff,
        };
        var context = new RouteCheckContext(plan, settings, sources, RouteCheckOptions.Default);

        var findings = new List<RouteFinding>();
        var berth = request.BerthRadiusMeters;
        void Collect(IReadOnlyList<RouteFinding> candidate)
        {
            foreach (var f in candidate)
            {
                if (f.Group != RouteFindingGroup.MustReview)
                {
                    continue;
                }

                var away = f.Location is { } location
                    ? location.StartDistanceMeters > berth && location.EndDistanceMeters < legLength - berth
                    : f.Distance is not { } d || (d.TotalMetres > berth && d.TotalMetres < legLength - berth);
                if (away)
                {
                    findings.Add(f);
                }
            }
        }

        if (sources.Charts is not null)
        {
            Collect(sources.PlannerChartCheck.Run(context, cancellationToken).Findings);
        }

        if (sources.Areas is not null)
        {
            Collect(new AreaCheck().Run(context, cancellationToken).Findings);
        }

        return findings;
    }

    private static double ExclusionRadius(RouteFinding finding, RoutePlanRequest request, double corridorHalfWidth, double trackClearance)
    {
        if (finding.Code == RouteFindingCodes.DangerInCorridor || finding.Code == RouteFindingCodes.OverheadOnRoute)
        {
            return Math.Max(corridorHalfWidth, request.ClearanceMeters) + 15;
        }

        if (finding.Code == RouteFindingCodes.StructureOnTrack
            || (finding.Code == RouteFindingCodes.CrossesSafetyContour && finding.Location is { IsPoint: true } && finding.Details is SafetyContourFeatureDetails))
        {
            return Math.Max(trackClearance, request.ClearanceMeters) + 15;
        }

        return Math.Max(15, request.ClearanceMeters + 10);
    }

    private static void AddExclusions(
        List<RepairExclusion> exclusions,
        IReadOnlyList<RouteFinding> findings,
        IReadOnlyList<GeoPosition> points,
        double[] cumDist,
        RoutePlanRequest request,
        double corridorHalfWidth,
        double trackClearance)
    {
        foreach (var finding in findings)
        {
            var radius = ExclusionRadius(finding, request, corridorHalfWidth, trackClearance);
            if (finding.Location is { Path.Count: > 0 } location)
            {
                exclusions.Add(new RepairExclusion(location.Path, radius));
            }
            else if (finding.Distance is { } distance)
            {
                exclusions.Add(new RepairExclusion([PositionAtDistance(points, cumDist, distance.TotalMetres)], radius));
            }
        }
    }

    private static List<RepairWindow> BuildRepairWindows(
        IReadOnlyList<RouteFinding> findings,
        double[] cumDist,
        double totalLength,
        RoutePlanRequest request,
        double corridorHalfWidth,
        double trackClearance)
    {
        var raw = new List<RepairWindow>(findings.Count);
        foreach (var f in findings)
        {
            var radius = ExclusionRadius(f, request, corridorHalfWidth, trackClearance);
            var lead = Math.Max(RepairAnchorLeadMeters, radius + 200);
            var start = f.Location?.StartDistanceMeters ?? f.Distance?.TotalMetres ?? 0;
            var end = f.Location?.EndDistanceMeters ?? start;
            var wStart = Math.Max(0, start - lead);
            var wEnd = Math.Min(totalLength, end + lead);

            // Snap to an existing bracketing waypoint when nearby to avoid unnecessary mid-segment kinks.
            var startVertex = LastVertexAtOrBefore(cumDist, wStart);
            if (wStart - cumDist[startVertex] <= RepairAnchorSnapMeters)
            {
                wStart = cumDist[startVertex];
            }

            var endVertex = FirstVertexAtOrAfter(cumDist, wEnd);
            if (cumDist[endVertex] - wEnd <= RepairAnchorSnapMeters)
            {
                wEnd = cumDist[endVertex];
            }

            if (wEnd > wStart + 1e-3)
            {
                raw.Add(new RepairWindow(wStart, wEnd));
            }
        }

        if (raw.Count == 0)
        {
            return raw;
        }

        raw.Sort((a, b) => a.StartDist.CompareTo(b.StartDist));
        var merged = new List<RepairWindow> { raw[0] };
        for (var i = 1; i < raw.Count; i++)
        {
            var last = merged[^1];
            if (raw[i].StartDist <= last.EndDist + 100)
            {
                merged[^1] = new RepairWindow(last.StartDist, Math.Max(last.EndDist, raw[i].EndDist));
            }
            else
            {
                merged.Add(raw[i]);
            }
        }

        return merged;
    }

    private static RepairPatch? TryRepairWindow(
        RouteCheckSources sources,
        RoutePlanRequest request,
        GeoPosition[] ends,
        IReadOnlyList<GeoPosition> points,
        double[] cumDist,
        RepairWindow window,
        double minBound,
        double maxBound,
        IReadOnlyList<RepairExclusion> exclusions,
        double extraRadius,
        double patchPad,
        double berthDepth,
        double hazardDepth,
        DateTimeOffset at,
        CancellationToken cancellationToken,
        double initialCellMeters = ApproachCellMeters)
    {
        var boxPoints = new List<GeoPosition>
        {
            PositionAtDistance(points, cumDist, Math.Max(minBound, window.StartDist - RepairAnchorNudgeMaxMeters)),
            PositionAtDistance(points, cumDist, window.StartDist),
            PositionAtDistance(points, cumDist, window.EndDist),
            PositionAtDistance(points, cumDist, Math.Min(maxBound, window.EndDist + RepairAnchorNudgeMaxMeters)),
        };
        for (var k = 1; k < points.Count - 1; k++)
        {
            if (cumDist[k] > window.StartDist && cumDist[k] < window.EndDist)
            {
                boxPoints.Add(points[k]);
            }
        }

        var box = Pad(boxPoints, patchPad);
        var gridRequest = new NavigabilityGridRequest(box, initialCellMeters, request.MinimumDepthMeters, hazardDepth, SafetyHeightMeters: request.SafetyHeightMeters, WaterLevel: request.WaterLevel);
        if (gridRequest.CellCount() > SingleGridCells)
        {
            var cell = SnapToCanonicalCellMeters(gridRequest.CellMetersFor(SingleGridCells));
            gridRequest = gridRequest with { CellMeters = cell };
        }

        var patchField = new Field(BuildGrid(sources, request, gridRequest, cancellationToken), sources, request, ends, berthDepth, at, cancellationToken);
        foreach (var exclusion in exclusions)
        {
            patchField.BlockExclusion(exclusion.Path, exclusion.RadiusMeters + extraRadius);
        }

        if (!TryResolveAnchor(patchField, points, cumDist, window.StartDist, minBound, -RepairAnchorNudgeStepMeters, out var startDist, out var startPos, out var startCell)
            || !TryResolveAnchor(patchField, points, cumDist, window.EndDist, maxBound, RepairAnchorNudgeStepMeters, out var endDist, out var endPos, out var endCell))
        {
            return null;
        }

        if (patchField.Search([(startCell, 0)], i => i == endCell ? 0 : double.PositiveInfinity, endCell, cancellationToken) is not { } path)
        {
            return null;
        }

        var simplified = patchField.Simplify(path);
        var resolvedStart = ExactVertexOrRound(points, cumDist, startDist, startPos);
        var resolvedEnd = ExactVertexOrRound(points, cumDist, endDist, endPos);
        var patchPoints = patchField.Points(simplified, resolvedStart, resolvedEnd);
        return new RepairPatch(startDist, endDist, patchPoints, patchField, path);
    }

    private static bool TryResolveAnchor(
        Field field,
        IReadOnlyList<GeoPosition> points,
        double[] cumDist,
        double initialDist,
        double boundDist,
        double stepMeters,
        out double resolvedDist,
        out GeoPosition resolvedPos,
        out int resolvedCell)
    {
        var hasFallback = false;
        var fallbackDist = initialDist;
        var fallbackPos = default(GeoPosition);
        var fallbackCell = -1;

        var maxSteps = (int)Math.Ceiling(RepairAnchorNudgeMaxMeters / Math.Abs(stepMeters));
        for (var s = 0; s <= maxSteps; s++)
        {
            var dist = stepMeters < 0
                ? Math.Max(boundDist, initialDist + (s * stepMeters))
                : Math.Min(boundDist, initialDist + (s * stepMeters));
            var pos = PositionAtDistance(points, cumDist, dist);
            if (field.CellOf(pos) is { } cell && field.Passable(cell))
            {
                if (field.IsBerth(cell) || field.Penalty(cell) <= 1f)
                {
                    resolvedDist = dist;
                    resolvedPos = pos;
                    resolvedCell = cell;
                    return true;
                }

                if (!hasFallback)
                {
                    hasFallback = true;
                    fallbackDist = dist;
                    fallbackPos = pos;
                    fallbackCell = cell;
                }
            }

            if (Math.Abs(dist - boundDist) <= 1e-6)
            {
                break;
            }
        }

        if (hasFallback)
        {
            resolvedDist = fallbackDist;
            resolvedPos = fallbackPos;
            resolvedCell = fallbackCell;
            return true;
        }

        resolvedDist = initialDist;
        resolvedPos = default;
        resolvedCell = -1;
        return false;
    }

    private static List<GeoPosition> SplicePatches(IReadOnlyList<GeoPosition> points, double[] cumDist, IReadOnlyList<RepairPatch> patches)
    {
        var result = new List<GeoPosition>();
        var cursor = 0.0;
        var totalLength = cumDist[^1];
        foreach (var patch in patches)
        {
            AppendSlice(result, points, cumDist, cursor, patch.StartDist);
            foreach (var p in patch.Points)
            {
                AppendPoint(result, p);
            }

            cursor = patch.EndDist;
        }

        AppendSlice(result, points, cumDist, cursor, totalLength);
        if (result.Count >= 2)
        {
            result[0] = points[0];
            result[^1] = points[^1];
        }

        return result;
    }

    private static void AppendSlice(List<GeoPosition> dest, IReadOnlyList<GeoPosition> points, double[] cumDist, double fromDist, double toDist)
    {
        if (toDist <= fromDist + 1e-6)
        {
            if (dest.Count == 0)
            {
                dest.Add(points[0]);
            }

            return;
        }

        var startPos = ExactVertexOrRound(points, cumDist, fromDist, PositionAtDistance(points, cumDist, fromDist));
        AppendPoint(dest, startPos);
        for (var k = 1; k < points.Count - 1; k++)
        {
            if (cumDist[k] > fromDist + 1e-3 && cumDist[k] < toDist - 1e-3)
            {
                AppendPoint(dest, points[k]);
            }
        }

        var endPos = ExactVertexOrRound(points, cumDist, toDist, PositionAtDistance(points, cumDist, toDist));
        AppendPoint(dest, endPos);
    }

    private static GeoPosition ExactVertexOrRound(IReadOnlyList<GeoPosition> points, double[] cumDist, double dist, GeoPosition fallback)
    {
        if (dist <= 1e-6)
        {
            return points[0];
        }

        if (dist >= cumDist[^1] - 1e-6)
        {
            return points[^1];
        }

        for (var k = 1; k < cumDist.Length - 1; k++)
        {
            if (Math.Abs(dist - cumDist[k]) <= 1e-6)
            {
                return points[k];
            }
        }

        return RoundPosition(fallback);
    }

    private static void AppendPoint(List<GeoPosition> dest, GeoPosition point)
    {
        if (dest.Count == 0 || PassageGeodesy.RhumbDistanceMeters(dest[^1], point) >= 0.05)
        {
            dest.Add(point);
        }
    }

    private static GeoPosition RoundPosition(GeoPosition p) => new(Math.Round(p.Latitude, 6), Math.Round(p.Longitude, 6));

    // Step spacing when sampling a route against caller AvoidZones for RoutePlanner.Repair (#1984).
    private const double AvoidZoneSampleStepMeters = 10.0;

    private readonly record struct RepairTarget(
        double StartDist,
        double EndDist,
        IReadOnlyList<GeoPosition> ExclusionPath,
        double ExclusionRadiusMeters,
        bool HardExcludeOnFirstPass);

    private static RoutePlanRequest ToPlanRequest(RouteRepairRequest request, DateTimeOffset at) =>
        new([request.Waypoints[0], request.Waypoints[^1]], request.MinimumDepthMeters)
        {
            BerthDepthMeters = request.BerthDepthMeters,
            HazardDepthMeters = request.HazardDepthMeters,
            SafetyHeightMeters = request.SafetyHeightMeters,
            ClearanceMeters = request.ClearanceMeters,
            ComfortMeters = request.ComfortMeters,
            BerthRadiusMeters = request.BerthRadiusMeters,
            CellMeters = request.CellMeters,
            PreferredAreas = request.PreferredAreas,
            PreferredLines = request.PreferredLines,
            PreferredCostFactor = request.PreferredCostFactor,
            DirectedLanes = request.DirectedLanes,
            At = at,
            AreaKindsOff = request.AreaKindsOff,
            Avoid = request.Avoid,
            RepairFindings = false,
            WaterLevel = request.WaterLevel,
            AvoidZones = request.AvoidZones,
            ReadArea = request.ReadArea,
        };

    private static RouteRepairResult BuildUnchangedRepairResult(
        GeoPosition[] origWaypoints,
        double[] origCumDist,
        int[] initialLegFindings,
        int totalFindings)
    {
        var legCount = origWaypoints.Length - 1;
        var legs = new RouteRepairLeg[legCount];
        for (var k = 0; k < legCount; k++)
        {
            GeoPosition[] pts = [origWaypoints[k], origWaypoints[k + 1]];
            legs[k] = new RouteRepairLeg(
                k,
                pts,
                Math.Round(origCumDist[k + 1] - origCumDist[k], 1),
                Changed: false,
                InitialFindings: initialLegFindings[k],
                RemainingFindings: initialLegFindings[k]);
        }

        return new RouteRepairResult(
            origWaypoints,
            legs,
            Math.Round(legs.Sum(l => l.DistanceMeters), 1),
            Changed: false,
            InitialFindingCount: totalFindings,
            RemainingFindingCount: totalFindings);
    }

    private static List<RepairTarget> EvaluateRepairTargets(
        RouteCheckSources sources,
        RoutePlanRequest planRequest,
        IReadOnlyList<GeoPosition> points,
        double[] cumDist,
        double hazardDepth,
        DateTimeOffset at,
        double corridorHalfWidth,
        double trackClearance,
        CancellationToken cancellationToken)
    {
        var totalLength = cumDist[^1];
        var berth = planRequest.BerthRadiusMeters;
        if (totalLength <= 2 * berth)
        {
            return [];
        }

        var targets = new List<RepairTarget>();
        var checkWarnings = planRequest.Avoid.HasFlag(RoutePlanAvoidance.Warnings) && sources.Warnings is not null;
        if (sources.Charts is not null || sources.Areas is not null || checkWarnings)
        {
            var draft = hazardDepth > planRequest.MinimumDepthMeters ? Depth.FromMetres(hazardDepth) : (Depth?)null;
            var segmentLegs = new PassageLeg[points.Count - 1];
            for (var k = 1; k < points.Count; k++)
            {
                segmentLegs[k - 1] = new PassageLeg
                {
                    Points = [points[k - 1], points[k]],
                    Draft = draft,
                };
            }

            var plan = new PassagePlan(segmentLegs, at)
            {
                AirDraft = planRequest.SafetyHeightMeters is { } height ? Length.FromMetres(height) : null,
            };
            var settings = new RouteCheckSettings
            {
                At = at,
                SafetyContour = Depth.FromMetres(planRequest.MinimumDepthMeters),
                SafetyDepth = Depth.FromMetres(planRequest.MinimumDepthMeters),
                BerthRadius = Length.FromMetres(berth),
                AreaKindsOff = planRequest.AreaKindsOff,
            };
            var context = new RouteCheckContext(plan, settings, sources, RouteCheckOptions.Default);

            void CollectFinding(RouteFinding f, double radius)
            {
                var start = f.Location?.StartDistanceMeters ?? f.Distance?.TotalMetres ?? 0;
                var end = f.Location?.EndDistanceMeters ?? start;
                var away = f.Location is { } location
                    ? location.StartDistanceMeters > berth && location.EndDistanceMeters < totalLength - berth
                    : f.Distance is not { } d || (d.TotalMetres > berth && d.TotalMetres < totalLength - berth);
                if (!away)
                {
                    return;
                }

                IReadOnlyList<GeoPosition> path = f.Location is { Path.Count: > 0 } loc
                    ? loc.Path
                    : f.Distance is { } dist
                        ? [PositionAtDistance(points, cumDist, dist.TotalMetres)]
                        : [];
                targets.Add(new RepairTarget(start, end, path, radius, HardExcludeOnFirstPass: true));
            }

            if (sources.Charts is not null)
            {
                foreach (var f in sources.PlannerChartCheck.Run(context, cancellationToken).Findings)
                {
                    if (f.Group == RouteFindingGroup.MustReview)
                    {
                        CollectFinding(f, ExclusionRadius(f, planRequest, corridorHalfWidth, trackClearance));
                    }
                }
            }

            if (sources.Areas is not null)
            {
                foreach (var f in new AreaCheck().Run(context, cancellationToken).Findings)
                {
                    if (f.Group == RouteFindingGroup.MustReview)
                    {
                        CollectFinding(f, ExclusionRadius(f, planRequest, corridorHalfWidth, trackClearance));
                    }
                }
            }

            if (checkWarnings)
            {
                var warningRadius = Math.Max(corridorHalfWidth, planRequest.ClearanceMeters) + 15;
                foreach (var f in new WarningCheck().Run(context, cancellationToken).Findings)
                {
                    if (f.Group == RouteFindingGroup.MustReview
                        || (f.Group == RouteFindingGroup.Check && f.Code == RouteFindingCodes.WarningOnRoute))
                    {
                        CollectFinding(f, warningRadius);
                    }
                }
            }
        }

        if (planRequest.AvoidZones is { Count: > 0 } avoidZones)
        {
            EvaluateAvoidZoneTargets(targets, avoidZones, points, cumDist, berth, totalLength, planRequest.ClearanceMeters, cancellationToken);
        }

        return targets;
    }

    private static void EvaluateAvoidZoneTargets(
        List<RepairTarget> targets,
        IReadOnlyList<RouteAvoidZone> avoidZones,
        IReadOnlyList<GeoPosition> points,
        double[] cumDist,
        double berth,
        double totalLength,
        double clearanceMeters,
        CancellationToken cancellationToken)
    {
        var exclusionRadius = Math.Max(15.0, clearanceMeters + 10.0);
        foreach (var zone in avoidZones)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (zSouth, zNorth, zWest, zEast, useLonBbox) = AvoidZoneBounds(zone);
            var inSpan = false;
            var spanStart = 0.0;
            var spanEnd = 0.0;
            List<GeoPosition>? spanPath = null;

            void FlushSpan()
            {
                if (!inSpan || spanPath is null || spanPath.Count == 0)
                {
                    inSpan = false;
                    spanPath = null;
                    return;
                }

                targets.Add(new RepairTarget(spanStart, spanEnd, spanPath, exclusionRadius, HardExcludeOnFirstPass: false));
                inSpan = false;
                spanPath = null;
            }

            for (var k = 0; k + 1 < points.Count; k++)
            {
                var a = points[k];
                var b = points[k + 1];
                var segStartDist = cumDist[k];
                var segEndDist = cumDist[k + 1];
                var segLen = segEndDist - segStartDist;
                if (segLen <= 1e-9 || segEndDist <= berth || segStartDist >= totalLength - berth)
                {
                    FlushSpan();
                    continue;
                }

                if (Math.Max(a.Latitude, b.Latitude) < zSouth || Math.Min(a.Latitude, b.Latitude) > zNorth)
                {
                    FlushSpan();
                    continue;
                }

                if (useLonBbox && Math.Abs(b.Longitude - a.Longitude) < 180
                    && (Math.Max(a.Longitude, b.Longitude) < zWest || Math.Min(a.Longitude, b.Longitude) > zEast))
                {
                    FlushSpan();
                    continue;
                }

                var steps = Math.Max(1, (int)Math.Ceiling(segLen / AvoidZoneSampleStepMeters));
                for (var s = k == 0 ? 0 : 1; s <= steps; s++)
                {
                    var frac = (double)s / steps;
                    var dist = segStartDist + (segLen * frac);
                    if (dist <= berth || dist >= totalLength - berth)
                    {
                        FlushSpan();
                        continue;
                    }

                    var pos = s == 0 ? a : s == steps ? b : PassageGeodesy.RhumbInterpolate(a, b, frac);
                    if (IsInsideAvoidZone(zone, pos))
                    {
                        if (!inSpan)
                        {
                            inSpan = true;
                            spanStart = dist;
                            spanEnd = dist;
                            spanPath = [pos];
                        }
                        else
                        {
                            spanEnd = dist;
                            spanPath!.Add(pos);
                        }
                    }
                    else
                    {
                        FlushSpan();
                    }
                }
            }

            FlushSpan();
        }
    }

    private static (double South, double North, double West, double East, bool UseLonBbox) AvoidZoneBounds(RouteAvoidZone zone)
    {
        if (zone.Surface is { } surface)
        {
            double south = double.MaxValue, north = double.MinValue, west = double.MaxValue, east = double.MinValue;
            foreach (var p in surface.ExteriorRing)
            {
                south = Math.Min(south, p.Latitude);
                north = Math.Max(north, p.Latitude);
                west = Math.Min(west, p.Longitude);
                east = Math.Max(east, p.Longitude);
            }

            return (south, north, west, east, (east - west) < 180);
        }

        var center = zone.Center!.Value;
        var radius = zone.RadiusMeters!.Value;
        var dLat = (radius / PassageGeodesy.MetersPerDegreeLatitude) + 1e-4;
        var maxAbsLat = Math.Min(89.9, Math.Max(Math.Abs(center.Latitude - dLat), Math.Abs(center.Latitude + dLat)));
        var dLon = dLat / Math.Max(0.01, Math.Cos(maxAbsLat * Math.PI / 180));
        var useLon = dLon < 90 && center.Longitude - dLon >= -180 && center.Longitude + dLon <= 180;
        return (Math.Max(-90, center.Latitude - dLat), Math.Min(90, center.Latitude + dLat), center.Longitude - dLon, center.Longitude + dLon, useLon);
    }

    private static bool IsInsideAvoidZone(RouteAvoidZone zone, GeoPosition pos) =>
        zone.Surface is { } surface
            ? GeoGeometry.Contains(surface, pos)
            : PassageGeodesy.GreatCircleDistanceMeters(zone.Center!.Value, pos) <= zone.RadiusMeters!.Value;

    private static void AddTargetExclusions(
        List<RepairExclusion> hardExclusions,
        List<RepairExclusion> softExclusions,
        IReadOnlyList<RepairTarget> targets)
    {
        foreach (var target in targets)
        {
            if (target.ExclusionPath.Count == 0 || !(target.ExclusionRadiusMeters > 0))
            {
                continue;
            }

            var exclusion = new RepairExclusion(target.ExclusionPath, target.ExclusionRadiusMeters);
            if (target.HardExcludeOnFirstPass)
            {
                hardExclusions.Add(exclusion);
            }
            else
            {
                softExclusions.Add(exclusion);
            }
        }
    }

    private static int[] CountTargetsPerLeg(IReadOnlyList<RepairTarget> targets, double[] legCumDist)
    {
        var counts = new int[legCumDist.Length - 1];
        foreach (var target in targets)
        {
            var isPoint = Math.Abs(target.EndDist - target.StartDist) <= 1e-6;
            for (var k = 0; k < counts.Length; k++)
            {
                var overlaps = isPoint
                    ? target.StartDist >= legCumDist[k] - 1e-6 && target.StartDist <= legCumDist[k + 1] + 1e-6
                    : target.EndDist > legCumDist[k] + 1e-6 && target.StartDist < legCumDist[k + 1] - 1e-6;
                if (overlaps)
                {
                    counts[k]++;
                }
            }
        }

        return counts;
    }

    private static double[] CollectIntactBoundaryDists(int[] boundaryIndices, double[] cumDist)
    {
        var dists = new List<double>(boundaryIndices.Length);
        foreach (var idx in boundaryIndices)
        {
            if (idx >= 0 && idx < cumDist.Length)
            {
                dists.Add(cumDist[idx]);
            }
        }

        return [.. dists];
    }

    private static List<RepairWindow> BuildSurgicalRepairWindows(
        IReadOnlyList<RepairTarget> targets,
        double[] cumDist,
        double totalLength,
        double[] intactBoundaryDists)
    {
        var raw = new List<RepairWindow>(targets.Count);
        foreach (var target in targets)
        {
            var lead = Math.Max(RepairAnchorLeadMeters, target.ExclusionRadiusMeters + 200);
            var leftBoundary = 0.0;
            for (var b = 0; b < intactBoundaryDists.Length; b++)
            {
                if (intactBoundaryDists[b] < target.StartDist - 1e-3)
                {
                    leftBoundary = intactBoundaryDists[b];
                }
                else
                {
                    break;
                }
            }

            var rightBoundary = totalLength;
            for (var b = 0; b < intactBoundaryDists.Length; b++)
            {
                if (intactBoundaryDists[b] > target.EndDist + 1e-3)
                {
                    rightBoundary = intactBoundaryDists[b];
                    break;
                }
            }

            var wStart = Math.Max(leftBoundary, target.StartDist - lead);
            var wEnd = Math.Min(rightBoundary, target.EndDist + lead);

            var startVertex = LastVertexAtOrBefore(cumDist, wStart);
            if (cumDist[startVertex] >= leftBoundary - 1e-6 && wStart - cumDist[startVertex] <= RepairAnchorSnapMeters)
            {
                wStart = Math.Max(leftBoundary, cumDist[startVertex]);
            }

            var endVertex = FirstVertexAtOrAfter(cumDist, wEnd);
            if (cumDist[endVertex] <= rightBoundary + 1e-6 && cumDist[endVertex] - wEnd <= RepairAnchorSnapMeters)
            {
                wEnd = Math.Min(rightBoundary, cumDist[endVertex]);
            }

            if (wEnd > wStart + 1e-3)
            {
                raw.Add(new RepairWindow(wStart, wEnd));
            }
        }

        if (raw.Count == 0)
        {
            return raw;
        }

        raw.Sort((a, b) => a.StartDist.CompareTo(b.StartDist));
        var merged = new List<RepairWindow> { raw[0] };
        for (var i = 1; i < raw.Count; i++)
        {
            var last = merged[^1];
            var overlaps = raw[i].StartDist < last.EndDist - 1e-6;
            var near = raw[i].StartDist <= last.EndDist + 100;
            if (overlaps || (near && !HasIntactBoundaryBetween(intactBoundaryDists, last.EndDist, raw[i].StartDist)))
            {
                merged[^1] = new RepairWindow(last.StartDist, Math.Max(last.EndDist, raw[i].EndDist));
            }
            else
            {
                merged.Add(raw[i]);
            }
        }

        return merged;

        static bool HasIntactBoundaryBetween(double[] boundaries, double a, double b)
        {
            var lo = Math.Min(a, b) - 1e-6;
            var hi = Math.Max(a, b) + 1e-6;
            for (var k = 1; k < boundaries.Length - 1; k++)
            {
                if (boundaries[k] >= lo && boundaries[k] <= hi)
                {
                    return true;
                }
            }

            return false;
        }
    }

    private static (List<GeoPosition> Points, int[] BoundaryIndices) SplicePatchesWithBoundaries(
        IReadOnlyList<GeoPosition> points,
        double[] cumDist,
        IReadOnlyList<RepairPatch> patches,
        int[] oldBoundaryIndices)
    {
        var newBounds = new int[oldBoundaryIndices.Length];
        Array.Fill(newBounds, -1);

        var surviving = new List<(int OrigIdx, double OldDist)>(oldBoundaryIndices.Length);
        for (var j = 0; j < oldBoundaryIndices.Length; j++)
        {
            var idx = oldBoundaryIndices[j];
            if (idx < 0 || idx >= cumDist.Length)
            {
                continue;
            }

            var dist = cumDist[idx];
            var bridged = false;
            if (j > 0 && j < oldBoundaryIndices.Length - 1)
            {
                foreach (var patch in patches)
                {
                    if (patch.StartDist + 1e-6 < dist && dist < patch.EndDist - 1e-6)
                    {
                        bridged = true;
                        break;
                    }
                }
            }

            if (!bridged)
            {
                surviving.Add((j, dist));
            }
        }

        var result = new List<GeoPosition>();
        var nextSurviving = 0;

        void MatchUpTo(double dist)
        {
            while (nextSurviving < surviving.Count && surviving[nextSurviving].OldDist <= dist + 1e-6)
            {
                newBounds[surviving[nextSurviving].OrigIdx] = result.Count - 1;
                nextSurviving++;
            }
        }

        void AppendSliceTracked(double fromDist, double toDist)
        {
            if (toDist <= fromDist + 1e-6)
            {
                if (result.Count == 0)
                {
                    result.Add(points[0]);
                }

                MatchUpTo(fromDist);
                return;
            }

            var startPos = ExactVertexOrRound(points, cumDist, fromDist, PositionAtDistance(points, cumDist, fromDist));
            AppendPoint(result, startPos);
            MatchUpTo(fromDist);
            for (var k = 1; k < points.Count - 1; k++)
            {
                if (cumDist[k] > fromDist + 1e-3 && cumDist[k] < toDist - 1e-3)
                {
                    AppendPoint(result, points[k]);
                    MatchUpTo(cumDist[k]);
                }
            }

            var endPos = ExactVertexOrRound(points, cumDist, toDist, PositionAtDistance(points, cumDist, toDist));
            AppendPoint(result, endPos);
            MatchUpTo(toDist);
        }

        var cursor = 0.0;
        var totalLength = cumDist[^1];
        foreach (var patch in patches)
        {
            AppendSliceTracked(cursor, patch.StartDist);
            if (patch.Points.Count > 0)
            {
                AppendPoint(result, patch.Points[0]);
                MatchUpTo(patch.StartDist);
                for (var p = 1; p < patch.Points.Count; p++)
                {
                    AppendPoint(result, patch.Points[p]);
                }

                MatchUpTo(patch.EndDist);
            }

            cursor = patch.EndDist;
        }

        AppendSliceTracked(cursor, totalLength);
        if (result.Count >= 2)
        {
            result[0] = points[0];
            result[^1] = points[^1];
        }

        newBounds[0] = 0;
        newBounds[^1] = result.Count - 1;
        return (result, newBounds);
    }

    private static (List<GeoPosition> Points, int[] BoundaryIndices) ResolveFinalLegBoundaries(
        GeoPosition[] origWaypoints,
        IReadOnlyList<GeoPosition> bestPoints,
        int[] boundaryIndices)
    {
        var points = new List<GeoPosition>(bestPoints);
        var bounds = (int[])boundaryIndices.Clone();
        bounds[0] = 0;
        bounds[^1] = points.Count - 1;

        var k = 1;
        while (k < bounds.Length - 1)
        {
            if (bounds[k] >= 0)
            {
                k++;
                continue;
            }

            var a = k - 1;
            var b = k + 1;
            while (b < bounds.Length - 1 && bounds[b] < 0)
            {
                b++;
            }

            var need = b - a - 1;
            var leftIdx = bounds[a];
            var rightIdx = bounds[b];
            while (rightIdx - leftIdx - 1 < need)
            {
                // Insert a collinear midpoint on the longest sub-segment in [leftIdx, rightIdx]
                // so every bridged leg retains at least two points without changing track geometry.
                var bestSeg = leftIdx;
                var bestLen = -1.0;
                for (var s = leftIdx; s < rightIdx; s++)
                {
                    var len = PassageGeodesy.RhumbDistanceMeters(points[s], points[s + 1]);
                    if (len > bestLen)
                    {
                        bestLen = len;
                        bestSeg = s;
                    }
                }

                var mid = RoundPosition(PassageGeodesy.RhumbInterpolate(points[bestSeg], points[bestSeg + 1], 0.5));
                points.Insert(bestSeg + 1, mid);
                rightIdx++;
                for (var j = b; j < bounds.Length; j++)
                {
                    if (bounds[j] >= 0)
                    {
                        bounds[j]++;
                    }
                }
            }

            var prev = leftIdx;
            for (var m = a + 1; m < b; m++)
            {
                var remaining = b - m;
                var maxChoice = rightIdx - remaining;
                var bestIdx = prev + 1;
                var bestDist = double.MaxValue;
                for (var v = prev + 1; v <= maxChoice; v++)
                {
                    var d = PassageGeodesy.GreatCircleDistanceMeters(points[v], origWaypoints[m]);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestIdx = v;
                    }
                }

                bounds[m] = bestIdx;
                prev = bestIdx;
            }

            k = b;
        }

        return (points, bounds);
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

    private static double[] CumulativeDistances(IReadOnlyList<GeoPosition> points)
    {
        var dists = new double[points.Count];
        for (var k = 1; k < points.Count; k++)
        {
            dists[k] = dists[k - 1] + PassageGeodesy.RhumbDistanceMeters(points[k - 1], points[k]);
        }

        return dists;
    }

    private static GeoPosition PositionAtDistance(IReadOnlyList<GeoPosition> points, double[] cumDist, double distance)
    {
        if (distance <= 0)
        {
            return points[0];
        }

        if (distance >= cumDist[^1])
        {
            return points[^1];
        }

        var lo = 0;
        var hi = cumDist.Length - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) / 2;
            if (cumDist[mid] <= distance)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        var segLen = cumDist[hi] - cumDist[lo];
        if (segLen <= 1e-9 || distance <= cumDist[lo] + 1e-6)
        {
            return points[lo];
        }

        if (distance >= cumDist[hi] - 1e-6)
        {
            return points[hi];
        }

        return PassageGeodesy.RhumbInterpolate(points[lo], points[hi], (distance - cumDist[lo]) / segLen);
    }

    private static int LastVertexAtOrBefore(double[] cumDist, double distance)
    {
        var idx = 0;
        for (var k = 1; k < cumDist.Length; k++)
        {
            if (cumDist[k] <= distance + 1e-6)
            {
                idx = k;
            }
            else
            {
                break;
            }
        }

        return idx;
    }

    private static int FirstVertexAtOrAfter(double[] cumDist, double distance)
    {
        for (var k = 0; k < cumDist.Length; k++)
        {
            if (cumDist[k] >= distance - 1e-6)
            {
                return k;
            }
        }

        return cumDist.Length - 1;
    }

    private static double CorridorHalfWidth(double cellMeters, double legLengthMeters) =>
        Math.Min(Math.Max(MinCorridorHalfWidthMeters, 4.0 * cellMeters), Math.Max(3.0 * cellMeters, legLengthMeters * 0.15));

    private static List<(int Cell, double Cost)> PenalizeSeeds(List<(int Cell, double Cost)> seeds, bool[] penalized)
    {
        var result = new List<(int Cell, double Cost)>(seeds.Count);
        foreach (var (cell, cost) in seeds)
        {
            result.Add((cell, penalized[cell] ? cost * CorridorPenalty : cost));
        }

        return result;
    }

    // Keeps candidate #1 (the primary optimal route) at index 0 and orders any
    // additional distinct alternatives by ascending distance.
    private static List<RoutePlanLeg> OrderLegCandidates(List<AcceptedLeg> accepted)
    {
        if (accepted.Count <= 2)
        {
            return [.. accepted.Select(x => x.Leg)];
        }

        var result = new List<RoutePlanLeg>(accepted.Count) { accepted[0].Leg };
        result.AddRange(accepted.Skip(1).Select(x => x.Leg).OrderBy(l => l.DistanceMeters));
        return result;
    }

    private static double OverlapFraction(List<(double X, double Y)> from, List<(double X, double Y)> to, double radius2)
    {
        if (from.Count == 0 || to.Count == 0)
        {
            return 1;
        }

        var near = 0;
        foreach (var (fx, fy) in from)
        {
            foreach (var (tx, ty) in to)
            {
                var dx = fx - tx;
                var dy = fy - ty;
                if ((dx * dx) + (dy * dy) <= radius2)
                {
                    near++;
                    break;
                }
            }
        }

        return (double)near / from.Count;
    }

    // The fine grid round a stop, flooded from (or, when reverse is true, toward) it.
    private static Approach? BuildApproach(
        RouteCheckSources sources,
        RoutePlanRequest request,
        GeoPosition stop,
        GeoPosition[] stops,
        double berthDepth,
        double hazardDepth,
        double cell,
        double half,
        bool reverse,
        DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        var grid = BuildGrid(
            sources,
            request,
            new NavigabilityGridRequest(NavigableSnap.Box(stop, half), cell, request.MinimumDepthMeters, hazardDepth, SafetyHeightMeters: request.SafetyHeightMeters, WaterLevel: request.WaterLevel),
            cancellationToken);
        var field = new Field(grid, sources, request, stops, berthDepth, at, cancellationToken);
        if (field.CellOf(stop) is not { } start)
        {
            return null;
        }

        var (cost, parent) = field.Flood(start, reverse, cancellationToken);
        return new Approach(field, cost, parent, stop, half);
    }

    // Drops a joining point the straight line past it doesn't need, on every grid that holds the line.
    private static List<GeoPosition> Smooth(List<GeoPosition> points, (Field Field, List<int> Path)[] fields, bool preserveHomotopy = false)
    {
        var result = new List<GeoPosition>(points);
        for (var k = 1; k < result.Count - 1;)
        {
            var clear = true;
            var held = false;
            foreach (var (field, path) in fields)
            {
                if (field.CellOf(result[k - 1]) is { } p && field.CellOf(result[k + 1]) is { } q)
                {
                    held = true;
                    clear &= field.Visible(p, q, field.LeastRoom(path), Math.Min(field.Penalty(p), field.Penalty(q)));
                    if (preserveHomotopy && clear && field.CellOf(result[k]) is { } mid)
                    {
                        clear &= field.HomotopicShortcut(p, mid, q);
                    }
                }
            }

            if (held && clear)
            {
                result.RemoveAt(k);
            }
            else
            {
                k++;
            }
        }

        return result;
    }

    private static RoutePlanLeg Leg(RoutePlanStop from, RoutePlanStop to, List<GeoPosition> points, (Field Field, List<int> Path)[] fields)
    {
        double? leastClearance = null;
        double? leastDepth = null;
        foreach (var (field, path) in fields)
        {
            foreach (var i in path)
            {
                if (field.IsBerth(i))
                {
                    continue;
                }

                leastClearance = Math.Min(leastClearance ?? double.MaxValue, field.Clearance(i));
                if (field.Depth(i) is { } d)
                {
                    leastDepth = Math.Min(leastDepth ?? double.MaxValue, d);
                }
            }
        }

        return new RoutePlanLeg(
            from.Index,
            to.Index,
            points,
            Math.Round(TotalRhumbDistanceMeters(points), 1),
            leastClearance is { } lc ? Math.Round(lc, 1) : null,
            leastDepth is { } ld ? Math.Round(ld, 2) : null,
            fields.Max(f => f.Field.CellMeters));
    }

    // The way a leg is first searched for: the box of its ends with room to round an island.
    private static double FirstPadMeters(double legMeters) => Math.Max(3_000, legMeters * 0.25);

    // Room round every box for what is judged beside it: the checks' corridor
    // and near dangers, and a catalogue extent rounded inwards.
    private const double ReadMarginMeters = 1_000;

    // What any plan searches: round each stop as far as it may move, and each
    // leg's first box. Asked for together, it's usually the only read.
    private static IEnumerable<BoundingBox> FirstArea(RoutePlanRequest request)
    {
        var snap = request.SnapRadiusMeters + (2 * NavigableSnap.CellMetersFor(request.SnapRadiusMeters));
        for (var i = 1; i < request.Stops.Count; i++)
        {
            var (a, b) = (request.Stops[i - 1], request.Stops[i]);
            yield return Pad(a, b, FirstPadMeters(PassageGeodesy.RhumbDistanceMeters(a, b)));
        }

        foreach (var stop in request.Stops)
        {
            yield return NavigableSnap.Box(stop, snap);
        }
    }

    private static NavigabilityGrid BuildGrid(RouteCheckSources sources, RoutePlanRequest request, NavigabilityGridRequest grid, CancellationToken cancellationToken)
    {
        RequireRead(request, [grid.Extent]);
        return NavigabilityGrid.BuildTiled(sources, grid, cancellationToken);
    }

    private static void RequireRead(RoutePlanRequest request, IEnumerable<BoundingBox> boxes)
    {
        if (request.ReadArea is not { } read)
        {
            return;
        }

        var missing = new List<BoundingBox>();
        foreach (var box in boxes)
        {
            var wanted = Widen(box, ReadMarginMeters);
            if (!read.Concat(missing).Any(r => Holds(r, wanted)))
            {
                missing.Add(wanted);
            }
        }

        if (missing.Count > 0)
        {
            throw new AreaNotReadException(missing);
        }
    }

    private static BoundingBox Widen(BoundingBox box, double meters)
    {
        var dLat = meters / PassageGeodesy.MetersPerDegreeLatitude;
        var south = Math.Max(-90, box.SouthLatitude - dLat);
        var north = Math.Min(90, box.NorthLatitude + dLat);
        var widest = Math.Max(Math.Abs(south), Math.Abs(north)) * Math.PI / 180;
        var dLon = dLat / Math.Max(0.01, Math.Cos(widest));
        return Width(box) + (2 * dLon) >= 360
            ? new BoundingBox(south, -180, north, 180)
            : new BoundingBox(south, Wrap(box.WestLongitude - dLon), north, Wrap(box.EastLongitude + dLon));
    }

    private static bool Holds(BoundingBox outer, BoundingBox inner)
    {
        const double slack = 1e-9;
        if (inner.SouthLatitude < outer.SouthLatitude - slack || inner.NorthLatitude > outer.NorthLatitude + slack)
        {
            return false;
        }

        var width = Width(outer);
        if (width >= 360 - slack)
        {
            return true;
        }

        var offset = (((inner.WestLongitude - outer.WestLongitude) % 360) + 360) % 360;
        if (offset > 360 - slack)
        {
            offset = 0;
        }

        return offset + Width(inner) <= width + slack;
    }

    private static double Width(BoundingBox box)
    {
        var width = box.EastLongitude - box.WestLongitude;
        return width < 0 ? width + 360 : width;
    }

    // Ends a search at the first box outside the request's area, whatever depth it's at.
    private sealed class AreaNotReadException(IReadOnlyList<BoundingBox> area) : Exception
    {
        public IReadOnlyList<BoundingBox> Area { get; } = area;
    }

    private static BoundingBox Pad(GeoPosition a, GeoPosition b, double padMeters)
    {
        var dLat = padMeters / PassageGeodesy.MetersPerDegreeLatitude;
        var midLat = (a.Latitude + b.Latitude) / 2;
        var dLon = dLat / Math.Max(0.01, Math.Cos(midLat * Math.PI / 180));
        var dLonAb = (((b.Longitude - a.Longitude) + 540) % 360) - 180;
        var west = dLonAb >= 0 ? a.Longitude : a.Longitude + dLonAb;
        var east = west + Math.Abs(dLonAb);
        return new BoundingBox(
            Math.Max(-90, Math.Min(a.Latitude, b.Latitude) - dLat),
            Wrap(west - dLon),
            Math.Min(90, Math.Max(a.Latitude, b.Latitude) + dLat),
            Wrap(east + dLon));
    }

    private static BoundingBox Pad(IReadOnlyList<GeoPosition> positions, double padMeters)
    {
        var originLon = positions[0].Longitude;
        double south = double.MaxValue, north = double.MinValue, minRelLon = double.MaxValue, maxRelLon = double.MinValue;
        foreach (var p in positions)
        {
            south = Math.Min(south, p.Latitude);
            north = Math.Max(north, p.Latitude);
            var relLon = (((p.Longitude - originLon) + 540) % 360) - 180;
            minRelLon = Math.Min(minRelLon, relLon);
            maxRelLon = Math.Max(maxRelLon, relLon);
        }

        var dLat = padMeters / PassageGeodesy.MetersPerDegreeLatitude;
        var midLat = (south + north) / 2;
        var dLon = dLat / Math.Max(0.01, Math.Cos(midLat * Math.PI / 180));
        return new BoundingBox(
            Math.Max(-90, south - dLat),
            Wrap(originLon + minRelLon - dLon),
            Math.Min(90, north + dLat),
            Wrap(originLon + maxRelLon + dLon));
    }

    private static double Wrap(double longitude) => ((longitude + 540) % 360) - 180;

    private enum AreaAction
    {
        None,
        SoftAvoid,
        HardBlock,
    }

    // A fine grid round a stop, with every cell's cost from the stop.
    private sealed class Approach(Field field, double[] cost, int[] parent, GeoPosition stop, double half)
    {
        public Field Field { get; } = field;

        // The coarse cells inside this grid (less a margin) that the stop reaches, with the cost in coarse cells.
        public List<(int Cell, double Cost)> Reached(Field coarse)
        {
            var result = new List<(int, double)>();
            var inner = half - (3 * coarse.CellMeters);
            if (inner <= 0 || coarse.CellOf(stop) is not { } centre)
            {
                return result;
            }

            var span = (int)Math.Ceiling(inner / coarse.CellMeters);
            var scale = Field.CellMeters / coarse.CellMeters;
            foreach (var i in coarse.Around(centre, span))
            {
                if (!coarse.Passable(i)
                    || PassageGeodesy.GreatCircleDistanceMeters(stop, coarse.Centre(i)) > inner
                    || Field.CellOf(coarse.Centre(i)) is not { } f
                    || !double.IsFinite(cost[f]))
                {
                    continue;
                }

                result.Add((i, cost[f] * scale));
            }

            return result;
        }

        // The way from the stop to a position, cell by cell.
        public List<int> PathTo(GeoPosition position)
        {
            var path = new List<int>();
            for (var k = Field.CellOf(position) ?? -1; k != -1; k = parent[k])
            {
                path.Add(k);
            }

            path.Reverse();
            return path;
        }
    }

    // One grid, with what the planner reads from each cell.
    private sealed class Field
    {
        [Flags]
        private enum BlockFlags : byte
        {
            None = 0,
            ProhibitedArea = 1,
            AvoidZone = 2,
            WeatherOrCyclone = 4,
        }

        private readonly NavigabilityGrid _grid;
        private readonly RoutePlanRequest _request;
        private readonly int _rows;
        private readonly int _cols;
        private readonly bool[] _passable;
        private readonly bool[] _berth;
        private readonly bool[] _preferred;
        private readonly float[] _clearance;
        private readonly double _comfort;
        private readonly bool _anyPreferred;
        private float[]? _laneEast;
        private float[]? _laneNorth;
        private readonly bool _anyLane;
        private float[]? _penalty;
        private BlockFlags[]? _blockedBy;

        public Field(
            NavigabilityGrid grid,
            RouteCheckSources sources,
            RoutePlanRequest request,
            IReadOnlyList<GeoPosition> stops,
            double berthDepth,
            DateTimeOffset at,
            CancellationToken cancellationToken)
        {
            _grid = grid;
            _request = request;
            _rows = grid.Rows;
            _cols = grid.Columns;
            var count = _rows * _cols;
            _passable = new bool[count];
            _berth = new bool[count];
            _clearance = new float[count];
            _preferred = new bool[count];
            _comfort = Math.Max(request.ComfortMeters, grid.CellMeters);

            var berthCells = request.BerthRadiusMeters / grid.CellMeters;
            var berth2 = berthCells * berthCells;
            var stopCells = stops.Select(s => grid.CellAt(s)).OfType<NavigabilityCell>().ToList();
            var classes = grid.Classes;
            var depths = grid.LeastDepths;
            for (var r = 0; r < _rows; r++)
            {
                for (var c = 0; c < _cols; c++)
                {
                    var i = (r * _cols) + c;
                    var clearance = grid.IsNavigable(r, c) ? Math.Max(0, grid.ClearanceMeters(r, c) - (grid.CellMeters / 2)) : 0;
                    _clearance[i] = (float)clearance;
                    var nearStop = false;
                    foreach (var s in stopCells)
                    {
                        if (Sq(r - s.Row) + Sq(c - s.Column) <= berth2)
                        {
                            nearStop = true;
                            break;
                        }
                    }

                    _berth[i] = nearStop;
                    _passable[i] = nearStop
                        ? classes[i] is NavigabilityCellClass.Navigable or NavigabilityCellClass.Shoal && depths[i] >= berthDepth
                        : classes[i] == NavigabilityCellClass.Navigable && clearance >= request.ClearanceMeters;
                }
            }

            ApplyAreas(sources.Areas, at, cancellationToken);
            ApplyWarnings(sources.Warnings, at, cancellationToken);
            ApplyAvoidZones(cancellationToken);
            ApplyWeather(sources.Weather, sources.Cyclones, at, cancellationToken);

            // A stop's own cell is always passable: the stop was moved to water at the berth depth on a finer grid.
            foreach (var s in stopCells)
            {
                _passable[(s.Row * _cols) + s.Column] = true;
            }

            var hasObstacles = false;
            for (var i = 0; i < count; i++)
            {
                if (!_passable[i])
                {
                    hasObstacles = true;
                    break;
                }
            }

            HasObstacles = hasObstacles;
            _anyPreferred = MarkPreferred();
            _anyLane = MarkDirectedLanes();
        }

        public bool HasObstacles { get; }

        public double CellMeters => _grid.CellMeters;

        public int? CellOf(GeoPosition position) => _grid.CellAt(position) is { } cell ? (cell.Row * _cols) + cell.Column : null;

        public GeoPosition Centre(int i) => _grid.CenterOf(new NavigabilityCell(i / _cols, i % _cols));

        public bool Passable(int i) => _passable[i];

        public bool IsBerth(int i) => _berth[i];

        public double Clearance(int i) => _clearance[i];

        public float Penalty(int i) => _penalty is null ? 1f : _penalty[i];

        public double? Depth(int i) => _grid.LeastDepthAt(i / _cols, i % _cols);

        // Hard-blocks cells within radiusMeters of a finding point or span,
        // leaving berth cells passable so stops remain reachable (#1967).
        public void BlockExclusion(IReadOnlyList<GeoPosition> path, double radiusMeters)
        {
            if (path.Count == 0 || !(radiusMeters > 0))
            {
                return;
            }

            if (path.Count == 1)
            {
                BlockDisc(path[0], radiusMeters);
                return;
            }

            var step = Math.Max(_grid.CellMeters, radiusMeters / 2);
            for (var k = 0; k + 1 < path.Count; k++)
            {
                var a = path[k];
                var b = path[k + 1];
                var length = PassageGeodesy.GreatCircleDistanceMeters(a, b);
                var n = Math.Max(1, (int)Math.Ceiling(length / step));
                var dLon = (((b.Longitude - a.Longitude) + 540) % 360) - 180;
                for (var s = 0; s <= n; s++)
                {
                    var t = (double)s / n;
                    BlockDisc(new GeoPosition(a.Latitude + ((b.Latitude - a.Latitude) * t), Wrap(a.Longitude + (dLon * t))), radiusMeters);
                }
            }
        }

        private void BlockDisc(GeoPosition position, double radiusMeters)
        {
            var centres = _grid.Centres;
            var centerRow = (position.Latitude - centres.South) / centres.LatitudeStep;
            var dLon = (((position.Longitude - centres.West) + 540) % 360) - 180;
            var centerCol = dLon / centres.LongitudeStep;
            var radiusCells = radiusMeters / _grid.CellMeters;
            var span = (int)Math.Ceiling(radiusCells) + 1;
            if (centerRow + span < 0 || centerRow - span >= _rows || centerCol + span < 0 || centerCol - span >= _cols)
            {
                return;
            }

            var r0 = Math.Max(0, (int)Math.Floor(centerRow) - span);
            var r1 = Math.Min(_rows - 1, (int)Math.Ceiling(centerRow) + span);
            var c0 = Math.Max(0, (int)Math.Floor(centerCol) - span);
            var c1 = Math.Min(_cols - 1, (int)Math.Ceiling(centerCol) + span);
            var r2 = radiusCells * radiusCells;
            for (var r = r0; r <= r1; r++)
            {
                var dr = r - centerRow;
                var dr2 = dr * dr;
                for (var c = c0; c <= c1; c++)
                {
                    var dc = c - centerCol;
                    if (dr2 + (dc * dc) <= r2)
                    {
                        var idx = (r * _cols) + c;
                        if (!_berth[idx])
                        {
                            _passable[idx] = false;
                        }
                    }
                }
            }
        }

        public bool EntersPenaltyAwayFromBerth(List<int> path)
        {
            if (_penalty is null)
            {
                return false;
            }

            foreach (var i in path)
            {
                if (!_berth[i] && _penalty[i] > 1f)
                {
                    return true;
                }
            }

            return false;
        }

        public IEnumerable<int> Around(int centre, int span)
        {
            int r0 = centre / _cols, c0 = centre % _cols;
            for (var r = Math.Max(0, r0 - span); r <= Math.Min(_rows - 1, r0 + span); r++)
            {
                for (var c = Math.Max(0, c0 - span); c <= Math.Min(_cols - 1, c0 + span); c++)
                {
                    yield return (r * _cols) + c;
                }
            }
        }

        public bool[] CreatePenaltyMask() => new bool[_rows * _cols];

        // Marks a Euclidean corridor band around the interior of a polyline (excluding cells
        // within stopExclusionMeters of either stop) using multi-source BFS.
        public void MarkCorridor(
            bool[] penalized,
            IReadOnlyList<GeoPosition> points,
            GeoPosition from,
            GeoPosition to,
            double stopExclusionMeters,
            double halfWidthMeters)
        {
            var (seed, queue, nearStop) = PrepareCorridor(from, to, stopExclusionMeters);
            var step = Math.Min(_grid.Centres.LatitudeStep, _grid.Centres.LongitudeStep) / 2;
            for (var k = 0; k + 1 < points.Count; k++)
            {
                var p = points[k];
                var q = points[k + 1];
                var dLat = q.Latitude - p.Latitude;
                var dLon = (((q.Longitude - p.Longitude) + 540) % 360) - 180;
                var n = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(dLat), Math.Abs(dLon)) / step));
                for (var s = 0; s <= n; s++)
                {
                    var u = (double)s / n;
                    var at = new GeoPosition(p.Latitude + (dLat * u), Wrap(p.Longitude + (dLon * u)));
                    if (_grid.CellAt(at) is not { } cell || nearStop(cell.Row, cell.Column))
                    {
                        continue;
                    }

                    var idx = (cell.Row * _cols) + cell.Column;
                    if (seed[idx] == -1)
                    {
                        seed[idx] = idx;
                        penalized[idx] = true;
                        queue.Enqueue(idx);
                    }
                }
            }

            ExpandCorridor(penalized, seed, queue, nearStop, halfWidthMeters);
        }

        // Marks a Euclidean corridor band around a raw cell path (excluding cells
        // within stopExclusionMeters of either stop) using multi-source BFS.
        public void MarkCorridorCells(
            bool[] penalized,
            IReadOnlyList<int> pathCells,
            GeoPosition from,
            GeoPosition to,
            double stopExclusionMeters,
            double halfWidthMeters)
        {
            var (seed, queue, nearStop) = PrepareCorridor(from, to, stopExclusionMeters);
            foreach (var idx in pathCells)
            {
                int r = idx / _cols, c = idx % _cols;
                if (nearStop(r, c) || seed[idx] != -1)
                {
                    continue;
                }

                seed[idx] = idx;
                penalized[idx] = true;
                queue.Enqueue(idx);
            }

            ExpandCorridor(penalized, seed, queue, nearStop, halfWidthMeters);
        }

        // Whether two routes between the same endpoints pass on opposite sides of an impassable
        // obstacle (an island, shoal or hazard), rather than merely bowing into open water.
        public bool SeparatedByObstacle(IReadOnlyList<GeoPosition> first, IReadOnlyList<GeoPosition> second)
        {
            const int checks = 17;
            for (var k = 1; k < checks - 1; k++)
            {
                var t = (double)k / (checks - 1);
                var p = InterpolatePolyline(first, t);
                var q = InterpolatePolyline(second, t);
                if (_grid.CellAt(p) is { } a && _grid.CellAt(q) is { } b && !PassableLine(a.Row, a.Column, b.Row, b.Column))
                {
                    return true;
                }
            }

            return false;
        }

        private static GeoPosition InterpolatePolyline(IReadOnlyList<GeoPosition> points, double fraction)
        {
            if (points.Count == 1)
            {
                return points[0];
            }

            var total = 0.0;
            for (var k = 1; k < points.Count; k++)
            {
                total += PassageGeodesy.RhumbDistanceMeters(points[k - 1], points[k]);
            }

            if (total <= 0)
            {
                return points[0];
            }

            var target = total * fraction;
            var acc = 0.0;
            for (var k = 1; k < points.Count; k++)
            {
                var seg = PassageGeodesy.RhumbDistanceMeters(points[k - 1], points[k]);
                if (acc + seg >= target && seg > 0)
                {
                    return PassageGeodesy.RhumbInterpolate(points[k - 1], points[k], (target - acc) / seg);
                }

                acc += seg;
            }

            return points[^1];
        }

        private (int[] Seed, Queue<int> Queue, Func<int, int, bool> NearStop) PrepareCorridor(
            GeoPosition from,
            GeoPosition to,
            double stopExclusionMeters)
        {
            var exclCells = stopExclusionMeters / CellMeters;
            var excl2 = exclCells * exclCells;
            var fromCell = _grid.CellAt(from);
            var toCell = _grid.CellAt(to);

            bool NearStop(int r, int c) =>
                (fromCell is { } f && Sq(r - f.Row) + Sq(c - f.Column) <= excl2)
                || (toCell is { } t && Sq(r - t.Row) + Sq(c - t.Column) <= excl2);

            var seed = new int[_rows * _cols];
            Array.Fill(seed, -1);
            return (seed, new Queue<int>(), NearStop);
        }

        private void ExpandCorridor(
            bool[] penalized,
            int[] seed,
            Queue<int> queue,
            Func<int, int, bool> nearStop,
            double halfWidthMeters)
        {
            var bandCells = (int)Math.Ceiling(halfWidthMeters / CellMeters);
            var bandCells2 = (long)bandCells * bandCells;
            ReadOnlySpan<(int Dr, int Dc)> dirs = [(1, 0), (-1, 0), (0, 1), (0, -1)];
            while (queue.TryDequeue(out var i))
            {
                int r = i / _cols, c = i % _cols;
                int src = seed[i], sr = src / _cols, sc = src % _cols;
                foreach (var (dr, dc) in dirs)
                {
                    int nr = r + dr, nc = c + dc;
                    if (nr < 0 || nc < 0 || nr >= _rows || nc >= _cols)
                    {
                        continue;
                    }

                    var j = (nr * _cols) + nc;
                    if (seed[j] != -1)
                    {
                        continue;
                    }

                    long d2 = ((long)(nr - sr) * (nr - sr)) + ((long)(nc - sc) * (nc - sc));
                    if (d2 > bandCells2)
                    {
                        continue;
                    }

                    seed[j] = src;
                    if (!nearStop(nr, nc))
                    {
                        penalized[j] = true;
                    }

                    queue.Enqueue(j);
                }
            }
        }

        // Every cell's least cost from (or, when reverse is true, to) a cell (Dijkstra), and the way back.
        public (double[] Cost, int[] From) Flood(int start, bool reverse, CancellationToken cancellationToken)
        {
            var cost = new double[_rows * _cols];
            Array.Fill(cost, double.PositiveInfinity);
            var from = new int[cost.Length];
            Array.Fill(from, -1);
            Run([(start, 0)], cost, from, _ => double.PositiveInfinity, -1, reverse, null, cancellationToken);
            return (cost, from);
        }

        // A* from the seeds to the cheapest goal (a goal's cost is added on arrival).
        public List<int>? Search(
            IReadOnlyList<(int Cell, double Cost)> seeds,
            Func<int, double> goal,
            int target,
            CancellationToken cancellationToken,
            bool[]? penalized = null)
        {
            var cost = new double[_rows * _cols];
            Array.Fill(cost, double.PositiveInfinity);
            var from = new int[cost.Length];
            Array.Fill(from, -1);
            var end = Run(seeds, cost, from, goal, target, reverse: false, penalized, cancellationToken);
            if (end < 0)
            {
                return null;
            }

            var path = new List<int>();
            for (var k = end; k != -1; k = from[k])
            {
                path.Add(k);
            }

            path.Reverse();
            return path;
        }

        private int Run(
            IReadOnlyList<(int Cell, double Cost)> seeds,
            double[] cost,
            int[] from,
            Func<int, double> goal,
            int target,
            bool reverse,
            bool[]? penalized,
            CancellationToken cancellationToken)
        {
            var frontier = new PriorityQueue<int, double>();
            var minFactor = (_anyPreferred ? _request.PreferredCostFactor : 1)
                * (_anyLane || _request.DirectedLanes is { Count: > 0 } ? LaneAlignedCostFactor : 1);
            var hScale = target < 0 ? 0 : minFactor;
            int tr = target < 0 ? 0 : target / _cols, tc = target < 0 ? 0 : target % _cols;
            double H(int i) => hScale == 0 ? 0 : hScale * Math.Sqrt(Sq((i / _cols) - tr) + Sq((i % _cols) - tc));

            foreach (var (cell, c) in seeds)
            {
                if (c < cost[cell])
                {
                    cost[cell] = c;
                    from[cell] = -1;
                    frontier.Enqueue(cell, c + H(cell));
                }
            }

            var best = -1;
            var bestCost = double.PositiveInfinity;
            var steps = 0;
            var laneEast = _laneEast;
            var laneNorth = _laneNorth;
            var dirSign = reverse ? -1.0 : 1.0;
            ReadOnlySpan<(int Dr, int Dc, double W)> moves =
            [
                (1, 0, 1), (-1, 0, 1), (0, 1, 1), (0, -1, 1),
                (1, 1, Math.Sqrt(2)), (1, -1, Math.Sqrt(2)), (-1, 1, Math.Sqrt(2)), (-1, -1, Math.Sqrt(2)),
            ];
            while (frontier.TryDequeue(out var i, out var f))
            {
                if (f >= bestCost)
                {
                    break;
                }

                if (f - H(i) > cost[i] + 1e-9)
                {
                    continue;
                }

                if (goal(i) is var exit && double.IsFinite(exit) && cost[i] + exit < bestCost)
                {
                    bestCost = cost[i] + exit;
                    best = i;
                }

                if ((++steps & 0xFFFF) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                int r = i / _cols, c = i % _cols;
                foreach (var (dr, dc, w) in moves)
                {
                    int nr = r + dr, nc = c + dc;
                    if (nr < 0 || nc < 0 || nr >= _rows || nc >= _cols)
                    {
                        continue;
                    }

                    var j = (nr * _cols) + nc;
                    if (!_passable[j] || (dr != 0 && dc != 0 && (!_passable[(nr * _cols) + c] || !_passable[(r * _cols) + nc])))
                    {
                        continue;
                    }

                    var laneFactor = 1.0;
                    if (laneEast is not null && laneNorth is not null && !_berth[j])
                    {
                        var le = laneEast[j];
                        var ln = laneNorth[j];
                        if (le != 0 || ln != 0)
                        {
                            var dot = ((dirSign * dc * le) + (dirSign * dr * ln)) / w;
                            if (dot <= LaneOpposingDot)
                            {
                                continue;
                            }

                            laneFactor = dot >= LaneAlignedDot ? LaneAlignedCostFactor : LaneCrossingCostFactor;
                        }
                    }

                    var close = _berth[j] ? 0 : Math.Max(0, 1 - (_clearance[j] / _comfort));
                    var factor = (_penalty is null ? 1.0 : _penalty[j]) * (_preferred[j] ? _request.PreferredCostFactor : 1) * laneFactor;
                    var stepCost = w * (1 + (ClosePenalty * close)) * factor;
                    if (penalized is not null && penalized[j])
                    {
                        stepCost *= CorridorPenalty;
                    }

                    var next = cost[i] + stepCost;
                    if (next < cost[j])
                    {
                        cost[j] = next;
                        from[j] = i;
                        frontier.Enqueue(j, next + H(j));
                    }
                }
            }

            return best;
        }

        // Keeps the turns a straight line can't skip. When preserveHomotopy is true,
        // shortcuts cannot jump across an obstacle to the opposite side of an island.
        public List<int> Simplify(List<int> path, bool preserveHomotopy = false)
        {
            if (path.Count <= 2)
            {
                return path;
            }

            var kept = new List<int> { path[0] };
            var i = 0;
            var maxFails = preserveHomotopy ? 2 : LookAhead;
            while (i < path.Count - 1)
            {
                var best = i + 1;
                var least = Room(path[i]);
                var startPenalty = Penalty(path[i]);
                var leastPenalty = startPenalty;
                var fails = 0;
                var lastFail = -1;
                for (var j = i + 1; j < path.Count && fails < maxFails; j++)
                {
                    least = Math.Min(least, Room(path[j]));
                    leastPenalty = Math.Min(leastPenalty, Penalty(path[j]));
                    if (startPenalty > leastPenalty)
                    {
                        break;
                    }

                    if (Visible(path[i], path[j], least, leastPenalty)
                        && (!preserveHomotopy || lastFail < 0 || HomotopicShortcut(path[i], path[lastFail], path[j])))
                    {
                        best = j;
                        fails = 0;
                        lastFail = -1;
                    }
                    else
                    {
                        fails++;
                        lastFail = j;
                    }
                }

                kept.Add(path[best]);
                i = best;
            }

            return kept;
        }

        // The positions of kept cells, with the given ends in place of the first and last cells' centres.
        public List<GeoPosition> Points(List<int> kept, GeoPosition first, GeoPosition last)
        {
            var points = new List<GeoPosition>(Math.Max(2, kept.Count)) { first };
            for (var k = 1; k < kept.Count - 1; k++)
            {
                var p = Centre(kept[k]);
                points.Add(new GeoPosition(Math.Round(p.Latitude, 6), Math.Round(p.Longitude, 6)));
            }

            points.Add(last);
            return points;
        }

        // The least room along a path, as the shortcut test counts it.
        public float LeastRoom(List<int> path)
        {
            var least = float.MaxValue;
            foreach (var i in path)
            {
                least = Math.Min(least, Room(i));
            }

            return least;
        }

        // A cell's room as the shortcut test counts it: berth cells don't
        // count, and a shortcut may come within half the comfort distance.
        private float Room(int i) => _berth[i] ? float.MaxValue : Math.Min(_clearance[i], (float)(_comfort / 2));

        // Whether a straight line between two cells stays in passable cells
        // with at least the given room (berth cells excepted), doesn't enter
        // cells with a higher penalty than maxPenalty, doesn't leave
        // preferred water it starts or ends in, and respects directed lanes.
        public bool Visible(int a, int b, float room, float maxPenalty)
        {
            int ar = a / _cols, ac = a % _cols, br = b / _cols, bc = b % _cols;
            var n = (int)Math.Ceiling(Math.Max(Math.Abs(br - ar), Math.Abs(bc - ac)) * 3.0);
            var keepPreferred = _anyPreferred && (_preferred[a] || _preferred[b]);
            var laneEast = _laneEast;
            var laneNorth = _laneNorth;
            double stepEast = 0, stepNorth = 0;
            var keepLane = false;
            if (laneEast is not null && laneNorth is not null)
            {
                var dr = br - ar;
                var dc = bc - ac;
                var len = Math.Sqrt((dr * dr) + (dc * dc));
                if (len > 0)
                {
                    stepEast = dc / len;
                    stepNorth = dr / len;
                }

                keepLane = HasLane(laneEast, laneNorth, a) && HasLane(laneEast, laneNorth, b);
            }

            var penalty = _penalty;
            for (var k = 0; k <= n; k++)
            {
                var t = n == 0 ? 0 : (double)k / n;
                var r = (int)Math.Round(ar + ((br - ar) * t));
                var c = (int)Math.Round(ac + ((bc - ac) * t));
                var i = (r * _cols) + c;
                if (!_passable[i]
                    || (!_berth[i] && _clearance[i] < room)
                    || (penalty is not null && penalty[i] > maxPenalty)
                    || (keepPreferred && !_preferred[i] && !_berth[i]))
                {
                    return false;
                }

                if (laneEast is not null && laneNorth is not null && !_berth[i])
                {
                    var le = laneEast[i];
                    var ln = laneNorth[i];
                    if (le != 0 || ln != 0)
                    {
                        if ((stepEast * le) + (stepNorth * ln) <= LaneOpposingDot)
                        {
                            return false;
                        }
                    }
                    else if (keepLane)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private void ApplyAreas(IRouteAreaSource? source, DateTimeOffset at, CancellationToken cancellationToken)
        {
            if (source is null)
            {
                return;
            }

            var raw = source.AreasNear(_grid.Request.Extent);
            if (raw.Count == 0)
            {
                return;
            }

            var kindsOff = _request.AreaKindsOff is { Count: > 0 } off ? new HashSet<int>(off) : null;
            var kept = new List<(RouteArea Area, AreaAction Action)>();
            var anyCell = false;
            foreach (var area in raw)
            {
                if (area.Surfaces.Count == 0)
                {
                    continue;
                }

                if (kindsOff is not null && EffectiveAreaKind(area) is { } areaKind && kindsOff.Contains(areaKind))
                {
                    continue;
                }

                var action = ClassifyArea(area, _request.Avoid);
                if (action == AreaAction.None || !AreaCheck.InForceOver(area, at, at))
                {
                    continue;
                }

                kept.Add((area, action));
                anyCell |= area.Cell is not null;
            }

            if (kept.Count == 0)
            {
                return;
            }

            List<RouteChartCell>? allCells = null;
            if (anyCell)
            {
                var near = source.CellsNear(_grid.Request.Extent);
                allCells = new List<RouteChartCell>(near);
                var known = new HashSet<RouteChartCell>(near, ReferenceEqualityComparer.Instance);
                foreach (var (area, _) in kept)
                {
                    if (area.Cell is { } cell && known.Add(cell))
                    {
                        allCells.Add(cell);
                    }
                }
            }

            foreach (var (area, action) in kept)
            {
                cancellationToken.ThrowIfCancellationRequested();
                RouteChartCell[]? finerCells = area.Cell is { } areaCell && allCells is not null
                    ? [.. allCells.Where(other => !ReferenceEquals(other, areaCell) && CellScaleRanking.IsFiner(other.Rank, areaCell.Rank))]
                    : null;

                foreach (var surface in area.Surfaces)
                {
                    if (surface.ExteriorRing.Count < 3)
                    {
                        continue;
                    }

                    MarkSurfaceInterior(surface, area.Cell, finerCells, action, null);
                    WalkClipped(surface.ExteriorRing, closed: true, (row, col) =>
                    {
                        if (!IsSuperseded(area.Cell, finerCells, _grid.Centres.PositionAt(row, col)))
                        {
                            ApplyAreaCell((row * _cols) + col, action);
                        }
                    });
                }
            }
        }

        private void ApplyWarnings(IRouteWarningSource? source, DateTimeOffset at, CancellationToken cancellationToken)
        {
            if (source is null || !_request.Avoid.HasFlag(RoutePlanAvoidance.Warnings))
            {
                return;
            }

            var raw = source.WarningsNear(_grid.Request.Extent);
            if (raw.Count == 0)
            {
                return;
            }

            Queue<(int Cell, int Dist)>? warningSeeds = null;
            foreach (var warning in raw)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (WarningCheck.StatusOver(warning.Info, source.Set, at, at).Status != RouteWarningStatus.InForce)
                {
                    continue;
                }

                foreach (var shape in warning.Shapes)
                {
                    if (shape.ExteriorRing.Count >= 3)
                    {
                        var surface = new SurfacePart(shape.ExteriorRing, shape.InteriorRings);
                        MarkSurfaceInterior(surface, null, null, AreaAction.None, WarningPenalty);
                        warningSeeds ??= new Queue<(int, int)>();
                        WalkClipped(surface.ExteriorRing, closed: true, (row, col) =>
                        {
                            var idx = (row * _cols) + col;
                            SetPenalty(idx, WarningPenalty);
                            warningSeeds.Enqueue((idx, 0));
                        });
                    }

                    foreach (var curve in shape.Curves)
                    {
                        if (curve.Count < 2)
                        {
                            continue;
                        }

                        warningSeeds ??= new Queue<(int, int)>();
                        WalkClipped(curve, closed: false, (row, col) =>
                        {
                            for (var dr = -1; dr <= 1; dr++)
                            {
                                for (var dc = -1; dc <= 1; dc++)
                                {
                                    int nr = row + dr, nc = col + dc;
                                    if (nr >= 0 && nc >= 0 && nr < _rows && nc < _cols)
                                    {
                                        var idx = (nr * _cols) + nc;
                                        SetPenalty(idx, WarningPenalty);
                                        warningSeeds.Enqueue((idx, 0));
                                    }
                                }
                            }
                        });
                    }
                }
            }

            if (warningSeeds is { Count: > 0 })
            {
                SpreadWarningBuffer(warningSeeds);
            }
        }

        // Soft buffer outside active warning boundaries so routes stay clear of
        // the route check's default 50 m corridor wherever open water allows.
        private void SpreadWarningBuffer(Queue<(int Cell, int Dist)> seeds)
        {
            var maxSteps = Math.Clamp((int)Math.Ceiling(WarningBufferMeters / _grid.CellMeters), 1, 12);
            var visited = new HashSet<int>();
            ReadOnlySpan<(int Dr, int Dc)> dirs = [(1, 0), (-1, 0), (0, 1), (0, -1)];
            while (seeds.TryDequeue(out var item))
            {
                var (cell, dist) = item;
                if (dist >= maxSteps)
                {
                    continue;
                }

                int r = cell / _cols, c = cell % _cols;
                foreach (var (dr, dc) in dirs)
                {
                    int nr = r + dr, nc = c + dc;
                    if (nr < 0 || nc < 0 || nr >= _rows || nc >= _cols)
                    {
                        continue;
                    }

                    var next = (nr * _cols) + nc;
                    if (Penalty(next) >= WarningPenalty || !visited.Add(next))
                    {
                        continue;
                    }

                    SetPenalty(next, WarningBufferPenalty);
                    if (dist + 1 < maxSteps)
                    {
                        seeds.Enqueue((next, dist + 1));
                    }
                }
            }
        }

        private void ApplyAvoidZones(CancellationToken cancellationToken)
        {
            if (_request.AvoidZones is not { Count: > 0 } zones)
            {
                return;
            }

            foreach (var zone in zones)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (zone.Surface is { } surface)
                {
                    MarkAvoidZoneSurface(surface, zone.Mode);
                }
                else if (zone.Center is { } center && zone.RadiusMeters is { } radius)
                {
                    MarkAvoidZoneCircle(center, radius, zone.Mode);
                }
            }
        }

        private void MarkAvoidZoneSurface(SurfacePart surface, RouteAvoidZoneMode mode)
        {
            var ring = surface.ExteriorRing;
            if (ring.Count < 3)
            {
                return;
            }

            var centres = _grid.Centres;
            double south = double.MaxValue, north = double.MinValue, west = double.MaxValue, east = double.MinValue;
            foreach (var p in ring)
            {
                south = Math.Min(south, p.Latitude);
                north = Math.Max(north, p.Latitude);
                var lon = centres.West + ((((p.Longitude - centres.West) + 540) % 360) - 180);
                west = Math.Min(west, lon);
                east = Math.Max(east, lon);
            }

            var r0 = Math.Max(0, (int)Math.Ceiling(((south - centres.South) / centres.LatitudeStep) - 1e-9));
            var r1 = Math.Min(_rows - 1, (int)Math.Floor(((north - centres.South) / centres.LatitudeStep) + 1e-9));
            var c0 = Math.Max(0, (int)Math.Ceiling(((west - centres.West) / centres.LongitudeStep) - 1e-9));
            var c1 = Math.Min(_cols - 1, (int)Math.Floor(((east - centres.West) / centres.LongitudeStep) + 1e-9));
            for (var r = r0; r <= r1; r++)
            {
                for (var c = c0; c <= c1; c++)
                {
                    if (GeoGeometry.Contains(surface, centres.PositionAt(r, c)))
                    {
                        ApplyAvoidZoneCell((r * _cols) + c, mode);
                    }
                }
            }

            WalkClipped(ring, closed: true, (row, col) => ApplyAvoidZoneCell((row * _cols) + col, mode));
        }

        private void MarkAvoidZoneCircle(GeoPosition center, double radiusMeters, RouteAvoidZoneMode mode)
        {
            var centres = _grid.Centres;
            var effectiveRadius = radiusMeters + (_grid.CellMeters * 0.5);
            var dLat = effectiveRadius / PassageGeodesy.MetersPerDegreeLatitude;
            var maxAbsLat = Math.Min(89.9, Math.Max(Math.Abs(center.Latitude - dLat), Math.Abs(center.Latitude + dLat)));
            var dLon = dLat / Math.Max(0.01, Math.Cos(maxAbsLat * Math.PI / 180));

            var r0 = Math.Max(0, (int)Math.Floor((center.Latitude - dLat - centres.South) / centres.LatitudeStep));
            var r1 = Math.Min(_rows - 1, (int)Math.Ceiling((center.Latitude + dLat - centres.South) / centres.LatitudeStep));
            if (r0 > r1)
            {
                return;
            }

            int c0, c1;
            if (dLon >= 180)
            {
                c0 = 0;
                c1 = _cols - 1;
            }
            else
            {
                var lonOffset = (((center.Longitude - centres.West) + 540) % 360) - 180;
                if (lonOffset + dLon < 0)
                {
                    lonOffset += 360;
                }

                c0 = Math.Max(0, (int)Math.Floor((lonOffset - dLon) / centres.LongitudeStep));
                c1 = Math.Min(_cols - 1, (int)Math.Ceiling((lonOffset + dLon) / centres.LongitudeStep));
            }

            if (c0 > c1)
            {
                return;
            }

            for (var r = r0; r <= r1; r++)
            {
                for (var c = c0; c <= c1; c++)
                {
                    if (PassageGeodesy.GreatCircleDistanceMeters(center, centres.PositionAt(r, c)) <= effectiveRadius)
                    {
                        ApplyAvoidZoneCell((r * _cols) + c, mode);
                    }
                }
            }
        }

        private void ApplyAvoidZoneCell(int index, RouteAvoidZoneMode mode)
        {
            if (mode == RouteAvoidZoneMode.Hard)
            {
                if (_berth[index])
                {
                    SetPenalty(index, BerthBlockedPenalty);
                }
                else
                {
                    if (_grid.Classes[index] == NavigabilityCellClass.Navigable)
                    {
                        SetBlockFlag(index, BlockFlags.AvoidZone);
                    }

                    _passable[index] = false;
                }
            }
            else
            {
                SetPenalty(index, SoftAvoidZonePenalty);
            }
        }

        private void ApplyWeather(
            IRouteWeatherSource? weatherSource,
            IReadOnlyList<IRouteCyclone>? cyclones,
            DateTimeOffset at,
            CancellationToken cancellationToken)
        {
            if (_request.Weather is not { } weather)
            {
                return;
            }

            var end = weather.ForecastEnd is { } fe && fe > at ? fe : at;
            var sampleTimes = BuildWeatherSampleTimes(at, end);

            if (weatherSource is not null)
            {
                ApplyWeatherGrids(weatherSource, weather, sampleTimes, cancellationToken);
            }

            if (cyclones is { Count: > 0 })
            {
                ApplyCyclones(cyclones, weather, sampleTimes, cancellationToken);
            }
        }

        private void ApplyWeatherGrids(
            IRouteWeatherSource weatherSource,
            RoutePlanWeather weather,
            DateTimeOffset[] sampleTimes,
            CancellationToken cancellationToken)
        {
            double? maxWindMps = weather.MaxWindKnots is { } wk && weatherSource.Carries(WeatherQuantity.WindSpeed)
                ? Speed.FromKnots(wk).TotalMetresPerSecond
                : null;
            double? maxWaveM = weather.MaxWaveHeightMeters is { } wh && weatherSource.Carries(WeatherQuantity.SignificantWaveHeight)
                ? wh
                : null;
            if (maxWindMps is null && maxWaveM is null)
            {
                return;
            }

            var stride = WeatherBlockStride();
            var centres = _grid.Centres;
            for (var r0 = 0; r0 < _rows; r0 += stride)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var r1 = Math.Min(_rows - 1, r0 + stride - 1);
                var rMid = (r0 + r1) / 2;
                for (var c0 = 0; c0 < _cols; c0 += stride)
                {
                    var c1 = Math.Min(_cols - 1, c0 + stride - 1);
                    if (!BlockHasPassableCell(r0, r1, c0, c1))
                    {
                        continue;
                    }

                    var pos = centres.PositionAt(rMid, (c0 + c1) / 2);
                    var exceeds = (maxWindMps is { } windLimit
                        && ExceedsWeatherLimit(weatherSource.Locate(pos, WeatherQuantity.WindSpeed), windLimit, sampleTimes))
                        || (maxWaveM is { } waveLimit
                            && ExceedsWeatherLimit(weatherSource.Locate(pos, WeatherQuantity.SignificantWaveHeight), waveLimit, sampleTimes));
                    if (!exceeds)
                    {
                        continue;
                    }

                    for (var r = r0; r <= r1; r++)
                    {
                        var rowBase = r * _cols;
                        for (var c = c0; c <= c1; c++)
                        {
                            var idx = rowBase + c;
                            if (_passable[idx])
                            {
                                SetPenalty(idx, WeatherPenalty);
                            }
                        }
                    }
                }
            }
        }

        private void ApplyCyclones(
            IReadOnlyList<IRouteCyclone> cyclones,
            RoutePlanWeather weather,
            DateTimeOffset[] sampleTimes,
            CancellationToken cancellationToken)
        {
            var tc = weather.Cyclones ?? TropicalCycloneCheckSettings.Default;
            var testedRadii = tc.TestedRadii;
            var mustReviewInside = tc.EffectiveMustReviewInside;
            var centres = _grid.Centres;
            var gridMid = centres.PositionAt(_rows / 2, _cols / 2);
            var gridHalfDiag = Math.Sqrt(((double)_rows * _rows) + ((double)_cols * _cols)) * 0.5 * _grid.CellMeters;
            var nearbyThreshold = gridHalfDiag + WeatherCheckOptions.Default.CycloneNearbyMeters;

            foreach (var cyclone in cyclones)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (cyclone.Track.Count > 0)
                {
                    var nearby = false;
                    foreach (var p in cyclone.Track)
                    {
                        if (PassageGeodesy.GreatCircleDistanceMeters(gridMid, p) <= nearbyThreshold)
                        {
                            nearby = true;
                            break;
                        }
                    }

                    if (!nearby)
                    {
                        continue;
                    }
                }

                var snapshots = new List<RouteCycloneAt>(sampleTimes.Length);
                var anyInForecast = false;
                foreach (var t in sampleTimes)
                {
                    if (cyclone.At(t) is { } snap)
                    {
                        snapshots.Add(snap);
                        if (t >= cyclone.ForecastStart && t <= cyclone.ForecastEnd)
                        {
                            anyInForecast = true;
                        }
                    }
                }

                if (snapshots.Count == 0)
                {
                    continue;
                }

                foreach (var snap in snapshots)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    foreach (var radius in testedRadii)
                    {
                        if (snap.RadiiOf(radius) is not { } extent || !(extent.MaximumNauticalMiles > 0))
                        {
                            continue;
                        }

                        var hardBlock = mustReviewInside is { } m && radius >= m;
                        MarkCycloneRadii(snap.Centre, extent, hardBlock, cancellationToken);
                    }
                }

                if (anyInForecast)
                {
                    var stride = WeatherBlockStride();
                    for (var r0 = 0; r0 < _rows; r0 += stride)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var r1 = Math.Min(_rows - 1, r0 + stride - 1);
                        var rMid = (r0 + r1) / 2;
                        for (var c0 = 0; c0 < _cols; c0 += stride)
                        {
                            var c1 = Math.Min(_cols - 1, c0 + stride - 1);
                            if (!BlockHasPassableCell(r0, r1, c0, c1))
                            {
                                continue;
                            }

                            if (!cyclone.InCone(centres.PositionAt(rMid, (c0 + c1) / 2)))
                            {
                                continue;
                            }

                            for (var r = r0; r <= r1; r++)
                            {
                                var rowBase = r * _cols;
                                for (var c = c0; c <= c1; c++)
                                {
                                    var idx = rowBase + c;
                                    if (_passable[idx])
                                    {
                                        SetPenalty(idx, CycloneConePenalty);
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        private void MarkCycloneRadii(
            GeoPosition centre,
            RouteCycloneRadii extent,
            bool hardBlock,
            CancellationToken cancellationToken)
        {
            var centres = _grid.Centres;
            var halfCell = _grid.CellMeters * 0.5;
            var maxMeters = (extent.MaximumNauticalMiles * PassageGeodesy.MetersPerNauticalMile) + halfCell;
            var minMeters = Math.Min(
                Math.Min(extent.NortheastNauticalMiles, extent.SoutheastNauticalMiles),
                Math.Min(extent.SouthwestNauticalMiles, extent.NorthwestNauticalMiles)) * PassageGeodesy.MetersPerNauticalMile;

            var dLat = maxMeters / PassageGeodesy.MetersPerDegreeLatitude;
            var maxAbsLat = Math.Min(89.9, Math.Max(Math.Abs(centre.Latitude - dLat), Math.Abs(centre.Latitude + dLat)));
            var dLon = dLat / Math.Max(0.01, Math.Cos(maxAbsLat * Math.PI / 180));

            var r0 = Math.Max(0, (int)Math.Floor((centre.Latitude - dLat - centres.South) / centres.LatitudeStep));
            var r1 = Math.Min(_rows - 1, (int)Math.Ceiling((centre.Latitude + dLat - centres.South) / centres.LatitudeStep));
            if (r0 > r1)
            {
                return;
            }

            int c0, c1;
            if (dLon >= 180)
            {
                c0 = 0;
                c1 = _cols - 1;
            }
            else
            {
                var lonOffset = (((centre.Longitude - centres.West) + 540) % 360) - 180;
                if (lonOffset + dLon < 0)
                {
                    lonOffset += 360;
                }

                c0 = Math.Max(0, (int)Math.Floor((lonOffset - dLon) / centres.LongitudeStep));
                c1 = Math.Min(_cols - 1, (int)Math.Ceiling((lonOffset + dLon) / centres.LongitudeStep));
            }

            if (c0 > c1)
            {
                return;
            }

            const int block = 16;
            for (var br0 = r0; br0 <= r1; br0 += block)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var br1 = Math.Min(r1, br0 + block - 1);
                var brMid = (br0 + br1) / 2;
                for (var bc0 = c0; bc0 <= c1; bc0 += block)
                {
                    var bc1 = Math.Min(c1, bc0 + block - 1);
                    var blockRows = br1 - br0 + 1;
                    var blockCols = bc1 - bc0 + 1;
                    var blockHalfDiag = Math.Sqrt(((double)blockRows * blockRows) + ((double)blockCols * blockCols)) * 0.5 * _grid.CellMeters;
                    var dMid = Wgs84Geodesy.GeodesicDistanceMetres(centre, centres.PositionAt(brMid, (bc0 + bc1) / 2));
                    if (dMid > maxMeters + blockHalfDiag + _grid.CellMeters)
                    {
                        continue;
                    }

                    if (minMeters > 0 && dMid + blockHalfDiag < minMeters)
                    {
                        for (var r = br0; r <= br1; r++)
                        {
                            var rowBase = r * _cols;
                            for (var c = bc0; c <= bc1; c++)
                            {
                                ApplyCycloneCell(rowBase + c, hardBlock);
                            }
                        }

                        continue;
                    }

                    for (var r = br0; r <= br1; r++)
                    {
                        var rowBase = r * _cols;
                        for (var c = bc0; c <= bc1; c++)
                        {
                            var pos = centres.PositionAt(r, c);
                            var dist = Wgs84Geodesy.GeodesicDistanceMetres(centre, pos);
                            var inside = dist > 0
                                ? dist <= (extent.ExtentToward(Wgs84Geodesy.GeodesicInitialBearingDegrees(centre, pos)) * PassageGeodesy.MetersPerNauticalMile) + halfCell
                                : extent.MaximumNauticalMiles > 0;
                            if (inside)
                            {
                                ApplyCycloneCell(rowBase + c, hardBlock);
                            }
                        }
                    }
                }
            }
        }

        private void ApplyCycloneCell(int index, bool hardBlock)
        {
            if (hardBlock)
            {
                if (_berth[index])
                {
                    SetPenalty(index, BerthBlockedPenalty);
                }
                else
                {
                    if (_grid.Classes[index] == NavigabilityCellClass.Navigable)
                    {
                        SetBlockFlag(index, BlockFlags.WeatherOrCyclone);
                    }

                    _passable[index] = false;
                }
            }
            else if (_passable[index])
            {
                SetPenalty(index, CycloneSoftRadiusPenalty);
            }
        }

        private int WeatherBlockStride()
        {
            const double targetStepMeters = 1_000;
            const double maxBlocks = 1_600;
            var byMeters = Math.Max(1, (int)Math.Round(targetStepMeters / _grid.CellMeters));
            var byGrid = Math.Max(1, Math.Min(_rows, _cols) / 8);
            var stride = Math.Min(byMeters, byGrid);
            var minForCap = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(((double)_rows * _cols) / maxBlocks)));
            return Math.Max(stride, minForCap);
        }

        private bool BlockHasPassableCell(int r0, int r1, int c0, int c1)
        {
            for (var r = r0; r <= r1; r++)
            {
                var rowBase = r * _cols;
                for (var c = c0; c <= c1; c++)
                {
                    if (_passable[rowBase + c])
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static DateTimeOffset[] BuildWeatherSampleTimes(DateTimeOffset start, DateTimeOffset end)
        {
            if (end <= start)
            {
                return [start];
            }

            const int maxSteps = 24;
            var span = end - start;
            var step = TimeSpan.FromTicks(Math.Max(TimeSpan.FromHours(1).Ticks, (span.Ticks + maxSteps - 1) / maxSteps));
            var times = new List<DateTimeOffset>();
            for (var t = start; t < end; t += step)
            {
                times.Add(t);
            }

            times.Add(end);
            return [.. times];
        }

        private static bool ExceedsWeatherLimit(IReadOnlyList<IRouteWeatherSeries> series, double limitSi, DateTimeOffset[] times)
        {
            if (series.Count == 0)
            {
                return false;
            }

            foreach (var time in times)
            {
                foreach (var s in series)
                {
                    if (WeatherCheck.Nearest(s, time) is not { } index)
                    {
                        continue;
                    }

                    if (s.ValueAt(index) is { } value && double.IsFinite(value))
                    {
                        if (value > limitSi)
                        {
                            return true;
                        }

                        break;
                    }
                }
            }

            return false;
        }

        private void ApplyAreaCell(int index, AreaAction action)
        {
            if (action == AreaAction.HardBlock)
            {
                if (_berth[index])
                {
                    SetPenalty(index, BerthBlockedPenalty);
                }
                else
                {
                    if (_grid.Classes[index] == NavigabilityCellClass.Navigable)
                    {
                        SetBlockFlag(index, BlockFlags.ProhibitedArea);
                    }

                    _passable[index] = false;
                }
            }
            else if (action == AreaAction.SoftAvoid)
            {
                SetPenalty(index, SoftAvoidPenalty);
            }
        }

        private void SetBlockFlag(int index, BlockFlags flag)
        {
            _blockedBy ??= new BlockFlags[_rows * _cols];
            _blockedBy[index] |= flag;
        }

        private void SetPenalty(int index, float value)
        {
            if (_penalty is null)
            {
                _penalty = new float[_rows * _cols];
                Array.Fill(_penalty, 1f);
            }

            if (value > _penalty[index])
            {
                _penalty[index] = value;
            }
        }

        private void MarkSurfaceInterior(
            SurfacePart surface,
            RouteChartCell? cell,
            RouteChartCell[]? finerCells,
            AreaAction action,
            float? fixedPenalty)
        {
            var ring = surface.ExteriorRing;
            var centres = _grid.Centres;
            double south = double.MaxValue, north = double.MinValue, west = double.MaxValue, east = double.MinValue;
            foreach (var p in ring)
            {
                south = Math.Min(south, p.Latitude);
                north = Math.Max(north, p.Latitude);
                var lon = centres.West + ((((p.Longitude - centres.West) + 540) % 360) - 180);
                west = Math.Min(west, lon);
                east = Math.Max(east, lon);
            }

            var r0 = Math.Max(0, (int)Math.Ceiling(((south - centres.South) / centres.LatitudeStep) - 1e-9));
            var r1 = Math.Min(_rows - 1, (int)Math.Floor(((north - centres.South) / centres.LatitudeStep) + 1e-9));
            var c0 = Math.Max(0, (int)Math.Ceiling(((west - centres.West) / centres.LongitudeStep) - 1e-9));
            var c1 = Math.Min(_cols - 1, (int)Math.Floor(((east - centres.West) / centres.LongitudeStep) + 1e-9));
            for (var r = r0; r <= r1; r++)
            {
                for (var c = c0; c <= c1; c++)
                {
                    var centre = centres.PositionAt(r, c);
                    if (!GeoGeometry.Contains(surface, centre) || IsSuperseded(cell, finerCells, centre))
                    {
                        continue;
                    }

                    var index = (r * _cols) + c;
                    if (fixedPenalty is { } penalty)
                    {
                        SetPenalty(index, penalty);
                    }
                    else
                    {
                        ApplyAreaCell(index, action);
                    }
                }
            }
        }

        // Walks each segment of a ring or curve clipped to the grid's bounds,
        // visiting every cell it passes through at a third of a cell step.
        private void WalkClipped(IReadOnlyList<GeoPosition> line, bool closed, Action<int, int> visit)
        {
            var centres = _grid.Centres;
            var minLat = centres.South - centres.LatitudeStep;
            var maxLat = centres.South + (_rows * centres.LatitudeStep);
            var minLon = -centres.LongitudeStep;
            var maxLon = _cols * centres.LongitudeStep;
            var latStep3 = centres.LatitudeStep / 3;
            var lonStep3 = centres.LongitudeStep / 3;
            int lastRow = -1, lastCol = -1;

            var segments = closed && line.Count >= 3 && !line[0].Equals(line[^1]) ? line.Count : line.Count - 1;
            for (var k = 0; k < segments; k++)
            {
                var a = line[k];
                var b = line[(k + 1) % line.Count];
                var aLon = (((a.Longitude - centres.West) + 540) % 360) - 180;
                var dLon = (((b.Longitude - a.Longitude) + 540) % 360) - 180;
                var dLat = b.Latitude - a.Latitude;

                var t0 = 0.0;
                var t1 = 1.0;
                if (!ClipAxis(a.Latitude, dLat, minLat, maxLat, ref t0, ref t1)
                    || !ClipAxis(aLon, dLon, minLon, maxLon, ref t0, ref t1))
                {
                    continue;
                }

                var span = t1 - t0;
                var n = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(dLat) * span / latStep3, Math.Abs(dLon) * span / lonStep3)));
                for (var s = 0; s <= n; s++)
                {
                    var t = t0 + (span * s / n);
                    var lat = a.Latitude + (dLat * t);
                    var lon = aLon + (dLon * t);
                    var row = (int)Math.Floor(((lat - centres.South) / centres.LatitudeStep) + 0.5);
                    var col = (int)Math.Floor((lon / centres.LongitudeStep) + 0.5);
                    if (row >= 0 && col >= 0 && row < _rows && col < _cols && (row != lastRow || col != lastCol))
                    {
                        lastRow = row;
                        lastCol = col;
                        visit(row, col);
                    }
                }
            }
        }

        private static bool ClipAxis(double origin, double delta, double min, double max, ref double t0, ref double t1)
        {
            if (delta == 0)
            {
                return origin >= min && origin <= max;
            }

            var ta = (min - origin) / delta;
            var tb = (max - origin) / delta;
            if (ta > tb)
            {
                (ta, tb) = (tb, ta);
            }

            t0 = Math.Max(t0, ta);
            t1 = Math.Min(t1, tb);
            return t0 <= t1;
        }

        private static bool IsSuperseded(RouteChartCell? cell, RouteChartCell[]? finerCells, GeoPosition position)
        {
            if (cell is null || finerCells is null || finerCells.Length == 0)
            {
                return false;
            }

            foreach (var finer in finerCells)
            {
                if (finer.Covers(position))
                {
                    return cell.Covers(position);
                }
            }

            return false;
        }

        private static AreaAction ClassifyArea(RouteArea area, RoutePlanAvoidance avoid)
        {
            // S-101 MustReview areas (#1127, #1964): entry prohibited (7),
            // area to be avoided (14), and traffic separation zones.
            if (area.Product == RouteAreaProduct.S101
                && (area.Restrictions.Contains(7)
                    || area.Restrictions.Contains(14)
                    || area.Kind == RouteAreaKind.SeparationZone
                    || area.AreaKind is RouteAreaKinds.TrafficSeparationZone or RouteAreaKinds.AreaToBeAvoided))
            {
                return AreaAction.HardBlock;
            }

            if (area.Product == RouteAreaProduct.S122 || area.Kind == RouteAreaKind.MarineProtectedArea)
            {
                return avoid.HasFlag(RoutePlanAvoidance.ProtectedAreas) ? AreaAction.SoftAvoid : AreaAction.None;
            }

            if (area.Kind == RouteAreaKind.CautionArea || area.AreaKind == RouteAreaKinds.CautionArea)
            {
                return avoid.HasFlag(RoutePlanAvoidance.CautionAreas) ? AreaAction.SoftAvoid : AreaAction.None;
            }

            if (area.Kind == RouteAreaKind.AnchorageArea || area.AreaKind == RouteAreaKinds.AnchorageArea)
            {
                return avoid.HasFlag(RoutePlanAvoidance.Anchorages) ? AreaAction.SoftAvoid : AreaAction.None;
            }

            if (area.Kind is RouteAreaKind.RestrictedArea or RouteAreaKind.MilitaryPracticeArea
                or RouteAreaKind.OffshoreProductionArea or RouteAreaKind.SeaplaneLandingArea
                or RouteAreaKind.MarineFarm or RouteAreaKind.Other)
            {
                return avoid.HasFlag(RoutePlanAvoidance.RestrictedAreas) ? AreaAction.SoftAvoid : AreaAction.None;
            }

            return AreaAction.None;
        }

        private static int? EffectiveAreaKind(RouteArea area)
        {
            if (area.AreaKind is { } kind)
            {
                return kind;
            }

            if (area.Product != RouteAreaProduct.S101)
            {
                return null;
            }

            return RouteAreaKinds.Of(area.FeatureType, area.Restrictions, area.Categories) ?? area.Kind switch
            {
                RouteAreaKind.SeparationZone => RouteAreaKinds.TrafficSeparationZone,
                RouteAreaKind.InshoreTrafficZone => RouteAreaKinds.InshoreTrafficZone,
                RouteAreaKind.RestrictedArea => area.Restrictions.Contains(14) ? RouteAreaKinds.AreaToBeAvoided : area.Categories.Contains(28) ? RouteAreaKinds.ParticularlySensitiveSeaArea : RouteAreaKinds.RestrictedArea,
                RouteAreaKind.CautionArea => RouteAreaKinds.CautionArea,
                RouteAreaKind.OffshoreProductionArea => RouteAreaKinds.OffshoreProductionArea,
                RouteAreaKind.MilitaryPracticeArea => RouteAreaKinds.MilitaryPracticeArea,
                RouteAreaKind.SeaplaneLandingArea => RouteAreaKinds.SeaplaneLandingArea,
                RouteAreaKind.SubmarineTransitLane => RouteAreaKinds.SubmarineTransitLane,
                RouteAreaKind.AnchorageArea => RouteAreaKinds.AnchorageArea,
                RouteAreaKind.MarineFarm => RouteAreaKinds.MarineFarm,
                _ => null,
            };
        }

        // Checks that replacing a -> mid -> b with a -> b does not cross an impassable
        // obstacle enclosed inside the triangle (a, mid, b).
        public bool HomotopicShortcut(int a, int mid, int b)
        {
            int ar = a / _cols, ac = a % _cols;
            int br = b / _cols, bc = b % _cols;
            int mr = mid / _cols, mc = mid % _cols;
            ReadOnlySpan<double> samples = [0.25, 0.5, 0.75];
            foreach (var t in samples)
            {
                var tr = (int)Math.Round(ar + ((br - ar) * t));
                var tc = (int)Math.Round(ac + ((bc - ac) * t));
                if (!PassableLine(mr, mc, tr, tc))
                {
                    return false;
                }
            }

            return true;
        }

        private bool PassableLine(int ar, int ac, int br, int bc)
        {
            var n = (int)Math.Ceiling(Math.Max(Math.Abs(br - ar), Math.Abs(bc - ac)) * 2.0);
            for (var k = 0; k <= n; k++)
            {
                var t = n == 0 ? 0 : (double)k / n;
                var r = (int)Math.Round(ar + ((br - ar) * t));
                var c = (int)Math.Round(ac + ((bc - ac) * t));
                if (!_passable[(r * _cols) + c])
                {
                    return false;
                }
            }

            return true;
        }

        private bool MarkPreferred()
        {
            var any = false;
            foreach (var surface in _request.PreferredAreas)
            {
                any |= MarkSurface(surface);
            }

            var step = Math.Min(_grid.Centres.LatitudeStep, _grid.Centres.LongitudeStep) / 3;
            foreach (var line in _request.PreferredLines)
            {
                for (var k = 0; k + 1 < line.Count; k++)
                {
                    var p = line[k];
                    var q = line[k + 1];
                    var n = (int)Math.Ceiling(Math.Max(Math.Abs(q.Latitude - p.Latitude), Math.Abs(q.Longitude - p.Longitude)) / step);
                    for (var s = 0; s <= n; s++)
                    {
                        var t = n == 0 ? 0 : (double)s / n;
                        var at = new GeoPosition(p.Latitude + ((q.Latitude - p.Latitude) * t), p.Longitude + ((q.Longitude - p.Longitude) * t));
                        if (_grid.CellAt(at) is not { } cell)
                        {
                            continue;
                        }

                        // A track is a line: a band a cell either side of it.
                        for (var dr = -1; dr <= 1; dr++)
                        {
                            for (var dc = -1; dc <= 1; dc++)
                            {
                                int r = cell.Row + dr, c = cell.Column + dc;
                                if (r >= 0 && c >= 0 && r < _rows && c < _cols)
                                {
                                    _preferred[(r * _cols) + c] = true;
                                    any = true;
                                }
                            }
                        }
                    }
                }
            }

            return any;
        }

        private bool MarkSurface(SurfacePart surface)
        {
            if (!TryCellBounds(surface, out var r0, out var r1, out var c0, out var c1))
            {
                return false;
            }

            var centres = _grid.Centres;
            var any = false;
            for (var r = r0; r <= r1; r++)
            {
                for (var c = c0; c <= c1; c++)
                {
                    if (GeoGeometry.Contains(surface, centres.PositionAt(r, c)))
                    {
                        _preferred[(r * _cols) + c] = true;
                        any = true;
                    }
                }
            }

            return any;
        }

        private bool MarkDirectedLanes()
        {
            if (_request.DirectedLanes is not { Count: > 0 } lanes)
            {
                return false;
            }

            var centres = _grid.Centres;
            var any = false;
            foreach (var lane in lanes)
            {
                if (!TryCellBounds(lane.Surface, out var r0, out var r1, out var c0, out var c1))
                {
                    continue;
                }

                var radians = lane.OrientationDegrees * (Math.PI / 180);
                var east = (float)Math.Sin(radians);
                var north = (float)Math.Cos(radians);
                for (var r = r0; r <= r1; r++)
                {
                    for (var c = c0; c <= c1; c++)
                    {
                        if (GeoGeometry.Contains(lane.Surface, centres.PositionAt(r, c)))
                        {
                            _laneEast ??= new float[_rows * _cols];
                            _laneNorth ??= new float[_rows * _cols];
                            var i = (r * _cols) + c;
                            _laneEast[i] = east;
                            _laneNorth[i] = north;
                            any = true;
                        }
                    }
                }
            }

            return any;
        }

        private bool TryCellBounds(SurfacePart surface, out int r0, out int r1, out int c0, out int c1)
        {
            var ring = surface.ExteriorRing;
            if (ring.Count < 3)
            {
                r0 = r1 = c0 = c1 = 0;
                return false;
            }

            double south = double.MaxValue, north = double.MinValue, west = double.MaxValue, east = double.MinValue;
            foreach (var p in ring)
            {
                south = Math.Min(south, p.Latitude);
                north = Math.Max(north, p.Latitude);
                west = Math.Min(west, p.Longitude);
                east = Math.Max(east, p.Longitude);
            }

            var centres = _grid.Centres;
            r0 = Math.Max(0, (int)Math.Ceiling((south - centres.South) / centres.LatitudeStep));
            r1 = Math.Min(_rows - 1, (int)Math.Floor((north - centres.South) / centres.LatitudeStep));
            c0 = Math.Max(0, (int)Math.Ceiling((west - centres.West) / centres.LongitudeStep));
            c1 = Math.Min(_cols - 1, (int)Math.Floor((east - centres.West) / centres.LongitudeStep));
            return r0 <= r1 && c0 <= c1;
        }

        private enum BlockCause : byte
        {
            Land,
            Shoal,
            Uncharted,
            HazardOrStructure,
            BridgeClearance,
            ProhibitedArea,
            AvoidZone,
            WeatherOrCyclone,
            ClearanceTooWide,
        }

        public RoutePlanBlockage? DiagnoseBlockage(GeoPosition a, GeoPosition b, RouteCheckSources sources, CancellationToken cancellationToken)
        {
            if (CellOf(a) is not { } start || CellOf(b) is not { } end)
            {
                return null;
            }

            var count = _rows * _cols;
            var side = new byte[count];
            var queue = new int[count];
            FloodReachable(start, 1, side, queue, reverse: false, cancellationToken);
            if (side[end] == 1)
            {
                // Both ends are connected on this grid; let a finer grid diagnose if available.
                return null;
            }

            FloodReachable(end, 2, side, queue, reverse: true, cancellationToken);

            var boundaryFrom = CollectBoundary(side, 1);
            if (boundaryFrom.Count == 0)
            {
                return null;
            }

            var parent = new int[count];
            var dist = new int[count];
            var hitV = FindBarrierCrossing(side, boundaryFrom, queue, parent, dist, waterOnly: true, cancellationToken);
            if (hitV < 0)
            {
                hitV = FindBarrierCrossing(side, boundaryFrom, queue, parent, dist, waterOnly: false, cancellationToken);
            }

            if (hitV < 0)
            {
                return null;
            }

            // Reconstruct the shortest crossing path u -> ... -> v.
            var crossing = new List<int>();
            var u = -1;
            for (var k = hitV; k != -1; k = parent[k])
            {
                if (side[k] == 1)
                {
                    u = k;
                    break;
                }

                if (k != hitV)
                {
                    crossing.Add(k);
                }
            }

            if (u < 0)
            {
                return null;
            }

            crossing.Reverse();
            var barrierCells = new List<int>(crossing.Count);
            foreach (var cell in crossing)
            {
                if (!_passable[cell])
                {
                    barrierCells.Add(cell);
                }
            }

            if (barrierCells.Count == 0)
            {
                // Only happens if directed lanes separated otherwise passable cells.
                return new RoutePlanBlockage(
                    "prohibited_area",
                    Centre(crossing.Count > 0 ? crossing[crossing.Count / 2] : u),
                    Centre(u),
                    Centre(hitV));
            }

            var classes = _grid.Classes;
            List<int>? hazardCells = null;
            foreach (var cell in barrierCells)
            {
                if (classes[cell] == NavigabilityCellClass.Hazard)
                {
                    hazardCells ??= [];
                    hazardCells.Add(cell);
                }
            }

            HashSet<int>? overheadCells = null;
            HashSet<int>? nonOverheadHazardCells = null;
            if (hazardCells is not null && _request.SafetyHeightMeters is not null && sources.Charts is { } charts)
            {
                (overheadCells, nonOverheadHazardCells) = _grid.ClassifyHazardCells(charts, hazardCells, cancellationToken);
            }

            var causes = new HashSet<BlockCause>();
            var nonClearanceCells = new List<int>(barrierCells.Count);
            List<int>? unchartedBarrierCells = null;
            foreach (var cell in barrierCells)
            {
                var cellCauses = ClassifyBarrierCell(cell, overheadCells, nonOverheadHazardCells);
                var onlyClearance = true;
                foreach (var cause in cellCauses)
                {
                    causes.Add(cause);
                    if (cause != BlockCause.ClearanceTooWide)
                    {
                        onlyClearance = false;
                    }

                    if (cause == BlockCause.Uncharted)
                    {
                        unchartedBarrierCells ??= [];
                        unchartedBarrierCells.Add(cell);
                    }
                }

                if (!onlyClearance)
                {
                    nonClearanceCells.Add(cell);
                }
            }

            // ClearanceMeters > 0 creates a halo of clearance-blocked navigable cells
            // around every real obstacle; ignore that halo when a real obstacle blocks the crossing.
            if (causes.Count > 1 && causes.Contains(BlockCause.ClearanceTooWide))
            {
                causes.Remove(BlockCause.ClearanceTooWide);
            }

            var primaryCells = nonClearanceCells.Count > 0 ? nonClearanceCells : barrierCells;
            var kind = causes.Count == 1
                ? CauseKind(causes.First())
                : "mixed";

            var location = Centre(primaryCells[primaryCells.Count / 2]);
            var closestFrom = Centre(u);
            var closestTo = Centre(hitV);

            double? controllingDepthMeters = null;
            if (causes.Contains(BlockCause.Shoal))
            {
                if (FindShoalControllingDepth(side, boundaryFrom, cancellationToken) is { } saddle)
                {
                    controllingDepthMeters = Math.Round(saddle.ControllingDepth, 2);
                    if (kind == "shoal_bar")
                    {
                        location = Centre(saddle.SaddleCell);
                        closestFrom = Centre(saddle.FromCell);
                        closestTo = Centre(saddle.ToCell);
                    }
                }
                else
                {
                    var depths = _grid.LeastDepths;
                    float? minShoal = null;
                    foreach (var cell in barrierCells)
                    {
                        if (classes[cell] == NavigabilityCellClass.Shoal && !float.IsNaN(depths[cell]))
                        {
                            minShoal = minShoal is { } cur ? Math.Min(cur, depths[cell]) : depths[cell];
                        }
                    }

                    if (minShoal is { } d)
                    {
                        controllingDepthMeters = Math.Round(d, 2);
                    }
                }
            }

            BoundingBox? gapExtent = null;
            if (causes.Contains(BlockCause.Uncharted) && unchartedBarrierCells is { Count: > 0 })
            {
                gapExtent = ComputeUnchartedGapExtent(side, unchartedBarrierCells, queue, cancellationToken);
            }

            return new RoutePlanBlockage(kind, location, closestFrom, closestTo, controllingDepthMeters, gapExtent);
        }

        private void FloodReachable(int seed, byte marker, byte[] side, int[] queue, bool reverse, CancellationToken cancellationToken)
        {
            if (side[seed] != 0)
            {
                return;
            }

            side[seed] = marker;
            int head = 0, tail = 0;
            queue[tail++] = seed;
            var laneEast = _laneEast;
            var laneNorth = _laneNorth;
            var dirSign = reverse ? -1.0 : 1.0;
            var steps = 0;
            ReadOnlySpan<(int Dr, int Dc)> dirs = [(1, 0), (-1, 0), (0, 1), (0, -1)];
            while (head < tail)
            {
                if ((++steps & 0xFFFF) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var i = queue[head++];
                int r = i / _cols, c = i % _cols;
                foreach (var (dr, dc) in dirs)
                {
                    int nr = r + dr, nc = c + dc;
                    if (nr < 0 || nc < 0 || nr >= _rows || nc >= _cols)
                    {
                        continue;
                    }

                    var j = (nr * _cols) + nc;
                    if (side[j] != 0 || !_passable[j])
                    {
                        continue;
                    }

                    if (laneEast is not null && laneNorth is not null && !_berth[j])
                    {
                        var le = laneEast[j];
                        var ln = laneNorth[j];
                        if ((le != 0 || ln != 0) && ((dirSign * dc * le) + (dirSign * dr * ln)) <= LaneOpposingDot)
                        {
                            continue;
                        }
                    }

                    side[j] = marker;
                    queue[tail++] = j;
                }
            }
        }

        private List<int> CollectBoundary(byte[] side, byte marker)
        {
            var boundary = new List<int>();
            ReadOnlySpan<(int Dr, int Dc)> dirs = [(1, 0), (-1, 0), (0, 1), (0, -1)];
            for (var r = 0; r < _rows; r++)
            {
                var rowBase = r * _cols;
                for (var c = 0; c < _cols; c++)
                {
                    var i = rowBase + c;
                    if (side[i] != marker)
                    {
                        continue;
                    }

                    foreach (var (dr, dc) in dirs)
                    {
                        int nr = r + dr, nc = c + dc;
                        if (nr >= 0 && nc >= 0 && nr < _rows && nc < _cols && side[(nr * _cols) + nc] != marker)
                        {
                            boundary.Add(i);
                            break;
                        }
                    }
                }
            }

            return boundary;
        }

        private int FindBarrierCrossing(
            byte[] side,
            List<int> boundaryFrom,
            int[] queue,
            int[] parent,
            int[] dist,
            bool waterOnly,
            CancellationToken cancellationToken)
        {
            Array.Fill(parent, -1);
            Array.Fill(dist, -1);
            int head = 0, tail = 0;
            foreach (var u in boundaryFrom)
            {
                dist[u] = 0;
                queue[tail++] = u;
            }

            var classes = _grid.Classes;
            var steps = 0;
            ReadOnlySpan<(int Dr, int Dc)> dirs = [(1, 0), (-1, 0), (0, 1), (0, -1)];
            while (head < tail)
            {
                if ((++steps & 0xFFFF) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var i = queue[head++];
                var nextDist = dist[i] + 1;
                int r = i / _cols, c = i % _cols;
                foreach (var (dr, dc) in dirs)
                {
                    int nr = r + dr, nc = c + dc;
                    if (nr < 0 || nc < 0 || nr >= _rows || nc >= _cols)
                    {
                        continue;
                    }

                    var j = (nr * _cols) + nc;
                    if (side[j] == 1)
                    {
                        continue;
                    }

                    if (side[j] == 2)
                    {
                        parent[j] = i;
                        return j;
                    }

                    if (dist[j] != -1)
                    {
                        continue;
                    }

                    if (waterOnly && classes[j] is NavigabilityCellClass.Land or NavigabilityCellClass.Uncharted or NavigabilityCellClass.NoDepth)
                    {
                        continue;
                    }

                    dist[j] = nextDist;
                    parent[j] = i;
                    queue[tail++] = j;
                }
            }

            return -1;
        }

        private List<BlockCause> ClassifyBarrierCell(int cell, HashSet<int>? overheadCells, HashSet<int>? nonOverheadHazardCells)
        {
            var result = new List<BlockCause>(2);
            switch (_grid.Classes[cell])
            {
                case NavigabilityCellClass.Land:
                    result.Add(BlockCause.Land);
                    break;
                case NavigabilityCellClass.Shoal:
                    result.Add(BlockCause.Shoal);
                    break;
                case NavigabilityCellClass.Uncharted:
                case NavigabilityCellClass.NoDepth:
                    result.Add(BlockCause.Uncharted);
                    break;
                case NavigabilityCellClass.Hazard:
                    var isOverhead = overheadCells is not null && overheadCells.Contains(cell);
                    var isNonOverhead = nonOverheadHazardCells is not null && nonOverheadHazardCells.Contains(cell);
                    if (isOverhead)
                    {
                        result.Add(BlockCause.BridgeClearance);
                    }

                    if (isNonOverhead || !isOverhead)
                    {
                        result.Add(BlockCause.HazardOrStructure);
                    }

                    break;
                case NavigabilityCellClass.Navigable:
                    var flags = _blockedBy is not null ? _blockedBy[cell] : BlockFlags.None;
                    if (flags.HasFlag(BlockFlags.ProhibitedArea))
                    {
                        result.Add(BlockCause.ProhibitedArea);
                    }

                    if (flags.HasFlag(BlockFlags.AvoidZone))
                    {
                        result.Add(BlockCause.AvoidZone);
                    }

                    if (flags.HasFlag(BlockFlags.WeatherOrCyclone))
                    {
                        result.Add(BlockCause.WeatherOrCyclone);
                    }

                    if (result.Count == 0)
                    {
                        result.Add(BlockCause.ClearanceTooWide);
                    }

                    break;
            }

            return result;
        }

        private static string CauseKind(BlockCause cause) => cause switch
        {
            BlockCause.Land => "land_barrier",
            BlockCause.Shoal => "shoal_bar",
            BlockCause.Uncharted => "uncharted_gap",
            BlockCause.HazardOrStructure => "hazard_or_structure",
            BlockCause.BridgeClearance => "bridge_clearance",
            BlockCause.ProhibitedArea => "prohibited_area",
            BlockCause.AvoidZone => "avoid_zone",
            BlockCause.WeatherOrCyclone => "weather_or_cyclone",
            BlockCause.ClearanceTooWide => "clearance_too_wide",
            _ => "mixed",
        };

        // Maximin search across charted water (passable + shoal + clearance-only navigable cells)
        // to find the deepest controlling depth across a shoal bar, breaking ties by shortest crossing.
        private (float ControllingDepth, int SaddleCell, int FromCell, int ToCell)? FindShoalControllingDepth(
            byte[] side,
            List<int> boundaryFrom,
            CancellationToken cancellationToken)
        {
            var count = _rows * _cols;
            var bestDepth = new float[count];
            Array.Fill(bestDepth, float.NegativeInfinity);
            var bestSteps = new int[count];
            Array.Fill(bestSteps, int.MaxValue);
            var via = new int[count];
            Array.Fill(via, -1);

            var pq = new PriorityQueue<int, (float NegDepth, int Steps)>();
            foreach (var u in boundaryFrom)
            {
                bestDepth[u] = float.PositiveInfinity;
                bestSteps[u] = 0;
                pq.Enqueue(u, (float.NegativeInfinity, 0));
            }

            var classes = _grid.Classes;
            var depths = _grid.LeastDepths;
            var blockedBy = _blockedBy;
            var steps = 0;
            ReadOnlySpan<(int Dr, int Dc)> dirs = [(1, 0), (-1, 0), (0, 1), (0, -1)];
            while (pq.TryDequeue(out var i, out var priority))
            {
                var curDepth = -priority.NegDepth;
                var curSteps = priority.Steps;
                if (curDepth < bestDepth[i] || (curDepth == bestDepth[i] && curSteps > bestSteps[i]))
                {
                    continue;
                }

                if (side[i] == 2)
                {
                    if (!float.IsFinite(curDepth))
                    {
                        return null;
                    }

                    var path = new List<int>();
                    var fromCell = -1;
                    for (var k = via[i]; k != -1; k = via[k])
                    {
                        if (side[k] == 1)
                        {
                            fromCell = k;
                            break;
                        }

                        path.Add(k);
                    }

                    if (fromCell < 0 || path.Count == 0)
                    {
                        return null;
                    }

                    path.Reverse();
                    var crestCells = new List<int>();
                    foreach (var cell in path)
                    {
                        if (classes[cell] == NavigabilityCellClass.Shoal
                            && !float.IsNaN(depths[cell])
                            && depths[cell] <= curDepth + 1e-4f)
                        {
                            crestCells.Add(cell);
                        }
                    }

                    var saddleCell = crestCells.Count > 0 ? crestCells[crestCells.Count / 2] : path[path.Count / 2];
                    return (curDepth, saddleCell, fromCell, i);
                }

                if ((++steps & 0xFFFF) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                int r = i / _cols, c = i % _cols;
                var nextSteps = curSteps + 1;
                foreach (var (dr, dc) in dirs)
                {
                    int nr = r + dr, nc = c + dc;
                    if (nr < 0 || nc < 0 || nr >= _rows || nc >= _cols)
                    {
                        continue;
                    }

                    var j = (nr * _cols) + nc;
                    if (side[j] == 1)
                    {
                        continue;
                    }

                    float nextDepth;
                    if (side[j] == 2)
                    {
                        nextDepth = curDepth;
                    }
                    else
                    {
                        var cls = classes[j];
                        var allowed = _passable[j]
                            || ((blockedBy is null || blockedBy[j] == BlockFlags.None)
                                && ((cls == NavigabilityCellClass.Shoal && !float.IsNaN(depths[j]))
                                    || cls == NavigabilityCellClass.Navigable));
                        if (!allowed)
                        {
                            continue;
                        }

                        var cellDepth = !float.IsNaN(depths[j]) ? depths[j] : float.PositiveInfinity;
                        nextDepth = Math.Min(curDepth, cellDepth);
                    }

                    if (nextDepth > bestDepth[j] || (nextDepth == bestDepth[j] && nextSteps < bestSteps[j]))
                    {
                        bestDepth[j] = nextDepth;
                        bestSteps[j] = nextSteps;
                        via[j] = i;
                        pq.Enqueue(j, (-nextDepth, nextSteps));
                    }
                }
            }

            return null;
        }

        private BoundingBox ComputeUnchartedGapExtent(
            byte[] side,
            List<int> seeds,
            int[] queue,
            CancellationToken cancellationToken)
        {
            int boundMinRow = _rows, boundMaxRow = -1, boundMinCol = _cols, boundMaxCol = -1;
            for (var r = 0; r < _rows; r++)
            {
                var rowBase = r * _cols;
                for (var c = 0; c < _cols; c++)
                {
                    if (side[rowBase + c] is 1 or 2)
                    {
                        boundMinRow = Math.Min(boundMinRow, r);
                        boundMaxRow = Math.Max(boundMaxRow, r);
                        boundMinCol = Math.Min(boundMinCol, c);
                        boundMaxCol = Math.Max(boundMaxCol, c);
                    }
                }
            }

            foreach (var cell in seeds)
            {
                var r = cell / _cols;
                var c = cell % _cols;
                boundMinRow = Math.Min(boundMinRow, r);
                boundMaxRow = Math.Max(boundMaxRow, r);
                boundMinCol = Math.Min(boundMinCol, c);
                boundMaxCol = Math.Max(boundMaxCol, c);
            }

            var visited = new bool[_rows * _cols];
            var classes = _grid.Classes;
            int head = 0, tail = 0;
            int minRow = _rows, maxRow = -1, minCol = _cols, maxCol = -1;
            foreach (var cell in seeds)
            {
                if (!visited[cell])
                {
                    visited[cell] = true;
                    queue[tail++] = cell;
                }
            }

            var steps = 0;
            ReadOnlySpan<(int Dr, int Dc)> dirs = [(1, 0), (-1, 0), (0, 1), (0, -1)];
            while (head < tail)
            {
                if ((++steps & 0xFFFF) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var i = queue[head++];
                int r = i / _cols, c = i % _cols;
                minRow = Math.Min(minRow, r);
                maxRow = Math.Max(maxRow, r);
                minCol = Math.Min(minCol, c);
                maxCol = Math.Max(maxCol, c);
                foreach (var (dr, dc) in dirs)
                {
                    int nr = r + dr, nc = c + dc;
                    if (nr < boundMinRow || nc < boundMinCol || nr > boundMaxRow || nc > boundMaxCol)
                    {
                        continue;
                    }

                    var j = (nr * _cols) + nc;
                    if (!visited[j] && classes[j] is NavigabilityCellClass.Uncharted or NavigabilityCellClass.NoDepth)
                    {
                        visited[j] = true;
                        queue[tail++] = j;
                    }
                }
            }

            var centres = _grid.Centres;
            var south = Math.Max(-90, centres.South + ((minRow - 0.5) * centres.LatitudeStep));
            var north = Math.Min(90, centres.South + ((maxRow + 0.5) * centres.LatitudeStep));
            var west = Wrap(centres.West + ((minCol - 0.5) * centres.LongitudeStep));
            var east = Wrap(centres.West + ((maxCol + 0.5) * centres.LongitudeStep));
            return new BoundingBox(south, west, north, east);
        }

        private static bool HasLane(float[] laneEast, float[] laneNorth, int i) => laneEast[i] != 0 || laneNorth[i] != 0;

        private static double Sq(double x) => x * x;
    }
}
