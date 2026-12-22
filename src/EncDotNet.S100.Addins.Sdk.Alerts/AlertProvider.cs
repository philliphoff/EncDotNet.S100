using EncDotNet.S100.Addins.Protocol.Alerts.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Addins.Sdk.Alerts;

/// <summary>The base of every alerts provider. Derive from <see cref="AlertProvider{TOptions}"/>.</summary>
public abstract class AlertProvider
{
    private protected AlertProvider()
    {
    }

    /// <summary>
    /// How the SDK batches the provider's raises and clears. By default they
    /// go out within a tenth of a second.
    /// </summary>
    public virtual AddinStreamOptions StreamOptions { get; } = new() { BatchInterval = TimeSpan.FromMilliseconds(100), MaxBatchSize = 100, Capacity = 1000 };

    internal abstract Task ServeAsync(AlertsStreamCall call, CancellationToken cancellationToken);
}

/// <summary>
/// An alerts provider: serves the <c>alerts.provider.v1</c> capability.
/// Register it with <see cref="AlertsAddinBuilderExtensions.AddAlertProvider{TProvider}"/>.
/// </summary>
/// <typeparam name="TOptions">The add-in's options type, or <see cref="AddinNoOptions"/>.</typeparam>
/// <remarks>
/// <para>
/// The SDK creates the provider from the add-in's services for each call, so
/// its constructor can take services, such as an <see cref="IHostContext"/>.
/// It binds the options the host sends, sends a status before anything else,
/// writes raises and clears from one writer, and passes on the host's
/// acknowledgements.
/// </para>
/// <para>
/// When the call ends, the host clears every alert the provider raised, so
/// there's no need to clear them on the way out.
/// </para>
/// </remarks>
/// <example>
/// <code language="csharp">
/// public sealed class DepthAlarm(IHostContext host) : AlertProvider&lt;DepthAlarmOptions&gt;
/// {
///     protected override async Task RunAsync(IAlertSession&lt;DepthAlarmOptions&gt; session, CancellationToken cancellationToken)
///     {
///         await foreach (var ship in host.OwnShip.WatchAsync(TimeSpan.FromSeconds(1), cancellationToken))
///         {
///             // Sample the depths ahead, then session.Raise(...) or session.Clear(...).
///         }
///     }
/// }
/// </code>
/// </example>
public abstract class AlertProvider<TOptions> : AlertProvider, IAddinProvider
    where TOptions : class, IAddinOptions<TOptions>
{
    /// <summary>Creates a provider.</summary>
    protected AlertProvider()
    {
    }

    /// <inheritdoc />
    static void IAddinProvider.AddOptionsTo(AddinApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddOptions<TOptions>();
    }

    /// <summary>
    /// Watches for one subscription until <paramref name="cancellationToken"/>
    /// is cancelled, when the host ends the subscription or the add-in stops.
    /// </summary>
    /// <param name="session">The subscription.</param>
    /// <param name="cancellationToken">Cancelled when the subscription ends.</param>
    /// <returns>A task that completes when the provider has stopped watching.</returns>
    /// <remarks>
    /// An exception other than cancellation ends the subscription: the SDK
    /// sends the host an <see cref="AlertsProviderState.Error"/> status with the
    /// exception's message, and the host clears the alerts and subscribes again
    /// later.
    /// </remarks>
    protected abstract Task RunAsync(IAlertSession<TOptions> session, CancellationToken cancellationToken);

    /// <summary>
    /// Called when the user acknowledges an alert, on the thread that reads the
    /// host's commands. Keep it short. By default it does nothing: the alert
    /// stays raised until the provider clears it.
    /// </summary>
    /// <param name="session">The subscription.</param>
    /// <param name="alertId">The alert's id.</param>
    protected virtual void OnAcknowledged(IAlertSession<TOptions> session, string alertId)
    {
    }

    internal override async Task ServeAsync(AlertsStreamCall call, CancellationToken cancellationToken)
    {
        var options = call.GetBinder<TOptions>().BindOrThrow(call.Subscribe.Config);
        var session = new AlertSession<TOptions>(options, call.Subscribe, StreamOptions);
        session.OnAcknowledged(id => OnAcknowledged(session, id));
        await call.RunAsync(session, ct => RunAsync(session, ct), cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>One <c>Stream</c> call, after its subscribe command.</summary>
internal sealed class AlertsStreamCall(
    AlertsSubscribeCommand subscribe,
    IAsyncStreamReader<AlertsClientCommand> commands,
    IServerStreamWriter<AlertsServerEvent> responses,
    IServiceProvider services,
    ILogger logger)
{
    public AlertsSubscribeCommand Subscribe => subscribe;

    public AddinOptionsBinder<TOptions> GetBinder<TOptions>()
        where TOptions : class, IAddinOptions<TOptions> =>
        services.GetRequiredService<AddinOptionsBinder<TOptions>>();

    public async Task RunAsync<TOptions>(AlertSession<TOptions> session, Func<CancellationToken, Task> run, CancellationToken cancellationToken)
        where TOptions : class
    {
        // Watching goes out first unless the provider sets a status before the writer starts.
        var watching = AlertsMapping.ToProto(AlertsProviderState.Watching, null);
        await responses.WriteAsync(new AlertsServerEvent { Status = watching }, cancellationToken).ConfigureAwait(false);
        await AddinStreams.RunProviderAsync(
            session.Queue,
            run,
            async (changes, status, ct) =>
            {
                if (AlertsMapping.ToEvent(changes, status) is { } evt)
                {
                    await responses.WriteAsync(evt, ct).ConfigureAwait(false);
                }
            },
            static ex => AlertsMapping.ToProto(AlertsProviderState.Error, ex.Message),
            ct => AddinStreams.ReadCommandsAsync(commands, session.Apply, ct),
            logger,
            cancellationToken).ConfigureAwait(false);
    }
}
