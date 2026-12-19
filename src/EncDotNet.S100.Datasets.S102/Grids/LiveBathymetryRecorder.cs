using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.DynamicSources;

namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// Records everything a live bathymetry source publishes, including the tiles
/// it evicts from its rolling window, and exports the recording as S-102.
/// </summary>
/// <remarks>
/// <para>
/// Recording starts when the recorder is made and ends with <see cref="Stop"/>
/// (or <see cref="Dispose"/>). The recording can be exported at any time,
/// also while it's running.
/// </para>
/// <para>
/// <b>What's kept.</b> The last snapshot of each tile, and, when the source
/// evicts or restarts a tile, its cells merged into the recording. Where a
/// place is seen again later, the shoaler depth is kept. Depths on different
/// vertical references are kept apart.
/// </para>
/// <para>
/// <b>Limits.</b> The recorder reads tiles after the source's
/// <see cref="IDynamicCoverageSource.Changed"/> event, so a tile that one ping
/// both updates and evicts loses that ping's update. Give the source a
/// <see cref="LiveBathymetryGridOptions.MaxTiles"/> well above the tiles one
/// swath covers. Memory grows with the area recorded, at about 8 bytes a cell.
/// </para>
/// </remarks>
public sealed class LiveBathymetryRecorder : IDisposable
{
    /// <summary>
    /// The vertical datum code declared for depths below the waterline:
    /// <c>localDatum</c> (24), since S-102 Ed 3.0.0 Table 10-2 has no code for
    /// the water surface and any other code would name a level these depths
    /// aren't on.
    /// </summary>
    public const int UnreducedVerticalDatum = (int)VerticalDatum.LocalDatum;

    private const double EarthRadiusMeters = 6_378_137.0;
    private const string WebMercator = "EPSG:3857";

    private readonly Lock _gate = new();
    private readonly IDynamicCoverageSource _source;
    private readonly long _sinceTicks;
    private readonly string _sourceName;
    private readonly string _horizontalCrs;
    private readonly double _cellSize;
    private readonly int _tileSize;
    private readonly Dictionary<DynamicCoverageTileKey, DynamicCoverageTileSnapshot> _current = [];
    private readonly Dictionary<RecordKey, RecordedTile> _recorded = [];
    private bool _stopped;

    /// <summary>Starts recording a source.</summary>
    /// <param name="source">The live source.</param>
    /// <param name="since">
    /// Cells last observed before this time are left out, so a recording can
    /// start from now; <c>null</c> also keeps what the source already holds.
    /// </param>
    /// <exception cref="NotSupportedException">The source's grid isn't in Web Mercator, a UTM zone or UPS.</exception>
    public LiveBathymetryRecorder(IDynamicCoverageSource source, DateTimeOffset? since = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var metadata = source.Metadata;
        if (metadata.HorizontalCrs != WebMercator && ProjectionOf(metadata.HorizontalCrs) is null)
        {
            throw new NotSupportedException($"Can't record a grid in {metadata.HorizontalCrs}; Web Mercator, UTM and UPS are supported.");
        }

        _source = source;
        _sinceTicks = since?.UtcTicks ?? 0;
        _sourceName = metadata.DisplayName;
        _horizontalCrs = metadata.HorizontalCrs;
        _cellSize = metadata.CellSize;
        _tileSize = metadata.TileSize;

        // Subscribe first, so a ping between the two is seen at least once.
        _source.Changed += OnChanged;
        Update(_source.ActiveTileKeys);
    }

    /// <summary>Whether the recorder is still following the source.</summary>
    public bool IsRecording
    {
        get
        {
            lock (_gate)
            {
                return !_stopped;
            }
        }
    }

    /// <summary>The number of cells recorded so far.</summary>
    public long RecordedCells
    {
        get
        {
            lock (_gate)
            {
                return Merge().Values.Sum(t => (long)t.Count);
            }
        }
    }

    /// <summary>Stops recording. What was recorded stays and can be exported.</summary>
    public void Stop()
    {
        _source.Changed -= OnChanged;
        lock (_gate)
        {
            _stopped = true;
        }
    }

    /// <inheritdoc />
    public void Dispose() => Stop();

    /// <summary>
    /// Exports the recording as one S-102 surface. Depths are only moved to the
    /// export grid's cells, the shoalest winning; a cell nothing was observed in
    /// has no depth.
    /// </summary>
    /// <param name="options">The vertical reference, and optionally the CRS, cell size and issue time.</param>
    /// <returns>The dataset and where it came from.</returns>
    /// <exception cref="ArgumentException">The options don't choose one vertical reference, or a value S-102 doesn't allow.</exception>
    /// <exception cref="InvalidOperationException">Nothing was recorded on the vertical reference asked for.</exception>
    public LiveBathymetryExport Export(LiveBathymetryExportOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.VerticalDatum is not null == options.AllowUnreducedDepths)
        {
            throw new ArgumentException(
                $"Give the vertical datum the depths were reduced to ({nameof(options.VerticalDatum)}), " +
                $"or allow depths below the waterline ({nameof(options.AllowUnreducedDepths)}), not both.",
                nameof(options));
        }

        if (options.VerticalDatum is { } requested && !S102DatasetWriter.IsS102VerticalDatum(requested))
        {
            throw new ArgumentException($"Vertical datum {requested} isn't one S-102 allows (Ed 3.0.0 Table 10-2).", nameof(options));
        }

        if (options.CellSize is { } size && !(double.IsFinite(size) && size > 0))
        {
            throw new ArgumentException($"The cell size {size} must be a positive number.", nameof(options));
        }

        Dictionary<RecordKey, RecordedTile> tiles;
        lock (_gate)
        {
            tiles = Merge();
        }

        var chosen = new List<KeyValuePair<RecordKey, RecordedTile>>();
        long omitted = 0;
        foreach (var tile in tiles)
        {
            var reduced = tile.Key.Reference == DynamicCoverageVerticalReferenceKind.VerticalDatum;
            if (options.AllowUnreducedDepths ? !reduced : reduced && tile.Key.Datum == options.VerticalDatum)
            {
                chosen.Add(tile);
            }
            else
            {
                omitted += tile.Value.Count;
            }
        }

        var exported = chosen.Sum(t => (long)t.Value.Count);
        if (exported == 0)
        {
            throw new InvalidOperationException(omitted == 0
                ? "Nothing has been recorded."
                : options.AllowUnreducedDepths
                    ? "Every recorded depth is already reduced to a vertical datum; give that datum instead."
                    : $"No recorded depth was reduced to vertical datum {options.VerticalDatum}; {omitted} cells are on another reference. " +
                      "Reduce the soundings as they're recorded, with a water level on that datum.");
        }

        var crs = options.HorizontalCrs ?? DefaultCrs(chosen);
        if (!S102HorizontalCrs.IsAllowed(crs) || GridProjection.TryFrom(crs) is not { } projection)
        {
            throw new ArgumentException($"EPSG:{crs} isn't a WGS 84 UTM zone or UPS.", nameof(options));
        }

        var grid = Rebin(chosen, crs, projection, options.CellSize ?? _cellSize);
        var first = new DateTimeOffset(chosen.Min(t => t.Value.FirstTicks), TimeSpan.Zero);
        var last = new DateTimeOffset(chosen.Max(t => t.Value.LastTicks), TimeSpan.Zero);
        var issued = (options.IssuedAt ?? last).UtcDateTime;
        var datum = options.VerticalDatum ?? UnreducedVerticalDatum;
        var dataset = grid.ToS102Dataset(new SurveyGridConversionOptions
        {
            VerticalDatum = datum,
            IssueDate = issued.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            IssueTime = issued.ToString("HHmmss'Z'", CultureInfo.InvariantCulture),
        });

        // A source that couldn't reduce a depth marks it Unreduced; it's below the waterline all the same.
        var reference = options.AllowUnreducedDepths
            ? DynamicCoverageVerticalReferenceKind.InstantaneousWaterline
            : DynamicCoverageVerticalReferenceKind.VerticalDatum;
        return new LiveBathymetryExport(
            dataset,
            grid,
            new LiveBathymetryProvenance(_source.Id, _sourceName, first, last, reference, datum, exported, omitted));
    }

    private void OnChanged(object? sender, DynamicCoverageChangedEventArgs e)
    {
        if (e.Kind == DynamicSourceChangeKind.Reset)
        {
            lock (_gate)
            {
                foreach (var snapshot in _current.Values)
                {
                    Keep(_recorded, snapshot);
                }

                _current.Clear();
            }
        }
        else if (e.EvictedTiles.Count > 0)
        {
            lock (_gate)
            {
                foreach (var key in e.EvictedTiles)
                {
                    if (_current.Remove(key, out var snapshot))
                    {
                        Keep(_recorded, snapshot);
                    }
                }
            }
        }

        Update(e.DirtyTiles);
    }

    private void Update(IReadOnlyList<DynamicCoverageTileKey> keys)
    {
        // Read outside the lock: the source takes its own.
        foreach (var key in keys)
        {
            if (_source.GetTileSnapshot(key) is not { } snapshot)
            {
                continue;
            }

            lock (_gate)
            {
                if (_stopped)
                {
                    return;
                }

                if (_current.TryGetValue(key, out var previous))
                {
                    var sameTile = previous.VerticalReference == snapshot.VerticalReference
                        && previous.VerticalDatumCode == snapshot.VerticalDatumCode;
                    if (sameTile && snapshot.Revision == previous.Revision)
                    {
                        continue;
                    }

                    // The tile started again, so its earlier cells are only here.
                    if (!sameTile || snapshot.Revision < previous.Revision)
                    {
                        Keep(_recorded, previous);
                    }
                }

                _current[key] = snapshot;
            }
        }
    }

    // A copy of the recording with the tiles still in the source, so an export
    // can read it while recording goes on.
    private Dictionary<RecordKey, RecordedTile> Merge()
    {
        var merged = new Dictionary<RecordKey, RecordedTile>(_recorded.Count + _current.Count);
        foreach (var (key, tile) in _recorded)
        {
            merged[key] = tile.Copy();
        }

        foreach (var snapshot in _current.Values)
        {
            Keep(merged, snapshot);
        }

        return merged;
    }

    private void Keep(Dictionary<RecordKey, RecordedTile> tiles, DynamicCoverageTileSnapshot snapshot)
    {
        var key = KeyOf(snapshot);
        if (!tiles.TryGetValue(key, out var tile))
        {
            tile = new RecordedTile(_tileSize * _tileSize);
        }

        tile.Add(snapshot, _sinceTicks);
        if (tile.Count > 0)
        {
            tiles[key] = tile;
        }
    }

    private static RecordKey KeyOf(DynamicCoverageTileSnapshot snapshot) =>
        new(snapshot.Key, snapshot.VerticalReference, snapshot.VerticalDatumCode);

    private SurveyGrid Rebin(List<KeyValuePair<RecordKey, RecordedTile>> tiles, int crs, GridProjection projection, double cellSize)
    {
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        var points = new List<(double X, double Y, long Column, long Row, float Depth, float Uncertainty)>();
        foreach (var (key, tile) in tiles)
        {
            for (var index = 0; index < tile.Depth.Length; index++)
            {
                if (float.IsNaN(tile.Depth[index]))
                {
                    continue;
                }

                var column = (key.Tile.TileX * _tileSize) + (index % _tileSize);
                var row = (key.Tile.TileY * _tileSize) + (index / _tileSize);
                var (x, y) = projection.Forward(ToPosition(column * _cellSize, row * _cellSize));
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
                points.Add((x, y, column, row, tile.Depth[index], tile.Uncertainty[index]));
            }
        }

        var binner = SoundingBinner.Create(minX, minY, maxX, maxY, cellSize, SoundingStatistic.Shoalest);
        foreach (var p in points)
        {
            binner.Add(p.X, p.Y, p.Depth, p.Uncertainty);
        }

        var grid = binner.ToGrid();
        var depth = grid.Depth;
        var uncertainty = grid.Uncertainty;

        // Two lattices at nearly the same spacing leave some export cells
        // without a recorded cell's centre, though they lie inside one. Their
        // centre was observed, so they get that cell's own values.
        foreach (var p in points)
        {
            var column = SoundingBinner.CellIndex(p.X - grid.OriginX, cellSize);
            var row = SoundingBinner.CellIndex(p.Y - grid.OriginY, cellSize);
            for (var r = Math.Max(0, row - 1); r <= Math.Min(grid.Rows - 1, row + 1); r++)
            {
                for (var c = Math.Max(0, column - 1); c <= Math.Min(grid.Columns - 1, column + 1); c++)
                {
                    var index = (r * grid.Columns) + c;
                    if (!float.IsNaN(depth[index]))
                    {
                        continue;
                    }

                    var (x, y) = ToNative(projection.Reverse(grid.OriginX + (c * cellSize), grid.OriginY + (r * cellSize)));
                    if (SoundingBinner.CellIndex(x, _cellSize) == p.Column && SoundingBinner.CellIndex(y, _cellSize) == p.Row)
                    {
                        depth[index] = p.Depth;
                        if (uncertainty is not null)
                        {
                            uncertainty[index] = p.Uncertainty;
                        }
                    }
                }
            }
        }

        return new SurveyGrid
        {
            Rows = grid.Rows,
            Columns = grid.Columns,
            OriginX = grid.OriginX,
            OriginY = grid.OriginY,
            SpacingX = cellSize,
            SpacingY = cellSize,
            Depth = depth,
            Uncertainty = uncertainty,
            HorizontalCrs = crs,
            PointCount = points.Count,
            Statistic = SoundingStatistic.Shoalest,
        };
    }

    // The WGS 84 UTM zone, or UPS near the poles, of the recording's centre.
    private int DefaultCrs(List<KeyValuePair<RecordKey, RecordedTile>> tiles)
    {
        var size = _tileSize * _cellSize;
        var centre = ToPosition(
            (tiles.Min(t => t.Key.Tile.TileX) + tiles.Max(t => t.Key.Tile.TileX) + 1) / 2.0 * size,
            (tiles.Min(t => t.Key.Tile.TileY) + tiles.Max(t => t.Key.Tile.TileY) + 1) / 2.0 * size);
        if (centre.Latitude >= 84)
        {
            return S102HorizontalCrs.UpsNorth;
        }

        if (centre.Latitude < -80)
        {
            return S102HorizontalCrs.UpsSouth;
        }

        var zone = Math.Clamp((int)Math.Floor((centre.Longitude + 180) / 6) + 1, 1, 60);
        return (centre.Latitude >= 0 ? 32600 : 32700) + zone;
    }

    private GeoPosition ToPosition(double x, double y) =>
        ProjectionOf(_horizontalCrs) is { } projection
            ? projection.Reverse(x, y)
            : new GeoPosition(
                ((2 * Math.Atan(Math.Exp(y / EarthRadiusMeters))) - (Math.PI / 2)) * 180 / Math.PI,
                x / EarthRadiusMeters * 180 / Math.PI);

    private (double X, double Y) ToNative(GeoPosition position) =>
        ProjectionOf(_horizontalCrs) is { } projection
            ? projection.Forward(position)
            : (EarthRadiusMeters * position.Longitude * Math.PI / 180,
                EarthRadiusMeters * Math.Log(Math.Tan((Math.PI / 4) + (position.Latitude * Math.PI / 360))));

    private static GridProjection? ProjectionOf(string crs) =>
        crs.StartsWith("EPSG:", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(crs.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out var code)
            && S102HorizontalCrs.IsAllowed(code)
            ? GridProjection.TryFrom(code)
            : null;

    private readonly record struct RecordKey(DynamicCoverageTileKey Tile, DynamicCoverageVerticalReferenceKind Reference, int? Datum);

    private sealed class RecordedTile
    {
        public RecordedTile(int cells)
        {
            Depth = new float[cells];
            Uncertainty = new float[cells];
            Array.Fill(Depth, float.NaN);
            Array.Fill(Uncertainty, float.NaN);
        }

        private RecordedTile(RecordedTile other)
        {
            Depth = (float[])other.Depth.Clone();
            Uncertainty = (float[])other.Uncertainty.Clone();
            Count = other.Count;
            FirstTicks = other.FirstTicks;
            LastTicks = other.LastTicks;
        }

        public float[] Depth { get; }

        public float[] Uncertainty { get; }

        public int Count { get; private set; }

        public long FirstTicks { get; private set; } = long.MaxValue;

        public long LastTicks { get; private set; }

        public RecordedTile Copy() => new(this);

        public void Add(DynamicCoverageTileSnapshot snapshot, long sinceTicks)
        {
            var depths = snapshot.DepthSpan;
            var uncertainties = snapshot.UncertaintySpan;
            var ticks = snapshot.LastObservedUtcTicksSpan;
            for (var i = 0; i < depths.Length; i++)
            {
                if (float.IsNaN(depths[i]) || ticks[i] < sinceTicks)
                {
                    continue;
                }

                FirstTicks = Math.Min(FirstTicks, ticks[i]);
                LastTicks = Math.Max(LastTicks, ticks[i]);
                var current = Depth[i];
                if (float.IsNaN(current))
                {
                    Count++;
                }
                else if (depths[i] >= current)
                {
                    continue;
                }

                Depth[i] = depths[i];
                Uncertainty[i] = uncertainties[i];
            }
        }
    }
}
