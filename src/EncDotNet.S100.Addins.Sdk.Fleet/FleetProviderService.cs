using System.Diagnostics.CodeAnalysis;
using EncDotNet.S100.Addins.Protocol.Fleet.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ProtocolFleetProvider = EncDotNet.S100.Addins.Protocol.Fleet.V1.FleetProvider;

namespace EncDotNet.S100.Addins.Sdk.Fleet;

/// <summary>Serves <c>fleet.provider.v1</c> with a provider from the add-in's services.</summary>
internal sealed class FleetProviderService<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>(
    IServiceProvider services,
    IHostApplicationLifetime lifetime,
    ILogger<TProvider> logger) : ProtocolFleetProvider.FleetProviderBase
    where TProvider : FleetProvider
{
    public override Task<FleetProviderCapabilities> GetCapabilities(GetFleetCapabilitiesRequest request, ServerCallContext context)
    {
        var provider = services.GetRequiredService<TProvider>();
        var interval = provider.RecommendedSyncInterval is { } recommended && recommended > TimeSpan.Zero
            ? (int)Math.Min(int.MaxValue, Math.Round(recommended.TotalSeconds))
            : 0;
        return Task.FromResult(new FleetProviderCapabilities
        {
            ProviderName = provider.ProviderName,
            IsSimulated = provider.IsSimulated,
            SupportsVoyageRoutes = provider.SupportsVoyageRoutes,
            SupportsRefreshCommand = provider.SupportsRefreshCommand,
            RecommendedSyncIntervalSeconds = interval,
        });
    }

    public override async Task Stream(
        IAsyncStreamReader<FleetClientCommand> requestStream,
        IServerStreamWriter<FleetServerEvent> responseStream,
        ServerCallContext context)
    {
        using var stop = AddinStreams.LinkToCall(context, lifetime);
        var subscribe = await AddinStreams.ReadSubscribeAsync(
            requestStream,
            static command => command.CommandCase == FleetClientCommand.CommandOneofCase.Subscribe,
            stop.Token).ConfigureAwait(false);
        var provider = services.GetRequiredService<TProvider>();
        var call = new FleetStreamCall(subscribe.Subscribe, requestStream, responseStream, services, logger);
        await provider.ServeAsync(call, stop.Token).ConfigureAwait(false);
    }
}
