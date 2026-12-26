namespace EncDotNet.S100.Addins.Fleet;

/// <summary>Capabilities reported by a <c>fleet.provider.v1</c> service.</summary>
/// <param name="ProviderName">Human-readable name of the fleet provider.</param>
/// <param name="IsSimulated">Whether the fleet data is synthetic, for a demonstration or test.</param>
/// <param name="SupportsVoyageRoutes">Whether the provider can supply planned voyage route assignments.</param>
/// <param name="SupportsRefreshCommand">Whether the provider honours on-demand refresh requests.</param>
/// <param name="RecommendedSyncInterval">Suggested sync interval, or <see langword="null"/> when none is recommended.</param>
public sealed record AddinFleetCapabilities(
    string ProviderName,
    bool IsSimulated,
    bool SupportsVoyageRoutes,
    bool SupportsRefreshCommand,
    TimeSpan? RecommendedSyncInterval);
