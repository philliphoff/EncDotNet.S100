using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.DynamicSources.Position;

namespace EncDotNet.S100.Addins.Position;

/// <summary>Result of probing a remote gRPC own-ship position endpoint via <see cref="PositionEndpointProbe.TryAsync"/>.</summary>
public sealed record PositionEndpointProbeResult
{
    /// <summary>The manifest returned by the endpoint when it speaks this protocol and provides <c>position.provider.v1</c>.</summary>
    public AddinManifest? Manifest { get; init; }

    /// <summary>Categorized failure when <see cref="Manifest"/> is <see langword="null"/>.</summary>
    public PositionConnectionFailure Failure { get; init; }

    /// <summary>Transport or RPC error detail when <see cref="Manifest"/> is <see langword="null"/>.</summary>
    public string? Error { get; init; }

    /// <summary>Whether the endpoint answered with a compatible <c>position.provider.v1</c> manifest.</summary>
    public bool Succeeded => Manifest is not null;
}
