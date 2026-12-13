namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// Bins scattered soundings into a regular grid of square cells, one
/// sounding at a time, with a per-cell <see cref="SoundingStatistic"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Snapping.</b> Cell centres lie on whole multiples of the cell size:
/// the cell with column index <c>i</c> has its centre at <c>x = i * size</c>
/// and holds the soundings with <c>(i - 0.5) * size &lt;= x &lt; (i + 0.5) * size</c>,
/// so <c>i = floor(x / size + 0.5)</c>, and the same for rows and y. The
/// grid runs from the cell holding the smallest x and y to the cell holding
/// the largest. Two binners with the same cell size therefore produce
/// aligned grids, whatever their soundings' extents.
/// </para>
/// <para>
/// <b>Statistics.</b> Depths are positive down. <see cref="SoundingStatistic.Shoalest"/>
/// keeps the least depth and <see cref="SoundingStatistic.Deepest"/> the
/// greatest, each with the uncertainty of the sounding kept (the larger one
/// when two soundings have the same depth); <see cref="SoundingStatistic.Mean"/>
/// averages the depths and keeps the largest uncertainty in the cell.
/// </para>
/// <para>
/// A cell without soundings has no depth (<see cref="float.NaN"/>) and so
/// becomes the S-102 fill value: nothing is interpolated. Memory is
/// proportional to the number of cells, not the number of soundings.
/// </para>
/// </remarks>
public sealed class SoundingBinner
{
    private readonly long _firstColumn;
    private readonly long _firstRow;
    private readonly float[] _depth;
    private readonly double[]? _sum;
    private readonly int[]? _count;
    private float[]? _uncertainty;
    private bool _finished;

    private SoundingBinner(double cellSize, SoundingStatistic statistic, long firstColumn, long firstRow, int columns, int rows)
    {
        CellSize = cellSize;
        Statistic = statistic;
        _firstColumn = firstColumn;
        _firstRow = firstRow;
        Columns = columns;
        Rows = rows;
        _depth = new float[(long)columns * rows];
        Array.Fill(_depth, float.NaN);
        if (statistic == SoundingStatistic.Mean)
        {
            _sum = new double[_depth.Length];
            _count = new int[_depth.Length];
        }
    }

    /// <summary>The width and height of a cell, in the CRS's units.</summary>
    public double CellSize { get; }

    /// <summary>The statistic each cell's depth is computed with.</summary>
    public SoundingStatistic Statistic { get; }

    /// <summary>The number of columns, west to east.</summary>
    public int Columns { get; }

    /// <summary>The number of rows, south to north.</summary>
    public int Rows { get; }

    /// <summary>The x of the south-west cell centre: a whole multiple of <see cref="CellSize"/>.</summary>
    public double OriginX => _firstColumn * CellSize;

    /// <summary>The y of the south-west cell centre: a whole multiple of <see cref="CellSize"/>.</summary>
    public double OriginY => _firstRow * CellSize;

    /// <summary>The number of soundings added.</summary>
    public long Count { get; private set; }

    /// <summary>
    /// Creates a binner whose grid covers a box, snapped as the remarks on
    /// <see cref="SoundingBinner"/> describe.
    /// </summary>
    /// <param name="minX">The smallest x of the soundings.</param>
    /// <param name="minY">The smallest y of the soundings.</param>
    /// <param name="maxX">The largest x of the soundings.</param>
    /// <param name="maxY">The largest y of the soundings.</param>
    /// <param name="cellSize">The width and height of a cell, in the CRS's units.</param>
    /// <param name="statistic">The statistic for each cell.</param>
    /// <returns>An empty binner.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="cellSize"/> isn't a positive number, the box isn't
    /// finite and ordered, or the grid would have more than
    /// <see cref="SurveyGrid.MaxCells"/> cells.
    /// </exception>
    public static SoundingBinner Create(double minX, double minY, double maxX, double maxY, double cellSize, SoundingStatistic statistic)
    {
        if (!double.IsFinite(cellSize) || cellSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cellSize), cellSize, "The cell size must be a positive number.");
        }

        if (!double.IsFinite(minX) || !double.IsFinite(minY) || !double.IsFinite(maxX) || !double.IsFinite(maxY) || minX > maxX || minY > maxY)
        {
            throw new ArgumentOutOfRangeException(nameof(minX), $"The box ({minX}, {minY}) to ({maxX}, {maxY}) isn't finite and ordered.");
        }

        long firstColumn = CellIndex(minX, cellSize);
        long firstRow = CellIndex(minY, cellSize);
        long columns = CellIndex(maxX, cellSize) - firstColumn + 1;
        long rows = CellIndex(maxY, cellSize) - firstRow + 1;
        if (columns > SurveyGrid.MaxCells || rows > SurveyGrid.MaxCells || columns * rows > SurveyGrid.MaxCells)
        {
            throw new ArgumentOutOfRangeException(
                nameof(cellSize),
                cellSize,
                $"A cell size of {cellSize} gives {rows} rows x {columns} columns, more than {SurveyGrid.MaxCells} cells; use a larger cell size.");
        }

        return new SoundingBinner(cellSize, statistic, firstColumn, firstRow, (int)columns, (int)rows);
    }

    /// <summary>
    /// Bins a list of soundings: the grid covers their extent. The list is
    /// enumerated twice.
    /// </summary>
    /// <param name="soundings">The soundings. Those with a <c>NaN</c> depth are ignored.</param>
    /// <param name="cellSize">The width and height of a cell, in the CRS's units.</param>
    /// <param name="statistic">The statistic for each cell.</param>
    /// <returns>The grid.</returns>
    /// <exception cref="ArgumentException"><paramref name="soundings"/> has no sounding with a depth.</exception>
    /// <exception cref="ArgumentOutOfRangeException">See <see cref="Create"/>.</exception>
    public static SurveyGrid Bin(IReadOnlyList<Sounding> soundings, double cellSize, SoundingStatistic statistic)
    {
        ArgumentNullException.ThrowIfNull(soundings);
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        foreach (var sounding in soundings)
        {
            if (float.IsNaN(sounding.Depth))
            {
                continue;
            }

            minX = Math.Min(minX, sounding.X);
            minY = Math.Min(minY, sounding.Y);
            maxX = Math.Max(maxX, sounding.X);
            maxY = Math.Max(maxY, sounding.Y);
        }

        if (minX > maxX)
        {
            throw new ArgumentException("There are no soundings with a depth to bin.", nameof(soundings));
        }

        var binner = Create(minX, minY, maxX, maxY, cellSize, statistic);
        foreach (var sounding in soundings)
        {
            binner.Add(sounding.X, sounding.Y, sounding.Depth, sounding.Uncertainty);
        }

        return binner.ToGrid();
    }

    /// <summary>
    /// The index of the cell whose centre is nearest <paramref name="coordinate"/>:
    /// <c>floor(coordinate / cellSize + 0.5)</c>. A coordinate halfway
    /// between two centres goes to the cell above it.
    /// </summary>
    /// <param name="coordinate">An x or y.</param>
    /// <param name="cellSize">The cell size.</param>
    /// <returns>The cell index; its centre is at <c>index * cellSize</c>.</returns>
    public static long CellIndex(double coordinate, double cellSize) => (long)Math.Floor((coordinate / cellSize) + 0.5);

    /// <summary>Adds a sounding to the cell that holds it.</summary>
    /// <param name="x">The x, in the CRS's units.</param>
    /// <param name="y">The y, in the CRS's units.</param>
    /// <param name="depth">The depth, positive down. A <c>NaN</c> depth is ignored.</param>
    /// <param name="uncertainty">The depth's uncertainty, or <see cref="float.NaN"/> for none.</param>
    /// <exception cref="ArgumentOutOfRangeException">The position is outside the grid.</exception>
    /// <exception cref="InvalidOperationException"><see cref="ToGrid"/> has already been called.</exception>
    public void Add(double x, double y, float depth, float uncertainty = float.NaN)
    {
        if (_finished)
        {
            throw new InvalidOperationException("The binner has already made its grid.");
        }

        if (float.IsNaN(depth))
        {
            return;
        }

        long column = double.IsFinite(x) ? CellIndex(x, CellSize) - _firstColumn : -1;
        long row = double.IsFinite(y) ? CellIndex(y, CellSize) - _firstRow : -1;
        if (column < 0 || column >= Columns || row < 0 || row >= Rows)
        {
            throw new ArgumentOutOfRangeException(nameof(x), $"The sounding at ({x}, {y}) is outside the grid.");
        }

        int index = (int)((row * Columns) + column);
        if (!float.IsNaN(uncertainty))
        {
            _uncertainty ??= CreateUncertainty(_depth.Length);
        }

        if (_sum is not null && _count is not null)
        {
            // Mean: _depth only marks the cell as having data until ToGrid.
            _sum[index] += depth;
            _count[index]++;
            _depth[index] = 0;
            SetUncertainty(index, Larger(UncertaintyAt(index), uncertainty));
        }
        else
        {
            float current = _depth[index];
            bool better = float.IsNaN(current) ||
                (Statistic == SoundingStatistic.Shoalest ? depth < current : depth > current);
            if (better)
            {
                _depth[index] = depth;
                SetUncertainty(index, uncertainty);
            }
            else if (depth == current)
            {
                SetUncertainty(index, Larger(UncertaintyAt(index), uncertainty));
            }
        }

        Count++;
    }

    /// <summary>
    /// Finishes binning and returns the grid. The binner hands over its
    /// arrays, so it can't be used afterwards.
    /// </summary>
    /// <returns>The grid; cells without soundings have no depth.</returns>
    public SurveyGrid ToGrid()
    {
        _finished = true;
        if (_sum is not null && _count is not null)
        {
            for (int index = 0; index < _depth.Length; index++)
            {
                if (_count[index] > 0)
                {
                    _depth[index] = (float)(_sum[index] / _count[index]);
                }
            }
        }

        return new SurveyGrid
        {
            Rows = Rows,
            Columns = Columns,
            OriginX = OriginX,
            OriginY = OriginY,
            SpacingX = CellSize,
            SpacingY = CellSize,
            Depth = _depth,
            Uncertainty = _uncertainty,
            PointCount = Count,
            Statistic = Statistic,
        };
    }

    private static float[] CreateUncertainty(int length)
    {
        var values = new float[length];
        Array.Fill(values, float.NaN);
        return values;
    }

    private float UncertaintyAt(int index) => _uncertainty is null ? float.NaN : _uncertainty[index];

    private void SetUncertainty(int index, float value)
    {
        if (_uncertainty is not null)
        {
            _uncertainty[index] = value;
        }
    }

    private static float Larger(float a, float b) => float.IsNaN(a) ? b : float.IsNaN(b) ? a : Math.Max(a, b);
}
