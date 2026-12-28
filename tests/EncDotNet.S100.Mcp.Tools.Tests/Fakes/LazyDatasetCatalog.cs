using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Geometry;

namespace EncDotNet.S100.Mcp.Tools.Tests.Fakes;

/// <summary>
/// A host with a large exchange set open: its catalog has only the datasets a
/// map has shown (<see cref="Show"/>) or a request has read.
/// </summary>
internal sealed class LazyDatasetCatalog : IDatasetCatalog
{
    private readonly List<LoadedDataset> _all;
    private readonly HashSet<string> _unreadable;
    private readonly int _limit;

    /// <summary>Opens the set with nothing read.</summary>
    /// <param name="all">The set's datasets.</param>
    /// <param name="unreadable">The names of those that can't be read.</param>
    /// <param name="limit">The most one request reads.</param>
    public LazyDatasetCatalog(IEnumerable<LoadedDataset> all, IEnumerable<string>? unreadable = null, int limit = int.MaxValue)
    {
        _all = [.. all];
        _unreadable = [.. unreadable ?? []];
        _limit = limit;
    }

    public IReadOnlyList<LoadedDataset> Datasets { get; private set; } = [];

    /// <summary>The boxes asked for, in order.</summary>
    public List<GeoBoundingBox> Asked { get; } = [];

    public event EventHandler<DatasetCatalogChangedEventArgs>? Changed;

    /// <summary>Reads datasets as a map showing them does.</summary>
    public void Show(params IEnumerable<string> names) => Read(_all.Where(d => names.Contains(d.Id.Value)));

    public Task<DatasetAreaRead> ReadAreaAsync(IReadOnlyList<GeoBoundingBox> area, IReadOnlyCollection<string>? products = null, CancellationToken cancellationToken = default)
    {
        Asked.AddRange(area);
        var wanted = _all.Where(d => !Datasets.Contains(d)
            && (products is null || products.Contains(d.Spec.Name))
            && area.Any(b => b.Meets(d.Bounds))).ToList();
        var bad = wanted.Where(d => _unreadable.Contains(d.Id.Value)).ToList();
        var good = wanted.Except(bad).ToList();
        Read(good.Take(_limit));
        return Task.FromResult(new DatasetAreaRead([.. bad.Concat(good.Skip(_limit)).Select(d => d.Id.Value).Order(StringComparer.Ordinal)])
        {
            ReachedLimit = good.Count > _limit,
        });
    }

    public IReadOnlyList<string> ListUnread(IReadOnlyCollection<string>? products = null) =>
        [.. _all.Except(Datasets).Where(d => products is null || products.Contains(d.Spec.Name)).Select(d => d.Id.Value).Order(StringComparer.Ordinal)];

    private void Read(IEnumerable<LoadedDataset> datasets)
    {
        foreach (var dataset in datasets.ToList())
        {
            if (Datasets.Contains(dataset))
                continue;

            // In the set's order, so two histories that read the same end the same.
            Datasets = [.. _all.Where(d => d == dataset || Datasets.Contains(d))];
            Changed?.Invoke(this, new DatasetCatalogChangedEventArgs { Kind = DatasetCatalogChangeKind.Added, DatasetId = dataset.Id });
        }
    }
}
