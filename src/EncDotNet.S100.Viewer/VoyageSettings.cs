using System.Text.Json.Serialization;

namespace EncDotNet.S100.Viewer;

/// <summary>
/// The routes assigned to managed fleet vessels (#2151), persisted under
/// <see cref="ViewerSettings.Voyages"/>.
/// </summary>
internal sealed record VoyageSettings
{
    /// <summary>One entry per fleet vessel that has a route.</summary>
    public List<SavedVoyage> Voyages { get; set; } = [];
}

/// <summary>A fleet vessel's assigned route, as saved.</summary>
internal sealed record SavedVoyage
{
    /// <summary>The vessel's <see cref="Tracking.Fleet.VesselKey"/> text.</summary>
    public string VesselKey { get; set; } = string.Empty;

    /// <summary>The route's id: what finds a planned route, which is saved in <c>routes.json</c>.</summary>
    public string RouteId { get; set; } = string.Empty;

    /// <summary>The file a received route (S-421 or RTZ) was opened from: what finds it after a restart.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RouteFilePath { get; set; }

    /// <summary>The route's name when it was assigned, shown while the route isn't open.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RouteName { get; set; }

    /// <summary>When the route was assigned.</summary>
    public DateTimeOffset AssignedAt { get; set; }

    /// <summary>Owning fleet provider source id for provider-pushed voyage bindings, or <see langword="null"/> for manual assignments.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProviderId { get; set; }

    /// <summary>Cached planned waypoints for provider-pushed voyages, preserved offline across restarts.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<SavedVoyageWaypoint>? Waypoints { get; set; }
}

/// <summary>One cached planned waypoint of a provider-pushed voyage assignment.</summary>
internal sealed record SavedVoyageWaypoint
{
    /// <summary>WGS-84 latitude in degrees.</summary>
    public double Latitude { get; set; }

    /// <summary>WGS-84 longitude in degrees.</summary>
    public double Longitude { get; set; }

    /// <summary>Optional waypoint name.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    /// <summary>Optional planned speed over ground in knots for the leg ending at this waypoint.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? PlannedSpeedKnots { get; set; }

    /// <summary>Optional planned UTC arrival time at this waypoint.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? PlannedEta { get; set; }

    /// <summary>Optional port cross-track distance limit in metres.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? PortCrossTrackMetres { get; set; }

    /// <summary>Optional starboard cross-track distance limit in metres.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? StarboardCrossTrackMetres { get; set; }
}
