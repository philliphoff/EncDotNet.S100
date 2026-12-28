using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.LazyLoading;

// Reading an area on request (Check route, plan_route, sample), wherever the maps are.
internal sealed partial class ExchangeSetLazyLoadCoordinator : ILazyAreaReader
{
    // All under _lock. _read: the cells that loaded at least once since they
    // were registered. The dataset catalog keeps what it read of a cell when
    // the cell is evicted, so an evicted cell needs no reading again.
    // _failed: the cells whose load didn't give a dataset; a request reports
    // them instead of trying them each time, and coming into view retries them.
    private readonly HashSet<DatasetEntry> _read = new();
    private readonly HashSet<DatasetEntry> _failed = new();
    private readonly List<AreaRead> _areaReads = new();

    // The loaded cells that a request read and no map has shown since, oldest first.
    private readonly List<DatasetEntry> _requestedOnly = new();

    /// <inheritdoc/>
    public event EventHandler? UnreadChanged;

    /// <summary>
    /// Reads every registered cell of <paramref name="area"/> that hasn't been
    /// read yet, whatever its usage band and whatever the maps show, as
    /// <see cref="LoadTier.Requested"/>: after the cells in view, which keep a
    /// slot free, and before anything speculative. Moving a map doesn't
    /// cancel them. A cell with no known footprint may be in the area, so it is
    /// read too, last. At most <see cref="LazyLoadOptions.MaxAreaCells"/> are
    /// read for one request.
    /// </summary>
    /// <param name="area">Boxes that make up the area, most wanted first.</param>
    /// <param name="products">The products to read, or <see langword="null"/> for every one.</param>
    /// <param name="cancellationToken">Stops waiting and drops the cells not started yet.</param>
    /// <returns>The cells that failed to load, now or before, and those beyond the limit.</returns>
    public Task<DatasetAreaRead> ReadAreaAsync(IReadOnlyList<GeoBoundingBox> area, IReadOnlyCollection<string>? products, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(area);
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled<DatasetAreaRead>(cancellationToken);

        AreaRead read;
        lock (_lock)
        {
            if (_disposed || (_deferred.Count == 0 && _failed.Count == 0) || area.Count == 0)
                return Task.FromResult(DatasetAreaRead.Complete);

            var wanted = new List<(DatasetEntry Entry, int Order)>();
            var unread = new List<DatasetEntry>();
            foreach (var entry in _deferred)
            {
                if (_read.Contains(entry) || entry.IsLoaded || !IsOf(entry, products) || AreaOrder(entry, area) is not { } order)
                    continue;
                if (_failed.Contains(entry) && !_running.ContainsKey(entry))
                    unread.Add(entry);
                else
                    wanted.Add((entry, order));
            }

            // The loader reports a cell it can't open itself, without throwing,
            // so such a cell is held as loaded with nothing to show for it.
            foreach (var entry in _failed)
            {
                if (_loadedEntries.Contains(entry) && !entry.IsLoaded && IsOf(entry, products) && AreaOrder(entry, area) is not null)
                    unread.Add(entry);
            }

            var reachedLimit = wanted.Count > _options.MaxAreaCells;
            if (reachedLimit)
            {
                wanted = [.. wanted.OrderBy(w => w.Order)];
                unread.AddRange(wanted.Skip(_options.MaxAreaCells).Select(w => w.Entry));
                wanted.RemoveRange(_options.MaxAreaCells, wanted.Count - _options.MaxAreaCells);
            }

            read = new AreaRead(wanted.ToDictionary(w => w.Entry, w => w.Order), unread, reachedLimit);
            if (wanted.Count == 0)
                return Task.FromResult(read.Result());

            _areaReads.Add(read);
            RebuildQueue(_lastFrames);
        }

        if (cancellationToken.CanBeCanceled)
        {
            var registration = cancellationToken.Register(() =>
            {
                lock (_lock)
                {
                    if (!_areaReads.Remove(read))
                        return;
                    // The cells not started yet go; the few running finish.
                    RebuildQueue(_lastFrames);
                }

                read.Completion.TrySetCanceled(cancellationToken);
            });
            _ = read.Completion.Task.ContinueWith(
                _ => registration.Dispose(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        // Loads start on the UI thread; a request can come from any.
        if (_marshal is not null)
            _marshal(StartQueuedLoads);
        else
            StartQueuedLoads();
        return read.Completion.Task;
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> ListUnread(IReadOnlyCollection<string>? products)
    {
        lock (_lock)
        {
            return
            [
                .. _deferred.Union(_running.Keys).Union(_failed)
                    .Where(e => !e.IsLoaded && !_read.Contains(e) && IsOf(e, products))
                    .Select(e => e.DisplayName)
                    .Order(StringComparer.Ordinal),
            ];
        }
    }

    private static bool IsOf(DatasetEntry entry, IReadOnlyCollection<string>? products) =>
        products is null || products.Contains(entry.ProductSpec, StringComparer.Ordinal);

    /// <summary>
    /// The place of a cell some request waits for in its area, or
    /// <see langword="null"/> when none does. Called under <see cref="_lock"/>.
    /// </summary>
    private int? RequestedOrder(DatasetEntry entry)
    {
        int? best = null;
        foreach (var read in _areaReads)
        {
            if (read.Pending.TryGetValue(entry, out var order) && (best is null || order < best))
                best = order;
        }

        return best;
    }

    /// <summary>
    /// Moves the queued cells a request waits for, such as one that finer cells
    /// cover in a view, up to <see cref="LoadTier.Requested"/>. Called under
    /// <see cref="_lock"/>.
    /// </summary>
    private void PromoteRequested()
    {
        if (_areaReads.Count == 0)
            return;

        foreach (var (entry, load) in _queued.ToArray())
        {
            if (load.Tier > LoadTier.Requested && RequestedOrder(entry) is { } order)
                _queued[entry] = new QueuedLoad(LoadTier.Requested, order, load.Resolution);
        }
    }

    /// <summary>
    /// Notes how a cell's load ended, and returns the requests that finishes.
    /// Called under <see cref="_lock"/>; complete them outside it.
    /// </summary>
    private List<AreaRead> NoteLoadEnded(DatasetEntry entry, bool cancelled)
    {
        if (entry.IsLoaded)
        {
            _read.Add(entry);
            _failed.Remove(entry);
        }
        else if (cancelled)
        {
            // Not an answer: a request that waits for the cell queues it again.
            return [];
        }
        else if (!_read.Contains(entry))
        {
            _failed.Add(entry);
        }

        return ResolveRequests(entry, failed: !_read.Contains(entry));
    }

    /// <summary>Drops a cell whose exchange set was closed. Called under <see cref="_lock"/>.</summary>
    private List<AreaRead> ForgetRead(DatasetEntry entry)
    {
        _read.Remove(entry);
        _failed.Remove(entry);
        _requestedOnly.Remove(entry);
        return ResolveRequests(entry, failed: false);
    }

    /// <summary>
    /// The cells to unload so that at most
    /// <see cref="LazyLoadOptions.RequestedRetention"/> stay loaded only for a
    /// request. One that a view or prediction wants isn't among them. Called
    /// under <see cref="_lock"/>.
    /// </summary>
    private List<DatasetEntry> SelectRequestedEvictions()
    {
        // A cell without a footprint counts as wanted by every view, so it
        // would only be loaded again.
        _requestedOnly.RemoveAll(e => e.GeographicBounds is null || ClassifyAll(e, _lastFrames) is not null);
        return [.. _requestedOnly.Take(Math.Max(0, _requestedOnly.Count - _options.RequestedRetention))];
    }

    private List<AreaRead> ResolveRequests(DatasetEntry entry, bool failed)
    {
        List<AreaRead> finished = [];
        foreach (var read in _areaReads)
        {
            if (!read.Pending.Remove(entry))
                continue;
            if (failed)
                read.Unread.Add(entry);
            if (read.Pending.Count == 0)
                finished.Add(read);
        }

        foreach (var read in finished)
            _areaReads.Remove(read);
        return finished;
    }

    /// <summary>
    /// Completes finished requests, then lets go of cells beyond the retention
    /// budget: a request can load more than a view does, and no map may move
    /// for a while. Call outside <see cref="_lock"/>, on the UI thread.
    /// </summary>
    private void Complete(List<AreaRead> finished)
    {
        if (finished.Count == 0)
            return;

        foreach (var read in finished)
            read.Completion.TrySetResult(read.Result());

        if (LoadedCount > _options.RetentionBudget && _viewports.Current is { Count: > 0 } views)
            Evaluate(views);
    }

    /// <summary>
    /// The index of the first box of <paramref name="area"/> the cell's
    /// footprint meets, <see cref="int.MaxValue"/> without a footprint, or
    /// <see langword="null"/> when it is elsewhere.
    /// </summary>
    private static int? AreaOrder(DatasetEntry entry, IReadOnlyList<GeoBoundingBox> area)
    {
        if (entry.GeographicBounds is not { } cell)
            return int.MaxValue;

        for (var i = 0; i < area.Count; i++)
        {
            var box = area[i];
            // Latitude first: it settles most of a large set's cells cheaply.
            if (cell.NorthBoundLatitude >= box.SouthLatitude && cell.SouthBoundLatitude <= box.NorthLatitude
                && LazyCellGate.IntersectsViewport(cell, box.SouthLatitude, box.WestLongitude, box.NorthLatitude, box.EastLongitude))
            {
                return i;
            }
        }

        return null;
    }

    /// <summary>One request: the cells it waits for, with their place in the area, and those it reports.</summary>
    private sealed class AreaRead(Dictionary<DatasetEntry, int> pending, List<DatasetEntry> unread, bool reachedLimit)
    {
        public Dictionary<DatasetEntry, int> Pending { get; } = pending;

        public List<DatasetEntry> Unread { get; } = unread;

        public TaskCompletionSource<DatasetAreaRead> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public DatasetAreaRead Result() => Unread.Count == 0
            ? DatasetAreaRead.Complete
            : new DatasetAreaRead([.. Unread.Select(e => e.DisplayName).Order(StringComparer.Ordinal)]) { ReachedLimit = reachedLimit };
    }
}
