using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;

namespace EncDotNet.S100.Cli.Infrastructure.Tiles;

/// <summary>
/// The chart cells of a <see cref="TileRenderSession"/> that are open and
/// portrayed, kept under a byte budget (issue #1933, <c>--dataset-memory-mb</c>).
/// The least recently used cells are closed first. Thread-safe.
/// </summary>
/// <remarks>
/// <para>
/// A cell is opened and portrayed in a style (a palette with mariner settings)
/// the first time a block it reaches is drawn in that style. Its weight is
/// the managed memory that loading retained: the heap after a full collection,
/// measured before and after the load. That covers opening the cell,
/// portraying it and preparing its scene. Several cells loaded together share
/// the measurement in proportion to their drawing instructions. A closed cell
/// keeps its last weight, so a block whose cells are known to be too heavy
/// fails without loading them again.
/// </para>
/// <para>
/// Cells are leased while a block that draws them renders and are never
/// closed during a lease. When the cells one block needs weigh more than the
/// whole budget, <see cref="Acquire"/> throws <see cref="DatasetMemoryBudgetException"/>
/// rather than growing without bound.
/// </para>
/// </remarks>
internal sealed class PreparedCellCache : IDisposable
{
    /// <summary>The least weight a loaded cell counts for.</summary>
    internal const long MinimumWeight = 64 * 1024;

    /// <summary>How many values made from leased cells (<see cref="Share{T}"/>) are kept.</summary>
    internal const int SharedCapacity = 8;

    private readonly long _budget;
    private readonly Func<int, IDatasetProcessor> _open;
    private readonly Func<long> _measure;
    private readonly Lock _gate = new();
    private readonly Dictionary<int, Entry> _entries = [];
    private readonly LinkedList<Entry> _recency = new();
    private readonly Dictionary<int, long> _knownWeights = [];
    private readonly Dictionary<object, Shared> _shared = [];
    private readonly LinkedList<Shared> _sharedRecency = new();
    private long _size;
    private long _loads;

    // Bytes retained per drawing instruction, over every load measured: a
    // floor under one load's own measurement, which garbage from earlier work
    // freed meanwhile can make too small.
    private double _bytesPerInstruction;
    private bool _disposed;

    /// <param name="budgetBytes">The most bytes the open cells may weigh.</param>
    /// <param name="open">Opens the cell at an input index.</param>
    /// <param name="measure">Measures the live managed heap, as <see cref="MeasureHeap"/> does.</param>
    public PreparedCellCache(long budgetBytes, Func<int, IDatasetProcessor> open, Func<long> measure)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(budgetBytes);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(measure);
        _budget = budgetBytes;
        _open = open;
        _measure = measure;
    }

    /// <summary>The budget, in bytes.</summary>
    public long Budget => _budget;

    /// <summary>The weight of the cells held, in bytes.</summary>
    public long Size
    {
        get
        {
            lock (_gate)
                return _size;
        }
    }

    /// <summary>The number of cells held open.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
                return _entries.Count;
        }
    }

    /// <summary>How many times a cell has been opened.</summary>
    public long Loads => Interlocked.Read(ref _loads);

    /// <summary>
    /// The default budget: a third of the memory available to the process
    /// (<see cref="GCMemoryInfo.TotalAvailableMemoryBytes"/>, which follows a
    /// container's memory limit), and at least 256 MB. The rest is for what
    /// portraying a block's cells allocates while it runs, the rendered tile
    /// caches and the server itself.
    /// </summary>
    public static long DefaultBudget() =>
        Math.Max(256L * 1024 * 1024, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 3);

    /// <summary>
    /// The managed heap after full, blocking collections: one, the
    /// finalizers it queued, and another for what they held (Skia objects
    /// keep their graphs alive for a cycle).
    /// </summary>
    public static long MeasureHeap()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
        GC.WaitForPendingFinalizers();
        // Aggressive: also hands the memory freed back to the system, so the
        // process stays near its live data rather than its high-water mark.
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        // GC.GetTotalMemory over-reports under server GC; the heap the last
        // full collection left, less its free space, is what is live.
        var info = GC.GetGCMemoryInfo(GCKind.FullBlocking);
        return info.HeapSizeBytes - info.FragmentedBytes;
    }

    /// <summary>
    /// Leases the cells <paramref name="cells"/> (input indices) portrayed in
    /// <paramref name="style"/>, opening and portraying those not held. Dispose
    /// the lease when the block is drawn.
    /// </summary>
    /// <param name="cells">The cells, by input index.</param>
    /// <param name="style">The style key: the palette and mariner settings the portrayal depends on.</param>
    /// <param name="portray">Portrays opened cells (with their input indices) in the style, in the order given.</param>
    /// <param name="describe">What the cells are drawn for, for the error message ("zoom 12").</param>
    /// <exception cref="DatasetMemoryBudgetException">The cells weigh more than the budget.</exception>
    public CellLease Acquire(
        IReadOnlyList<int> cells,
        string style,
        Func<IReadOnlyList<(int Index, IDatasetProcessor Processor)>, IReadOnlyList<VectorPortrayalResult>> portray,
        string describe)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(portray);
        var held = new List<Entry>(cells.Count);
        var missing = new List<int>();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            long known = 0;
            foreach (int index in cells)
            {
                if (_entries.TryGetValue(index, out var entry))
                {
                    entry.Leases++;
                    Touch(entry);
                    held.Add(entry);
                    known += entry.Weight;
                    if (!entry.Portrayals.ContainsKey(style))
                        missing.Add(index);
                }
                else
                {
                    missing.Add(index);
                    known += _knownWeights.GetValueOrDefault(index);
                }
            }

            if (known > _budget)
            {
                Release(held);
                throw new DatasetMemoryBudgetException(known, _budget, cells.Count, describe);
            }

            // Room for what is coming, before loading it: a cell's last
            // weight, or the average of those loaded so far.
            long incoming = missing.Where(i => !_entries.ContainsKey(i)).Sum(EstimatedWeight);
            EvictTo(_budget - incoming);
        }

        if (missing.Count > 0)
        {
            try
            {
                Load(missing, style, portray, held);
            }
            catch (Exception e) when (IsOutOfMemory(e))
            {
                // The process ran out of memory portraying the cells: close
                // every cell not in use, and say what to change.
                lock (_gate)
                {
                    Release(held);
                    EvictTo(0);
                }

                throw new DatasetMemoryBudgetException(held.Sum(h => h.Weight), _budget, cells.Count, describe, outOfMemory: true);
            }
            catch
            {
                lock (_gate)
                    Release(held);
                throw;
            }
        }

        lock (_gate)
        {
            long leased = held.Sum(e => e.Weight);
            if (leased > _budget)
            {
                Release(held);
                EvictTo(_budget);
                throw new DatasetMemoryBudgetException(leased, _budget, cells.Count, describe);
            }

            EvictTo(_budget);
            var byIndex = held.ToDictionary(e => e.Index);
            return new CellLease(this, [.. cells.Select(i => byIndex[i])], style);
        }
    }

    /// <summary>Opens and portrays the cells not held, adding them to <paramref name="held"/> leased.</summary>
    private void Load(
        List<int> missing,
        string style,
        Func<IReadOnlyList<(int Index, IDatasetProcessor Processor)>, IReadOnlyList<VectorPortrayalResult>> portray,
        List<Entry> held)
    {
        long before = _measure();
        var processors = new List<(int Index, IDatasetProcessor Processor)>(missing.Count);
        var opened = new List<IDatasetProcessor>();
        Dictionary<int, Entry> heldByIndex;
        lock (_gate)
            heldByIndex = held.ToDictionary(e => e.Index);
        try
        {
            foreach (int index in missing)
            {
                if (heldByIndex.TryGetValue(index, out var entry))
                {
                    processors.Add((index, entry.Processor));
                    continue;
                }

                var processor = _open(index);
                Interlocked.Increment(ref _loads);
                opened.Add(processor);
                processors.Add((index, processor));
            }

            var portrayals = portray(processors);
            long after = _measure();
            long retained = Math.Max(0, after - before);
            long instructions = Math.Max(1, portrayals.Sum(Instructions));

            lock (_gate)
            {
                double measured = (double)retained / instructions;
                _bytesPerInstruction = _bytesPerInstruction == 0 ? measured : (0.75 * _bytesPerInstruction) + (0.25 * measured);
                for (int m = 0; m < missing.Count; m++)
                {
                    long own = Math.Max(1, Instructions(portrayals[m]));
                    long share = Math.Max(MinimumWeight, (long)(Math.Max(measured, _bytesPerInstruction) * own));
                    if (!heldByIndex.TryGetValue(missing[m], out var entry))
                    {
                        entry = new Entry(missing[m], processors[m].Processor) { Leases = 1 };
                        entry.Node = _recency.AddFirst(entry);
                        _entries[entry.Index] = entry;
                        held.Add(entry);
                    }

                    entry.Portrayals[style] = portrayals[m];
                    entry.Weight += share;
                    _size += share;
                    _knownWeights[entry.Index] = entry.Weight;
                }
            }
        }
        catch
        {
            foreach (var processor in opened)
                (processor as IDisposable)?.Dispose();
            throw;
        }
    }

    /// <summary>
    /// A value made from <paramref name="lease"/>'s cells, such as a block's
    /// composition, kept under <paramref name="key"/> and shared by later
    /// leases of the same cells. It is dropped as soon as any of those cells
    /// is closed, so it never keeps a closed cell's portrayal alive, and only
    /// the <see cref="SharedCapacity"/> most recently used are kept.
    /// </summary>
    /// <param name="lease">The leased cells the value is made from.</param>
    /// <param name="key">The value's key; it must tell apart values made from other cells.</param>
    /// <param name="create">Makes the value; called at most once per kept value, outside the cache's lock.</param>
    public T Share<T>(CellLease lease, object key, Func<T> create)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(create);
        Lazy<object> value;
        lock (_gate)
        {
            if (_shared.TryGetValue(key, out var shared) && shared.Entries.SequenceEqual(lease.Entries))
            {
                _sharedRecency.Remove(shared.Node!);
                _sharedRecency.AddFirst(shared.Node!);
                value = shared.Value;
            }
            else
            {
                if (shared is not null)
                    Drop(shared);
                value = new Lazy<object>(() => create());
                shared = new Shared(key, lease.Entries, value);
                if (!lease.Entries.Any(e => e.Closed))
                {
                    shared.Node = _sharedRecency.AddFirst(shared);
                    _shared[key] = shared;
                    foreach (var entry in shared.Entries)
                        entry.Shared.Add(shared);
                    while (_shared.Count > SharedCapacity && _sharedRecency.Last is { } oldest)
                        Drop(oldest.Value);
                }
            }
        }

        return (T)value.Value;
    }

    private void Drop(Shared shared)
    {
        if (shared.Node is { } node)
            _sharedRecency.Remove(node);
        shared.Node = null;
        _shared.Remove(shared.Key);
        foreach (var entry in shared.Entries)
            entry.Shared.Remove(shared);
    }

    /// <summary>The weight a cell not held is expected to have: its last, or the average so far.</summary>
    private long EstimatedWeight(int index) =>
        _knownWeights.TryGetValue(index, out long known) ? known
        : _knownWeights.Count > 0 ? _knownWeights.Values.Sum() / _knownWeights.Count
        : 0;

    /// <summary>Whether <paramref name="exception"/> is, or wraps, an <see cref="OutOfMemoryException"/>.</summary>
    internal static bool IsOutOfMemory(Exception exception) => exception switch
    {
        OutOfMemoryException => true,
        AggregateException aggregate => aggregate.InnerExceptions.Any(IsOutOfMemory),
        { InnerException: { } inner } => IsOutOfMemory(inner),
        _ => false,
    };

    private static long Instructions(VectorPortrayalResult result) => result.SubLayers.Sum(s => (long)s.Instructions.Count);

    /// <summary>Ends a lease, then closes the least recently used cells past the budget.</summary>
    internal void Return(IReadOnlyList<Entry> entries)
    {
        lock (_gate)
        {
            Release(entries);
            EvictTo(_budget);
        }
    }

    private static void Release(IEnumerable<Entry> entries)
    {
        foreach (var entry in entries)
            entry.Leases--;
    }

    private void Touch(Entry entry)
    {
        if (entry.Node is { } node)
        {
            _recency.Remove(node);
            _recency.AddFirst(node);
        }
    }

    /// <summary>Closes the least recently used unleased cells until the cells held weigh at most <paramref name="target"/>.</summary>
    private void EvictTo(long target)
    {
        var node = _recency.Last;
        while (_size > target && node is not null)
        {
            var previous = node.Previous;
            var entry = node.Value;
            if (entry.Leases == 0)
                Close(entry);
            node = previous;
        }
    }

    private void Close(Entry entry)
    {
        if (entry.Node is { } node)
            _recency.Remove(node);
        entry.Node = null;
        entry.Closed = true;
        _entries.Remove(entry.Index);
        _size -= entry.Weight;
        entry.Portrayals.Clear();
        foreach (var shared in entry.Shared.ToList())
            Drop(shared);
        (entry.Processor as IDisposable)?.Dispose();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            foreach (var entry in _entries.Values.ToList())
                Close(entry);
        }
    }

    /// <summary>One open cell: its processor and its portrayal in each style asked for.</summary>
    internal sealed class Entry(int index, IDatasetProcessor processor)
    {
        public int Index { get; } = index;

        public IDatasetProcessor Processor { get; } = processor;

        public Dictionary<string, VectorPortrayalResult> Portrayals { get; } = new(StringComparer.Ordinal);

        public long Weight { get; set; }

        public int Leases { get; set; }

        public bool Closed { get; set; }

        public LinkedListNode<Entry>? Node { get; set; }

        /// <summary>The shared values made from this cell (<see cref="Share{T}"/>).</summary>
        public HashSet<Shared> Shared { get; } = [];
    }

    /// <summary>A value made from some cells (<see cref="Share{T}"/>).</summary>
    internal sealed class Shared(object key, IReadOnlyList<Entry> entries, Lazy<object> value)
    {
        public object Key { get; } = key;

        public IReadOnlyList<Entry> Entries { get; } = entries;

        public Lazy<object> Value { get; } = value;

        public LinkedListNode<Shared>? Node { get; set; }
    }
}

/// <summary>
/// Cells leased from a <see cref="PreparedCellCache"/> for one block: open
/// and portrayed until the lease is disposed.
/// </summary>
internal sealed class CellLease : IDisposable
{
    private readonly PreparedCellCache _cache;
    private readonly PreparedCellCache.Entry[] _entries;
    private int _disposed;

    internal CellLease(PreparedCellCache cache, PreparedCellCache.Entry[] entries, string style)
    {
        _cache = cache;
        _entries = entries;
        Portrayals = [.. entries.Select(e => e.Portrayals[style])];
    }

    /// <summary>Each cell's portrayal, in the order asked for.</summary>
    public IReadOnlyList<VectorPortrayalResult> Portrayals { get; }

    /// <summary>The cells leased, in the order asked for.</summary>
    internal IReadOnlyList<PreparedCellCache.Entry> Entries => _entries;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
            _cache.Return(_entries);
    }
}

/// <summary>
/// The chart cells one block of tiles (or one WMS view) draws weigh more than
/// the <c>--dataset-memory-mb</c> budget (issue #1933).
/// </summary>
internal sealed class DatasetMemoryBudgetException(long needed, long budget, int cells, string what, bool outOfMemory = false)
    : InvalidOperationException(outOfMemory
        ? string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"The process ran out of memory portraying the {cells} chart cell(s) needed to draw {what}, with a --dataset-memory-mb budget of {Megabytes(budget):N0} MB. Give the process more memory, or lower --dataset-memory-mb or --metatile.")
        : string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"The {cells} chart cell(s) needed to draw {what} take about {Megabytes(needed):N0} MB, more than the --dataset-memory-mb budget of {Megabytes(budget):N0} MB. Raise --dataset-memory-mb, or lower --metatile so each block of tiles needs fewer cells."))
{
    /// <summary>The weight of the cells needed, in bytes.</summary>
    public long Needed { get; } = needed;

    /// <summary>The budget, in bytes.</summary>
    public long Budget { get; } = budget;

    private static double Megabytes(long bytes) => Math.Ceiling(bytes / (1024.0 * 1024.0));
}
