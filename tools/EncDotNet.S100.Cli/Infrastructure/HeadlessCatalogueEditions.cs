using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// <c>s100 mcp serve</c>'s <see cref="ICatalogueEditionController"/>, behind
/// <c>set_catalogue_version</c>: sets a product's policy on the session's
/// <see cref="CatalogueEditions"/> and reopens the product's datasets in the
/// <see cref="HeadlessMutableCatalog"/>, keeping their ids, so the next render
/// draws them with the edition it chooses.
/// </summary>
internal sealed class HeadlessCatalogueEditions : ICatalogueEditionController
{
    private readonly CatalogueEditions _editions;
    private readonly HeadlessMutableCatalog _catalog;

    /// <summary>Creates the controller.</summary>
    /// <param name="editions">The policies the session's processor factory reads.</param>
    /// <param name="catalog">The session's datasets.</param>
    public HeadlessCatalogueEditions(CatalogueEditions editions, HeadlessMutableCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(editions);
        ArgumentNullException.ThrowIfNull(catalog);
        _editions = editions;
        _catalog = catalog;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> VersionedProducts => CatalogueEditions.VersionedProducts;

    /// <inheritdoc />
    public IReadOnlyList<SpecVersion> GetBundledVersions(string product) => CatalogueEditions.GetBundledVersions(product);

    /// <inheritdoc />
    public CatalogueEditionPolicy GetPolicy(string product) => _editions.GetPolicy(product);

    /// <inheritdoc />
    public Task<IReadOnlyList<CatalogueEditionInUse>> SetPolicyAsync(
        string product, CatalogueEditionPolicy policy, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(product);
        cancellationToken.ThrowIfCancellationRequested();

        var name = SpecName.Normalize(product);
        bool IsProducts(IDatasetProcessor p) =>
            p is ICatalogueEditionProcessor && string.Equals(SpecName.Normalize(p.Spec.Name), name, StringComparison.Ordinal);

        // Setting the current policy reopens nothing: report the charts as drawn now.
        var datasets = _editions.GetPolicy(name) == policy
            ? _catalog.ProcessorsWhere(IsProducts)
            : SetAndReopen();

        IReadOnlyList<CatalogueEditionInUse> inUse = [.. datasets
            .Select(d => d.Processor is ICatalogueEditionProcessor editioned ? new CatalogueEditionInUse(d.Id.Value, editioned.CatalogueEdition) : null)
            .OfType<CatalogueEditionInUse>()];
        return Task.FromResult(inUse);

        IReadOnlyList<(Datasets.Pipelines.Catalog.DatasetId Id, IDatasetProcessor Processor)> SetAndReopen()
        {
            _editions.SetPolicy(name, policy);
            return _catalog.Reopen(IsProducts);
        }
    }
}
