using EncDotNet.S100.Addins.Protocol.Fleet.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Addins.Sdk.Fleet;

/// <summary>
/// The base of every fleet provider. Derive from <see cref="FleetProvider{TOptions}"/>.
/// </summary>
public abstract class FleetProvider
{
    private protected FleetProvider()
    {
    }

    /// <summary>Human-readable name of the fleet provider or upstream system.</summary>
    public abstract string ProviderName { get; }

    /// <summary>
    /// Whether the fleet data is synthetic, for a demonstration or a test.
    /// <see langword="false"/> by default.
    /// </summary>
    public virtual bool IsSimulated => false;

    /// <summary>
    /// Whether this provider can supply planned voyage route assignments.
    /// <see langword="false"/> by default.
    /// </summary>
    public virtual bool SupportsVoyageRoutes => false;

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

    internal abstract Task ServeAsync(FleetStreamCall call, CancellationToken cancellationToken);
}

/// <summary>
/// A fleet provider: serves the <c>fleet.provider.v1</c> capability. Register
/// it with <see cref="FleetAddinBuilderExtensions.AddFleetProvider{TProvider}"/>.
/// </summary>
/// <typeparam name="TOptions">The add-in's options type, or <see cref="AddinNoOptions"/>.</typeparam>
/// <remarks>
/// The SDK creates the provider from the add-in's services for each call, so
/// its constructor can take services. It binds the options the host sends,
/// answers <c>GetCapabilities</c> without options, ensures the first stream
/// message carries a status, serialises outbound writes, and delivers
/// <c>Refresh</c> commands through <see cref="IFleetSession{TOptions}.RefreshRequested"/>,
/// <see cref="IFleetSession{TOptions}.WaitForRefreshAsync"/>, and
/// <see cref="OnRefreshRequested"/>.
/// </remarks>
public abstract class FleetProvider<TOptions> : FleetProvider, IAddinProvider
    where TOptions : class, IAddinOptions<TOptions>
{
    /// <summary>Creates a provider.</summary>
    protected FleetProvider()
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
    /// <remarks>
    /// An exception other than cancellation ends the subscription: the SDK
    /// sends the host a <see cref="FleetProviderState.Error"/> status with the
    /// exception's message.
    /// </remarks>
    protected abstract Task RunAsync(IFleetSession<TOptions> session, CancellationToken cancellationToken);

    /// <summary>
    /// Called when the host sends a refresh command, on the thread that reads
    /// the host's commands. Keep it short. By default it does nothing; the
    /// command is also queued for <see cref="IFleetSession{TOptions}.WaitForRefreshAsync"/>
    /// and raised on <see cref="IFleetSession{TOptions}.RefreshRequested"/>.
    /// </summary>
    /// <param name="session">The subscription.</param>
    /// <param name="reason">Optional reason supplied by the host.</param>
    protected virtual void OnRefreshRequested(IFleetSession<TOptions> session, string? reason)
    {
    }

    internal override async Task ServeAsync(FleetStreamCall call, CancellationToken cancellationToken)
    {
        var options = call.GetBinder<TOptions>().BindOrThrow(call.Subscribe.Config);
        var session = new FleetSession<TOptions>(options, call.Subscribe, StreamOptions);
        session.OnRefreshRequested(reason => OnRefreshRequested(session, reason));
        await call.RunAsync(session, ct => RunAsync(session, ct), cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>One <c>Stream</c> call, after its subscribe command.</summary>
internal sealed class FleetStreamCall(
    FleetSubscribeRequest subscribe,
    IAsyncStreamReader<FleetClientCommand> commands,
    IServerStreamWriter<FleetServerEvent> responses,
    IServiceProvider services,
    ILogger logger)
{
    public FleetSubscribeRequest Subscribe => subscribe;

    public AddinOptionsBinder<TOptions> GetBinder<TOptions>()
        where TOptions : class, IAddinOptions<TOptions> =>
        services.GetRequiredService<AddinOptionsBinder<TOptions>>();

    public Task RunAsync<TOptions>(FleetSession<TOptions> session, Func<CancellationToken, Task> run, CancellationToken cancellationToken)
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
                        await responses.WriteAsync(new FleetServerEvent { Status = status }, ct).ConfigureAwait(false);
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
                    // Only emit a separate status message if the provider explicitly set a newer status
                    // that differs from the initial Connecting status.
                    if (status.State != FleetStreamState.Connecting)
                    {
                        await responses.WriteAsync(new FleetServerEvent { Status = status }, ct).ConfigureAwait(false);
                    }
                }
            },
            static ex => FleetMapping.ToProto(FleetProviderState.Error, ex.Message, null),
            ct => AddinStreams.ReadCommandsAsync(commands, session.Apply, ct),
            logger,
            cancellationToken);
}
