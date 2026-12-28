using System.Diagnostics.CodeAnalysis;
using EncDotNet.S100.Addins.Protocol.Ais.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ProtocolAisProvider = EncDotNet.S100.Addins.Protocol.Ais.V1.AisProvider;

namespace EncDotNet.S100.Addins.Sdk.Ais;

/// <summary>Serves <c>ais.provider.v1</c> with a provider from the add-in's services.</summary>
internal sealed class AisProviderService<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>(
    IServiceProvider services,
    IHostApplicationLifetime lifetime,
    ILogger<TProvider> logger) : ProtocolAisProvider.AisProviderBase
    where TProvider : AisProvider
{
    public override Task<AisProviderCapabilities> GetCapabilities(GetAisCapabilitiesRequest request, ServerCallContext context)
    {
        var provider = services.GetRequiredService<TProvider>();
        return Task.FromResult(new AisProviderCapabilities
        {
            // The SDK applies the filter itself, so every provider supports it.
            SupportsAreaFilter = true,
            SupportsLiveAreaUpdate = true,
            SupportsMmsiFilter = true,
            SupportsLiveMmsiUpdate = true,
            SupportsTargetLost = provider.ReportsLostTargets,
            MaxViewportSpanDegrees = provider.MaxAreaSpanDegrees,
            SourceKind = provider.SourceKind switch
            {
                AddinSourceKind.Simulated => AisSourceKind.Simulated,
                AddinSourceKind.Replayed => AisSourceKind.Replayed,
                _ => AisSourceKind.Live,
            },
        });
    }

    public override async Task Stream(
        IAsyncStreamReader<AisClientCommand> requestStream,
        IServerStreamWriter<AisServerBatch> responseStream,
        ServerCallContext context)
    {
        using var stop = AddinStreams.LinkToCall(context, lifetime);
        var subscribe = await AddinStreams.ReadSubscribeAsync(
            requestStream,
            static command => command.CommandCase == AisClientCommand.CommandOneofCase.Subscribe,
            stop.Token).ConfigureAwait(false);
        var provider = services.GetRequiredService<TProvider>();
        var call = new AisStreamCall(subscribe.Subscribe, requestStream, responseStream, services, logger);
        await provider.ServeAsync(call, stop.Token).ConfigureAwait(false);
    }
}
