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
    public string? RouteFilePath { get; set; }

    /// <summary>The route's name when it was assigned, shown while the route isn't open.</summary>
    public string? RouteName { get; set; }

    /// <summary>When the route was assigned.</summary>
    public DateTimeOffset AssignedAt { get; set; }
}
