using System.Collections.ObjectModel;
using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Addins.Routes;

/// <summary>Category hint of a contributed route.</summary>
public enum AddinRouteCategory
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
public enum AddinRouteLegGeometry
{
    /// <summary>Not specified (host defaults to loxodrome).</summary>
    Unspecified,

    /// <summary>Rhumb line (constant bearing).</summary>
    Loxodrome,

    /// <summary>Great circle (geodesic).</summary>
    Geodesic,
}

/// <summary>Route-level passage defaults inherited by legs of a contributed route.</summary>
public sealed record AddinRoutePassageDefaults(
    double? PlannedSpeedKnots = null,
    double? PortCrossTrackMetres = null,
    double? StarboardCrossTrackMetres = null,
    double? DraftMetres = null,
    double? SquatMetres = null,
    double? RequiredUkcMetres = null,
    double? AirDraftMetres = null,
    double? RequiredAirGapMetres = null);

/// <summary>A single structured waypoint of a contributed route.</summary>
public sealed record AddinRouteWaypoint(
    GeoPosition Position,
    int? Number = null,
    string? Name = null,
    bool? Fixed = null,
    double? TurnRadiusNm = null);

/// <summary>Navigational envelope attributes for one leg of a contributed route.</summary>
public sealed record AddinRouteLeg(
    AddinRouteLegGeometry Geometry = AddinRouteLegGeometry.Unspecified,
    double? PlannedSpeedKnots = null,
    double? PortCrossTrackMetres = null,
    double? StarboardCrossTrackMetres = null,
    double? PortChannelLimitMetres = null,
    double? StarboardChannelLimitMetres = null,
    double? SafetyContourMetres = null,
    double? SafetyDepthMetres = null,
    double? SogMinKnots = null,
    double? SogMaxKnots = null,
    double? DraftMetres = null,
    double? StaticUkcMetres = null,
    double? DynamicUkcMetres = null,
    double? SafetyMarginMetres = null,
    string? Note = null);

/// <summary>A curated route supplied by a <c>routes.provider.v1</c> service.</summary>
public sealed class AddinContributedRoute
{
    /// <summary>Creates an immutable contributed route decoded from a route provider.</summary>
    public AddinContributedRoute(
        string routeId,
        string name,
        int? edition = null,
        string? group = null,
        AddinRouteCategory category = AddinRouteCategory.Unspecified,
        IReadOnlyList<string>? tags = null,
        IReadOnlyList<string>? fleetIds = null,
        bool isBidirectional = false,
        string? author = null,
        string? description = null,
        string? departurePortId = null,
        string? arrivalPortId = null,
        DateTimeOffset? validityStart = null,
        DateTimeOffset? validityEnd = null,
        DateTimeOffset? updatedAt = null,
        IReadOnlyDictionary<string, string>? metadata = null,
        AddinRoutePassageDefaults? defaults = null,
        IReadOnlyList<AddinRouteWaypoint>? waypoints = null,
        IReadOnlyList<AddinRouteLeg>? legs = null,
        string? rtzXml = null,
        ReadOnlyMemory<byte> s421Payload = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(routeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        RouteId = routeId;
        Name = name;
        Edition = edition;
        Group = group;
        Category = category;
        Tags = tags is null || tags.Count == 0 ? ReadOnlyCollection<string>.Empty : Array.AsReadOnly([.. tags]);
        FleetIds = fleetIds is null || fleetIds.Count == 0 ? ReadOnlyCollection<string>.Empty : Array.AsReadOnly([.. fleetIds]);
        IsBidirectional = isBidirectional;
        Author = author;
        Description = description;
        DeparturePortId = departurePortId;
        ArrivalPortId = arrivalPortId;
        ValidityStart = validityStart;
        ValidityEnd = validityEnd;
        UpdatedAt = updatedAt;
        Metadata = metadata is null || metadata.Count == 0
            ? ReadOnlyDictionary<string, string>.Empty
            : new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(metadata, StringComparer.Ordinal));
        Defaults = defaults;
        Waypoints = waypoints is null || waypoints.Count == 0 ? ReadOnlyCollection<AddinRouteWaypoint>.Empty : Array.AsReadOnly([.. waypoints]);
        Legs = legs is null || legs.Count == 0 ? ReadOnlyCollection<AddinRouteLeg>.Empty : Array.AsReadOnly([.. legs]);
        RtzXml = rtzXml;
        S421Payload = s421Payload.IsEmpty ? ReadOnlyMemory<byte>.Empty : s421Payload.ToArray();
    }

    /// <summary>Stable identifier for the route within its provider.</summary>
    public string RouteId { get; }

    /// <summary>Human-readable route name.</summary>
    public string Name { get; }

    /// <summary>Optional edition or revision number.</summary>
    public int? Edition { get; }

    /// <summary>Optional folder or group label for panel organization.</summary>
    public string? Group { get; }

    /// <summary>Optional category hint.</summary>
    public AddinRouteCategory Category { get; }

    /// <summary>Optional free-form tags.</summary>
    public IReadOnlyList<string> Tags { get; }

    /// <summary>Optional associated fleet identifiers.</summary>
    public IReadOnlyList<string> FleetIds { get; }

    /// <summary>Whether the route is commonly run in both directions.</summary>
    public bool IsBidirectional { get; }

    /// <summary>Optional route author or originator.</summary>
    public string? Author { get; }

    /// <summary>Optional route description.</summary>
    public string? Description { get; }

    /// <summary>Optional departure port identifier.</summary>
    public string? DeparturePortId { get; }

    /// <summary>Optional arrival port identifier.</summary>
    public string? ArrivalPortId { get; }

    /// <summary>Optional validity start timestamp (UTC).</summary>
    public DateTimeOffset? ValidityStart { get; }

    /// <summary>Optional validity end timestamp (UTC).</summary>
    public DateTimeOffset? ValidityEnd { get; }

    /// <summary>Optional last-updated timestamp from the provider (UTC).</summary>
    public DateTimeOffset? UpdatedAt { get; }

    /// <summary>Arbitrary key/value metadata.</summary>
    public IReadOnlyDictionary<string, string> Metadata { get; }

    /// <summary>Optional route-level passage defaults.</summary>
    public AddinRoutePassageDefaults? Defaults { get; }

    /// <summary>Ordered structured waypoints, when supplied directly.</summary>
    public IReadOnlyList<AddinRouteWaypoint> Waypoints { get; }

    /// <summary>Optional leg attributes matching <see cref="Waypoints"/>.</summary>
    public IReadOnlyList<AddinRouteLeg> Legs { get; }

    /// <summary>Optional raw IEC 61174 RTZ XML document.</summary>
    public string? RtzXml { get; }

    /// <summary>Optional raw IHO S-421 GML payload.</summary>
    public ReadOnlyMemory<byte> S421Payload { get; }
}
