using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Watch;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>
/// The loaded charts' compliance zones (<see cref="ChartComplianceZoneSource"/>):
/// one source per <see cref="IDatasetCatalog.Datasets"/> snapshot, built again
/// only when the catalog's dataset list changes.
/// </summary>
internal sealed class ChartComplianceZones
{
    private readonly IDatasetCatalog _catalog;
    private readonly Lock _lock = new();
    private (IReadOnlyList<LoadedDataset> Datasets, ChartComplianceZoneSource Source)? _cached;

    /// <summary>Creates the service over a dataset catalog.</summary>
    /// <param name="catalog">The loaded datasets.</param>
    public ChartComplianceZones(IDatasetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
    }

    /// <summary>The compliance zone source of the datasets loaded now.</summary>
    public ChartComplianceZoneSource Current
    {
        get
        {
            var datasets = _catalog.Datasets;
            lock (_lock)
            {
                if (_cached is { } cached && ReferenceEquals(cached.Datasets, datasets))
                    return cached.Source;
                var source = ChartComplianceZoneSource.FromDatasets(datasets);
                _cached = (datasets, source);
                return source;
            }
        }
    }
}
