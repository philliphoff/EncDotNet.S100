using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.DynamicSources.Ais;

namespace EncDotNet.S100.Addins.Ais;

/// <summary>What <see cref="AisEndpointProbe.TryAsync"/> found.</summary>
public sealed record AisEndpointProbeResult
{
    /// <summary>What the endpoint says about itself, or <see langword="null"/> when the try failed.</summary>
    public AddinManifest? Manifest { get; init; }

    /// <summary>Why it failed, when that's known.</summary>
    public AisConnectionFailure Failure { get; init; }

    /// <summary>The failure in the transport's words, if it said anything.</summary>
    public string? Error { get; init; }
}
