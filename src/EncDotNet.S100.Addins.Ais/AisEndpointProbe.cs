using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Core;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Ais;

/// <summary>
/// Tries a remote AIS endpoint once and reads what it says about itself. It
/// sends no options, so no keys.
/// </summary>
public static class AisEndpointProbe
{
    /// <summary>How long a try may take in all.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Connects to <paramref name="address"/> and reads its manifest.</summary>
    /// <param name="address">An address that <see cref="AddinChannelFactory.IsAllowedRemoteAddress"/> accepts.</param>
    /// <param name="timeout">How long it may take; <see cref="DefaultTimeout"/> when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the try.</param>
    /// <returns>The manifest, or why there isn't one.</returns>
    /// <exception cref="ArgumentException">The address is relative, or unencrypted and not on this computer.</exception>
    public static async Task<AisEndpointProbeResult> TryAsync(
        Uri address,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        using var channel = AddinChannelFactory.CreateRemoteChannel(address);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout ?? DefaultTimeout);
        try
        {
            var manifest = await new AddinHost.AddinHostClient(channel)
                .GetManifestAsync(new GetManifestRequest(), cancellationToken: deadline.Token)
                .ConfigureAwait(false);
            return IsAisProvider(manifest)
                ? new AisEndpointProbeResult { Manifest = manifest }
                : new AisEndpointProbeResult { Failure = new CodedError(ConnectionErrors.NotOffered, AddinCapabilities.AisProviderV1) };
        }
        catch (Exception ex) when (ex is RpcException or OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new AisEndpointProbeResult
            {
                Failure = deadline.IsCancellationRequested
                    ? ConnectionErrors.Of(ConnectionErrors.TimedOut, address.AbsoluteUri)
                    : AddinErrors.FromCall(ex, address.AbsoluteUri, AddinCapabilities.AisProviderV1),
            };
        }
    }

    /// <summary>Whether the add-in speaks this version of the protocol and provides AIS.</summary>
    /// <param name="manifest">What the add-in says about itself.</param>
    public static bool IsAisProvider(AddinManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return manifest.ProtocolVersion == AddinCapabilities.CurrentProtocolVersion
            && manifest.Capabilities.Contains(AddinCapabilities.AisProviderV1, StringComparer.OrdinalIgnoreCase);
    }

    internal static string ErrorText(Exception ex) =>
        ex is RpcException { Status.Detail: { Length: > 0 } detail } ? detail : ex.Message;
}
