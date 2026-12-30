using System.Text.Json.Serialization;

namespace EncDotNet.S100.Viewer;

/// <summary>
/// Persisted configuration for external <c>routes.provider.v1</c> route sources,
/// stored under <see cref="ViewerSettings.RouteSources"/>.
/// </summary>
/// <remarks>The properties have setters, not <c>init</c>: source-generated JSON would otherwise drop their defaults.</remarks>
internal sealed record RouteSourcesSettings
{
    /// <summary>Configured external route provider sources (local add-ins and remote HTTPS endpoints).</summary>
    public List<SavedRouteSource> Sources { get; set; } = [];
}

/// <summary>Where a configured route provider source comes from.</summary>
internal enum RouteProviderSourceKind
{
    /// <summary>A local out-of-process gRPC add-in offering <c>routes.provider.v1</c>.</summary>
    LocalAddin,

    /// <summary>A remote HTTPS gRPC endpoint offering <c>routes.provider.v1</c>.</summary>
    RemoteEndpoint,
}

/// <summary>One configured route provider source persisted in <see cref="RouteSourcesSettings.Sources"/>.</summary>
internal sealed record SavedRouteSource
{
    /// <summary>Stable unique source identifier (used as <see cref="Routing.RouteSource.ProviderId"/>).</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Display name shown in the Route sources dialog and Routes panel group headers.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Whether this source is enabled and actively synced.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Whether the source is a local add-in or remote HTTPS endpoint.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<RouteProviderSourceKind>))]
    public RouteProviderSourceKind Kind { get; set; } = RouteProviderSourceKind.LocalAddin;

    /// <summary>Add-in manifest id when <see cref="Kind"/> is <see cref="RouteProviderSourceKind.LocalAddin"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AddinId { get; set; }

    /// <summary>Remote HTTPS endpoint URL when <see cref="Kind"/> is <see cref="RouteProviderSourceKind.RemoteEndpoint"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EndpointUrl { get; set; }

    /// <summary>Configured option values by name; secrets are stored as <c>sc-secret:</c> references.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? Options { get; set; }

    /// <summary>Option names whose values are stored in <see cref="Services.Secrets.ISecretStore"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? SecretOptionKeys { get; set; }
}
