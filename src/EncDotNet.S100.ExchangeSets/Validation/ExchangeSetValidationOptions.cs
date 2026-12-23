namespace EncDotNet.S100.ExchangeSets.Validation;

/// <summary>What <see cref="ExchangeSetValidationView.ReadAsync"/> can't learn from the exchange set itself.</summary>
public sealed class ExchangeSetValidationOptions
{
    /// <summary>
    /// The name of the folder that holds the catalogue, empty when the
    /// catalogue is at the top of an archive, or <see langword="null"/> when
    /// it isn't known, which skips the folder-name check (S-100 Part 17
    /// §17-4.2).
    /// </summary>
    public string? RootFolderName { get; init; }

    /// <summary>
    /// The verification of the exchange set (<see cref="ExchangeSetVerifier"/>).
    /// The signature checks read its results; without it they find nothing.
    /// </summary>
    public ExchangeSetVerificationResult? Verification { get; init; }

    /// <summary>
    /// Whether <see cref="Verification"/> had trusted Scheme Administrator
    /// roots. Without any, no signer can be trusted, so an untrusted signer
    /// isn't reported.
    /// </summary>
    public bool HasTrustedRoots { get; init; }

    /// <summary>
    /// What the datasets say about themselves, by their path in the exchange
    /// set (<see cref="DatasetDiscoveryMetadata.RelativePath"/>). A dataset
    /// that isn't here isn't compared with the catalogue.
    /// </summary>
    public IReadOnlyDictionary<string, ExchangeSetDatasetFacts> DatasetFacts { get; init; } =
        new Dictionary<string, ExchangeSetDatasetFacts>();
}
