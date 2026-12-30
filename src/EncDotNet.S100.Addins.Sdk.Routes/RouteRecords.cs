using System.Collections.ObjectModel;

namespace EncDotNet.S100.Addins.Sdk.Routes;

/// <summary>What a route provider is doing.</summary>
public enum RouteProviderState
{
    /// <summary>Connecting to the upstream route source.</summary>
    Connecting,

    /// <summary>Fetching or applying a route sync.</summary>
    Syncing,

    /// <summary>Synchronised with the upstream route source.</summary>
    Synced,

    /// <summary>The upstream source cannot be reached or returned an error. The message says why.</summary>
    Error,
}

/// <summary>Category hint of a contributed route.</summary>
public enum RouteCategory
{
    /// <summary>No category specified.</summary>
    Unspecified,

    /// <summary>Routine company or fleet standard passage.</summary>
    Standard,

    /// <summary>Alternate, weather, or emergency contingency route.</summary>
    Contingency,

    /// <summary>Corridor derived from historical traffic or fleet tracks.</summary>
    Corridor,

    /// <summary>Recommended or optimised passage from a routing service.</summary>
    Recommended,
}

/// <summary>Leg path geometry of a contributed route.</summary>
public enum RouteLegGeometry
{
    /// <summary>Not specified (host defaults to loxodrome).</summary>
    Unspecified,

    /// <summary>Rhumb line (constant bearing).</summary>
    Loxodrome,

    /// <summary>Great circle (geodesic).</summary>
    Geodesic,
}

/// <summary>Event arguments raised when the host requests an on-demand route refresh.</summary>
public sealed class RouteRefreshRequestedEventArgs : EventArgs
{
    /// <summary>Creates refresh event arguments.</summary>
    /// <param name="reason">Optional reason supplied by the host, or <see langword="null"/> when none was given.</param>
    public RouteRefreshRequestedEventArgs(string? reason)
    {
        Reason = string.IsNullOrWhiteSpace(reason) ? null : reason;
    }

    /// <summary>Optional reason supplied by the host (for example <c>"user"</c>).</summary>
    public string? Reason { get; }
}

/// <summary>Optional route-level passage defaults inherited by legs.</summary>
public sealed class RoutePassageDefaults
{
    /// <summary>Planned speed over ground in knots.</summary>
    public double? PlannedSpeedKnots { get; init; }

    /// <summary>Port cross-track distance limit in metres.</summary>
    public double? PortCrossTrackMetres { get; init; }

    /// <summary>Starboard cross-track distance limit in metres.</summary>
    public double? StarboardCrossTrackMetres { get; init; }

    /// <summary>Default vessel draft in metres.</summary>
    public double? DraftMetres { get; init; }

    /// <summary>Default squat allowance in metres.</summary>
    public double? SquatMetres { get; init; }

    /// <summary>Default required static under-keel clearance in metres.</summary>
    public double? RequiredUkcMetres { get; init; }

    /// <summary>Default air draft in metres.</summary>
    public double? AirDraftMetres { get; init; }

    /// <summary>Default required air gap in metres.</summary>
    public double? RequiredAirGapMetres { get; init; }

    internal void Validate()
    {
        RouteValidation.ValidateOptionalPositive(PlannedSpeedKnots, nameof(PlannedSpeedKnots));
        RouteValidation.ValidateOptionalNonNegative(PortCrossTrackMetres, nameof(PortCrossTrackMetres));
        RouteValidation.ValidateOptionalNonNegative(StarboardCrossTrackMetres, nameof(StarboardCrossTrackMetres));
        RouteValidation.ValidateOptionalNonNegative(DraftMetres, nameof(DraftMetres));
        RouteValidation.ValidateOptionalNonNegative(SquatMetres, nameof(SquatMetres));
        RouteValidation.ValidateOptionalNonNegative(RequiredUkcMetres, nameof(RequiredUkcMetres));
        RouteValidation.ValidateOptionalNonNegative(AirDraftMetres, nameof(AirDraftMetres));
        RouteValidation.ValidateOptionalNonNegative(RequiredAirGapMetres, nameof(RequiredAirGapMetres));
    }
}

/// <summary>A single structured waypoint of a contributed route.</summary>
/// <param name="Latitude">WGS-84 latitude in decimal degrees (−90 to 90).</param>
/// <param name="Longitude">WGS-84 longitude in decimal degrees (−180 to 180).</param>
public sealed record RouteWaypoint(double Latitude, double Longitude)
{
    /// <summary>Optional author-assigned waypoint ordinal.</summary>
    public int? Number { get; init; }

    /// <summary>Optional waypoint name.</summary>
    public string? Name { get; init; }

    /// <summary>Whether the waypoint position is fixed.</summary>
    public bool? Fixed { get; init; }

    /// <summary>Optional turn radius at this waypoint, in nautical miles.</summary>
    public double? TurnRadiusNm { get; init; }

    internal void Validate()
    {
        if (!double.IsFinite(Latitude) || Latitude is < -90 or > 90)
        {
            throw new ArgumentOutOfRangeException(nameof(Latitude), Latitude, "Latitude must be finite and between -90 and 90.");
        }

        if (!double.IsFinite(Longitude) || Longitude is < -180 or > 180)
        {
            throw new ArgumentOutOfRangeException(nameof(Longitude), Longitude, "Longitude must be finite and between -180 and 180.");
        }

        RouteValidation.ValidateOptionalNonNegative(TurnRadiusNm, nameof(TurnRadiusNm));
    }
}

/// <summary>Optional navigational envelope attributes for one leg of a contributed route.</summary>
public sealed class RouteLeg
{
    /// <summary>Leg path geometry type.</summary>
    public RouteLegGeometry Geometry { get; init; } = RouteLegGeometry.Unspecified;

    /// <summary>Planned speed over ground for this leg in knots.</summary>
    public double? PlannedSpeedKnots { get; init; }

    /// <summary>Port cross-track distance limit in metres.</summary>
    public double? PortCrossTrackMetres { get; init; }

    /// <summary>Starboard cross-track distance limit in metres.</summary>
    public double? StarboardCrossTrackMetres { get; init; }

    /// <summary>Port channel limit in metres.</summary>
    public double? PortChannelLimitMetres { get; init; }

    /// <summary>Starboard channel limit in metres.</summary>
    public double? StarboardChannelLimitMetres { get; init; }

    /// <summary>Safety contour in metres.</summary>
    public double? SafetyContourMetres { get; init; }

    /// <summary>Safety depth in metres.</summary>
    public double? SafetyDepthMetres { get; init; }

    /// <summary>Minimum speed over ground in knots.</summary>
    public double? SogMinKnots { get; init; }

    /// <summary>Maximum speed over ground in knots.</summary>
    public double? SogMaxKnots { get; init; }

    /// <summary>Planned draft for this leg in metres.</summary>
    public double? DraftMetres { get; init; }

    /// <summary>Required static under-keel clearance in metres.</summary>
    public double? StaticUkcMetres { get; init; }

    /// <summary>Required dynamic under-keel clearance in metres.</summary>
    public double? DynamicUkcMetres { get; init; }

    /// <summary>Safety margin in metres.</summary>
    public double? SafetyMarginMetres { get; init; }

    /// <summary>Free-text note for this leg.</summary>
    public string? Note { get; init; }

    internal void Validate()
    {
        RouteValidation.ValidateOptionalPositive(PlannedSpeedKnots, nameof(PlannedSpeedKnots));
        RouteValidation.ValidateOptionalNonNegative(PortCrossTrackMetres, nameof(PortCrossTrackMetres));
        RouteValidation.ValidateOptionalNonNegative(StarboardCrossTrackMetres, nameof(StarboardCrossTrackMetres));
        RouteValidation.ValidateOptionalNonNegative(PortChannelLimitMetres, nameof(PortChannelLimitMetres));
        RouteValidation.ValidateOptionalNonNegative(StarboardChannelLimitMetres, nameof(StarboardChannelLimitMetres));
        RouteValidation.ValidateOptionalNonNegative(SafetyContourMetres, nameof(SafetyContourMetres));
        RouteValidation.ValidateOptionalNonNegative(SafetyDepthMetres, nameof(SafetyDepthMetres));
        RouteValidation.ValidateOptionalNonNegative(SogMinKnots, nameof(SogMinKnots));
        RouteValidation.ValidateOptionalPositive(SogMaxKnots, nameof(SogMaxKnots));
        RouteValidation.ValidateOptionalNonNegative(DraftMetres, nameof(DraftMetres));
        RouteValidation.ValidateOptionalNonNegative(StaticUkcMetres, nameof(StaticUkcMetres));
        RouteValidation.ValidateOptionalNonNegative(DynamicUkcMetres, nameof(DynamicUkcMetres));
        RouteValidation.ValidateOptionalNonNegative(SafetyMarginMetres, nameof(SafetyMarginMetres));
    }
}

/// <summary>A curated route supplied by a route provider.</summary>
public sealed class ContributedRoute
{
    /// <summary>The longest <see cref="RouteId"/>.</summary>
    public const int MaxIdLength = 128;

    /// <summary>The longest <see cref="Name"/>.</summary>
    public const int MaxNameLength = 200;

    /// <summary>Stable unique identifier for this route within the provider (1 to <see cref="MaxIdLength"/> characters).</summary>
    public required string RouteId { get; init; }

    /// <summary>Human-readable route name (1 to <see cref="MaxNameLength"/> characters).</summary>
    public required string Name { get; init; }

    /// <summary>Optional edition or revision number.</summary>
    public int? Edition { get; init; }

    /// <summary>Optional folder or group label for panel organization.</summary>
    public string? Group { get; init; }

    /// <summary>Optional category hint.</summary>
    public RouteCategory Category { get; init; } = RouteCategory.Unspecified;

    /// <summary>Optional free-form tags.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>Optional associated fleet identifiers.</summary>
    public IReadOnlyList<string> FleetIds { get; init; } = [];

    /// <summary>Hint that the route is commonly run in both directions.</summary>
    public bool IsBidirectional { get; init; }

    /// <summary>Optional route author or originator.</summary>
    public string? Author { get; init; }

    /// <summary>Optional route description.</summary>
    public string? Description { get; init; }

    /// <summary>Optional departure port identifier.</summary>
    public string? DeparturePortId { get; init; }

    /// <summary>Optional arrival port identifier.</summary>
    public string? ArrivalPortId { get; init; }

    /// <summary>Optional validity start timestamp (UTC).</summary>
    public DateTimeOffset? ValidityStart { get; init; }

    /// <summary>Optional validity end timestamp (UTC).</summary>
    public DateTimeOffset? ValidityEnd { get; init; }

    /// <summary>Optional last-updated timestamp (UTC).</summary>
    public DateTimeOffset? UpdatedAt { get; init; }

    /// <summary>Arbitrary key/value metadata.</summary>
    public IReadOnlyDictionary<string, string> Metadata { get; init; } = ReadOnlyDictionary<string, string>.Empty;

    /// <summary>Optional route-level passage defaults.</summary>
    public RoutePassageDefaults? Defaults { get; init; }

    /// <summary>Ordered structured waypoints; supply at least two waypoints, <see cref="RtzXml"/>, or <see cref="S421Payload"/>.</summary>
    public IReadOnlyList<RouteWaypoint> Waypoints { get; init; } = [];

    /// <summary>Optional leg attributes; when non-empty, its length must equal <c>Waypoints.Count - 1</c>.</summary>
    public IReadOnlyList<RouteLeg> Legs { get; init; } = [];

    /// <summary>Optional raw IEC 61174 RTZ XML document.</summary>
    public string? RtzXml { get; init; }

    /// <summary>Optional raw IHO S-421 GML payload.</summary>
    public ReadOnlyMemory<byte> S421Payload { get; init; }

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(RouteId) || RouteId.Length > MaxIdLength)
        {
            throw new ArgumentException($"A route's id is from 1 to {MaxIdLength} characters.", nameof(RouteId));
        }

        if (string.IsNullOrWhiteSpace(Name) || Name.Length > MaxNameLength)
        {
            throw new ArgumentException($"A route's name is from 1 to {MaxNameLength} characters.", nameof(Name));
        }

        if (Edition is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(Edition), Edition, "Edition must be non-negative.");
        }

        ArgumentNullException.ThrowIfNull(Tags, nameof(Tags));
        ArgumentNullException.ThrowIfNull(FleetIds, nameof(FleetIds));
        ArgumentNullException.ThrowIfNull(Metadata, nameof(Metadata));
        ArgumentNullException.ThrowIfNull(Waypoints, nameof(Waypoints));
        ArgumentNullException.ThrowIfNull(Legs, nameof(Legs));

        var hasWaypoints = Waypoints.Count > 0;
        var hasRtz = !string.IsNullOrWhiteSpace(RtzXml);
        var hasS421 = !S421Payload.IsEmpty;

        if (!hasWaypoints && !hasRtz && !hasS421)
        {
            throw new ArgumentException($"Route '{RouteId}' must supply Waypoints, RtzXml, or S421Payload.", nameof(Waypoints));
        }

        if (hasWaypoints && Waypoints.Count < 2)
        {
            throw new ArgumentException($"Route '{RouteId}' must supply at least two waypoints.", nameof(Waypoints));
        }

        if (Legs.Count > 0 && Legs.Count != Waypoints.Count - 1)
        {
            throw new ArgumentException($"Route '{RouteId}' has {Legs.Count} legs for {Waypoints.Count} waypoints.", nameof(Legs));
        }

        Defaults?.Validate();

        foreach (var wp in Waypoints)
        {
            ArgumentNullException.ThrowIfNull(wp, nameof(Waypoints));
            wp.Validate();
        }

        foreach (var leg in Legs)
        {
            ArgumentNullException.ThrowIfNull(leg, nameof(Legs));
            leg.Validate();
        }
    }
}

/// <summary>An incremental set of route upserts and removals.</summary>
public sealed class RouteDelta
{
    /// <summary>Routes to add or replace.</summary>
    public IReadOnlyList<ContributedRoute> UpsertedRoutes { get; init; } = [];

    /// <summary>Identifiers of routes removed since the previous update.</summary>
    public IReadOnlyList<string> RemovedRouteIds { get; init; } = [];

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(UpsertedRoutes, nameof(UpsertedRoutes));
        ArgumentNullException.ThrowIfNull(RemovedRouteIds, nameof(RemovedRouteIds));

        foreach (var route in UpsertedRoutes)
        {
            ArgumentNullException.ThrowIfNull(route, nameof(UpsertedRoutes));
            route.Validate();
        }

        foreach (var id in RemovedRouteIds)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > ContributedRoute.MaxIdLength)
            {
                throw new ArgumentException($"A removed route id is from 1 to {ContributedRoute.MaxIdLength} characters.", nameof(RemovedRouteIds));
            }
        }
    }
}

internal static class RouteValidation
{
    public static void ValidateOptionalPositive(double? value, string name)
    {
        if (value is { } v && (!double.IsFinite(v) || v <= 0))
        {
            throw new ArgumentOutOfRangeException(name, v, $"{name} must be finite and positive.");
        }
    }

    public static void ValidateOptionalNonNegative(double? value, string name)
    {
        if (value is { } v && (!double.IsFinite(v) || v < 0))
        {
            throw new ArgumentOutOfRangeException(name, v, $"{name} must be finite and non-negative.");
        }
    }
}
