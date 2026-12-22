using System.Diagnostics.CodeAnalysis;
using EncDotNet.S100.Addins.Protocol.Alerts.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ProtocolAlertsProvider = EncDotNet.S100.Addins.Protocol.Alerts.V1.AlertsProvider;

namespace EncDotNet.S100.Addins.Sdk.Alerts;

/// <summary>Serves <c>alerts.provider.v1</c> with a provider from the add-in's services.</summary>
internal sealed class AlertsProviderService<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>(
    IServiceProvider services,
    IHostApplicationLifetime lifetime,
    ILogger<TProvider> logger) : ProtocolAlertsProvider.AlertsProviderBase
    where TProvider : AlertProvider
{
    public override async Task Stream(
        IAsyncStreamReader<AlertsClientCommand> requestStream,
        IServerStreamWriter<AlertsServerEvent> responseStream,
        ServerCallContext context)
    {
        using var stop = AddinStreams.LinkToCall(context, lifetime);
        var subscribe = await AddinStreams.ReadSubscribeAsync(
            requestStream,
            static command => command.CommandCase == AlertsClientCommand.CommandOneofCase.Subscribe,
            stop.Token).ConfigureAwait(false);
        var provider = services.GetRequiredService<TProvider>();
        var call = new AlertsStreamCall(subscribe.Subscribe, requestStream, responseStream, services, logger);
        await provider.ServeAsync(call, stop.Token).ConfigureAwait(false);
    }
}
