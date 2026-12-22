using EncDotNet.S100.Addins.Protocol.Sonar.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Addins.Sdk.Sonar;

/// <summary>One <c>Stream</c> call.</summary>
internal sealed class SonarStreamCall(
    SonarSubscribeRequest request,
    IServerStreamWriter<SonarServerEvent> responses,
    IServiceProvider services,
    ILogger logger)
{
    public SonarSubscribeRequest Request => request;

    public AddinOptionsBinder<TOptions> GetBinder<TOptions>()
        where TOptions : class, IAddinOptions<TOptions> =>
        services.GetRequiredService<AddinOptionsBinder<TOptions>>();

    public Task RunAsync<TOptions>(SonarSession<TOptions> session, Func<CancellationToken, Task> run, CancellationToken cancellationToken)
        where TOptions : class
    {
        var streamingSent = false;
        return AddinStreams.RunProviderAsync(
            session.Queue,
            run,
            async (pings, status, ct) =>
            {
                // The first pings say Streaming, even over the SDK's own Connecting, unless the provider set a status.
                if (pings.Count > 0 && !streamingSent && !session.StatusSet)
                {
                    status = SonarMapping.ToProto(SonarProviderState.Streaming, null);
                }

                streamingSent |= pings.Count > 0;
                await responses.WriteAsync(SonarMapping.ToEvent(pings, status), ct).ConfigureAwait(false);
            },
            static ex => SonarMapping.ToProto(SonarProviderState.Error, ex.Message),
            readCommands: null,
            logger,
            cancellationToken);
    }
}
