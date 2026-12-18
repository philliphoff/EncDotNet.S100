namespace EncDotNet.S100.DynamicSources;

/// <summary>
/// Immutable point-in-time snapshot of one square tile in an
/// <see cref="IDynamicCoverageSource"/>.
/// </summary>
/// <remarks>
/// <para>
/// Cells are stored in flat row-major order (<c>row * TileSize + column</c>),
/// where row <c>0</c> is the southernmost row and column <c>0</c> is the
/// westernmost column, matching <c>SampledCoverage</c> and
/// <c>SoundingBinner</c>.
/// </para>
/// <para>
/// Cell centres lie at whole multiples of <see cref="CellSize"/>; the outer
/// footprint (<see cref="MinX"/>, <see cref="MinY"/>, <see cref="MaxX"/>,
/// <see cref="MaxY"/>) extends half a cell beyond the outer cell centres.
/// </para>
/// </remarks>
public sealed class DynamicCoverageTileSnapshot
{
    private readonly float[] _depth;
    private readonly float[] _uncertainty;
    private readonly float[] _confidence;
    private readonly long[] _lastObservedUtcTicks;
    private readonly int[] _hitCount;

    /// <summary>
    /// Creates an immutable snapshot of a tile from privately owned arrays.
    /// </summary>
    /// <param name="key">Tile coordinates.</param>
    /// <param name="tileSize">Cells per tile edge (must be positive).</param>
    /// <param name="cellSize">Cell width and height in native CRS units (must be positive).</param>
    /// <param name="depth">Flat row-major depth array of length <c>tileSize * tileSize</c>.</param>
    /// <param name="uncertainty">Flat row-major uncertainty array of length <c>tileSize * tileSize</c>.</param>
    /// <param name="confidence">Flat row-major confidence array of length <c>tileSize * tileSize</c>.</param>
    /// <param name="lastObservedUtcTicks">
    /// Flat row-major UTC tick timestamps (<c>0</c> for unobserved cells) of length <c>tileSize * tileSize</c>.
    /// </param>
    /// <param name="hitCount">Flat row-major observation counts of length <c>tileSize * tileSize</c>.</param>
    /// <param name="latestObservedUtc">Latest UTC timestamp of any populated cell in the tile.</param>
    /// <param name="revision">Monotonic per-tile revision number.</param>
    /// <param name="populatedCellCount">Number of populated (non-NoData) cells in the tile.</param>
    /// <param name="verticalReference">Vertical reference basis for cells in this tile.</param>
    /// <param name="verticalDatumCode">S-100 vertical datum code when datum-reduced, or <see langword="null"/>.</param>
    public DynamicCoverageTileSnapshot(
        DynamicCoverageTileKey key,
        int tileSize,
        double cellSize,
        float[] depth,
        float[] uncertainty,
        float[] confidence,
        long[] lastObservedUtcTicks,
        int[] hitCount,
        DateTimeOffset latestObservedUtc,
        long revision,
        int populatedCellCount,
        DynamicCoverageVerticalReferenceKind verticalReference = DynamicCoverageVerticalReferenceKind.InstantaneousWaterline,
        int? verticalDatumCode = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tileSize);
        if (!double.IsFinite(cellSize) || cellSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cellSize), cellSize, "Cell size must be a positive finite number.");
        }

        ArgumentNullException.ThrowIfNull(depth);
        ArgumentNullException.ThrowIfNull(uncertainty);
        ArgumentNullException.ThrowIfNull(confidence);
        ArgumentNullException.ThrowIfNull(lastObservedUtcTicks);
        ArgumentNullException.ThrowIfNull(hitCount);

        var expectedLength = tileSize * tileSize;
        ValidateLength(depth, expectedLength, nameof(depth));
        ValidateLength(uncertainty, expectedLength, nameof(uncertainty));
        ValidateLength(confidence, expectedLength, nameof(confidence));
        ValidateLength(lastObservedUtcTicks, expectedLength, nameof(lastObservedUtcTicks));
        ValidateLength(hitCount, expectedLength, nameof(hitCount));

        Key = key;
        TileSize = tileSize;
        CellSize = cellSize;
        _depth = depth;
        _uncertainty = uncertainty;
        _confidence = confidence;
        _lastObservedUtcTicks = lastObservedUtcTicks;
        _hitCount = hitCount;
        LatestObservedUtc = latestObservedUtc;
        Revision = revision;
        PopulatedCellCount = populatedCellCount;
        VerticalReference = verticalReference;
        VerticalDatumCode = verticalDatumCode;

        var firstCol = key.TileX * tileSize;
        var firstRow = key.TileY * tileSize;
        OriginX = firstCol * cellSize;
        OriginY = firstRow * cellSize;
        MinX = (firstCol - 0.5) * cellSize;
        MinY = (firstRow - 0.5) * cellSize;
        MaxX = (firstCol + tileSize - 0.5) * cellSize;
        MaxY = (firstRow + tileSize - 0.5) * cellSize;
    }

    /// <summary>Tile index within the coverage grid.</summary>
    public DynamicCoverageTileKey Key { get; }

    /// <summary>Number of cells along each edge of the tile.</summary>
    public int TileSize { get; }

    /// <summary>Cell width and height in native CRS units.</summary>
    public double CellSize { get; }

    /// <summary>Native X coordinate of the south-west cell centre.</summary>
    public double OriginX { get; }

    /// <summary>Native Y coordinate of the south-west cell centre.</summary>
    public double OriginY { get; }

    /// <summary>Western outer edge of the tile in native CRS units.</summary>
    public double MinX { get; }

    /// <summary>Southern outer edge of the tile in native CRS units.</summary>
    public double MinY { get; }

    /// <summary>Eastern outer edge of the tile in native CRS units.</summary>
    public double MaxX { get; }

    /// <summary>Northern outer edge of the tile in native CRS units.</summary>
    public double MaxY { get; }

    /// <summary>Depth values in metres (positive down), row-major; <see cref="float.NaN"/> for no-data.</summary>
    public IReadOnlyList<float> Depth => _depth;

    /// <summary>Vertical uncertainty values in metres, row-major; <see cref="float.NaN"/> when unavailable.</summary>
    public IReadOnlyList<float> Uncertainty => _uncertainty;

    /// <summary>Normalized confidence values in <c>[0, 1]</c>, row-major.</summary>
    public IReadOnlyList<float> Confidence => _confidence;

    /// <summary>UTC ticks of the latest observation per cell, row-major (<c>0</c> for unobserved cells).</summary>
    public IReadOnlyList<long> LastObservedUtcTicks => _lastObservedUtcTicks;

    /// <summary>Number of observations accumulated per cell, row-major.</summary>
    public IReadOnlyList<int> HitCount => _hitCount;

    /// <summary>Zero-copy span over <see cref="Depth"/>.</summary>
    public ReadOnlySpan<float> DepthSpan => _depth;

    /// <summary>Zero-copy span over <see cref="Uncertainty"/>.</summary>
    public ReadOnlySpan<float> UncertaintySpan => _uncertainty;

    /// <summary>Zero-copy span over <see cref="Confidence"/>.</summary>
    public ReadOnlySpan<float> ConfidenceSpan => _confidence;

    /// <summary>Zero-copy span over <see cref="LastObservedUtcTicks"/>.</summary>
    public ReadOnlySpan<long> LastObservedUtcTicksSpan => _lastObservedUtcTicks;

    /// <summary>Zero-copy span over <see cref="HitCount"/>.</summary>
    public ReadOnlySpan<int> HitCountSpan => _hitCount;

    /// <summary>Most recent observation timestamp among populated cells in this tile.</summary>
    public DateTimeOffset LatestObservedUtc { get; }

    /// <summary>Monotonically increasing revision for this tile; unchanged revisions can skip re-rendering.</summary>
    public long Revision { get; }

    /// <summary>Count of populated (non-NoData) cells in this tile.</summary>
    public int PopulatedCellCount { get; }

    /// <summary>Vertical reference surface for depths in this tile.</summary>
    public DynamicCoverageVerticalReferenceKind VerticalReference { get; }

    /// <summary>S-100 vertical datum code when <see cref="VerticalReference"/> is <see cref="DynamicCoverageVerticalReferenceKind.VerticalDatum"/>.</summary>
    public int? VerticalDatumCode { get; }

    /// <summary>
    /// Copies the tile's depth array into a newly allocated <see cref="float"/>
    /// array suitable for APIs such as <c>IsolineTracer.Trace</c>.
    /// </summary>
    public float[] CopyDepthArray() => (float[])_depth.Clone();

    private static void ValidateLength<T>(T[] array, int expectedLength, string paramName)
    {
        if (array.Length != expectedLength)
        {
            throw new ArgumentException(
                $"Expected {expectedLength} elements for a {Math.Sqrt(expectedLength)}x{Math.Sqrt(expectedLength)} tile, got {array.Length}.",
                paramName);
        }
    }
}
