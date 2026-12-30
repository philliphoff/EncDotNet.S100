namespace EncDotNet.S100.Viewer.Routing;

/// <summary>Where a received, read-only route came from.</summary>
public enum RouteSourceKind
{
    /// <summary>An exchange file opened on disk (S-421 or RTZ).</summary>
    File,

    /// <summary>A live or cached <c>routes.provider.v1</c> add-in or remote endpoint.</summary>
    Provider,
}

/// <summary>
/// Where a received route came from: either an exchange file on disk or a
/// <c>routes.provider.v1</c> route provider source, together with the identity
/// and catalog metadata it carries (#960, #391).
/// </summary>
/// <param name="Format">The exchange format, e.g. <c>"S-421"</c>, <c>"RTZ"</c> or <c>"Provider"</c> (see <see cref="RouteSourceFormats"/>).</param>
/// <param name="FormatVersion">The format's version as the source declares it, e.g. <c>"1.0"</c>, or <c>null</c>.</param>
/// <param name="FilePath">The file the route was read from, or empty for provider-contributed routes.</param>
/// <param name="RouteId">The source's route identifier (S-421 <c>routeID</c> or provider <c>route_id</c>), or <c>null</c> when it has none.</param>
/// <param name="Edition">The route's edition (S-421 <c>routeEditionNo</c> or provider <c>edition</c>), or <c>null</c>.</param>
/// <param name="Status">The raw route status code (S-421 <c>routeInfoStatus</c>, 1 = Initial, 2 = Planned…), or <c>null</c>.</param>
/// <param name="Kind">Whether the route came from an exchange file or a route provider.</param>
/// <param name="ProviderId">Stable identifier of the owning <c>routes.provider.v1</c> source when <paramref name="Kind"/> is <see cref="RouteSourceKind.Provider"/>.</param>
/// <param name="ProviderName">Human-readable name of the owning route provider, when known.</param>
/// <param name="Group">Optional logical grouping within the provider (e.g. <c>"North Sea"</c>).</param>
/// <param name="Category">Optional route category label (e.g. <c>"Standard"</c>, <c>"Approach"</c>).</param>
/// <param name="Tags">Optional free-form tags supplied by the provider.</param>
/// <param name="FleetIds">Optional fleet identifiers this route is associated with.</param>
/// <param name="IsBidirectional">Whether the provider marks this route as commonly traveled in both directions.</param>
/// <param name="LastSyncedAt">UTC timestamp when this provider route was last synced, when known.</param>
/// <param name="IsStale">Whether this provider route is currently showing cached offline data.</param>
/// <param name="UpdatedAt">Provider-supplied last-updated timestamp, when known.</param>
public sealed record RouteSource(
    string Format,
    string? FormatVersion,
    string FilePath,
    string? RouteId,
    int? Edition,
    int? Status,
    RouteSourceKind Kind = RouteSourceKind.File,
    string? ProviderId = null,
    string? ProviderName = null,
    string? Group = null,
    string? Category = null,
    IReadOnlyList<string>? Tags = null,
    IReadOnlyList<string>? FleetIds = null,
    bool IsBidirectional = false,
    DateTimeOffset? LastSyncedAt = null,
    bool IsStale = false,
    DateTimeOffset? UpdatedAt = null)
{
    /// <summary>Creates a <see cref="RouteSource"/> for a route contributed by a <c>routes.provider.v1</c> source.</summary>
    public static RouteSource ForProvider(
        string providerId,
        string providerName,
        string routeId,
        string format = RouteSourceFormats.Provider,
        string? formatVersion = null,
        int? edition = null,
        int? status = null,
        string? group = null,
        string? category = null,
        IReadOnlyList<string>? tags = null,
        IReadOnlyList<string>? fleetIds = null,
        bool isBidirectional = false,
        DateTimeOffset? lastSyncedAt = null,
        bool isStale = false,
        DateTimeOffset? updatedAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(routeId);
        return new RouteSource(
            Format: format,
            FormatVersion: formatVersion,
            FilePath: string.Empty,
            RouteId: routeId,
            Edition: edition,
            Status: status,
            Kind: RouteSourceKind.Provider,
            ProviderId: providerId,
            ProviderName: string.IsNullOrWhiteSpace(providerName) ? providerId : providerName,
            Group: string.IsNullOrWhiteSpace(group) ? null : group.Trim(),
            Category: string.IsNullOrWhiteSpace(category) ? null : category.Trim(),
            Tags: tags is { Count: > 0 } ? [.. tags] : null,
            FleetIds: fleetIds is { Count: > 0 } ? [.. fleetIds] : null,
            IsBidirectional: isBidirectional,
            LastSyncedAt: lastSyncedAt,
            IsStale: isStale,
            UpdatedAt: updatedAt);
    }

    /// <summary>Whether this route came from a <c>routes.provider.v1</c> provider.</summary>
    public bool IsProvider => Kind == RouteSourceKind.Provider;

    /// <summary>Whether this route came from an exchange file on disk.</summary>
    public bool IsFile => Kind == RouteSourceKind.File;

    /// <summary>The file name without its directory, or empty for provider routes.</summary>
    public string FileName => Kind == RouteSourceKind.File && !string.IsNullOrEmpty(FilePath)
        ? Path.GetFileName(FilePath)
        : string.Empty;

    /// <summary>
    /// The key the local check-settings layer and map-pin state are kept under:
    /// <c>provider|{providerId}|{routeId}</c> for provider routes (edition-independent so
    /// check settings and pin state survive routine provider refreshes), else route ID and
    /// edition for exchange files, else the file path when the file gives no ID.
    /// </summary>
    public string CheckSettingsKey
    {
        get
        {
            if (Kind == RouteSourceKind.Provider && !string.IsNullOrEmpty(ProviderId) && !string.IsNullOrEmpty(RouteId))
                return $"provider|{ProviderId}|{RouteId}";
            return RouteId is { Length: > 0 } id
                ? $"{id}|{Edition?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}"
                : $"file|{FilePath}";
        }
    }

    /// <summary>Value-based comparison of all fields including tag and fleet-id sequences.</summary>
    internal bool ValueEquals(RouteSource? other)
    {
        if (ReferenceEquals(this, other))
            return true;
        if (other is null)
            return false;
        return Kind == other.Kind
            && string.Equals(Format, other.Format, StringComparison.Ordinal)
            && string.Equals(FormatVersion, other.FormatVersion, StringComparison.Ordinal)
            && string.Equals(FilePath, other.FilePath, StringComparison.Ordinal)
            && string.Equals(RouteId, other.RouteId, StringComparison.Ordinal)
            && Edition == other.Edition
            && Status == other.Status
            && string.Equals(ProviderId, other.ProviderId, StringComparison.Ordinal)
            && string.Equals(ProviderName, other.ProviderName, StringComparison.Ordinal)
            && string.Equals(Group, other.Group, StringComparison.Ordinal)
            && string.Equals(Category, other.Category, StringComparison.Ordinal)
            && IsBidirectional == other.IsBidirectional
            && LastSyncedAt == other.LastSyncedAt
            && IsStale == other.IsStale
            && UpdatedAt == other.UpdatedAt
            && SequenceEquals(Tags, other.Tags)
            && SequenceEquals(FleetIds, other.FleetIds);
    }

    private static bool SequenceEquals(IReadOnlyList<string>? a, IReadOnlyList<string>? b)
    {
        if (ReferenceEquals(a, b))
            return true;
        if (a is null || b is null || a.Count != b.Count)
            return false;
        for (var i = 0; i < a.Count; i++)
        {
            if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
                return false;
        }
        return true;
    }
}

/// <summary>The exchange format names <see cref="RouteSource.Format"/> uses.</summary>
public static class RouteSourceFormats
{
    /// <summary>IHO S-421 route plan (IEC 63173-1).</summary>
    public const string S421 = "S-421";

    /// <summary>IEC 61174 Annex S route exchange (RTZ). RTZ gives a route no ID or edition.</summary>
    public const string Rtz = "RTZ";

    /// <summary>Structured waypoints and leg metadata from a <c>routes.provider.v1</c> provider.</summary>
    public const string Provider = "Provider";
}

/// <summary>
/// How the map draws a route (#391 concern 11): a display property of any
/// route, not of its kind.
/// </summary>
public enum RouteDisplayMode
{
    /// <summary>The route renderer draws the route (owned routes always; received routes on request).</summary>
    Planning,

    /// <summary>The route's dataset draws it with its own portrayal, and the route renderer draws nothing.</summary>
    Native,
}

/// <summary>An edit was attempted on a received, read-only route.</summary>
public sealed class RouteReadOnlyException : InvalidOperationException
{
    /// <summary>Creates the exception for <paramref name="routeId"/>.</summary>
    /// <param name="routeId">The read-only route's id.</param>
    public RouteReadOnlyException(string routeId)
        : base($"Route '{routeId}' is a received route and is read-only; copy it to edit.")
    {
        RouteId = routeId;
    }

    /// <summary>The read-only route's id.</summary>
    public string RouteId { get; }
}
