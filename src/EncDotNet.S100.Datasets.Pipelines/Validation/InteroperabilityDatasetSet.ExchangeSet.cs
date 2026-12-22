using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.Pipelines.Validation;

public sealed partial class InteroperabilityDatasetSet
{
    /// <summary>
    /// Reads the datasets of an exchange set into memory. S-101 cells have
    /// their updates applied. Withdrawn datasets and products that this
    /// library doesn't know are left out; a dataset that is encrypted,
    /// compressed or can't be read is in <see cref="Unread"/>.
    /// </summary>
    /// <param name="exchangeSet">The exchange set.</param>
    /// <param name="transforms">The transform factory that the rules run with (<see cref="EncDotNet.S100.Validation.ValidationContext.CrsTransformFactory"/>).</param>
    /// <param name="cells">The S-101 cells when the caller has read them (<see cref="S101ExchangeSetValidation.ReadAsync"/>), so they aren't read again.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    public static async Task<InteroperabilityDatasetSet> ReadAsync(
        ExchangeSet exchangeSet,
        ICrsTransformFactory? transforms = null,
        IReadOnlyList<S101DatasetFiles>? cells = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exchangeSet);
        cells ??= await S101ExchangeSetValidation.ReadAsync(exchangeSet, cancellationToken).ConfigureAwait(false);

        var entries = exchangeSet.Catalogue.DatasetDiscoveryMetadata.Where(d => !d.IsWithdrawal).ToList();
        var repeated = entries.GroupBy(d => FileName(d), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var datasets = new List<InteroperabilityDataset>();
        var unread = new List<UnreadInteroperabilityDataset>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = FileName(entry);
            var cell = cells.FirstOrDefault(c => string.Equals(c.Base.Name, name, StringComparison.OrdinalIgnoreCase));
            var product = cell is not null ? "S-101" : DatasetPipelineFactory.MapProductSpecificationToSpec(entry.ProductSpecification);

            // An update has no data of its own.
            if (product is null || (cell is null && IsUpdate(entry)))
            {
                continue;
            }

            // The same names as the exchange-set findings have, unless two
            // datasets share one.
            var id = repeated.Contains(name) ? entry.RelativePath : name;
            if (!used.Add(id))
            {
                continue;
            }

            if ((entry.DataProtection ? "it is encrypted" : entry.CompressionFlag ? "it is compressed" : null) is { } closed)
            {
                unread.Add(new UnreadInteroperabilityDataset(id, product, closed));
                continue;
            }

            try
            {
                if (await LoadAsync(exchangeSet, entry, id, product, cell, transforms, cancellationToken).ConfigureAwait(false) is { } dataset)
                {
                    datasets.Add(new InteroperabilityDataset { Dataset = dataset, Metadata = entry });
                }
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                // Its own rule pack or the exchange-set checks say what is wrong with it.
                unread.Add(new UnreadInteroperabilityDataset(id, product, "it can't be read"));
            }
        }

        return new InteroperabilityDatasetSet { Datasets = datasets, Unread = unread };
    }

    private static async Task<LoadedDataset?> LoadAsync(
        ExchangeSet exchangeSet, DatasetDiscoveryMetadata entry, string id, string product, S101DatasetFiles? cell,
        ICrsTransformFactory? transforms, CancellationToken cancellationToken)
    {
        if (cell is not null)
        {
            var document = cell.Base.Document ?? throw new FormatException(cell.Base.ReadError);
            var updates = cell.Updates.Select(u => u.Document).OfType<S101Document>().ToArray();
            var applied = updates.Length == 0 ? document : S101UpdateApplicator.Apply(document, updates, out _);
            return LoadedDatasetProjector.BuildFromData(new DatasetId(id), new S101DatasetData(S101Dataset.FromDocument(applied)), transforms);
        }

        using var stream = await AssetSourceHelpers.OpenSeekableAsync(exchangeSet.Source, entry.RelativePath, cancellationToken).ConfigureAwait(false);
        return LoadedDatasetProjector.Project(new DatasetId(id), product, stream, transforms: transforms);
    }

    private static bool IsUpdate(DatasetDiscoveryMetadata entry) =>
        !string.Equals(entry.Purpose?.Trim(), "reissue", StringComparison.OrdinalIgnoreCase)
        && (entry.UpdateNumber > 0 || string.Equals(entry.Purpose?.Trim(), "update", StringComparison.OrdinalIgnoreCase));

    private static string FileName(DatasetDiscoveryMetadata entry) =>
        entry.RelativePath[(entry.RelativePath.LastIndexOf('/') + 1)..];
}
