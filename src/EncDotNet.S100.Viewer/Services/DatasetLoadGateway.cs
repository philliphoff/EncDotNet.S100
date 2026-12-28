using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Production <see cref="IDatasetLoadGateway"/> that drives the viewer's
/// existing load / unload code paths on the UI thread.
/// </summary>
internal sealed class DatasetLoadGateway : IDatasetLoadGateway
{
    private readonly DatasetsViewModel _datasets;
    private readonly IDatasetLoaderService _loader;
    private readonly IExchangeSetService _exchangeSet;
    private readonly Func<Func<Task>, Task> _dispatcher;
    private readonly SemaphoreSlim _operationGate = new(1, 1);

    /// <param name="datasets">The Datasets panel the loads go through.</param>
    /// <param name="loader">The dataset loader.</param>
    /// <param name="exchangeSet">Opens exchange sets.</param>
    /// <param name="dispatcher">Runs work on the UI thread (the app passes <see cref="UiThread.InvokeAsync(Func{Task})"/>).</param>
    public DatasetLoadGateway(
        DatasetsViewModel datasets,
        IDatasetLoaderService loader,
        IExchangeSetService exchangeSet,
        Func<Func<Task>, Task> dispatcher)
    {
        ArgumentNullException.ThrowIfNull(datasets);
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(exchangeSet);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _datasets = datasets;
        _loader = loader;
        _exchangeSet = exchangeSet;
        _dispatcher = dispatcher;
    }

    /// <inheritdoc />
    public bool IsReady => _loader.IsInitialized;

    /// <inheritdoc />
    public DatasetPathKind Classify(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        if (System.IO.Directory.Exists(path))
        {
            return ExchangeSetDetection.LooksLikeExchangeSetFolder(path)
                    || ExchangeSetDetection.LooksLikeS57ExchangeSetFolder(path)
                    || ExchangeSetDetection.LooksLikeLooseCellFolder(path)
                ? DatasetPathKind.ExchangeSet
                : DatasetPathKind.File;
        }

        if (ExchangeSetDetection.IsZipPath(path)
            && ExchangeSetDetection.LooksLikeExchangeSetZip(path))
        {
            return DatasetPathKind.ExchangeSet;
        }

        if (ExchangeSetDetection.IsS57CataloguePath(path))
        {
            return DatasetPathKind.ExchangeSet;
        }

        return DatasetPathKind.File;
    }

    /// <inheritdoc />
    public async Task<bool> LoadFileAsync(
        string path, string? specHint, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        var loaded = false;
        await _dispatcher(async () =>
        {
            var spec = string.IsNullOrWhiteSpace(specHint)
                ? DatasetPipelineFactory.DetectProductSpec(path)
                : specHint.Trim();
            if (spec is null)
            {
                loaded = false;
                return;
            }

            var entry = _datasets.Add(path, spec);
            try
            {
                await _loader.LoadAsync(entry, cancellationToken).ConfigureAwait(true);
            }
            catch
            {
                // Do not leave a half-loaded entry in the panel / catalog
                // when the load throws; remove it before surfacing the error.
                _datasets.Entries.Remove(entry);
                throw;
            }
            loaded = true;
        }).ConfigureAwait(false);
        return loaded;
    }

    /// <inheritdoc />
    public async Task<ExchangeSetDispatch> TriggerExchangeSetAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var dispatch = ExchangeSetDispatch.Of(0);
        await _dispatcher(async () =>
        {
            var result = await _exchangeSet.OpenAsync(path, progress: null, cancellationToken).ConfigureAwait(true);
            var problems = new List<string>();
            if (!string.IsNullOrWhiteSpace(result.FailureMessage))
            {
                problems.Add(result.FailureMessage);
            }
            problems.AddRange(result.SkipMessages);
            dispatch = new ExchangeSetDispatch(result.Loaded, problems, result.Deferred);
        }).ConfigureAwait(false);
        return dispatch;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<RemovedDataset>> RemoveAsync(string datasetId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(datasetId);
        return RemoveWhereAsync(e => string.Equals(e.DisplayName, datasetId, StringComparison.Ordinal));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<RemovedDataset>> RemoveAllAsync(
        IReadOnlySet<string> datasetIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(datasetIds);
        return RemoveWhereAsync(e => e.IsDeferred || datasetIds.Contains(e.DisplayName));
    }

    private async Task<IReadOnlyList<RemovedDataset>> RemoveWhereAsync(Func<DatasetEntry, bool> matches)
    {
        IReadOnlyList<RemovedDataset> removed = [];
        await _dispatcher(() =>
        {
            var entries = _datasets.Entries.Where(matches).ToList();
            // Read before removing: closing an entry changes its state.
            removed = [.. entries.Select(e => new RemovedDataset(e.DisplayName, e.ProductSpec, e.IsDeferred))];

            // Closing also stops the lazy loader from reading a cell when the
            // map next shows it. It removes the deferred cells completely.
            var read = entries.Where(e => !e.IsDeferred).ToList();
            _exchangeSet.CloseEntries(entries);
            foreach (var entry in read)
            {
                // Remove from the panel collection AND drop the loader's
                // layers/processor directly. Both are idempotent, so the
                // overlap with CloseEntries and MainWindow's CollectionChanged
                // handler is a harmless no-op — this keeps the gateway
                // self-sufficient and independent of that window wiring.
                _datasets.Entries.Remove(entry);
                _loader.RemoveEntry(entry);
            }
            return Task.CompletedTask;
        }).ConfigureAwait(false);
        return removed;
    }

    /// <inheritdoc />
    public async Task<IDisposable> LockAsync(CancellationToken cancellationToken = default)
    {
        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Releaser(_operationGate);
    }

    private sealed class Releaser : IDisposable
    {
        private SemaphoreSlim? _gate;
        public Releaser(SemaphoreSlim gate) => _gate = gate;
        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
    }
}
