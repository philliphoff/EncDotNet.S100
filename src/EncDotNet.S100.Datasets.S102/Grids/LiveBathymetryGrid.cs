using EncDotNet.S100.DynamicSources;

namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// Thread-safe, streaming, spatially tiled bathymetry grid for high-rate live
/// sensor feeds such as forward-looking sonar.
/// </summary>
/// <remarks>
/// <para>
/// <b>Snapping parity.</b> Global cell indices follow
/// <see cref="SoundingBinner"/>: column <c>i</c> has its centre at
/// <c>x = i * CellSize</c> and spans <c>[(i - 0.5) * CellSize, (i + 0.5) * CellSize)</c>,
/// so <c>i = floor(x / CellSize + 0.5)</c>. Tiles partition global indices into
/// fixed <see cref="TileSize"/> × <see cref="TileSize"/> chunks using Euclidean
/// floor division, ensuring seamless negative-coordinate tiling and exact
/// alignment with <see cref="SoundingBinner"/> and S-102 export.
/// </para>
/// <para>
/// <b>Multi-ping persistence.</b> When
/// <see cref="LiveBathymetryGridOptions.MinPersistenceHits"/> is greater than
/// <c>1</c>, provisional observations accumulate per cell until the hit count
/// reaches the threshold; only then is the cell committed to snapshots and
/// samples, filtering single-ping water-column noise (fish, kelp, wake).
/// </para>
/// <para>
/// <b>Confirmed depth.</b> A hit count alone can't confirm a shoal: in
/// <see cref="LiveBathymetryUpdateMode.Shoalest"/> mode one false echo followed
/// by clean pings keeps the false depth while the count rises. The grid
/// therefore also keeps the shoalest depths of separate pings, and reports as
/// <see cref="DynamicCoverageCellSample.ConfirmedDepth"/> the depth that
/// <see cref="ConfirmationPings"/> of them measured at or above.
/// </para>
/// <para>
/// <b>One vertical basis per tile.</b> Depths on different vertical references
/// can't be combined. When an observation arrives on another reference (for
/// example, when the water level used for the reduction stops covering the
/// vessel), the tile drops its earlier cells and starts again on the new one.
/// </para>
/// <para>
/// <b>Memory bound.</b> Resident tiles are tracked in an LRU order and evicted
/// once the active count exceeds <see cref="MaxTiles"/>.
/// </para>
/// </remarks>
public sealed class LiveBathymetryGrid
{
    private const int MaxConfirmationPings = 16;

    private readonly Lock _gate = new();
    private readonly Dictionary<DynamicCoverageTileKey, TileState> _tiles = [];
    private readonly LinkedList<DynamicCoverageTileKey> _lru = [];
    private readonly int _minPersistenceHits;
    private readonly int _confirmationPings;
    private readonly float _minConfidence;
    private readonly DynamicCoverageVerticalReferenceKind _defaultVerticalReference;
    private readonly int? _defaultVerticalDatumCode;

    /// <summary>
    /// Creates an empty <see cref="LiveBathymetryGrid"/> with the given options.
    /// </summary>
    /// <param name="options">Grid geometry, memory bound, and aggregation options. Uses defaults when <see langword="null"/>.</param>
    public LiveBathymetryGrid(LiveBathymetryGridOptions? options = null)
    {
        var resolved = options ?? new LiveBathymetryGridOptions();
        if (!double.IsFinite(resolved.CellSize) || resolved.CellSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), resolved.CellSize, "Cell size must be a positive finite number.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(resolved.TileSize);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(resolved.MaxTiles);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(resolved.MinPersistenceHits);
        ArgumentOutOfRangeException.ThrowIfNegative(resolved.ConfirmationPings);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(resolved.ConfirmationPings, MaxConfirmationPings);
        if (!float.IsFinite(resolved.MinConfidence) || resolved.MinConfidence < 0f || resolved.MinConfidence > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(options), resolved.MinConfidence, "MinConfidence must be in [0, 1].");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(resolved.HorizontalCrs);

        CellSize = resolved.CellSize;
        TileSize = resolved.TileSize;
        MaxTiles = resolved.MaxTiles;
        UpdateMode = resolved.UpdateMode;
        HorizontalCrs = resolved.HorizontalCrs;
        _minPersistenceHits = resolved.MinPersistenceHits;
        _confirmationPings = resolved.ConfirmationPings;
        _minConfidence = resolved.MinConfidence;
        _defaultVerticalReference = resolved.VerticalReference;
        _defaultVerticalDatumCode = resolved.VerticalDatumCode;
    }

    /// <summary>Width and height of one square cell in native CRS units.</summary>
    public double CellSize { get; }

    /// <summary>Number of cells along each edge of a spatial tile.</summary>
    public int TileSize { get; }

    /// <summary>Maximum number of tiles kept resident in memory before LRU eviction.</summary>
    public int MaxTiles { get; }

    /// <summary>Statistic used to combine observations landing in the same cell.</summary>
    public LiveBathymetryUpdateMode UpdateMode { get; }

    /// <summary>Minimum number of observations required before a cell is committed.</summary>
    public int MinPersistenceHits => _minPersistenceHits;

    /// <summary>
    /// Number of separate pings a depth needs before it's reported as
    /// <see cref="DynamicCoverageCellSample.ConfirmedDepth"/>; <c>0</c> when
    /// confirmation is off.
    /// </summary>
    public int ConfirmationPings => _confirmationPings;

    /// <summary>Native horizontal CRS identifier.</summary>
    public string HorizontalCrs { get; }

    /// <summary>Number of tiles currently resident in memory.</summary>
    public int TileCount
    {
        get
        {
            lock (_gate)
            {
                return _tiles.Count;
            }
        }
    }

    /// <summary>Total number of accepted observations ingested since creation or last <see cref="Clear"/>.</summary>
    public long TotalAcceptedObservations { get; private set; }

    /// <summary>
    /// Computes the snapped global cell index for a native coordinate, matching
    /// <see cref="SoundingBinner"/>.
    /// </summary>
    /// <param name="coordinate">Coordinate in native CRS units.</param>
    /// <param name="cellSize">Cell size in native CRS units.</param>
    /// <returns>The global cell index whose centre lies at <c>index * cellSize</c>.</returns>
    public static long GlobalCellIndex(double coordinate, double cellSize) =>
        (long)Math.Floor(coordinate / cellSize + 0.5);

    /// <summary>
    /// Computes the tile key and local cell coordinates for a native point.
    /// </summary>
    /// <param name="x">Easting / X in native CRS units.</param>
    /// <param name="y">Northing / Y in native CRS units.</param>
    /// <returns>The tile key and local <c>(Column, Row)</c> within <c>[0, TileSize)</c>.</returns>
    public (DynamicCoverageTileKey TileKey, int LocalColumn, int LocalRow) LocateCell(double x, double y)
    {
        var globalCol = GlobalCellIndex(x, CellSize);
        var globalRow = GlobalCellIndex(y, CellSize);
        var tileX = FloorDiv(globalCol, TileSize);
        var tileY = FloorDiv(globalRow, TileSize);
        var localCol = (int)(globalCol - tileX * TileSize);
        var localRow = (int)(globalRow - tileY * TileSize);
        return (new DynamicCoverageTileKey(tileX, tileY), localCol, localRow);
    }

    /// <summary>
    /// Ingests a batch of georeferenced observations in native CRS coordinates.
    /// </summary>
    /// <param name="observations">The observations to ingest.</param>
    /// <param name="verticalReference">Optional vertical reference override for this batch.</param>
    /// <param name="verticalDatumCode">Optional S-100 vertical datum code for this batch.</param>
    /// <returns>Dirty and evicted tile keys and acceptance counts.</returns>
    public LiveBathymetryBatchResult Ingest(
        ReadOnlySpan<LiveBathymetryObservation> observations,
        DynamicCoverageVerticalReferenceKind? verticalReference = null,
        int? verticalDatumCode = null)
    {
        if (observations.IsEmpty)
        {
            return LiveBathymetryBatchResult.Empty;
        }

        var vRef = verticalReference ?? _defaultVerticalReference;
        var vDatum = verticalReference.HasValue ? verticalDatumCode : _defaultVerticalDatumCode;

        lock (_gate)
        {
            var dirtySet = new HashSet<DynamicCoverageTileKey>();
            var accepted = 0;
            var committed = 0;

            for (var i = 0; i < observations.Length; i++)
            {
                var obs = observations[i];
                if (!double.IsFinite(obs.X)
                    || !double.IsFinite(obs.Y)
                    || !float.IsFinite(obs.Depth))
                {
                    continue;
                }

                var confidence = float.IsFinite(obs.Confidence)
                    ? Math.Clamp(obs.Confidence, 0f, 1f)
                    : 1f;
                if (confidence < _minConfidence)
                {
                    continue;
                }

                var uncertainty = float.IsFinite(obs.Uncertainty) && obs.Uncertainty >= 0f
                    ? obs.Uncertainty
                    : float.NaN;

                var (tileKey, localCol, localRow) = LocateCell(obs.X, obs.Y);
                var tile = GetOrCreateTileLocked(tileKey, vRef, vDatum);
                var cellIndex = localRow * TileSize + localCol;
                var ticks = obs.ObservedUtc.UtcTicks;

                if (tile.ApplyObservation(
                    cellIndex,
                    obs.Depth,
                    uncertainty,
                    confidence,
                    ticks,
                    UpdateMode,
                    _minPersistenceHits,
                    vRef,
                    vDatum))
                {
                    dirtySet.Add(tileKey);
                    committed++;
                }

                accepted++;
            }

            TotalAcceptedObservations += accepted;
            var evicted = EvictOverflowLocked(dirtySet);

            if (dirtySet.Count == 0 && evicted.Count == 0 && accepted == 0)
            {
                return LiveBathymetryBatchResult.Empty;
            }

            return new LiveBathymetryBatchResult(
                dirtySet.Count > 0 ? [.. dirtySet] : [],
                evicted,
                accepted,
                committed);
        }
    }

    /// <summary>
    /// Ingests a batch of vessel-local soundings by transforming them with a
    /// single affine rotation/scale around <paramref name="originX"/>,
    /// <paramref name="originY"/>, avoiding per-point CRS reprojection.
    /// </summary>
    /// <param name="originX">Sensor origin easting in native CRS units.</param>
    /// <param name="originY">Sensor origin northing in native CRS units.</param>
    /// <param name="headingRadians">True heading clockwise from north, in radians.</param>
    /// <param name="soundings">Local-frame soundings ahead/abeam of the sensor origin.</param>
    /// <param name="observedUtc">UTC timestamp for all soundings in the ping.</param>
    /// <param name="metersToNativeScale">
    /// Multiplier converting ground metres to native CRS units along both axes
    /// (for example <c>1.0</c> for UTM).
    /// </param>
    /// <param name="verticalReference">Optional vertical reference override for this ping.</param>
    /// <param name="verticalDatumCode">Optional S-100 vertical datum code for this ping.</param>
    /// <returns>Dirty and evicted tile keys and acceptance counts.</returns>
    public LiveBathymetryBatchResult IngestLocalFrame(
        double originX,
        double originY,
        double headingRadians,
        ReadOnlySpan<LocalFrameSounding> soundings,
        DateTimeOffset observedUtc,
        double metersToNativeScale = 1.0,
        DynamicCoverageVerticalReferenceKind? verticalReference = null,
        int? verticalDatumCode = null) =>
        IngestLocalFrame(
            originX,
            originY,
            headingRadians,
            soundings,
            observedUtc,
            metersToNativeScale,
            metersToNativeScale,
            verticalReference,
            verticalDatumCode);

    /// <summary>
    /// Ingests a batch of vessel-local soundings by transforming them with a
    /// single affine rotation and per-axis metric scale around
    /// <paramref name="originX"/>, <paramref name="originY"/>, avoiding
    /// per-point CRS reprojection while preserving WGS-84 ellipsoid fidelity
    /// in projections such as EPSG:3857.
    /// </summary>
    /// <param name="originX">Sensor origin easting in native CRS units.</param>
    /// <param name="originY">Sensor origin northing in native CRS units.</param>
    /// <param name="headingRadians">True heading clockwise from north, in radians.</param>
    /// <param name="soundings">Local-frame soundings ahead/abeam of the sensor origin.</param>
    /// <param name="observedUtc">UTC timestamp for all soundings in the ping.</param>
    /// <param name="metersToNativeScaleX">Multiplier converting eastward ground metres to native X units.</param>
    /// <param name="metersToNativeScaleY">Multiplier converting northward ground metres to native Y units.</param>
    /// <param name="verticalReference">Optional vertical reference override for this ping.</param>
    /// <param name="verticalDatumCode">Optional S-100 vertical datum code for this ping.</param>
    /// <returns>Dirty and evicted tile keys and acceptance counts.</returns>
    public LiveBathymetryBatchResult IngestLocalFrame(
        double originX,
        double originY,
        double headingRadians,
        ReadOnlySpan<LocalFrameSounding> soundings,
        DateTimeOffset observedUtc,
        double metersToNativeScaleX,
        double metersToNativeScaleY,
        DynamicCoverageVerticalReferenceKind? verticalReference = null,
        int? verticalDatumCode = null)
    {
        if (!double.IsFinite(originX) || !double.IsFinite(originY) || !double.IsFinite(headingRadians))
        {
            throw new ArgumentOutOfRangeException(nameof(originX), "Origin and heading must be finite.");
        }

        if (!double.IsFinite(metersToNativeScaleX) || metersToNativeScaleX <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(metersToNativeScaleX), metersToNativeScaleX, "Scale must be positive and finite.");
        }

        if (!double.IsFinite(metersToNativeScaleY) || metersToNativeScaleY <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(metersToNativeScaleY), metersToNativeScaleY, "Scale must be positive and finite.");
        }

        if (soundings.IsEmpty)
        {
            return LiveBathymetryBatchResult.Empty;
        }

        // Heading is clockwise from north:
        //   eastMetres  = forward * sin(h) + starboard * cos(h)
        //   northMetres = forward * cos(h) - starboard * sin(h)
        var sinH = Math.Sin(headingRadians);
        var cosH = Math.Cos(headingRadians);
        var fwdToX = sinH * metersToNativeScaleX;
        var stbdToX = cosH * metersToNativeScaleX;
        var fwdToY = cosH * metersToNativeScaleY;
        var stbdToY = -sinH * metersToNativeScaleY;
        var vRef = verticalReference ?? _defaultVerticalReference;
        var vDatum = verticalReference.HasValue ? verticalDatumCode : _defaultVerticalDatumCode;
        var ticks = observedUtc.UtcTicks;

        lock (_gate)
        {
            var dirtySet = new HashSet<DynamicCoverageTileKey>();
            var accepted = 0;
            var committed = 0;

            for (var i = 0; i < soundings.Length; i++)
            {
                var s = soundings[i];
                if (!double.IsFinite(s.ForwardMetres)
                    || !double.IsFinite(s.StarboardMetres)
                    || !float.IsFinite(s.Depth))
                {
                    continue;
                }

                var confidence = float.IsFinite(s.Confidence)
                    ? Math.Clamp(s.Confidence, 0f, 1f)
                    : 1f;
                if (confidence < _minConfidence)
                {
                    continue;
                }

                var uncertainty = float.IsFinite(s.Uncertainty) && s.Uncertainty >= 0f
                    ? s.Uncertainty
                    : float.NaN;

                var x = originX + s.ForwardMetres * fwdToX + s.StarboardMetres * stbdToX;
                var y = originY + s.ForwardMetres * fwdToY + s.StarboardMetres * stbdToY;

                var (tileKey, localCol, localRow) = LocateCell(x, y);
                var tile = GetOrCreateTileLocked(tileKey, vRef, vDatum);
                var cellIndex = localRow * TileSize + localCol;

                if (tile.ApplyObservation(
                    cellIndex,
                    s.Depth,
                    uncertainty,
                    confidence,
                    ticks,
                    UpdateMode,
                    _minPersistenceHits,
                    vRef,
                    vDatum))
                {
                    dirtySet.Add(tileKey);
                    committed++;
                }

                accepted++;
            }

            TotalAcceptedObservations += accepted;
            var evicted = EvictOverflowLocked(dirtySet);

            if (dirtySet.Count == 0 && evicted.Count == 0 && accepted == 0)
            {
                return LiveBathymetryBatchResult.Empty;
            }

            return new LiveBathymetryBatchResult(
                dirtySet.Count > 0 ? [.. dirtySet] : [],
                evicted,
                accepted,
                committed);
        }
    }

    /// <summary>
    /// Returns a snapshot of all currently resident tile keys.
    /// </summary>
    public IReadOnlyList<DynamicCoverageTileKey> GetActiveTileKeys()
    {
        lock (_gate)
        {
            if (_tiles.Count == 0)
            {
                return [];
            }

            var keys = new List<DynamicCoverageTileKey>(_tiles.Count);
            foreach (var (key, tile) in _tiles)
            {
                if (tile.PopulatedCellCount > 0)
                {
                    keys.Add(key);
                }
            }

            return keys;
        }
    }

    /// <summary>
    /// Returns the combined native CRS bounding box of all tiles that contain
    /// at least one committed cell, or <see langword="null"/> when empty.
    /// </summary>
    public (double MinX, double MinY, double MaxX, double MaxY)? GetNativeExtent()
    {
        lock (_gate)
        {
            if (_tiles.Count == 0)
            {
                return null;
            }

            var minX = double.PositiveInfinity;
            var minY = double.PositiveInfinity;
            var maxX = double.NegativeInfinity;
            var maxY = double.NegativeInfinity;
            var any = false;

            foreach (var (key, tile) in _tiles)
            {
                if (tile.PopulatedCellCount == 0)
                {
                    continue;
                }

                any = true;
                var firstCol = key.TileX * TileSize;
                var firstRow = key.TileY * TileSize;
                minX = Math.Min(minX, (firstCol - 0.5) * CellSize);
                minY = Math.Min(minY, (firstRow - 0.5) * CellSize);
                maxX = Math.Max(maxX, (firstCol + TileSize - 0.5) * CellSize);
                maxY = Math.Max(maxY, (firstRow + TileSize - 0.5) * CellSize);
            }

            return any ? (minX, minY, maxX, maxY) : null;
        }
    }

    /// <summary>
    /// Returns an immutable snapshot of <paramref name="key"/>, or
    /// <see langword="null"/> if the tile is not resident or has no committed
    /// cells.
    /// </summary>
    /// <param name="key">The tile key to fetch.</param>
    public DynamicCoverageTileSnapshot? GetTileSnapshot(DynamicCoverageTileKey key)
    {
        lock (_gate)
        {
            if (!_tiles.TryGetValue(key, out var tile) || tile.PopulatedCellCount == 0)
            {
                return null;
            }

            return tile.GetOrBuildSnapshot(key, TileSize, CellSize);
        }
    }

    /// <summary>
    /// Samples the committed cell covering native coordinates
    /// (<paramref name="x"/>, <paramref name="y"/>), or returns
    /// <see langword="null"/> when unobserved.
    /// </summary>
    /// <param name="x">Easting / X in native CRS units.</param>
    /// <param name="y">Northing / Y in native CRS units.</param>
    public DynamicCoverageCellSample? TrySampleNative(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y))
        {
            return null;
        }

        var (tileKey, localCol, localRow) = LocateCell(x, y);
        lock (_gate)
        {
            if (!_tiles.TryGetValue(tileKey, out var tile))
            {
                return null;
            }

            return tile.TrySampleCell(localRow * TileSize + localCol);
        }
    }

    /// <summary>
    /// Clears all resident tiles and returns the keys that were removed.
    /// </summary>
    public IReadOnlyList<DynamicCoverageTileKey> Clear()
    {
        lock (_gate)
        {
            if (_tiles.Count == 0)
            {
                TotalAcceptedObservations = 0;
                return [];
            }

            var removed = _tiles.Keys.ToArray();
            _tiles.Clear();
            _lru.Clear();
            TotalAcceptedObservations = 0;
            return removed;
        }
    }

    private TileState GetOrCreateTileLocked(
        DynamicCoverageTileKey key,
        DynamicCoverageVerticalReferenceKind verticalReference,
        int? verticalDatumCode)
    {
        if (_tiles.TryGetValue(key, out var existing))
        {
            _lru.Remove(existing.LruNode);
            _lru.AddFirst(existing.LruNode);
            return existing;
        }

        var node = _lru.AddFirst(key);
        var created = new TileState(TileSize * TileSize, UpdateMode, _confirmationPings, node, verticalReference, verticalDatumCode);
        _tiles[key] = created;
        return created;
    }

    private List<DynamicCoverageTileKey> EvictOverflowLocked(HashSet<DynamicCoverageTileKey> dirtySet)
    {
        var evicted = new List<DynamicCoverageTileKey>();
        while (_tiles.Count > MaxTiles && _lru.Last is { } oldest)
        {
            var key = oldest.Value;
            _lru.RemoveLast();
            _tiles.Remove(key);
            dirtySet.Remove(key);
            evicted.Add(key);
        }

        return evicted;
    }

    private static long FloorDiv(long value, int divisor)
    {
        var quotient = value / divisor;
        var remainder = value % divisor;
        if (remainder < 0)
        {
            quotient--;
        }

        return quotient;
    }

    private sealed class TileState
    {
        private readonly float[] _rawDepth;
        private readonly float[] _rawUncertainty;
        private readonly float[] _rawConfidence;
        private readonly long[] _rawTicks;
        private readonly int[] _rawHits;
        private readonly double[]? _weightedSum;
        private readonly double[]? _weightTotal;

        private readonly float[] _committedDepth;
        private readonly float[] _committedUncertainty;
        private readonly float[] _committedConfidence;
        private readonly long[] _committedTicks;
        private readonly int[] _committedHits;

        // The shoalest depths of separate pings, ascending, _confirmationPings
        // slots per cell, with each ping's time (milliseconds, wrapped) beside it.
        private readonly int _confirmationPings;
        private readonly LiveBathymetryUpdateMode _mode;
        private readonly float[]? _pingDepth;
        private readonly int[]? _pingTime;

        private long _revision;
        private long _latestTicks;
        private DynamicCoverageVerticalReferenceKind _verticalReference;
        private int? _verticalDatumCode;
        private DynamicCoverageTileSnapshot? _cachedSnapshot;

        public TileState(
            int cellCount,
            LiveBathymetryUpdateMode mode,
            int confirmationPings,
            LinkedListNode<DynamicCoverageTileKey> lruNode,
            DynamicCoverageVerticalReferenceKind verticalReference,
            int? verticalDatumCode)
        {
            LruNode = lruNode;
            _verticalReference = verticalReference;
            _verticalDatumCode = verticalDatumCode;
            _mode = mode;
            _confirmationPings = confirmationPings;
            if (confirmationPings > 0)
            {
                _pingDepth = new float[cellCount * confirmationPings];
                _pingTime = new int[cellCount * confirmationPings];
                Array.Fill(_pingDepth, float.NaN);
            }

            _rawDepth = new float[cellCount];
            _rawUncertainty = new float[cellCount];
            _rawConfidence = new float[cellCount];
            _rawTicks = new long[cellCount];
            _rawHits = new int[cellCount];
            Array.Fill(_rawDepth, float.NaN);
            Array.Fill(_rawUncertainty, float.NaN);

            if (mode is LiveBathymetryUpdateMode.Mean or LiveBathymetryUpdateMode.ConfidenceWeighted)
            {
                _weightedSum = new double[cellCount];
                _weightTotal = new double[cellCount];
            }

            _committedDepth = new float[cellCount];
            _committedUncertainty = new float[cellCount];
            _committedConfidence = new float[cellCount];
            _committedTicks = new long[cellCount];
            _committedHits = new int[cellCount];
            Array.Fill(_committedDepth, float.NaN);
            Array.Fill(_committedUncertainty, float.NaN);
        }

        public LinkedListNode<DynamicCoverageTileKey> LruNode { get; }

        public int PopulatedCellCount { get; private set; }

        public bool ApplyObservation(
            int index,
            float depth,
            float uncertainty,
            float confidence,
            long ticks,
            LiveBathymetryUpdateMode mode,
            int minPersistenceHits,
            DynamicCoverageVerticalReferenceKind verticalReference,
            int? verticalDatumCode)
        {
            // Depths on another reference can't be combined or relabelled.
            var restarted = verticalReference != _verticalReference || verticalDatumCode != _verticalDatumCode;
            if (restarted)
            {
                Reset();
                _verticalReference = verticalReference;
                _verticalDatumCode = verticalDatumCode;
            }

            RecordPing(index, depth, ticks);

            var prevHits = _rawHits[index];
            var newHits = prevHits + 1;
            _rawHits[index] = newHits;
            _rawTicks[index] = Math.Max(_rawTicks[index], ticks);

            switch (mode)
            {
                case LiveBathymetryUpdateMode.Shoalest:
                    if (prevHits == 0 || depth < _rawDepth[index])
                    {
                        _rawDepth[index] = depth;
                        _rawUncertainty[index] = uncertainty;
                        _rawConfidence[index] = confidence;
                    }
                    else if (depth == _rawDepth[index])
                    {
                        _rawUncertainty[index] = MaxUncertainty(_rawUncertainty[index], uncertainty);
                        _rawConfidence[index] = Math.Max(_rawConfidence[index], confidence);
                    }

                    break;

                case LiveBathymetryUpdateMode.Mean:
                    if (_weightedSum is not null && _weightTotal is not null)
                    {
                        _weightedSum[index] += depth;
                        _weightTotal[index] += 1.0;
                        _rawDepth[index] = (float)(_weightedSum[index] / _weightTotal[index]);
                        _rawUncertainty[index] = MaxUncertainty(_rawUncertainty[index], uncertainty);
                        _rawConfidence[index] = Math.Max(_rawConfidence[index], confidence);
                    }

                    break;

                case LiveBathymetryUpdateMode.ConfidenceWeighted:
                    if (_weightedSum is not null && _weightTotal is not null)
                    {
                        var weight = Math.Max((double)confidence, 1e-3);
                        _weightedSum[index] += depth * weight;
                        _weightTotal[index] += weight;
                        _rawDepth[index] = (float)(_weightedSum[index] / _weightTotal[index]);
                        _rawUncertainty[index] = prevHits == 0
                            ? uncertainty
                            : BlendUncertainty(_rawUncertainty[index], uncertainty, confidence, _rawConfidence[index]);
                        _rawConfidence[index] = Math.Max(_rawConfidence[index], confidence);
                    }

                    break;
            }

            if (newHits < minPersistenceHits)
            {
                // The cells a restart dropped still need repainting.
                return restarted;
            }

            if (float.IsNaN(_committedDepth[index]))
            {
                PopulatedCellCount++;
            }

            _committedDepth[index] = _rawDepth[index];
            _committedUncertainty[index] = _rawUncertainty[index];
            _committedConfidence[index] = _rawConfidence[index];
            _committedTicks[index] = _rawTicks[index];
            _committedHits[index] = newHits;
            _latestTicks = Math.Max(_latestTicks, ticks);
            _revision++;
            _cachedSnapshot = null;
            return true;
        }

        public DynamicCoverageCellSample? TrySampleCell(int index)
        {
            var depth = _committedDepth[index];
            if (float.IsNaN(depth))
            {
                return null;
            }

            return new DynamicCoverageCellSample(
                depth,
                _committedUncertainty[index],
                _committedConfidence[index],
                new DateTimeOffset(_committedTicks[index], TimeSpan.Zero),
                _committedHits[index],
                _verticalReference,
                _verticalDatumCode,
                ConfirmedDepth(index));
        }

        /// <summary>The depth enough separate pings measured at or above, or null.</summary>
        private float? ConfirmedDepth(int index)
        {
            if (_pingDepth is null)
            {
                return null;
            }

            var last = _pingDepth[((index + 1) * _confirmationPings) - 1];
            if (float.IsNaN(last))
            {
                return null;
            }

            // An average already weighs every ping; it only needs enough of them.
            return _mode == LiveBathymetryUpdateMode.Shoalest ? last : _committedDepth[index];
        }

        /// <summary>
        /// Keeps the shoalest depths of separate pings, so several beams of one
        /// ping in a cell count as one observation.
        /// </summary>
        private void RecordPing(int index, float depth, long ticks)
        {
            if (_pingDepth is null || _pingTime is null)
            {
                return;
            }

            var time = unchecked((int)(ticks / TimeSpan.TicksPerMillisecond));
            var depths = _pingDepth.AsSpan(index * _confirmationPings, _confirmationPings);
            var times = _pingTime.AsSpan(index * _confirmationPings, _confirmationPings);

            // Take this ping's own slot, else the deepest (or an empty) one.
            var slot = _confirmationPings - 1;
            for (var i = 0; i < _confirmationPings && !float.IsNaN(depths[i]); i++)
            {
                if (times[i] == time)
                {
                    slot = i;
                    break;
                }
            }

            if (!float.IsNaN(depths[slot]) && depth >= depths[slot])
            {
                return;
            }

            while (slot > 0 && (float.IsNaN(depths[slot - 1]) || depths[slot - 1] > depth))
            {
                depths[slot] = depths[slot - 1];
                times[slot] = times[slot - 1];
                slot--;
            }

            depths[slot] = depth;
            times[slot] = time;
        }

        private void Reset()
        {
            Array.Fill(_rawDepth, float.NaN);
            Array.Fill(_rawUncertainty, float.NaN);
            Array.Clear(_rawConfidence);
            Array.Clear(_rawTicks);
            Array.Clear(_rawHits);
            if (_weightedSum is not null && _weightTotal is not null)
            {
                Array.Clear(_weightedSum);
                Array.Clear(_weightTotal);
            }

            if (_pingDepth is not null)
            {
                Array.Fill(_pingDepth, float.NaN);
            }

            Array.Fill(_committedDepth, float.NaN);
            Array.Fill(_committedUncertainty, float.NaN);
            Array.Clear(_committedConfidence);
            Array.Clear(_committedTicks);
            Array.Clear(_committedHits);
            PopulatedCellCount = 0;
            _latestTicks = 0;
            _revision++;
            _cachedSnapshot = null;
        }

        public DynamicCoverageTileSnapshot GetOrBuildSnapshot(
            DynamicCoverageTileKey key,
            int tileSize,
            double cellSize)
        {
            if (_cachedSnapshot is not null)
            {
                return _cachedSnapshot;
            }

            _cachedSnapshot = new DynamicCoverageTileSnapshot(
                key,
                tileSize,
                cellSize,
                (float[])_committedDepth.Clone(),
                (float[])_committedUncertainty.Clone(),
                (float[])_committedConfidence.Clone(),
                (long[])_committedTicks.Clone(),
                (int[])_committedHits.Clone(),
                new DateTimeOffset(_latestTicks, TimeSpan.Zero),
                _revision,
                PopulatedCellCount,
                _verticalReference,
                _verticalDatumCode);

            return _cachedSnapshot;
        }

        private static float MaxUncertainty(float existing, float incoming)
        {
            if (float.IsNaN(existing))
            {
                return incoming;
            }

            if (float.IsNaN(incoming))
            {
                return existing;
            }

            return Math.Max(existing, incoming);
        }

        private static float BlendUncertainty(float existing, float incoming, float incomingConfidence, float existingConfidence)
        {
            if (float.IsNaN(existing))
            {
                return incoming;
            }

            if (float.IsNaN(incoming))
            {
                return existing;
            }

            return incomingConfidence >= existingConfidence ? incoming : existing;
        }
    }
}
