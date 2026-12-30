using System.Diagnostics.CodeAnalysis;
using EncDotNet.S100.Addins.Protocol.Routes.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ProtocolRouteProvider = EncDotNet.S100.Addins.Protocol.Routes.V1.RouteProvider;

namespace EncDotNet.S100.Addins.Sdk.Routes;

/// <summary>Serves <c>routes.provider.v1</c> with a provider from the add-in's services.</summary>
internal sealed class RouteProviderService<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>(
    IServiceProvider services,
    IHostApplicationLifetime lifetime,
    ILogger<TProvider> logger) : ProtocolRouteProvider.RouteProviderBase
    where TProvider : RouteProvider
{
    public override Task<RouteProviderCapabilities> GetCapabilities(GetRouteCapabilitiesRequest request, ServerCallContext context)
    {
        var provider = services.GetRequiredService<TProvider>();
        var interval = provider.RecommendedSyncInterval is { } recommended && recommended > TimeSpan.Zero
            ? (int)Math.Min(int.MaxValue, Math.Round(recommended.TotalSeconds))
            : 0;
        return Task.FromResult(new RouteProviderCapabilities
        {
            ProviderName = provider.ProviderName,
            IsSimulated = provider.IsSimulated,
            SupportsRefreshCommand = provider.SupportsRefreshCommand,
            RecommendedSyncIntervalSeconds = interval,
        });
    }

    public override async Task Stream(
        IAsyncStreamReader<RouteClientCommand> requestStream,
        IServerStreamWriter<RouteServerEvent> responseStream,
        ServerCallContext context)
    {
        using var stop = AddinStreams.LinkToCall(context, lifetime);
        var subscribe = await AddinStreams.ReadSubscribeAsync(
            requestStream,
            static command => command.CommandCase == RouteClientCommand.CommandOneofCase.Subscribe,
            stop.Token).ConfigureAwait(false);
        var provider = services.GetRequiredService<TProvider>();
        var call = new RouteStreamCall(subscribe.Subscribe, requestStream, responseStream, services, logger);
        await provider.ServeAsync(call, stop.Token).ConfigureAwait(false);
    }
}
