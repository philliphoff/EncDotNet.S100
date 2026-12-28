using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Services.LazyLoading;
using EncDotNet.S100.Viewer.ViewModels;
using IDatasetCatalog = EncDotNet.S100.Datasets.Pipelines.Catalog.IDatasetCatalog;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Adapts the viewer's <see cref="IDatasetLoaderService"/> to the MCP
/// <see cref="IDatasetCatalog"/> contract, exposing each successfully
/// loaded dataset as a typed <see cref="LoadedDataset"/> for the
/// MCP tool surface.
/// </summary>
/// <remarks>
/// <para>
/// Most specs are re-opened from their bytes through
/// <see cref="LoadedDatasetProjector"/>'s stream overload so the catalog
/// snapshot is self-contained — read-only and independent of the loader's
/// rendering state. Re-opening doubles memory for in-process datasets,
/// which is acceptable for an off-by-default tool surface.
/// </para>
/// <para>
/// Legacy S-57 cells are the exception: they are projected from the loader's
/// resident <see cref="S57DatasetProcessor"/> (via
/// <see cref="IDatasetLoaderService.AcquireProcessors"/>), which already holds
/// the cell translated to the S-101 model with any exchange-set updates
/// folded in. That keeps the catalog identity <c>S-57</c>, the real cell
/// bounds, and the same features the map draws. When no processor is
/// available the stream overload translates the base cell itself.
/// </para>
/// <para>
/// Live sources (<see cref="DatasetEntry.IsSource"/>: AIS targets, NDBC
/// observations, predicted tide stations) are projected from their resident
/// processor too, as a <see cref="LiveSourceDatasetData"/> that reads the
/// source's current features on each query, so identify and pick find them.
/// </para>
/// <para>
/// Entries are cached by <see cref="DatasetEntry"/> identity so each
/// file is parsed only once per dataset lifetime. Cache entries are
/// evicted on <see cref="IDatasetLoaderService.DatasetRemoved"/>.
/// </para>
/// <para>
/// Exchange-set entries (where <see cref="DatasetEntry.Source"/> is
/// non-null) are read through their asset source. Specs the projector
/// cannot model are silently skipped — the MCP surface only ever sees
/// datasets it can fully model.
/// </para>
/// </remarks>
internal sealed class ViewerDatasetCatalog : IDatasetCatalog, IDisposable
{
    // LoadedDataset.Bounds is contractually WGS-84; an S-102 tile may be in a
    // projected CRS (e.g. a UTM zone) whose grid georeferencing is native
    // metres, so the projector reprojects its extent through this factory.
    private static readonly ICrsTransformFactory CrsTransforms = new ProjNetCrsTransformFactory();

    private readonly IDatasetLoaderService _loader;
    private readonly Dictionary<DatasetEntry, LoadedDataset> _cache = new();
    private readonly object _gate = new();
    private IReadOnlyList<LoadedDataset> _snapshot = [];
    private ILazyAreaReader? _areaReader;
    private bool _disposed;

    public ViewerDatasetCatalog(IDatasetLoaderService loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        _loader = loader;
        _loader.DatasetLoaded += OnDatasetLoaded;
        _loader.DatasetRemoved += OnDatasetRemoved;
    }

    /// <inheritdoc />
    public IReadOnlyList<LoadedDataset> Datasets => _snapshot;

    /// <inheritdoc />
    public event EventHandler<DatasetCatalogChangedEventArgs>? Changed;

    /// <summary>
    /// Gives the catalog the lazy loader, which reads the cells of a large
    /// exchange set as the maps show them, or for <see cref="ReadAreaAsync"/>.
    /// Without one every opened dataset is read.
    /// </summary>
    /// <param name="reader">The lazy loader.</param>
    internal void AttachAreaReader(ILazyAreaReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        if (_areaReader is { } previous)
            previous.UnreadChanged -= OnUnreadChanged;
        _areaReader = reader;
        reader.UnreadChanged += OnUnreadChanged;
    }

    /// <inheritdoc />
    public Task<DatasetAreaRead> ReadAreaAsync(
        IReadOnlyList<GeoBoundingBox> area,
        IReadOnlyCollection<string>? products = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(area);
        return _areaReader?.ReadAreaAsync(area, products, cancellationToken) ?? Task.FromResult(DatasetAreaRead.Complete);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> ListUnread(IReadOnlyCollection<string>? products = null) => _areaReader?.ListUnread(products) ?? [];

    private void OnUnreadChanged(object? sender, EventArgs e)
    {
        if (!_disposed)
            Changed?.Invoke(this, new DatasetCatalogChangedEventArgs { Kind = DatasetCatalogChangeKind.UnreadChanged });
    }

    /// <summary>
    /// The time map <paramref name="map"/> last drew the entry
    /// <paramref name="dataset"/> was projected from at
    /// (<see cref="DatasetEntry.PortrayalTimeIn"/>; with no map,
    /// <see cref="DatasetEntry.PortrayalTime"/>), or <see langword="null"/>
    /// when it draws it with no time or the dataset isn't one of this catalog's.
    /// </summary>
    /// <param name="dataset">A dataset of <see cref="Datasets"/>.</param>
    /// <param name="map">The map; <see langword="null"/> while no map is open.</param>
    public DateTimeOffset? PortrayalTimeOf(LoadedDataset dataset, MapViewId? map)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        lock (_gate)
        {
            foreach (var (entry, projected) in _cache)
            {
                if (ReferenceEquals(projected, dataset))
                {
                    var time = map is { } id ? entry.PortrayalTimeIn(id) : entry.PortrayalTime;
                    return time?.Start.ToUniversalTime();
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The features map <paramref name="map"/> hides of the entry
    /// <paramref name="dataset"/> was projected from
    /// (<see cref="DatasetEntry.HiddenFeaturesIn"/>; with no map,
    /// <see cref="DatasetEntry.HiddenFeatures"/>), or <see langword="null"/>
    /// when it hides none or the dataset isn't one of this catalog's.
    /// </summary>
    /// <param name="dataset">A dataset of <see cref="Datasets"/>.</param>
    /// <param name="map">The map; <see langword="null"/> while no map is open.</param>
    public IReadOnlySet<string>? HiddenFeaturesOf(LoadedDataset dataset, MapViewId? map)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        lock (_gate)
        {
            foreach (var (entry, projected) in _cache)
            {
                if (ReferenceEquals(projected, dataset))
                    return map is { } id ? entry.HiddenFeaturesIn(id) : entry.HiddenFeatures;
            }
        }

        return null;
    }

    private void OnDatasetLoaded(DatasetEntry entry)
    {
        if (_disposed) return;

        // Plain on-disk entries: require the file to be present so any
        // downstream consumer that DOES need a path can find one.
        // Exchange-set entries instead carry an IAssetSource +
        // RelativePath and are read via streams further down — no on-disk
        // path is required. A live source (AIS targets, NDBC, predicted
        // tide stations) has no file: it's projected from its processor.
        if (!entry.IsFromExchangeSet
            && !entry.IsSource
            && (string.IsNullOrEmpty(entry.FilePath) || !File.Exists(entry.FilePath)))
        {
            return;
        }

        if (entry.IsFromExchangeSet
            && (entry.Source is null || string.IsNullOrEmpty(entry.RelativePath)))
        {
            return;
        }

        LoadedDataset? projected;
        try
        {
            projected = TryProject(entry);
        }
        catch
        {
            // A malformed dataset shouldn't poison the catalog. The
            // viewer will already have surfaced the load error via its
            // own diagnostics; we just skip it here.
            return;
        }

        if (projected is null) return;

        IReadOnlyList<LoadedDataset> next;
        lock (_gate)
        {
            _cache[entry] = projected;
            next = _cache.Values.ToArray();
            _snapshot = next;
        }
        Changed?.Invoke(this, new DatasetCatalogChangedEventArgs
        {
            Kind = DatasetCatalogChangeKind.Added,
            DatasetId = projected.Id,
        });
    }

    private void OnDatasetRemoved(DatasetEntry entry)
    {
        if (_disposed) return;

        DatasetId? removedId = null;
        lock (_gate)
        {
            if (!_cache.TryGetValue(entry, out var prev)) return;
            removedId = prev.Id;
            _cache.Remove(entry);
            _snapshot = _cache.Values.ToArray();
        }
        Changed?.Invoke(this, new DatasetCatalogChangedEventArgs
        {
            Kind = DatasetCatalogChangeKind.Removed,
            DatasetId = removedId,
        });
    }

    private LoadedDataset? TryProject(DatasetEntry entry)
    {
        var id = new DatasetId(entry.DisplayName);
        var externalTextResolver = BuildExternalTextResolver(entry);

        // Prefer the resident processor's model: the loader has already
        // parsed the dataset, so re-reading its bytes here (on the UI thread,
        // once per load) only repeats that work. It is also authoritative
        // about identity — a legacy S-57 cell is translated to the S-101
        // model but stays "S-57" — and carries any exchange-set updates the
        // raw base-cell bytes lack.
        if (TryProjectFromProcessor(entry, id, externalTextResolver) is { } fromProcessor)
        {
            return fromProcessor;
        }

        // A live source's features exist only in its processor.
        if (entry.IsSource)
            return null;

        using var stream = OpenEntryStream(entry);
        return LoadedDatasetProjector.Project(id, entry.ProductSpec, stream, externalTextResolver, CrsTransforms);
    }

    private LoadedDataset? TryProjectFromProcessor(
        DatasetEntry entry, DatasetId id, Func<string, string?>? externalTextResolver)
    {
        using var processors = _loader.AcquireProcessors();
        return processors.TryGetValue(entry, out var processor)
            ? LoadedDatasetProjector.Project(id, processor, externalTextResolver, CrsTransforms)
            : null;
    }

    /// <summary>
    /// Opens the dataset bytes for <paramref name="entry"/> — either from
    /// disk (plain entry) or from its <see cref="DatasetEntry.Source"/>
    /// asset source (exchange-set entry). The returned stream must be
    /// disposed by the caller.
    /// </summary>
    private static Stream OpenEntryStream(DatasetEntry entry)
    {
        if (entry.IsFromExchangeSet)
        {
            // SYNC BRIDGE: IAssetSource.OpenAsync for FileSystem / Zip
            // backings is effectively synchronous (no real I/O latency),
            // and TryProject is called from the synchronous DatasetLoaded
            // event chain. Async-up-the-stack would require flipping the
            // event signature, which is not justified for a one-shot open.
            return entry.Source!.OpenAsync(entry.RelativePath!).GetAwaiter().GetResult();
        }
        return File.OpenRead(entry.FilePath);
    }

    /// <summary>
    /// Builds a file-name → text resolver for an S-101 cell's
    /// <c>fileReference</c> attributes (S-101 Feature Catalogue, aliases
    /// <c>TXTDSC</c> / <c>NTXTDS</c>) when the cell was loaded from an
    /// exchange set, so MCP consumers (<c>identify_features</c> /
    /// <c>pick_features</c>) can surface the referenced text. Returns
    /// <c>null</c> for loose cells with no asset source.
    /// </summary>
    private static Func<string, string?>? BuildExternalTextResolver(DatasetEntry entry)
    {
        if (!entry.IsFromExchangeSet || entry.Source is null)
            return null;

        return new ExternalTextFileResolver(entry.Source, entry.RelativePath).AsDelegate();
    }


    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _loader.DatasetLoaded -= OnDatasetLoaded;
        _loader.DatasetRemoved -= OnDatasetRemoved;
        if (_areaReader is { } reader)
            reader.UnreadChanged -= OnUnreadChanged;
        lock (_gate)
        {
            _cache.Clear();
            _snapshot = [];
        }
    }
}
