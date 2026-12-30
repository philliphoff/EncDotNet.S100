using System.Collections.ObjectModel;

namespace EncDotNet.S100.Addins.Routes;

/// <summary>
/// Immutable point-in-time snapshot of the contributed routes and sync status
/// held by an <see cref="AddinRouteFeed"/>.
/// </summary>
public sealed class AddinRouteSnapshot
{
    /// <summary>An empty snapshot for a stopped feed.</summary>
    public static AddinRouteSnapshot Empty { get; } = new(
        ReadOnlyCollection<AddinContributedRoute>.Empty,
        AddinRouteFeedState.Stopped,
        statusMessage: null,
        lastSyncedAt: null);

    /// <summary>Creates an immutable route snapshot.</summary>
    /// <param name="routes">Contributed routes held by the feed.</param>
    /// <param name="state">Feed state at the time of the snapshot.</param>
    /// <param name="statusMessage">Optional status or error text.</param>
    /// <param name="lastSyncedAt">When the provider last completed a sync, if known.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="routes"/> is <see langword="null"/>.</exception>
    public AddinRouteSnapshot(
        IReadOnlyList<AddinContributedRoute> routes,
        AddinRouteFeedState state,
        string? statusMessage,
        DateTimeOffset? lastSyncedAt)
    {
        ArgumentNullException.ThrowIfNull(routes);
        Routes = routes.Count == 0 ? ReadOnlyCollection<AddinContributedRoute>.Empty : Array.AsReadOnly([.. routes]);
        State = state;
        StatusMessage = statusMessage;
        LastSyncedAt = lastSyncedAt;
    }

    /// <summary>Contributed routes, in arrival order.</summary>
    public IReadOnlyList<AddinContributedRoute> Routes { get; }

    /// <summary>Feed state when this snapshot was produced.</summary>
    public AddinRouteFeedState State { get; }

    /// <summary>Optional status or error message reported by the provider or transport.</summary>
    public string? StatusMessage { get; }

    /// <summary>When the provider last completed a sync, or <see langword="null"/> if not yet synced.</summary>
    public DateTimeOffset? LastSyncedAt { get; }
}
