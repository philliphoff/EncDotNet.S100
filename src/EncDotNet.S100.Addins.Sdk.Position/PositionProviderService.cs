using System.Diagnostics.CodeAnalysis;
using EncDotNet.S100.Addins.Protocol.Position.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ProtocolPositionProvider = EncDotNet.S100.Addins.Protocol.Position.V1.PositionProvider;

namespace EncDotNet.S100.Addins.Sdk.Position;

/// <summary>Serves <c>position.provider.v1</c> with a provider from the add-in's services.</summary>
internal sealed class PositionProviderService<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>(
    IServiceProvider services,
    IHostApplicationLifetime lifetime,
    PositionLatestFix<TProvider> latest,
    ILogger<TProvider> logger) : ProtocolPositionProvider.PositionProviderBase
    where TProvider : PositionProvider
{
    public override Task<PositionProviderCapabilities> GetCapabilities(GetPositionCapabilitiesRequest request, ServerCallContext context)
    {
        var provider = services.GetRequiredService<TProvider>();
        return Task.FromResult(new PositionProviderCapabilities
        {
            ProvidesPosition = true,
            ProvidesHeading = provider.ProvidesHeading,
            // The SDK answers; when the provider can't, the host falls back to a subscription.
            SupportsOneShotQuery = true,
            ProvidesAccuracy = provider.ProvidesAccuracy,
            ProvidesSatellites = provider.ProvidesSatellites,
            SupportsRateControl = provider.SupportsRateControl,
            MaxUpdateRateHz = provider.MaxUpdateRateHz,
            SourceKind = provider.SourceKind switch
            {
                AddinSourceKind.Simulated => PositionSourceKind.Simulated,
                AddinSourceKind.Replayed => PositionSourceKind.Replayed,
                _ => PositionSourceKind.Live,
            },
        });
    }

    public override async Task<GetCurrentPositionResponse> GetCurrentPosition(GetCurrentPositionRequest request, ServerCallContext context)
    {
        using var stop = AddinStreams.LinkToCall(context, lifetime);
        if (request.TimeoutMs > 0)
        {
            stop.CancelAfter(TimeSpan.FromMilliseconds(request.TimeoutMs));
        }

        var provider = services.GetRequiredService<TProvider>();
        PositionFix? fix;
        try
        {
            fix = await provider.GetCurrentPositionCoreAsync(new PositionQuery(request, latest, services), stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!context.CancellationToken.IsCancellationRequested)
        {
            fix = null;
        }

        if (fix is null)
        {
            throw new RpcException(new Status(StatusCode.Unimplemented, "No fix to hand; subscribe for one."));
        }

        PositionMapping.Validate(fix);
        return new GetCurrentPositionResponse { Fix = PositionMapping.ToProto(fix) };
    }

    public override async Task Stream(
        IAsyncStreamReader<PositionClientCommand> requestStream,
        IServerStreamWriter<PositionServerEvent> responseStream,
        ServerCallContext context)
    {
        using var stop = AddinStreams.LinkToCall(context, lifetime);
        var subscribe = await AddinStreams.ReadSubscribeAsync(
            requestStream,
            static command => command.CommandCase == PositionClientCommand.CommandOneofCase.Subscribe,
            stop.Token).ConfigureAwait(false);
        var provider = services.GetRequiredService<TProvider>();
        var call = new PositionStreamCall(subscribe.Subscribe, requestStream, responseStream, latest, services, logger);
        await provider.ServeAsync(call, stop.Token).ConfigureAwait(false);
    }
}
