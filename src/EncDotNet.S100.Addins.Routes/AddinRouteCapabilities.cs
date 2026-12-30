namespace EncDotNet.S100.Addins.Routes;

/// <summary>Capabilities reported by a <c>routes.provider.v1</c> service.</summary>
/// <param name="ProviderName">Human-readable name of the route provider.</param>
/// <param name="IsSimulated">Whether the route data is synthetic, for a demonstration or test.</param>
/// <param name="SupportsRefreshCommand">Whether the provider honours on-demand refresh requests.</param>
/// <param name="RecommendedSyncInterval">Suggested sync interval, or <see langword="null"/> when none is recommended.</param>
public sealed record AddinRouteCapabilities(
    string ProviderName,
    bool IsSimulated,
    bool SupportsRefreshCommand,
    TimeSpan? RecommendedSyncInterval);
