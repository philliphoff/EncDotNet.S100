using EncDotNet.S100.Addins.Protocol.Routes.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Addins.Sdk.Routes;

/// <summary>The base of every route provider. Derive from <see cref="RouteProvider{TOptions}"/>.</summary>
public abstract class RouteProvider
{
    private protected RouteProvider()
    {
    }

    /// <summary>Human-readable name of the route provider or upstream system.</summary>
    public abstract string ProviderName { get; }

    /// <summary>
    /// Whether the route data is synthetic, for a demonstration or a test.
    /// <see langword="false"/> by default.
    /// </summary>
    public virtual bool IsSimulated => false;

    /// <summary>
    /// Whether this provider honours on-demand refresh commands from the host.
    /// <see langword="true"/> by default.
    /// </summary>
    public virtual bool SupportsRefreshCommand => true;

    /// <summary>
    /// Suggested sync interval, or <see langword="null"/> when none is
    /// recommended. <see langword="null"/> by default.
    /// </summary>
    public virtual TimeSpan? RecommendedSyncInterval => null;

    /// <summary>
    /// How the SDK queues and writes the provider's snapshots and updates.
    /// By default each snapshot or delta goes out immediately.
    /// </summary>
    public virtual AddinStreamOptions StreamOptions { get; } = new() { BatchInterval = TimeSpan.Zero, MaxBatchSize = 16, Capacity = 128 };

    internal abstract Task ServeAsync(RouteStreamCall call, CancellationToken cancellationToken);
}

/// <summary>
/// A route provider: serves the <c>routes.provider.v1</c> capability. Register
/// it with <see cref="RouteAddinBuilderExtensions.AddRouteProvider{TProvider}"/>.
/// </summary>
/// <typeparam name="TOptions">The add-in's options type, or <see cref="AddinNoOptions"/>.</typeparam>
public abstract class RouteProvider<TOptions> : RouteProvider, IAddinProvider
    where TOptions : class, IAddinOptions<TOptions>
{
    /// <summary>Creates a provider.</summary>
    protected RouteProvider()
    {
    }

    /// <inheritdoc />
    static void IAddinProvider.AddOptionsTo(AddinApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddOptions<TOptions>();
    }

    /// <summary>
    /// Runs one subscription until <paramref name="cancellationToken"/> is
    /// cancelled, when the host ends the subscription or the add-in stops.
    /// </summary>
    /// <param name="session">The subscription.</param>
    /// <param name="cancellationToken">Cancelled when the subscription ends.</param>
    /// <returns>A task that completes when the provider has stopped.</returns>
    protected abstract Task RunAsync(IRouteSession<TOptions> session, CancellationToken cancellationToken);

    /// <summary>
    /// Called when the host sends a refresh command, on the thread that reads
    /// the host's commands. Keep it short. By default it does nothing; the
    /// command is also queued for <see cref="IRouteSession{TOptions}.WaitForRefreshAsync"/>
    /// and raised on <see cref="IRouteSession{TOptions}.RefreshRequested"/>.
    /// </summary>
    /// <param name="session">The subscription.</param>
    /// <param name="reason">Optional reason supplied by the host.</param>
    protected virtual void OnRefreshRequested(IRouteSession<TOptions> session, string? reason)
    {
    }

    internal override async Task ServeAsync(RouteStreamCall call, CancellationToken cancellationToken)
    {
        var options = call.GetBinder<TOptions>().BindOrThrow(call.Subscribe.Config);
        var session = new RouteSession<TOptions>(options, call.Subscribe, StreamOptions);
        session.OnRefreshRequested(reason => OnRefreshRequested(session, reason));
        await call.RunAsync(session, ct => RunAsync(session, ct), cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>One <c>Stream</c> call, after its subscribe command.</summary>
internal sealed class RouteStreamCall(
    RouteSubscribeRequest subscribe,
    IAsyncStreamReader<RouteClientCommand> commands,
    IServerStreamWriter<RouteServerEvent> responses,
    IServiceProvider services,
    ILogger logger)
{
    public RouteSubscribeRequest Subscribe => subscribe;

    public AddinOptionsBinder<TOptions> GetBinder<TOptions>()
        where TOptions : class, IAddinOptions<TOptions> =>
        services.GetRequiredService<AddinOptionsBinder<TOptions>>();

    public Task RunAsync<TOptions>(RouteSession<TOptions> session, Func<CancellationToken, Task> run, CancellationToken cancellationToken)
        where TOptions : class =>
        AddinStreams.RunProviderAsync(
            session.Queue,
            run,
            async (events, status, ct) =>
            {
                if (events.Count == 0)
                {
                    if (status is not null)
                    {
                        await responses.WriteAsync(new RouteServerEvent { Status = status }, ct).ConfigureAwait(false);
                    }

                    return;
                }

                for (var i = 0; i < events.Count; i++)
                {
                    var evt = events[i];
                    if (i == events.Count - 1 && status is not null && evt.Status is null)
                    {
                        evt.Status = status;
                    }

                    await responses.WriteAsync(evt, ct).ConfigureAwait(false);
                }

                if (status is not null && events[^1].Status is not null && !ReferenceEquals(events[^1].Status, status))
                {
                    if (status.State != RouteStreamState.Connecting)
                    {
                        await responses.WriteAsync(new RouteServerEvent { Status = status }, ct).ConfigureAwait(false);
                    }
                }
            },
            static ex => RouteMapping.ToProto(RouteProviderState.Error, ex.Message, null),
            ct => AddinStreams.ReadCommandsAsync(commands, session.Apply, ct),
            logger,
            cancellationToken);
}
