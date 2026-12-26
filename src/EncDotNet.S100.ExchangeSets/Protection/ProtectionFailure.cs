namespace EncDotNet.S100.ExchangeSets.Protection;

/// <summary>
/// Why protected data can't be read, as one classification across permit
/// authentication, permit policy and decryption.
/// </summary>
/// <remarks>
/// S-100 Edition 5.2.1 Part 15 §15-6, §15-7.4. The detailed outcome stays on the
/// result or exception that carries this value.
/// </remarks>
public enum ProtectionFailure
{
    /// <summary>No permit covers the dataset (§15-7.4.4).</summary>
    PermitMissing,

    /// <summary>
    /// The permit file is unsigned, malformed, or doesn't match its signature
    /// (§15-7.4.5).
    /// </summary>
    PermitInvalid,

    /// <summary>
    /// The permit file's signer has no valid certificate from a trusted Scheme
    /// Administrator (§15-7.4.5).
    /// </summary>
    PermitUntrusted,

    /// <summary>The dataset was issued after its permit expired (§15-7.4.4).</summary>
    PermitExpired,

    /// <summary>
    /// The permit is for another edition or issue of the dataset, or the
    /// catalogue lacks what's needed to tell (§15-7.4.4).
    /// </summary>
    PermitNotApplicable,

    /// <summary>The permit was issued for a system that isn't one of the client's (§15-7.4.2).</summary>
    PermitForAnotherSystem,

    /// <summary>
    /// The permit authorizes the dataset, but its key doesn't decrypt it, most
    /// likely because the hardware id is wrong (§15-7.3).
    /// </summary>
    WrongKey,

    /// <summary>The protected file is damaged, whatever the key (§15-5.2, §15-6.2).</summary>
    DataCorrupt,
}
