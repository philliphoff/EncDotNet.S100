using EncDotNet.S100.Addins.Protocol.Routes.V1;

namespace EncDotNet.S100.Addins.Sdk.Routes;

/// <summary>
/// One subscription from the host: its options, where the provider publishes
/// route snapshots and incremental updates, and how it receives refresh
/// requests. Every member can be used from any thread.
/// </summary>
/// <typeparam name="TOptions">The add-in's options type.</typeparam>
public interface IRouteSession<out TOptions>
    where TOptions : class
{
    /// <summary>The options the host sent, bound and validated.</summary>
    TOptions Options { get; }

    /// <summary>The subscribe request as the host sent it, for a field the SDK doesn't give yet.</summary>
    RouteSubscribeRequest Raw { get; }

    /// <summary>Raised on the command reader thread when the host sends a refresh command.</summary>
    event EventHandler<RouteRefreshRequestedEventArgs>? RefreshRequested;

    /// <summary>Waits for the next refresh request sent by the host.</summary>
    /// <param name="cancellationToken">Cancels waiting.</param>
    /// <returns>The optional reason supplied by the host, or <see langword="null"/> when none was given.</returns>
    Task<string?> WaitForRefreshAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Publishes a full snapshot replacing the host's entire route catalog for
    /// this provider.
    /// </summary>
    /// <param name="routes">All curated routes currently provided.</param>
    /// <param name="syncedAt">When the snapshot was synced; <see langword="null"/> for now.</param>
    /// <param name="cancellationToken">Cancels waiting when the send queue is full.</param>
    /// <returns>A task that completes when the snapshot is queued.</returns>
    /// <exception cref="ArgumentException">A route, waypoint, or leg is invalid.</exception>
    ValueTask PublishSnapshotAsync(
        IReadOnlyList<ContributedRoute> routes,
        DateTimeOffset? syncedAt = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Publishes an incremental route delta to merge into the host's state.
    /// </summary>
    /// <param name="update">The upserts and removals to apply.</param>
    /// <param name="syncedAt">When the delta was synced; <see langword="null"/> for now.</param>
    /// <param name="cancellationToken">Cancels waiting when the send queue is full.</param>
    /// <returns>A task that completes when the update is queued.</returns>
    /// <exception cref="ArgumentException">A route, waypoint, leg, or removed id is invalid.</exception>
    ValueTask PublishUpdateAsync(
        RouteDelta update,
        DateTimeOffset? syncedAt = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the provider's status. The SDK sends
    /// <see cref="RouteProviderState.Connecting"/> first unless the provider
    /// sets another status. When the upstream source cannot be reached, report
    /// <see cref="RouteProviderState.Error"/> and keep trying: there's no need
    /// to end the subscription.
    /// </summary>
    /// <param name="state">What the provider is doing.</param>
    /// <param name="message">A sentence for the user; <see langword="null"/> for none.</param>
    /// <param name="lastSyncedAt">When the provider last completed a sync, if known.</param>
    void SetStatus(RouteProviderState state, string? message = null, DateTimeOffset? lastSyncedAt = null);
}
