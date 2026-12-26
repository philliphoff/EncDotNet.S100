namespace EncDotNet.S100.ExchangeSets.Protection;

/// <summary>
/// An <see cref="IDatasetKeyProvider"/> backed by a <see cref="PermitStore"/>.
/// It finds the permit that authorizes a requested dataset and unwraps its cell
/// key with the hardware id of the system the permit is for.
/// </summary>
/// <remarks>
/// S-100 Edition 5.2.1 Part 15 §15-7. The hardware id is the Data Client system
/// identifier that data permits are bound to. Permits are issued for base
/// datasets only, and the same permit decrypts the incremental updates
/// (§15-7.4.4). When several permits match a dataset, any that authorizes it is
/// enough; the most recently issued one is tried first.
/// </remarks>
public sealed class PermitKeyProvider : IDatasetKeyProvider
{
    private readonly PermitStore _permits;
    private readonly CatalogueDatasetIndex _datasets;

    /// <summary>
    /// Creates a key provider over a permit store.
    /// </summary>
    /// <param name="permits">The client's permits and systems.</param>
    /// <param name="catalogue">
    /// The exchange catalogue whose edition and issue metadata constrain the
    /// permits.
    /// </param>
    public PermitKeyProvider(PermitStore permits, ExchangeCatalogue catalogue)
    {
        ArgumentNullException.ThrowIfNull(permits);
        _permits = permits;
        _datasets = new CatalogueDatasetIndex(catalogue);
    }

    /// <summary>
    /// Creates a key provider over one permit file for one system.
    /// </summary>
    /// <param name="permitFile">The authenticated permit file.</param>
    /// <param name="hardwareId">The Data Client system hardware id.</param>
    /// <param name="catalogue">
    /// The exchange catalogue whose edition and issue metadata constrain the
    /// permits.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="permitFile"/> isn't authenticated.</exception>
    public PermitKeyProvider(PermitFile permitFile, HardwareId hardwareId, ExchangeCatalogue catalogue)
        : this(StoreOf(permitFile, hardwareId), catalogue)
    {
    }

    private static PermitStore StoreOf(PermitFile permitFile, HardwareId hardwareId)
    {
        ArgumentNullException.ThrowIfNull(permitFile);
        return new PermitStore([new DataClientSystem(hardwareId)], [permitFile]);
    }

    /// <summary>
    /// Evaluates the permits that apply to a catalogue dataset.
    /// </summary>
    /// <param name="datasetPath">The dataset's path in the exchange set, or its file name.</param>
    /// <returns>
    /// The structured permit-policy outcome. When every matching permit refuses
    /// the dataset, it is the most recently issued one's.
    /// </returns>
    public PermitEvaluationResult Evaluate(string datasetPath) => EvaluateAll(datasetPath)[0];

    /// <inheritdoc />
    public IReadOnlyList<byte[]> GetCellKeys(string datasetPath)
    {
        var evaluations = EvaluateAll(datasetPath);
        if (evaluations[0].Outcome == PermitEvaluationOutcome.NotProtected)
        {
            return [];
        }

        if (!evaluations[0].IsAllowed)
        {
            throw new DatasetPermitException(evaluations[0]);
        }

        var keys = new List<byte[]>();
        foreach (var stored in evaluations.Where(e => e.IsAllowed).Select(e => e.StoredPermit).OfType<StoredPermit>())
        {
            foreach (var system in stored.Systems)
            {
                var key = stored.Permit.DecryptCellKey(system.HardwareId);
                if (!keys.Exists(k => k.AsSpan().SequenceEqual(key)))
                {
                    keys.Add(key);
                }
            }
        }

        return keys;
    }

    // Every matching permit's outcome, those that authorize the dataset first;
    // never empty.
    private IReadOnlyList<PermitEvaluationResult> EvaluateAll(string datasetPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(datasetPath);

        var fileName = CatalogueDatasetIndex.GetFileName(datasetPath);
        var dataset = _datasets.Find(datasetPath);
        if (dataset is not { DataProtection: true })
        {
            return
            [
                new PermitEvaluationResult(
                    PermitEvaluationOutcome.NotProtected,
                    dataset ?? new DatasetDiscoveryMetadata { FileName = fileName },
                    null),
            ];
        }

        var isUpdate = dataset.UpdateNumber is not (null or 0);
        var baseDataset = isUpdate ? FindBase(dataset) : dataset;
        PermitEvaluationResult[] results =
        [
            .. _permits.Permits
                .Where(p => p.Permit.AppliesTo(fileName) ||
                    (baseDataset is not null && p.Permit.AppliesTo(CatalogueDatasetIndex.GetFileName(baseDataset.RelativePath))))
                .Select(p => Evaluate(p, dataset, baseDataset, fileName))
                .OrderByDescending(r => r.IsAllowed)
                .ThenBy(r => r.Outcome == PermitEvaluationOutcome.AddressedToAnotherSystem),
        ];

        return results.Length > 0
            ? results
            :
            [
                new PermitEvaluationResult(
                    PermitEvaluationOutcome.PermitNotFound,
                    dataset,
                    null,
                    $"No dataset permit was found for protected dataset '{fileName}'."),
            ];
    }

    private static PermitEvaluationResult Evaluate(
        StoredPermit stored,
        DatasetDiscoveryMetadata dataset,
        DatasetDiscoveryMetadata? identityDataset,
        string fileName)
    {
        var permit = stored.Permit;

        PermitEvaluationResult Reject(PermitEvaluationOutcome outcome, string detail) =>
            new(outcome, dataset, stored, detail);

        if (!stored.IsForKnownSystem)
        {
            return Reject(
                PermitEvaluationOutcome.AddressedToAnotherSystem,
                $"The permit for protected dataset '{fileName}' was issued for another system.");
        }

        if (identityDataset is null)
        {
            return Reject(
                PermitEvaluationOutcome.BaseDatasetMissing,
                $"Protected update '{fileName}' cannot be evaluated because its base dataset is absent.");
        }

        if (permit.EditionNumber is int permittedEdition)
        {
            if (identityDataset.EditionNumber is not int datasetEdition)
            {
                return Reject(
                    PermitEvaluationOutcome.EditionNumberMissing,
                    $"Protected dataset '{fileName}' omits the edition number required by its permit.");
            }

            if (datasetEdition != permittedEdition)
            {
                return Reject(
                    PermitEvaluationOutcome.EditionMismatch,
                    $"Protected dataset '{fileName}' is edition {datasetEdition}, but its permit is for edition {permittedEdition}.");
            }
        }

        if (permit.EditionNumber is null && permit.IssueDate is DateOnly permittedIssueDate)
        {
            if (PermitFile.ParseDate(identityDataset.IssueDate) is not DateOnly identityIssueDate)
            {
                return Reject(
                    PermitEvaluationOutcome.IssueDateMissing,
                    $"Protected dataset '{fileName}' omits the issue date required by its permit.");
            }

            if (identityIssueDate != permittedIssueDate)
            {
                return Reject(
                    PermitEvaluationOutcome.IssueDateMismatch,
                    $"The base dataset for '{fileName}' was issued on {identityIssueDate:yyyy-MM-dd}, but its permit is for {permittedIssueDate:yyyy-MM-dd}.");
            }
        }

        if (PermitFile.ParseDate(dataset.IssueDate) is not DateOnly issueDate)
        {
            return Reject(
                PermitEvaluationOutcome.IssueDateMissing,
                $"Protected dataset '{fileName}' omits the issue date needed to enforce permit expiry.");
        }

        if (issueDate > permit.Expiry)
        {
            return Reject(
                PermitEvaluationOutcome.IssuedAfterExpiry,
                $"Protected dataset '{fileName}' was issued on {issueDate:yyyy-MM-dd}, after its permit expired on {permit.Expiry:yyyy-MM-dd}.");
        }

        return new PermitEvaluationResult(PermitEvaluationOutcome.Allowed, dataset, stored);
    }

    // An update shares its base dataset's name and differs in extension.
    private DatasetDiscoveryMetadata? FindBase(DatasetDiscoveryMetadata update)
    {
        var name = BaseName(update);
        return _datasets.Datasets.FirstOrDefault(candidate =>
            candidate.UpdateNumber is null or 0 &&
            !candidate.IsWithdrawal &&
            string.Equals(BaseName(candidate), name, StringComparison.OrdinalIgnoreCase));
    }

    private static string BaseName(DatasetDiscoveryMetadata dataset) =>
        Path.GetFileNameWithoutExtension(CatalogueDatasetIndex.GetFileName(dataset.RelativePath));
}
