using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Tiles;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Rendering.Engine;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// Tests for <see cref="PreparedCellCache"/> (issue #1933): chart cells opened
/// and portrayed on demand, weighed by the heap their load retains, closed
/// least recently used past the budget, never while leased, and refused with
/// a clear error when one block's cells weigh more than the whole budget.
/// The heap is measured by the test, so the weights are exact.
/// </summary>
public sealed class PreparedCellCacheTests : IDisposable
{
    private const long Megabyte = 1024 * 1024;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "prepared-cells-" + Guid.NewGuid().ToString("N"));
    private readonly string[] _cells;
    private readonly DatasetPipelineFactory _factory;
    private readonly IDisposable _catalogues;
    private readonly List<IDatasetProcessor> _opened = [];

    // The heap the cache measures: each load adds 100 MB per cell to it.
    private long _heap;
    private long _perCellLoad = 100 * Megabyte;

    public PreparedCellCacheTests()
    {
        Directory.CreateDirectory(_root);
        _cells =
        [
            SyntheticS101Cell.Write(_root, "101AA00CELLA.000", new(10.0, 50.0, 10.1, 50.1), 90_000, land: new(10.0, 50.0, 10.1, 50.1)),
            SyntheticS101Cell.Write(_root, "101AA00CELLB.000", new(11.0, 50.0, 11.1, 50.1), 90_000, land: new(11.0, 50.0, 11.1, 50.1)),
            SyntheticS101Cell.Write(_root, "101AA00CELLC.000", new(12.0, 50.0, 12.1, 50.1), 90_000, land: new(12.0, 50.0, 12.1, 50.1)),
        ];
        (_factory, var catalogues) = ProcessorFactoryBuilder.Build();
        _catalogues = catalogues;
    }

    public void Dispose()
    {
        _catalogues.Dispose();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private PreparedCellCache Cache(long budget) => new(budget, Open, () => _heap);

    private IDatasetProcessor Open(int index)
    {
        var processor = DatasetProcessorLoader.Create(_factory, "S-101", _cells[index], noUpdates: true);
        _opened.Add(processor);
        return processor;
    }

    // Portrays the cells, and grows the measured heap by what they "retain".
    private IReadOnlyList<VectorPortrayalResult> Portray(IReadOnlyList<(int Index, IDatasetProcessor Processor)> cells)
    {
        var portrayed = ChartRenderer.PortrayAsync(
            [.. cells.Select(c => new ChartPortrayalRequest(c.Processor, RenderContextBuilder.Build(c.Processor, PaletteType.Day, 1, 1, 0)))])
            .GetAwaiter().GetResult();
        _heap += _perCellLoad * cells.Count;
        return [.. portrayed.Select(p => p.Vector!)];
    }

    private CellLease Acquire(PreparedCellCache cache, params int[] cells) =>
        cache.Acquire(cells, "day", Portray, "a block at zoom 12");

    [Fact]
    public void A_cell_is_opened_once_and_shared_by_later_leases()
    {
        using var cache = Cache(1024 * Megabyte);
        VectorPortrayalResult first;
        using (var lease = Acquire(cache, 0))
            first = Assert.Single(lease.Portrayals);
        using (var again = Acquire(cache, 0))
            Assert.Same(first, Assert.Single(again.Portrayals));

        Assert.Equal(1, cache.Loads);
        Assert.Equal(1, cache.Count);
        Assert.Equal(100 * Megabyte, cache.Size);
    }

    [Fact]
    public void A_load_shares_its_measured_heap_among_its_cells()
    {
        using var cache = Cache(1024 * Megabyte);
        using (Acquire(cache, 0, 1))
        {
        }

        Assert.Equal(2, cache.Count);
        Assert.Equal(200 * Megabyte, cache.Size);
    }

    [Fact]
    public void The_least_recently_used_cells_are_closed_past_the_budget()
    {
        using var cache = Cache(250 * Megabyte);
        using (Acquire(cache, 0))
        {
        }

        using (Acquire(cache, 1))
        {
        }

        using (Acquire(cache, 0))
        {
            // Cell 0 is used again, so cell 1 is now the least recently used.
        }

        using (var lease = Acquire(cache, 2))
            Assert.Single(lease.Portrayals);

        Assert.Equal(2, cache.Count);
        Assert.True(cache.Size <= 250 * Megabyte);

        // Cell 1 was closed and opens again; cell 0 was kept.
        long loads = cache.Loads;
        using (Acquire(cache, 0))
        {
        }

        Assert.Equal(loads, cache.Loads);
        using (Acquire(cache, 1))
        {
        }

        Assert.Equal(loads + 1, cache.Loads);
    }

    [Fact]
    public void Leased_cells_stay_open_until_their_lease_ends()
    {
        using var cache = Cache(150 * Megabyte);
        var held = Acquire(cache, 0);

        // Cell 1 fits the budget alone, but cell 0 is in use: both stay open.
        using (Acquire(cache, 1))
            Assert.Equal(2, cache.Count);

        Assert.Equal(1, cache.Count);
        held.Dispose();
        Assert.Equal(1, cache.Count);
        Assert.True(cache.Size <= 150 * Megabyte);
    }

    [Fact]
    public void A_block_heavier_than_the_budget_fails_naming_the_option()
    {
        using var cache = Cache(150 * Megabyte);
        var error = Assert.Throws<DatasetMemoryBudgetException>(() => Acquire(cache, 0, 1));
        Assert.Contains("--dataset-memory-mb", error.Message, StringComparison.Ordinal);
        Assert.Contains("2 chart cell(s)", error.Message, StringComparison.Ordinal);
        Assert.Equal(200 * Megabyte, error.Needed);
        Assert.Equal(1, cache.Count);

        // The cells' weights are known now, so asking again fails without loading them.
        long loads = cache.Loads;
        Assert.Throws<DatasetMemoryBudgetException>(() => Acquire(cache, 0, 1));
        Assert.Equal(loads, cache.Loads);
    }

    [Fact]
    public void A_cell_counts_for_at_least_the_bytes_per_instruction_of_earlier_loads()
    {
        using var cache = Cache(1024 * Megabyte);
        using (Acquire(cache, 0))
        {
        }

        // Garbage freed during this load hides what it kept: it measures nothing.
        _perCellLoad = 0;
        using (Acquire(cache, 1))
        {
        }

        Assert.True(cache.Size > 150 * Megabyte, $"Size {cache.Size / Megabyte} MB");
    }

    [Fact]
    public void Values_made_from_cells_are_shared_until_a_cell_closes()
    {
        using var cache = Cache(150 * Megabyte);
        int made = 0;
        object Make() => new object[] { ++made };

        object first;
        using (var lease = Acquire(cache, 0))
            first = cache.Share(lease, "key", Make);
        using (var lease = Acquire(cache, 0))
            Assert.Same(first, cache.Share(lease, "key", Make));
        Assert.Equal(1, made);

        // Cell 1 pushes cell 0 out; what was made from it goes with it.
        using (Acquire(cache, 1))
        {
        }

        using (var lease = Acquire(cache, 0))
            Assert.NotSame(first, cache.Share(lease, "key", Make));
        Assert.Equal(2, made);
    }

    [Fact]
    public void Out_of_memory_is_recognised_inside_wrapping_exceptions()
    {
        Assert.True(PreparedCellCache.IsOutOfMemory(new OutOfMemoryException()));
        Assert.True(PreparedCellCache.IsOutOfMemory(new AggregateException(new InvalidOperationException("x", new OutOfMemoryException()))));
        Assert.False(PreparedCellCache.IsOutOfMemory(new InvalidOperationException("x")));
    }
}
