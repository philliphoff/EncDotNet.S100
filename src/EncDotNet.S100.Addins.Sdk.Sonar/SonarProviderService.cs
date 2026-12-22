using System.Diagnostics.CodeAnalysis;
using EncDotNet.S100.Addins.Protocol.Sonar.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ProtocolSonarProvider = EncDotNet.S100.Addins.Protocol.Sonar.V1.SonarProvider;

namespace EncDotNet.S100.Addins.Sdk.Sonar;

/// <summary>Serves <c>sonar.provider.v1</c> with a provider from the add-in's services.</summary>
internal sealed class SonarProviderService<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>(
    IServiceProvider services,
    IHostApplicationLifetime lifetime,
    ILogger<TProvider> logger) : ProtocolSonarProvider.SonarProviderBase
    where TProvider : SonarProvider
{
    public override Task<SonarProviderCapabilities> GetCapabilities(GetSonarCapabilitiesRequest request, ServerCallContext context)
    {
        var provider = services.GetRequiredService<TProvider>();
        return Task.FromResult(new SonarProviderCapabilities
        {
            Model = provider.Model,
            IsSimulated = provider.IsSimulated,
            IsMotionCompensated = provider.IsMotionCompensated,
        });
    }

    public override async Task Stream(SonarSubscribeRequest request, IServerStreamWriter<SonarServerEvent> responseStream, ServerCallContext context)
    {
        using var stop = AddinStreams.LinkToCall(context, lifetime);
        var provider = services.GetRequiredService<TProvider>();
        await provider.ServeAsync(new SonarStreamCall(request, responseStream, services, logger), stop.Token).ConfigureAwait(false);
    }
}
