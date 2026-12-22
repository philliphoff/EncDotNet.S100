using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.Pipelines.Validation;

/// <summary>
/// The datasets that <see cref="S158Part98Rules"/> checks together, such as
/// the datasets of an exchange set.
/// </summary>
/// <remarks>
/// The set keeps what the rules work out about its datasets (their data
/// areas, scales and values), so build it, run the rules and drop it. See
/// <c>docs/design/s158-98-interoperability-checks.md</c>.
/// </remarks>
public sealed class InteroperabilityDatasetSet
{
    private readonly object _gate = new();
    private (ICrsTransformFactory? Transforms, InteroperabilityIndex Index)? _index;

    /// <summary>The datasets, in any order. The findings don't depend on it.</summary>
    public required IReadOnlyList<InteroperabilityDataset> Datasets { get; init; }

    /// <summary>The facts about the datasets, worked out once for each transform factory.</summary>
    internal InteroperabilityIndex GetIndex(ICrsTransformFactory? transforms)
    {
        lock (_gate)
        {
            if (_index is not { } current || !ReferenceEquals(current.Transforms, transforms))
            {
                current = (transforms, new InteroperabilityIndex(Datasets, transforms));
                _index = current;
            }

            return current.Index;
        }
    }
}

/// <summary>One dataset of an <see cref="InteroperabilityDatasetSet"/>.</summary>
public sealed class InteroperabilityDataset
{
    /// <summary>The dataset, as an <see cref="IDatasetCatalog"/> loads it. Findings name it by its <see cref="LoadedDataset.Id"/>.</summary>
    public required LoadedDataset Dataset { get; init; }

    /// <summary>
    /// The dataset's entry in the exchange catalogue, or
    /// <see langword="null"/> for a file opened on its own. Only the
    /// catalogue has the display scales of S-102, S-104 and S-111 datasets.
    /// </summary>
    public DatasetDiscoveryMetadata? Metadata { get; init; }
}
