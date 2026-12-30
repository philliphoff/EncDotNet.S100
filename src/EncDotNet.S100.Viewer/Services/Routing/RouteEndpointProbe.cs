using System.Globalization;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Routes.V1;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Viewer.Resources;
using Grpc.Core;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>Result of probing a remote <c>routes.provider.v1</c> gRPC endpoint.</summary>
internal sealed record RouteEndpointProbeResult
{
    /// <summary>The endpoint's manifest when it offers <c>routes.provider.v1</c>.</summary>
    public AddinManifest? Manifest { get; init; }

    /// <summary>The endpoint's route provider capabilities when available.</summary>
    public RouteProviderCapabilities? Capabilities { get; init; }

    /// <summary>Localized failure reason, or <see langword="null"/> on success.</summary>
    public string? Error { get; init; }
}

/// <summary>Connects once to a remote route provider endpoint to inspect its manifest and options without sending secrets.</summary>
internal static class RouteEndpointProbe
{
    /// <summary>Default timeout for probing a remote route endpoint.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Connects to <paramref name="address"/> and reads its manifest and route capabilities.</summary>
    public static async Task<RouteEndpointProbeResult> TryAsync(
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
            if (!IsRouteProvider(manifest))
            {
                return new RouteEndpointProbeResult
                {
                    Error = string.Format(
                        CultureInfo.CurrentCulture,
                        Strings.RouteSources_Error_UnsupportedCapabilityFormat,
                        AddinCapabilities.RouteProviderV1),
                };
            }

            var capabilities = await new RouteProvider.RouteProviderClient(channel)
                .GetCapabilitiesAsync(new GetRouteCapabilitiesRequest(), cancellationToken: deadline.Token)
                .ConfigureAwait(false);
            return new RouteEndpointProbeResult { Manifest = manifest, Capabilities = capabilities };
        }
        catch (Exception ex) when (ex is RpcException or OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var error = deadline.IsCancellationRequested
                ? Strings.RouteSources_Error_Timeout
                : ErrorText(ex);
            return new RouteEndpointProbeResult { Error = error };
        }
    }

    /// <summary>Whether <paramref name="manifest"/> matches the current protocol and declares <c>routes.provider.v1</c>.</summary>
    public static bool IsRouteProvider(AddinManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return manifest.ProtocolVersion == AddinCapabilities.CurrentProtocolVersion
            && manifest.Capabilities.Contains(AddinCapabilities.RouteProviderV1, StringComparer.OrdinalIgnoreCase);
    }

    private static string ErrorText(Exception exception) => exception is RpcException rpc
        ? rpc.StatusCode == StatusCode.Unimplemented
            ? string.Format(CultureInfo.CurrentCulture, Strings.RouteSources_Error_UnsupportedCapabilityFormat, AddinCapabilities.RouteProviderV1)
            : rpc.Status.DebugException is { } inner && rpc.StatusCode == StatusCode.Unavailable
                ? inner.GetBaseException().Message
                : rpc.Status.Detail is { Length: > 0 } detail
                    ? detail
                    : rpc.Message
        : exception.Message;
}
