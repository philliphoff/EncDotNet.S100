namespace EncDotNet.S100.Addins.Host;

/// <summary>
/// Cryptographic verification status of an add-in's publisher identity.
/// Signing is deferred to a later stage; hosts currently produce
/// <see cref="Unverified"/> and surface that clearly to the user.
/// </summary>
public enum AddinVerificationStatus
{
    /// <summary>No cryptographic signature was verified; publisher text (if any) is self-declared.</summary>
    Unverified,

    /// <summary>Verified against a trusted signing certificate (reserved for future signing support).</summary>
    Verified,

    /// <summary>A signature was present but failed verification (reserved for future signing support).</summary>
    InvalidSignature,
}

/// <summary>Outcome of evaluating an add-in's publisher and signature.</summary>
public sealed record AddinVerificationResult
{
    /// <summary>Whether the publisher identity was cryptographically verified.</summary>
    public required AddinVerificationStatus Status { get; init; }

    /// <summary>Verified or self-declared publisher name, or <see langword="null"/> when omitted.</summary>
    public string? Publisher { get; init; }

    /// <summary>Optional diagnostic or certificate detail (for example thumbprint or failure reason).</summary>
    public string? Details { get; init; }
}

/// <summary>
/// Extension seam for verifying add-in authenticity before approval or launch.
/// The default implementation (<see cref="UnverifiedAddinVerifier"/>) reports
/// every add-in as unverified; a future signing implementation can plug in here
/// without changing the manifest, trust store, or host lifecycle contracts.
/// </summary>
public interface IAddinVerifier
{
    /// <summary>Verifies the add-in described by <paramref name="manifest"/>.</summary>
    /// <param name="manifest">The loaded static manifest.</param>
    /// <param name="contentHash">The computed SHA-256 content fingerprint of the add-in.</param>
    AddinVerificationResult Verify(AddinManifestFile manifest, string contentHash);
}

/// <summary>
/// Default <see cref="IAddinVerifier"/> used until code signing is implemented:
/// reports <see cref="AddinVerificationStatus.Unverified"/> with the manifest's
/// self-declared <see cref="AddinManifestFile.Publisher"/>.
/// </summary>
public sealed class UnverifiedAddinVerifier : IAddinVerifier
{
    /// <summary>Shared singleton instance.</summary>
    public static UnverifiedAddinVerifier Instance { get; } = new();

    /// <inheritdoc />
    public AddinVerificationResult Verify(AddinManifestFile manifest, string contentHash)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return new AddinVerificationResult
        {
            Status = AddinVerificationStatus.Unverified,
            Publisher = manifest.Publisher,
        };
    }
}
