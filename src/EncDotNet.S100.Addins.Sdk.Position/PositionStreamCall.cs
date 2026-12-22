using EncDotNet.S100.Addins.Protocol.Position.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Addins.Sdk.Position;

/// <summary>One <c>Stream</c> call, after its subscribe command.</summary>
internal sealed class PositionStreamCall(
    PositionSubscribeCommand subscribe,
    IAsyncStreamReader<PositionClientCommand> commands,
    IServerStreamWriter<PositionServerEvent> responses,
    PositionLatestFix latest,
    IServiceProvider services,
    ILogger logger)
{
    public PositionSubscribeCommand Subscribe => subscribe;

    public PositionLatestFix Latest => latest;

    public AddinOptionsBinder<TOptions> GetBinder<TOptions>()
        where TOptions : class, IAddinOptions<TOptions> =>
        services.GetRequiredService<AddinOptionsBinder<TOptions>>();

    public async Task RunAsync<TOptions>(PositionSession<TOptions> session, Func<CancellationToken, Task> run, CancellationToken cancellationToken)
        where TOptions : class
    {
        using var running = latest.Running();
        var streamingSent = false;
        await AddinStreams.RunProviderAsync(
            session.Queue,
            run,
            async (items, status, ct) =>
            {
                if (status is null && items.Count > 0 && !streamingSent && !session.StatusSet)
                {
                    status = PositionMapping.ToProto(PositionProviderState.Streaming, null);
                }

                streamingSent |= status is not null;
                foreach (var evt in PositionMapping.ToEvents(items, status))
                {
                    await responses.WriteAsync(evt, ct).ConfigureAwait(false);
                }
            },
            static ex => PositionMapping.ToProto(PositionProviderState.Error, ex.Message),
            ct => AddinStreams.ReadCommandsAsync(commands, session.Apply, ct),
            logger,
            cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>One <c>GetCurrentPosition</c> call.</summary>
internal sealed class PositionQuery(GetCurrentPositionRequest request, PositionLatestFix latest, IServiceProvider services)
{
    public GetCurrentPositionRequest Request => request;

    public PositionLatestFix Latest => latest;

    public AddinOptionsBinder<TOptions> GetBinder<TOptions>()
        where TOptions : class, IAddinOptions<TOptions> =>
        services.GetRequiredService<AddinOptionsBinder<TOptions>>();
}
