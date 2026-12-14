using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Watch;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>
/// The loaded charts' watch features (<see cref="ChartWatchFeatureSource"/>):
/// one source per set of loaded datasets, built again when the set changes,
/// so each is read once however often it is asked.
/// </summary>
internal sealed class ChartWatchFeatures
{
    private readonly IDatasetCatalog _catalog;
    private readonly Lock _lock = new();
    private (IReadOnlyList<LoadedDataset> Datasets, ChartWatchFeatureSource Source)? _cached;

    /// <summary>Creates the service over a catalog.</summary>
    /// <param name="catalog">The loaded datasets.</param>
    public ChartWatchFeatures(IDatasetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
    }

    /// <summary>The watch features of the datasets loaded now.</summary>
    public ChartWatchFeatureSource Current
    {
        get
        {
            var datasets = _catalog.Datasets;
            lock (_lock)
            {
                if (_cached is { } cached && ReferenceEquals(cached.Datasets, datasets))
                    return cached.Source;
                var source = ChartWatchFeatureSource.FromDatasets(datasets);
                _cached = (datasets, source);
                return source;
            }
        }
    }

    /// <summary>The limits a new area starts at, from the charted water it covers.</summary>
    /// <param name="area">The new area.</param>
    public WatchLimits SuggestLimits(WatchArea area) => Current.SuggestLimits(area);
}
