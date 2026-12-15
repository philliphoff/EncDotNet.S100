using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.DynamicSources.Position;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Position;

/// <summary>
/// Probes a remote gRPC own-ship position endpoint once and reads its manifest
/// without sending any options or secrets.
/// </summary>
public static class PositionEndpointProbe
{
    /// <summary>Default probe timeout.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Connects to <paramref name="address"/> and reads its manifest.</summary>
    /// <param name="address">An address accepted by <see cref="AddinChannelFactory.IsAllowedRemoteAddress"/>.</param>
    /// <param name="timeout">Maximum duration for the probe; defaults to <see cref="DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the probe.</param>
    public static async Task<PositionEndpointProbeResult> TryAsync(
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
            return IsPositionProvider(manifest)
                ? new PositionEndpointProbeResult { Manifest = manifest }
                : new PositionEndpointProbeResult { Failure = PositionConnectionFailure.NotOffered };
        }
        catch (Exception ex) when (ex is RpcException or OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new PositionEndpointProbeResult
            {
                Failure = deadline.IsCancellationRequested ? PositionConnectionFailure.TimedOut : Classify(ex),
                Error = ErrorText(ex),
            };
        }
    }

    /// <summary>Whether the add-in speaks this protocol version and offers <c>position.provider.v1</c>.</summary>
    /// <param name="manifest">The manifest reported by the add-in.</param>
    public static bool IsPositionProvider(AddinManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return manifest.ProtocolVersion == AddinCapabilities.CurrentProtocolVersion
            && manifest.Capabilities.Contains(AddinCapabilities.PositionProviderV1, StringComparer.OrdinalIgnoreCase);
    }

    internal static PositionConnectionFailure Classify(Exception ex) => ex switch
    {
        RpcException { StatusCode: StatusCode.Unimplemented } => PositionConnectionFailure.NotOffered,
        RpcException { StatusCode: StatusCode.DeadlineExceeded } => PositionConnectionFailure.TimedOut,
        RpcException { StatusCode: StatusCode.PermissionDenied } => PositionConnectionFailure.PermissionDenied,
        RpcException rpc => PositionConnectionFailures.Classify(rpc.Status.DebugException),
        _ => PositionConnectionFailures.Classify(ex),
    };

    internal static string ErrorText(Exception ex) =>
        ex is RpcException { Status.Detail: { Length: > 0 } detail } ? detail : ex.Message;
}
