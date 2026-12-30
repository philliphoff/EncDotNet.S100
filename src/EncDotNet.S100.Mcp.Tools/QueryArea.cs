using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Query;

namespace EncDotNet.S100.Mcp.Tools;

/// <summary>Reads the datasets a spatial query is about, before a tool looks through the catalog.</summary>
internal static class QueryArea
{
    /// <summary>
    /// Reads the query's area. Without one the query is about everything the
    /// host has open, which it doesn't read; the datasets it hasn't are reported.
    /// </summary>
    /// <param name="catalog">The loaded datasets.</param>
    /// <param name="query">The area, or <c>null</c>.</param>
    /// <param name="spec">The product asked for, or <c>null</c> for every one.</param>
    /// <param name="dataset">The dataset asked for: its id comes from the catalog, so it's read already.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>The datasets the answer lacks, or <c>null</c>.</returns>
    public static async Task<UnreadDatasets?> ReadAsync(
        IDatasetCatalog catalog, GeoQuery? query, SpecRef? spec, DatasetId? dataset, CancellationToken cancellationToken)
    {
        if (dataset is not null)
        {
            return null;
        }

        var products = Products(spec);
        if (query is null)
        {
            return UnreadDatasets.From(catalog.ListUnread(products));
        }

        var reader = new CatalogAreaReader(catalog);
        await reader.ReadAsync([query.GetBoundingBox().Expand(CatalogAreaReader.MarginMeters)], products, cancellationToken).ConfigureAwait(false);
        return UnreadDatasets.From(reader.Unread);
    }

    /// <summary>A product filter for one spec, or <c>null</c> for every product.</summary>
    /// <param name="spec">The spec, or <c>null</c>.</param>
    public static IReadOnlyCollection<string>? Products(SpecRef? spec) => spec is { } one ? [one.Name] : null;
}
