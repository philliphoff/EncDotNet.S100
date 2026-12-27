using System.Globalization;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Fleet.V1;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Viewer.Resources;
using Grpc.Core;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>Result of probing a remote <c>fleet.provider.v1</c> gRPC endpoint.</summary>
internal sealed record FleetEndpointProbeResult
{
    /// <summary>The endpoint's manifest when it offers <c>fleet.provider.v1</c>.</summary>
    public AddinManifest? Manifest { get; init; }

    /// <summary>The endpoint's fleet provider capabilities when available.</summary>
    public FleetProviderCapabilities? Capabilities { get; init; }

    /// <summary>Localized failure reason, or <see langword="null"/> on success.</summary>
    public string? Error { get; init; }
}

/// <summary>Connects once to a remote fleet provider endpoint to inspect its manifest and options without sending secrets.</summary>
internal static class FleetEndpointProbe
{
    /// <summary>Default timeout for probing a remote fleet endpoint.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Connects to <paramref name="address"/> and reads its manifest and fleet capabilities.</summary>
    /// <param name="address">An endpoint accepted by <see cref="AddinChannelFactory.IsAllowedRemoteAddress"/>.</param>
    /// <param name="timeout">Optional probe timeout; defaults to <see cref="DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the probe.</param>
    public static async Task<FleetEndpointProbeResult> TryAsync(
        Uri address,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(address);
        using var channel = AddinChannelFactory.CreateRemoteChannel(address);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout ?? DefaultTimeout);
        try
        {
            var manifest = await new AddinHost.AddinHostClient(channel)
                .GetManifestAsync(new GetManifestRequest(), cancellationToken: deadline.Token)
                .ConfigureAwait(false);
            if (!IsFleetProvider(manifest))
            {
                return new FleetEndpointProbeResult
                {
                    Error = string.Format(
                        CultureInfo.CurrentCulture,
                        Strings.FleetSources_Error_UnsupportedCapabilityFormat,
                        AddinCapabilities.FleetProviderV1),
                };
            }

            var capabilities = await new FleetProvider.FleetProviderClient(channel)
                .GetCapabilitiesAsync(new GetFleetCapabilitiesRequest(), cancellationToken: deadline.Token)
                .ConfigureAwait(false);
            return new FleetEndpointProbeResult { Manifest = manifest, Capabilities = capabilities };
        }
        catch (Exception ex) when (ex is RpcException or OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var error = deadline.IsCancellationRequested
                ? Strings.FleetSources_Error_Timeout
                : ErrorText(ex);
            return new FleetEndpointProbeResult { Error = error };
        }
    }

    /// <summary>Whether <paramref name="manifest"/> matches the current protocol and declares <c>fleet.provider.v1</c>.</summary>
    /// <param name="manifest">The manifest reported by the endpoint.</param>
    public static bool IsFleetProvider(AddinManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return manifest.ProtocolVersion == AddinCapabilities.CurrentProtocolVersion
            && manifest.Capabilities.Contains(AddinCapabilities.FleetProviderV1, StringComparer.OrdinalIgnoreCase);
    }

    private static string ErrorText(Exception exception) => exception is RpcException rpc
        ? rpc.StatusCode == StatusCode.Unimplemented
            ? string.Format(CultureInfo.CurrentCulture, Strings.FleetSources_Error_UnsupportedCapabilityFormat, AddinCapabilities.FleetProviderV1)
            : rpc.Status.DebugException is { } inner && rpc.StatusCode == StatusCode.Unavailable
                ? inner.GetBaseException().Message
                : rpc.Status.Detail is { Length: > 0 } detail
                    ? detail
                    : rpc.Message
        : exception.Message;
}
