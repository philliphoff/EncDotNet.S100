namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// What a first pass over an XYZ file found (<see cref="XyzReader.Scan(string, CancellationToken)"/>):
/// the point count, the extent and the lattice the points lie on, if any.
/// Its methods read the file a second time to make a grid.
/// </summary>
public sealed class XyzScan
{
    // A lattice spacing matches a cell size within 0.1%, as BagReader allows for resolution.
    private const double SpacingTolerance = 1e-3;

    private readonly Func<TextReader> _open;

    internal XyzScan(Func<TextReader> open) => _open = open;

    /// <summary>The number of points (lines with a finite z).</summary>
    public required long PointCount { get; init; }

    /// <summary>Whether the lines have a fourth column, an uncertainty.</summary>
    public required bool HasUncertainty { get; init; }

    /// <summary>The smallest x.</summary>
    public required double MinX { get; init; }

    /// <summary>The smallest y.</summary>
    public required double MinY { get; init; }

    /// <summary>The largest x.</summary>
    public required double MaxX { get; init; }

    /// <summary>The largest y.</summary>
    public required double MaxY { get; init; }

    /// <summary>
    /// The regular grid the points lie on (see <see cref="XyzReader"/>), or
    /// <c>null</c> when they're scattered.
    /// </summary>
    public XyzLattice? Lattice { get; init; }

    /// <summary>The EPSG code a sidecar <c>.prj</c> file identified, or <c>null</c>.</summary>
    public int? HorizontalCrs { get; init; }

    /// <summary>The text of the sidecar <c>.prj</c> file, or <c>null</c> when there's none.</summary>
    public string? HorizontalReferenceSystem { get; init; }

    /// <summary>
    /// Makes the grid: the lattice as it is when there's no
    /// <paramref name="cellSize"/>, or when the lattice's spacing in both
    /// directions equals it; otherwise the soundings binned into cells of
    /// <paramref name="cellSize"/>.
    /// </summary>
    /// <param name="positive">Whether z is an elevation (up) or a depth (down).</param>
    /// <param name="cellSize">The cell size to bin with, in the CRS's units, or <c>null</c> to read a lattice.</param>
    /// <param name="statistic">The statistic for binning.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The grid.</returns>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="cellSize"/> is <c>null</c> and the points aren't a
    /// lattice, or two of them fall on one node.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">See <see cref="SoundingBinner.Create"/>.</exception>
    /// <exception cref="GridFileFormatException">The file changed since the scan.</exception>
    public SurveyGrid ToSurveyGrid(ZPositive positive, double? cellSize, SoundingStatistic statistic = SoundingStatistic.Shoalest, CancellationToken cancellationToken = default)
    {
        if (cellSize is not { } size)
        {
            return ReadGrid(positive, cancellationToken);
        }

        if (Lattice is { } lattice && Matches(lattice.SpacingX, size) && Matches(lattice.SpacingY, size) &&
            TryReadGrid(positive, lattice, cancellationToken) is { } grid)
        {
            return grid;
        }

        return Bin(positive, size, statistic, cancellationToken);
    }

    /// <summary>Reads the points onto their <see cref="Lattice"/>.</summary>
    /// <param name="positive">Whether z is an elevation (up) or a depth (down).</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The grid; nodes without a point have no depth.</returns>
    /// <exception cref="InvalidOperationException">There's no lattice, or two points fall on one node.</exception>
    /// <exception cref="GridFileFormatException">The file changed since the scan.</exception>
    public SurveyGrid ReadGrid(ZPositive positive, CancellationToken cancellationToken = default)
    {
        var lattice = Lattice ?? throw new InvalidOperationException(
            "The points don't lie on a regular grid; bin them with a cell size.");
        return TryReadGrid(positive, lattice, cancellationToken) ?? throw new InvalidOperationException(
            "Two points fall on one node of the grid the points seem to lie on, so they aren't a grid; bin them with a cell size.");
    }

    /// <summary>Bins the points into square cells, as <see cref="SoundingBinner"/> describes.</summary>
    /// <param name="positive">Whether z is an elevation (up) or a depth (down).</param>
    /// <param name="cellSize">The width and height of a cell, in the CRS's units.</param>
    /// <param name="statistic">The statistic for each cell.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The grid; cells without soundings have no depth.</returns>
    /// <exception cref="ArgumentOutOfRangeException">See <see cref="SoundingBinner.Create"/>.</exception>
    /// <exception cref="GridFileFormatException">The file changed since the scan.</exception>
    public SurveyGrid Bin(ZPositive positive, double cellSize, SoundingStatistic statistic = SoundingStatistic.Shoalest, CancellationToken cancellationToken = default)
    {
        var binner = SoundingBinner.Create(MinX, MinY, MaxX, MaxY, cellSize, statistic);
        foreach (var point in XyzReader.ReadPoints(_open, cancellationToken))
        {
            if (point.X < MinX || point.X > MaxX || point.Y < MinY || point.Y > MaxY)
            {
                throw Changed(point.LineNumber);
            }

            binner.Add(point.X, point.Y, SurveyGrid.ToDepth(point.Z, positive), (float)point.Uncertainty);
        }

        if (binner.Count != PointCount)
        {
            throw Changed(null);
        }

        return WithReferenceSystem(binner.ToGrid());
    }

    private SurveyGrid? TryReadGrid(ZPositive positive, XyzLattice lattice, CancellationToken cancellationToken)
    {
        long cells = (long)lattice.Rows * lattice.Columns;
        var depth = new float[cells];
        Array.Fill(depth, float.NaN);
        float[]? uncertainty = null;
        if (HasUncertainty)
        {
            uncertainty = new float[cells];
            Array.Fill(uncertainty, float.NaN);
        }

        long read = 0;
        foreach (var point in XyzReader.ReadPoints(_open, cancellationToken))
        {
            long column = (long)Math.Round((point.X - lattice.OriginX) / lattice.SpacingX);
            long row = (long)Math.Round((point.Y - lattice.OriginY) / lattice.SpacingY);
            if (column < 0 || column >= lattice.Columns || row < 0 || row >= lattice.Rows)
            {
                throw Changed(point.LineNumber);
            }

            long index = (row * lattice.Columns) + column;
            if (!float.IsNaN(depth[index]))
            {
                return null;
            }

            depth[index] = SurveyGrid.ToDepth(point.Z, positive);
            if (uncertainty is not null)
            {
                uncertainty[index] = (float)point.Uncertainty;
            }

            read++;
        }

        if (read != PointCount)
        {
            throw Changed(null);
        }

        return WithReferenceSystem(new SurveyGrid
        {
            Rows = lattice.Rows,
            Columns = lattice.Columns,
            OriginX = lattice.OriginX,
            OriginY = lattice.OriginY,
            SpacingX = lattice.SpacingX,
            SpacingY = lattice.SpacingY,
            Depth = depth,
            Uncertainty = uncertainty,
            PointCount = read,
        });
    }

    private SurveyGrid WithReferenceSystem(SurveyGrid grid) => new()
    {
        Rows = grid.Rows,
        Columns = grid.Columns,
        OriginX = grid.OriginX,
        OriginY = grid.OriginY,
        SpacingX = grid.SpacingX,
        SpacingY = grid.SpacingY,
        Depth = grid.Depth,
        Uncertainty = grid.Uncertainty,
        PointCount = grid.PointCount,
        Statistic = grid.Statistic,
        HorizontalCrs = HorizontalCrs,
        HorizontalReferenceSystem = HorizontalReferenceSystem,
    };

    private static bool Matches(double spacing, double cellSize) => Math.Abs(spacing - cellSize) <= SpacingTolerance * cellSize;

    private static GridFileFormatException Changed(long? lineNumber) =>
        new(XyzReader.Format, lineNumber, "The file changed after it was scanned.");
}
