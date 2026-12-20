using EncDotNet.S100.Addins.Protocol.Ais.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Addins.Sdk.Ais;

/// <summary>One <c>Stream</c> call, after its subscribe command.</summary>
internal sealed class AisStreamCall(
    AisSubscribeCommand subscribe,
    IAsyncStreamReader<AisClientCommand> commands,
    IServerStreamWriter<AisServerBatch> responses,
    IServiceProvider services,
    ILogger logger)
{
    public AisSubscribeCommand Subscribe => subscribe;

    public AddinOptionsBinder<TOptions> GetBinder<TOptions>()
        where TOptions : class, IAddinOptions<TOptions> =>
        services.GetRequiredService<AddinOptionsBinder<TOptions>>();

    public Task RunAsync<TOptions>(AisSession<TOptions> session, Func<CancellationToken, Task> run, CancellationToken cancellationToken)
        where TOptions : class
    {
        var streamingSent = false;
        return AddinStreams.RunProviderAsync(
            session.Queue,
            run,
            async (reports, status, ct) =>
            {
                if (status is null && reports.Count > 0 && !streamingSent && !session.StatusSet)
                {
                    status = AisMapping.ToProto(AisProviderState.Streaming, null);
                }

                streamingSent |= status is not null;
                await responses.WriteAsync(AisMapping.ToBatch(reports, status), ct).ConfigureAwait(false);
            },
            static ex => AisMapping.ToProto(AisProviderState.Error, ex.Message),
            ct => AddinStreams.ReadCommandsAsync(commands, session.Apply, ct),
            logger,
            cancellationToken);
    }
}
