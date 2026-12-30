using System.Text.Json;
using System.Text.Json.Serialization;
using EncDotNet.S100.Addins.Routes;
using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Viewer.Routing.Persistence;

/// <summary>Cached snapshot of one route provider source for offline resilience.</summary>
/// <param name="SourceId">Configured route source id.</param>
/// <param name="ProviderName">Last reported human-readable provider name.</param>
/// <param name="LastSyncedAt">UTC timestamp of the last completed sync.</param>
/// <param name="Routes">The last synced contributed routes.</param>
internal sealed record CachedRouteSourceSnapshot(
    string SourceId,
    string ProviderName,
    DateTimeOffset? LastSyncedAt,
    IReadOnlyList<AddinContributedRoute> Routes);

/// <summary>
/// Persists the last synced routes per configured <c>routes.provider.v1</c>
/// source to <c>route-sources-cache.json</c> so curated passages stay
/// available offline and across restarts.
/// </summary>
internal sealed partial class RouteSourceCache
{
    private const int CurrentSchemaVersion = 1;

    private static readonly CacheJsonContext CacheJson = new(new JsonSerializerOptions
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    });

    [JsonSerializable(typeof(RouteSourceCacheDocument))]
    private sealed partial class CacheJsonContext : JsonSerializerContext;

    private readonly string? _path;
    private readonly bool _readOnly;
    private readonly Dictionary<string, CachedRouteSourceSnapshot> _entries = new(StringComparer.Ordinal);

    /// <summary>Creates a cache backed by <paramref name="path"/>.</summary>
    /// <param name="path">Path to <c>route-sources-cache.json</c>, or <see langword="null"/> for in-memory only.</param>
    /// <param name="readOnly">When <see langword="true"/> (for <c>--ephemeral</c>), reads existing cache without writing back.</param>
    public RouteSourceCache(string? path, bool readOnly = false)
    {
        _path = string.IsNullOrWhiteSpace(path) ? null : path;
        _readOnly = readOnly;
    }

    /// <summary>Loads cached snapshots from disk; missing or corrupt files are ignored.</summary>
    public void Load()
    {
        _entries.Clear();
        if (_path is null || !File.Exists(_path))
            return;

        RouteSourceCacheDocument? doc;
        try
        {
            var json = File.ReadAllText(_path);
            if (string.IsNullOrWhiteSpace(json))
                return;
            doc = JsonSerializer.Deserialize(json, CacheJson.RouteSourceCacheDocument);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return;
        }

        if (doc is null || doc.SchemaVersion != CurrentSchemaVersion)
            return;

        foreach (var entry in doc.Sources)
        {
            if (string.IsNullOrWhiteSpace(entry.SourceId))
                continue;

            var routes = new List<AddinContributedRoute>(entry.Routes.Count);
            foreach (var r in entry.Routes)
            {
                if (FromDocument(r) is { } restored)
                    routes.Add(restored);
            }

            _entries[entry.SourceId] = new CachedRouteSourceSnapshot(
                entry.SourceId,
                string.IsNullOrWhiteSpace(entry.ProviderName) ? entry.SourceId : entry.ProviderName,
                entry.LastSyncedAt,
                routes);
        }
    }

    /// <summary>Returns the cached snapshot for <paramref name="sourceId"/>, or <see langword="null"/>.</summary>
    public CachedRouteSourceSnapshot? Get(string sourceId)
        => _entries.TryGetValue(sourceId, out var snap) ? snap : null;

    /// <summary>Updates the cached snapshot for <paramref name="sourceId"/> and persists it.</summary>
    public void Set(string sourceId, string providerName, DateTimeOffset? lastSyncedAt, IReadOnlyList<AddinContributedRoute> routes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentNullException.ThrowIfNull(routes);
        _entries[sourceId] = new CachedRouteSourceSnapshot(
            sourceId,
            string.IsNullOrWhiteSpace(providerName) ? sourceId : providerName,
            lastSyncedAt,
            [.. routes]);
        Save();
    }

    /// <summary>Removes the cached snapshot for <paramref name="sourceId"/> and persists the change.</summary>
    public bool Remove(string sourceId)
    {
        if (!_entries.Remove(sourceId))
            return false;
        Save();
        return true;
    }

    /// <summary>Removes cached entries for sources no longer configured.</summary>
    public void Prune(IReadOnlySet<string> activeSourceIds)
    {
        var removed = false;
        foreach (var key in _entries.Keys.Where(k => !activeSourceIds.Contains(k)).ToArray())
        {
            _entries.Remove(key);
            removed = true;
        }

        if (removed)
            Save();
    }

    private void Save()
    {
        if (_readOnly || _path is null)
            return;

        try
        {
            var doc = new RouteSourceCacheDocument
            {
                SchemaVersion = CurrentSchemaVersion,
                Sources =
                [
                    .. _entries.Values
                        .OrderBy(e => e.SourceId, StringComparer.Ordinal)
                        .Select(e => new CachedRouteSourceDocument
                        {
                            SourceId = e.SourceId,
                            ProviderName = e.ProviderName,
                            LastSyncedAt = e.LastSyncedAt,
                            Routes = [.. e.Routes.Select(ToDocument)],
                        }),
                ],
            };

            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(doc, CacheJson.RouteSourceCacheDocument);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep the in-memory cache; never fail sync on a cache write error.
        }
    }

    private static CachedContributedRouteDocument ToDocument(AddinContributedRoute r) => new()
    {
        RouteId = r.RouteId,
        Name = r.Name,
        Edition = r.Edition,
        Group = r.Group,
        Category = r.Category == AddinRouteCategory.Unspecified ? null : r.Category.ToString(),
        Tags = r.Tags.Count > 0 ? [.. r.Tags] : null,
        FleetIds = r.FleetIds.Count > 0 ? [.. r.FleetIds] : null,
        IsBidirectional = r.IsBidirectional ? true : null,
        Author = r.Author,
        Description = r.Description,
        DeparturePortId = r.DeparturePortId,
        ArrivalPortId = r.ArrivalPortId,
        ValidityStart = r.ValidityStart,
        ValidityEnd = r.ValidityEnd,
        UpdatedAt = r.UpdatedAt,
        Metadata = r.Metadata.Count > 0 ? new Dictionary<string, string>(r.Metadata, StringComparer.Ordinal) : null,
        Defaults = r.Defaults is { } d
            ? new CachedRouteDefaultsDocument
            {
                PlannedSpeedKnots = d.PlannedSpeedKnots,
                PortCrossTrackMetres = d.PortCrossTrackMetres,
                StarboardCrossTrackMetres = d.StarboardCrossTrackMetres,
                DraftMetres = d.DraftMetres,
                SquatMetres = d.SquatMetres,
                RequiredUkcMetres = d.RequiredUkcMetres,
                AirDraftMetres = d.AirDraftMetres,
                RequiredAirGapMetres = d.RequiredAirGapMetres,
            }
            : null,
        Waypoints = r.Waypoints.Count > 0
            ? [.. r.Waypoints.Select(w => new CachedRouteWaypointDocument
            {
                Latitude = w.Position.Latitude,
                Longitude = w.Position.Longitude,
                Number = w.Number,
                Name = w.Name,
                Fixed = w.Fixed,
                TurnRadiusNm = w.TurnRadiusNm,
            })]
            : null,
        Legs = r.Legs.Count > 0
            ? [.. r.Legs.Select(l => new CachedRouteLegDocument
            {
                Geometry = l.Geometry == AddinRouteLegGeometry.Unspecified ? null : l.Geometry.ToString(),
                PlannedSpeedKnots = l.PlannedSpeedKnots,
                PortCrossTrackMetres = l.PortCrossTrackMetres,
                StarboardCrossTrackMetres = l.StarboardCrossTrackMetres,
                PortChannelLimitMetres = l.PortChannelLimitMetres,
                StarboardChannelLimitMetres = l.StarboardChannelLimitMetres,
                SafetyContourMetres = l.SafetyContourMetres,
                SafetyDepthMetres = l.SafetyDepthMetres,
                SogMinKnots = l.SogMinKnots,
                SogMaxKnots = l.SogMaxKnots,
                DraftMetres = l.DraftMetres,
                StaticUkcMetres = l.StaticUkcMetres,
                DynamicUkcMetres = l.DynamicUkcMetres,
                SafetyMarginMetres = l.SafetyMarginMetres,
                Note = l.Note,
            })]
            : null,
        RtzXml = r.RtzXml,
        S421PayloadBase64 = r.S421Payload.IsEmpty ? null : Convert.ToBase64String(r.S421Payload.Span),
    };

    private static AddinContributedRoute? FromDocument(CachedContributedRouteDocument d)
    {
        if (string.IsNullOrWhiteSpace(d.RouteId) || string.IsNullOrWhiteSpace(d.Name))
            return null;

        var category = Enum.TryParse<AddinRouteCategory>(d.Category, ignoreCase: true, out var cat)
            ? cat
            : AddinRouteCategory.Unspecified;

        List<AddinRouteWaypoint>? waypoints = null;
        if (d.Waypoints is { Count: > 0 })
        {
            waypoints = new List<AddinRouteWaypoint>(d.Waypoints.Count);
            foreach (var w in d.Waypoints)
            {
                if (!double.IsFinite(w.Latitude) || w.Latitude is < -90 or > 90
                    || !double.IsFinite(w.Longitude) || w.Longitude is < -180 or > 180)
                {
                    return null;
                }

                waypoints.Add(new AddinRouteWaypoint(
                    new GeoPosition(w.Latitude, w.Longitude),
                    w.Number,
                    w.Name,
                    w.Fixed,
                    w.TurnRadiusNm));
            }
        }

        List<AddinRouteLeg>? legs = null;
        if (d.Legs is { Count: > 0 })
        {
            legs = new List<AddinRouteLeg>(d.Legs.Count);
            foreach (var l in d.Legs)
            {
                var geom = Enum.TryParse<AddinRouteLegGeometry>(l.Geometry, ignoreCase: true, out var g)
                    ? g
                    : AddinRouteLegGeometry.Unspecified;
                legs.Add(new AddinRouteLeg(
                    geom,
                    l.PlannedSpeedKnots,
                    l.PortCrossTrackMetres,
                    l.StarboardCrossTrackMetres,
                    l.PortChannelLimitMetres,
                    l.StarboardChannelLimitMetres,
                    l.SafetyContourMetres,
                    l.SafetyDepthMetres,
                    l.SogMinKnots,
                    l.SogMaxKnots,
                    l.DraftMetres,
                    l.StaticUkcMetres,
                    l.DynamicUkcMetres,
                    l.SafetyMarginMetres,
                    l.Note));
            }
        }

        ReadOnlyMemory<byte> s421 = ReadOnlyMemory<byte>.Empty;
        if (!string.IsNullOrEmpty(d.S421PayloadBase64))
        {
            try
            {
                s421 = Convert.FromBase64String(d.S421PayloadBase64);
            }
            catch (FormatException)
            {
                return null;
            }
        }

        var defaults = d.Defaults is { } def
            ? new AddinRoutePassageDefaults(
                def.PlannedSpeedKnots,
                def.PortCrossTrackMetres,
                def.StarboardCrossTrackMetres,
                def.DraftMetres,
                def.SquatMetres,
                def.RequiredUkcMetres,
                def.AirDraftMetres,
                def.RequiredAirGapMetres)
            : null;

        return new AddinContributedRoute(
            d.RouteId,
            d.Name,
            edition: d.Edition,
            group: d.Group,
            category: category,
            tags: d.Tags,
            fleetIds: d.FleetIds,
            isBidirectional: d.IsBidirectional == true,
            author: d.Author,
            description: d.Description,
            departurePortId: d.DeparturePortId,
            arrivalPortId: d.ArrivalPortId,
            validityStart: d.ValidityStart,
            validityEnd: d.ValidityEnd,
            updatedAt: d.UpdatedAt,
            metadata: d.Metadata,
            defaults: defaults,
            waypoints: waypoints,
            legs: legs,
            rtzXml: d.RtzXml,
            s421Payload: s421);
    }

    internal sealed class RouteSourceCacheDocument
    {
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;
        public List<CachedRouteSourceDocument> Sources { get; set; } = [];
    }

    internal sealed class CachedRouteSourceDocument
    {
        public string SourceId { get; set; } = string.Empty;
        public string? ProviderName { get; set; }
        public DateTimeOffset? LastSyncedAt { get; set; }
        public List<CachedContributedRouteDocument> Routes { get; set; } = [];
    }

    internal sealed class CachedContributedRouteDocument
    {
        public string? RouteId { get; set; }
        public string? Name { get; set; }
        public int? Edition { get; set; }
        public string? Group { get; set; }
        public string? Category { get; set; }
        public List<string>? Tags { get; set; }
        public List<string>? FleetIds { get; set; }
        public bool? IsBidirectional { get; set; }
        public string? Author { get; set; }
        public string? Description { get; set; }
        public string? DeparturePortId { get; set; }
        public string? ArrivalPortId { get; set; }
        public DateTimeOffset? ValidityStart { get; set; }
        public DateTimeOffset? ValidityEnd { get; set; }
        public DateTimeOffset? UpdatedAt { get; set; }
        public Dictionary<string, string>? Metadata { get; set; }
        public CachedRouteDefaultsDocument? Defaults { get; set; }
        public List<CachedRouteWaypointDocument>? Waypoints { get; set; }
        public List<CachedRouteLegDocument>? Legs { get; set; }
        public string? RtzXml { get; set; }
        public string? S421PayloadBase64 { get; set; }
    }

    internal sealed class CachedRouteDefaultsDocument
    {
        public double? PlannedSpeedKnots { get; set; }
        public double? PortCrossTrackMetres { get; set; }
        public double? StarboardCrossTrackMetres { get; set; }
        public double? DraftMetres { get; set; }
        public double? SquatMetres { get; set; }
        public double? RequiredUkcMetres { get; set; }
        public double? AirDraftMetres { get; set; }
        public double? RequiredAirGapMetres { get; set; }
    }

    internal sealed class CachedRouteWaypointDocument
    {
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public int? Number { get; set; }
        public string? Name { get; set; }
        public bool? Fixed { get; set; }
        public double? TurnRadiusNm { get; set; }
    }

    internal sealed class CachedRouteLegDocument
    {
        public string? Geometry { get; set; }
        public double? PlannedSpeedKnots { get; set; }
        public double? PortCrossTrackMetres { get; set; }
        public double? StarboardCrossTrackMetres { get; set; }
        public double? PortChannelLimitMetres { get; set; }
        public double? StarboardChannelLimitMetres { get; set; }
        public double? SafetyContourMetres { get; set; }
        public double? SafetyDepthMetres { get; set; }
        public double? SogMinKnots { get; set; }
        public double? SogMaxKnots { get; set; }
        public double? DraftMetres { get; set; }
        public double? StaticUkcMetres { get; set; }
        public double? DynamicUkcMetres { get; set; }
        public double? SafetyMarginMetres { get; set; }
        public string? Note { get; set; }
    }
}
