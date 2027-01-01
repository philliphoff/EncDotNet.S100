using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Sonar.V1;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Core;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Sonar;

/// <summary>What an endpoint answered to <see cref="SonarEndpointProbe.TryAsync"/>.</summary>
public sealed record SonarEndpointProbeResult
{
    /// <summary>Its manifest, when it offers <c>sonar.provider.v1</c>.</summary>
    public AddinManifest? Manifest { get; init; }

    /// <summary>Its sonar, when it offers <c>sonar.provider.v1</c>.</summary>
    public SonarProviderCapabilities? Capabilities { get; init; }

    /// <summary>Why it can't be used, or <see langword="null"/>.</summary>
    public CodedError? Error { get; init; }
}

/// <summary>Asks an endpoint once what it is, without sending it any option or secret.</summary>
public static class SonarEndpointProbe
{
    /// <summary>How long to wait for an answer by default.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Connects to an endpoint and reads its manifest and its sonar's description.</summary>
    /// <param name="address">An address that <see cref="AddinChannelFactory.IsAllowedRemoteAddress"/> accepts.</param>
    /// <param name="timeout">How long to wait; <see cref="DefaultTimeout"/> when it's <c>null</c>.</param>
    /// <param name="cancellationToken">Cancels the probe.</param>
    /// <returns>What it answered.</returns>
    public static async Task<SonarEndpointProbeResult> TryAsync(Uri address, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        using var channel = AddinChannelFactory.CreateRemoteChannel(address);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout ?? DefaultTimeout);
        try
        {
            var manifest = await new AddinHost.AddinHostClient(channel)
                .GetManifestAsync(new GetManifestRequest(), cancellationToken: deadline.Token).ConfigureAwait(false);
            if (!IsSonarProvider(manifest))
            {
                return new SonarEndpointProbeResult { Error = new CodedError(ConnectionErrors.NotOffered, AddinCapabilities.SonarProviderV1) };
            }

            var capabilities = await new SonarProvider.SonarProviderClient(channel)
                .GetCapabilitiesAsync(new GetSonarCapabilitiesRequest(), cancellationToken: deadline.Token).ConfigureAwait(false);
            return new SonarEndpointProbeResult { Manifest = manifest, Capabilities = capabilities };
        }
        catch (Exception ex) when (ex is RpcException or OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new SonarEndpointProbeResult
            {
                Error = deadline.IsCancellationRequested
                    ? ConnectionErrors.Of(ConnectionErrors.TimedOut, address.AbsoluteUri)
                    : AddinErrors.FromCall(ex, address.AbsoluteUri, AddinCapabilities.SonarProviderV1),
            };
        }
    }

    /// <summary>Whether an add-in speaks this protocol version and offers <c>sonar.provider.v1</c>.</summary>
    /// <param name="manifest">The manifest the add-in reported.</param>
    /// <returns>Whether it can be used as a sonar.</returns>
    public static bool IsSonarProvider(AddinManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return manifest.ProtocolVersion == AddinCapabilities.CurrentProtocolVersion
            && manifest.Capabilities.Contains(AddinCapabilities.SonarProviderV1, StringComparer.OrdinalIgnoreCase);
    }
}
