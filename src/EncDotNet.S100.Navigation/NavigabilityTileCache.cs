using System.Collections.Concurrent;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// Thread-safe, LRU-bounded cache of fixed-size geographic base tiles
/// (water mask + least charted depth, depth-independent) and per-depth /
/// safety-height hazard overlays, attached to one <see cref="RouteCheckSources"/>
/// instance so <see cref="NavigableSnap"/> and <see cref="RoutePlanner"/> share
/// rasterized tiles across snaps, approaches, legs and repeated plans.
/// </summary>
internal sealed class NavigabilityTileCache
{
    /// <summary>Cells per tile side (128 × 128 = 16,384 cells; ~80 KB per base tile).</summary>
    internal const int TileSize = 128;

    /// <summary>Cells in one tile.</summary>
    internal const int TileCells = TileSize * TileSize;

    /// <summary>Latitude band width in degrees used to quantize the longitudinal cell step.</summary>
    internal const double LatBandDegrees = 2.0;

    /// <summary>Default total memory budget across base and hazard tiles (64 MB).</summary>
    internal const long DefaultMaxBytes = 64L * 1024 * 1024;

    private const int BaseTileOverheadBytes = 128;
    private const int HazardTileOverheadBytes = 64;
    private const int HazardEntryOverheadBytes = 32;

    private readonly long _maxBytes;
    private readonly ConcurrentDictionary<TileKey, CacheEntry<BaseTile>> _baseTiles = new();
    private readonly ConcurrentDictionary<HazardTileKey, CacheEntry<HazardTile>> _hazardTiles = new();
    private readonly object _lruLock = new();
    private readonly LinkedList<LruItem> _lru = new();
    private long _totalBytes;

    internal NavigabilityTileCache(long maxBytes = DefaultMaxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);
        _maxBytes = maxBytes;
    }

    internal long MaxBytes => _maxBytes;

    internal long TotalBytes
    {
        get
        {
            lock (_lruLock)
            {
                return _totalBytes;
            }
        }
    }

    internal int BaseTileCount => _baseTiles.Count;

    internal int HazardTileCount => _hazardTiles.Count;

    internal BaseTile GetOrAddBaseTile(TileKey key, Func<BaseTile> build) =>
        GetOrAdd(_baseTiles, key, build, isHazard: false, key, default);

    internal HazardTile GetOrAddHazardTile(HazardTileKey key, Func<HazardTile> build) =>
        GetOrAdd(_hazardTiles, key, build, isHazard: true, default, key);

    internal static long DoubleBits(double value) =>
        BitConverter.DoubleToInt64Bits(value == 0 ? 0.0 : value);

    internal static long NullableDoubleBits(double? value) =>
        value is { } v ? DoubleBits(v) : BitConverter.DoubleToInt64Bits(double.NaN);

    internal static long FloorDiv(long value, int divisor) =>
        value >= 0 ? value / divisor : -((-value + divisor - 1) / divisor);

    internal static long FloorMod(long value, long divisor)
    {
        var remainder = value % divisor;
        return remainder < 0 ? remainder + divisor : remainder;
    }

    private T GetOrAdd<TKey, T>(
        ConcurrentDictionary<TKey, CacheEntry<T>> map,
        TKey key,
        Func<T> build,
        bool isHazard,
        TileKey baseKey,
        HazardTileKey hazardKey)
        where TKey : notnull
        where T : class, ITilePayload
    {
        if (_maxBytes == 0)
        {
            return build();
        }

        var entry = map.GetOrAdd(key, static _ => new CacheEntry<T>());

        T tile;
        try
        {
            tile = entry.GetOrCreate(build);
        }
        catch
        {
            map.TryRemove(KeyValuePair.Create(key, entry));
            throw;
        }

        lock (_lruLock)
        {
            if (entry.Node is { } existing)
            {
                _lru.Remove(existing);
                _lru.AddLast(existing);
            }
            else if (!entry.Evicted && map.TryGetValue(key, out var current) && ReferenceEquals(current, entry))
            {
                var bytes = tile.EstimatedBytes;
                if (bytes <= _maxBytes)
                {
                    var node = _lru.AddLast(new LruItem(isHazard, baseKey, hazardKey, entry, bytes));
                    entry.Node = node;
                    _totalBytes += bytes;
                    EvictToBudgetLocked();
                }
                else
                {
                    entry.Evicted = true;
                    map.TryRemove(KeyValuePair.Create(key, entry));
                }
            }
        }

        return tile;
    }

    private void EvictToBudgetLocked()
    {
        while (_totalBytes > _maxBytes && _lru.First is { } oldest)
        {
            _lru.RemoveFirst();
            _totalBytes -= oldest.Value.Bytes;
            if (oldest.Value.IsHazard)
            {
                var entry = (CacheEntry<HazardTile>)oldest.Value.Entry;
                entry.Node = null;
                entry.Evicted = true;
                _hazardTiles.TryRemove(KeyValuePair.Create(oldest.Value.HazardKey, entry));
            }
            else
            {
                var entry = (CacheEntry<BaseTile>)oldest.Value.Entry;
                entry.Node = null;
                entry.Evicted = true;
                _baseTiles.TryRemove(KeyValuePair.Create(oldest.Value.BaseKey, entry));
            }
        }
    }

    internal interface ITilePayload
    {
        long EstimatedBytes { get; }
    }

    internal readonly record struct TileKey(long CellMetersBits, int LatBand, long TileRow, long TileCol);

    internal readonly record struct HazardTileKey(TileKey Tile, long MinimumDepthBits, long HazardDepthBits, long SafetyHeightBits);

    internal readonly record struct HazardDatasetEntry(string DatasetId, ushort[] Cells);

    internal sealed class BaseTile(byte[] water, float[] leastDepths) : ITilePayload
    {
        public byte[] Water { get; } = water;

        public float[] LeastDepths { get; } = leastDepths;

        public long EstimatedBytes { get; } = water.Length + ((long)leastDepths.Length * sizeof(float)) + BaseTileOverheadBytes;
    }

    internal sealed class HazardTile(HazardDatasetEntry[] entries) : ITilePayload
    {
        public static HazardTile Empty { get; } = new([]);

        public HazardDatasetEntry[] Entries { get; } = entries;

        public long EstimatedBytes { get; } = ComputeBytes(entries);

        private static long ComputeBytes(HazardDatasetEntry[] entries)
        {
            long total = HazardTileOverheadBytes;
            foreach (var entry in entries)
            {
                total += HazardEntryOverheadBytes + ((long)entry.Cells.Length * sizeof(ushort));
            }

            return total;
        }
    }

    internal readonly record struct TileLattice(
        double CellMeters,
        long CellMetersBits,
        int LatBand,
        double LatStep,
        double LonStep,
        long TotalTilesLon)
    {
        public static bool TryCreate(BoundingBox extent, double cellMeters, out TileLattice lattice)
        {
            var midLat = Math.Clamp((extent.SouthLatitude + extent.NorthLatitude) / 2, -90, 90);
            var latBand = Math.Clamp((int)Math.Floor(midLat / LatBandDegrees), -45, 44);
            var bandLat = (latBand + 0.5) * LatBandDegrees;
            var latStep = cellMeters / PassageGeodesy.MetersPerDegreeLatitude;
            var rawLonStep = cellMeters / (PassageGeodesy.MetersPerDegreeLatitude * Math.Max(Math.Cos(bandLat * Math.PI / 180), 1e-6));

            var rawTilesLon = 360.0 / (rawLonStep * TileSize);
            if (!double.IsFinite(rawTilesLon) || rawTilesLon < 1.0 || rawTilesLon > int.MaxValue)
            {
                lattice = default;
                return false;
            }

            var totalTilesLon = Math.Max(1L, (long)Math.Ceiling(rawTilesLon));
            var lonStep = 360.0 / ((double)totalTilesLon * TileSize);
            lattice = new TileLattice(cellMeters, DoubleBits(cellMeters), latBand, latStep, lonStep, totalTilesLon);
            return true;
        }

        public double TileSouth(long tileRow) => tileRow * TileSize * LatStep;

        public double TileWest(long tileCol) => -180.0 + (tileCol * TileSize * LonStep);

        public double TileEast(long tileCol) =>
            tileCol == TotalTilesLon - 1 ? 180.0 : -180.0 + ((tileCol + 1) * TileSize * LonStep);

        public bool IsAntimeridianEastTile(long tileCol) => tileCol == TotalTilesLon - 1;

        public WaterMaskGrid CentresFor(long tileRow, long tileCol) =>
            new(TileSouth(tileRow) + (LatStep / 2), TileWest(tileCol) + (LonStep / 2), LatStep, LonStep, TileSize, TileSize);

        public WaterMaskGrid CornersFor(long tileRow, long tileCol) =>
            new(TileSouth(tileRow), TileWest(tileCol), LatStep, LonStep, TileSize + 1, TileSize + 1);

        public BoundingBox BoundsFor(long tileRow, long tileCol)
        {
            var south = Math.Clamp(TileSouth(tileRow), -90, 90);
            var north = Math.Clamp((tileRow + 1) * TileSize * LatStep, -90, 90);
            return new BoundingBox(south, TileWest(tileCol), north, TileEast(tileCol));
        }
    }

    private sealed class CacheEntry<T>
        where T : class
    {
        private readonly object _buildLock = new();
        private T? _value;

        public LinkedListNode<LruItem>? Node { get; set; }

        public bool Evicted { get; set; }

        public T GetOrCreate(Func<T> build)
        {
            if (Volatile.Read(ref _value) is { } ready)
            {
                return ready;
            }

            lock (_buildLock)
            {
                if (_value is { } existing)
                {
                    return existing;
                }

                var created = build();
                Volatile.Write(ref _value, created);
                return created;
            }
        }
    }

    private readonly record struct LruItem(
        bool IsHazard,
        TileKey BaseKey,
        HazardTileKey HazardKey,
        object Entry,
        long Bytes);
}
