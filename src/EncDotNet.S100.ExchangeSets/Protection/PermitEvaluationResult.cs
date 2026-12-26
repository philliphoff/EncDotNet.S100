namespace EncDotNet.S100.ExchangeSets.Protection;

/// <summary>
/// The result of evaluating a dataset against its Part 15 permit.
/// </summary>
public sealed class PermitEvaluationResult
{
    internal PermitEvaluationResult(
        PermitEvaluationOutcome outcome,
        DatasetDiscoveryMetadata dataset,
        StoredPermit? storedPermit,
        string? detail = null)
    {
        Outcome = outcome;
        Dataset = dataset;
        StoredPermit = storedPermit;
        Detail = detail;
    }

    /// <summary>The permit-policy outcome.</summary>
    public PermitEvaluationOutcome Outcome { get; }

    /// <summary>The catalogue dataset that was evaluated.</summary>
    public DatasetDiscoveryMetadata Dataset { get; }

    /// <summary>The matching permit, when one was found.</summary>
    public DataPermit? Permit => StoredPermit?.Permit;

    /// <summary>
    /// The matching permit with its Data Server and product, when one was found.
    /// </summary>
    public StoredPermit? StoredPermit { get; }

    /// <summary>Additional detail for a rejected dataset.</summary>
    public string? Detail { get; }

    /// <summary>
    /// Why the dataset can't be read, or <see langword="null"/> when the permit
    /// authorizes it or it isn't protected.
    /// </summary>
    public ProtectionFailure? Failure => Outcome switch
    {
        PermitEvaluationOutcome.Allowed or PermitEvaluationOutcome.NotProtected => null,
        PermitEvaluationOutcome.PermitNotFound => ProtectionFailure.PermitMissing,
        PermitEvaluationOutcome.IssuedAfterExpiry => ProtectionFailure.PermitExpired,
        PermitEvaluationOutcome.AddressedToAnotherSystem => ProtectionFailure.PermitForAnotherSystem,
        _ => ProtectionFailure.PermitNotApplicable,
    };

    /// <summary>Whether the permit authorizes the dataset.</summary>
    public bool IsAllowed => Outcome == PermitEvaluationOutcome.Allowed;
}
