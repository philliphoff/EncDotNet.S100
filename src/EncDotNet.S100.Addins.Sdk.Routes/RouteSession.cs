using System.Threading.Channels;
using EncDotNet.S100.Addins.Protocol.Routes.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;

namespace EncDotNet.S100.Addins.Sdk.Routes;

/// <summary>The <see cref="IRouteSession{TOptions}"/> of one call.</summary>
internal sealed class RouteSession<TOptions> : IRouteSession<TOptions>
    where TOptions : class
{
    private readonly Channel<string?> _refreshes = Channel.CreateUnbounded<string?>(new UnboundedChannelOptions { SingleWriter = true });
    private Action<string?>? _onRefreshRequested;

    public RouteSession(TOptions options, RouteSubscribeRequest raw, AddinStreamOptions streamOptions)
    {
        Options = options;
        Raw = raw;
        Queue = new AddinEventQueue<RouteServerEvent, RouteStreamStatusProto>(streamOptions);

        // The first message always carries a status so the host knows the provider answered.
        Queue.SetStatus(RouteMapping.ToProto(RouteProviderState.Connecting, null, null));
    }

    public TOptions Options { get; }

    public RouteSubscribeRequest Raw { get; }

    public AddinEventQueue<RouteServerEvent, RouteStreamStatusProto> Queue { get; }

    public event EventHandler<RouteRefreshRequestedEventArgs>? RefreshRequested;

    public Task<string?> WaitForRefreshAsync(CancellationToken cancellationToken = default) =>
        _refreshes.Reader.ReadAsync(cancellationToken).AsTask();

    public async ValueTask PublishSnapshotAsync(
        IReadOnlyList<ContributedRoute> routes,
        DateTimeOffset? syncedAt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(routes);
        foreach (var route in routes)
        {
            ArgumentNullException.ThrowIfNull(route, nameof(routes));
            route.Validate();
        }

        var evt = RouteMapping.ToSnapshotEvent(routes, syncedAt ?? DateTimeOffset.UtcNow);
        await Queue.ReportAsync(evt, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask PublishUpdateAsync(
        RouteDelta update,
        DateTimeOffset? syncedAt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        update.Validate();
        var evt = RouteMapping.ToUpdateEvent(update, syncedAt ?? DateTimeOffset.UtcNow);
        await Queue.ReportAsync(evt, cancellationToken).ConfigureAwait(false);
    }

    public void SetStatus(RouteProviderState state, string? message = null, DateTimeOffset? lastSyncedAt = null)
    {
        Queue.SetStatus(RouteMapping.ToProto(state, message, lastSyncedAt));
    }

    public void OnRefreshRequested(Action<string?> handler) => _onRefreshRequested = handler;

    public void Apply(RouteClientCommand command)
    {
        if (command.CommandCase != RouteClientCommand.CommandOneofCase.Refresh)
        {
            return;
        }

        var reason = string.IsNullOrWhiteSpace(command.Refresh.Reason) ? null : command.Refresh.Reason;
        _refreshes.Writer.TryWrite(reason);
        RefreshRequested?.Invoke(this, new RouteRefreshRequestedEventArgs(reason));
        _onRefreshRequested?.Invoke(reason);
    }
}
