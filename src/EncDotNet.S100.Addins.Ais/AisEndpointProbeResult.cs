using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Addins.Ais;

/// <summary>What <see cref="AisEndpointProbe.TryAsync"/> found.</summary>
public sealed record AisEndpointProbeResult
{
    /// <summary>What the endpoint says about itself, or <see langword="null"/> when the try failed.</summary>
    public AddinManifest? Manifest { get; init; }

    /// <summary>Why it failed, or <see langword="null"/> when there's a <see cref="Manifest"/>.</summary>
    public CodedError? Failure { get; init; }
}
