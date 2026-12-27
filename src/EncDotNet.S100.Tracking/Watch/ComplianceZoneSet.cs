using System.Collections.Frozen;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// An immutable, thread-safe collection of <see cref="ComplianceZone"/>
/// instances with unique identifiers and grid-indexed spatial/temporal lookups.
/// </summary>
/// <remarks>
/// Zones are indexed into a 0.1° WGS-84 cell grid at construction time, with
/// large zones that span more than 64 cells placed into an overflow bucket so
/// point (<see cref="At(GeoPosition)"/>) and box (<see cref="Near"/>) queries
/// avoid linear scans over hundreds of polygons while preserving original set
/// order and antimeridian safety.
/// </remarks>
public sealed class ComplianceZoneSet
{
    private const double CellsPerDegree = 10.0;
    private const double BoundaryEpsilon = 1e-9;
    private const int MinLatCell = -900;
    private const int MaxLatCell = 899;
    private const int MinLonCell = -1800;
    private const int MaxLonCell = 1799;
    private const int MaxCellsPerZone = 64;
    private const int MaxGridQueryCells = 256;
    private const int LinearScanThreshold = 16;

    private readonly ComplianceZone[] _zones;
    private readonly FrozenDictionary<string, ComplianceZone> _byId;
    private readonly FrozenDictionary<long, int[]> _cells;
    private readonly int[] _overflow;

    /// <summary>Creates a set from the given compliance zones.</summary>
    /// <param name="zones">The zones, in caller order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="zones"/> or any element is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Two zones share the same <see cref="ComplianceZone.Id"/>.</exception>
    public ComplianceZoneSet(IEnumerable<ComplianceZone> zones)
    {
        ArgumentNullException.ThrowIfNull(zones);
        _zones = zones.ToArray();

        var byId = new Dictionary<string, ComplianceZone>(_zones.Length, StringComparer.Ordinal);
        var cellLists = new Dictionary<long, List<int>>();
        var overflow = new List<int>();

        for (var i = 0; i < _zones.Length; i++)
        {
            var zone = _zones[i];
            ArgumentNullException.ThrowIfNull(zone, nameof(zones));
            if (!byId.TryAdd(zone.Id, zone))
            {
                throw new ArgumentException($"Two compliance zones share the id '{zone.Id}'.", nameof(zones));
            }

            IndexZone(zone.Bounds, i, cellLists, overflow);
        }

        _byId = byId.ToFrozenDictionary(StringComparer.Ordinal);
        _cells = cellLists.ToFrozenDictionary(
            static kvp => kvp.Key,
            static kvp => kvp.Value.ToArray());
        _overflow = overflow.ToArray();
    }

    /// <summary>An empty compliance zone set.</summary>
    public static ComplianceZoneSet Empty { get; } = new([]);

    /// <summary>All zones in the set, in order.</summary>
    public IReadOnlyList<ComplianceZone> Zones => _zones;

    /// <summary>Number of zones in the set.</summary>
    public int Count => _zones.Length;

    /// <summary>Finds a zone by its <see cref="ComplianceZone.Id"/>, or returns <see langword="null"/>.</summary>
    /// <param name="zoneId">The zone identifier.</param>
    /// <returns>The matching zone, or <see langword="null"/>.</returns>
    public ComplianceZone? Find(string zoneId)
    {
        ArgumentNullException.ThrowIfNull(zoneId);
        return _byId.TryGetValue(zoneId, out var zone) ? zone : null;
    }

    /// <summary>Returns every zone whose bounding box overlaps <paramref name="extent"/>.</summary>
    /// <param name="extent">The WGS-84 query box.</param>
    /// <returns>The overlapping zones, in set order.</returns>
    public IReadOnlyList<ComplianceZone> Near(BoundingBox extent)
    {
        ArgumentNullException.ThrowIfNull(extent);
        if (_zones.Length == 0)
        {
            return [];
        }

        if (_zones.Length <= LinearScanThreshold || CountCoveredCells(extent) > MaxGridQueryCells)
        {
            return NearLinear(extent);
        }

        var candidates = new SortedSet<int>();
        foreach (var index in _overflow)
        {
            candidates.Add(index);
        }

        var minLat = LatCell(extent.SouthLatitude - BoundaryEpsilon);
        var maxLat = LatCell(extent.NorthLatitude + BoundaryEpsilon);
        foreach (var (west, east) in LongitudeIntervals(extent))
        {
            var minLon = LonCell(west - BoundaryEpsilon);
            var maxLon = LonCell(east + BoundaryEpsilon);
            for (var lat = minLat; lat <= maxLat; lat++)
            {
                for (var lon = minLon; lon <= maxLon; lon++)
                {
                    if (_cells.TryGetValue(PackCell(lat, lon), out var bucket))
                    {
                        foreach (var index in bucket)
                        {
                            candidates.Add(index);
                        }
                    }
                }
            }
        }

        List<ComplianceZone>? result = null;
        foreach (var index in candidates)
        {
            var zone = _zones[index];
            if (Overlaps(zone.Bounds, extent))
            {
                (result ??= []).Add(zone);
            }
        }

        return result ?? (IReadOnlyList<ComplianceZone>)[];
    }

    /// <summary>Returns every zone that geometrically contains <paramref name="position"/>.</summary>
    /// <param name="position">The WGS-84 position to test.</param>
    /// <returns>The containing zones, in set order.</returns>
    public IReadOnlyList<ComplianceZone> At(GeoPosition position) =>
        QueryAt(position, time: null);

    /// <summary>Returns every zone that contains <paramref name="position"/> and is in force at <paramref name="time"/>.</summary>
    /// <param name="position">The WGS-84 position to test.</param>
    /// <param name="time">The instant at which temporal validity is evaluated.</param>
    /// <returns>The containing, in-force zones, in set order.</returns>
    public IReadOnlyList<ComplianceZone> At(GeoPosition position, DateTimeOffset time) =>
        QueryAt(position, time);

    private IReadOnlyList<ComplianceZone> QueryAt(GeoPosition position, DateTimeOffset? time)
    {
        if (_zones.Length == 0)
        {
            return [];
        }

        var normalizedLon = NormalizeLongitude(position.Longitude);
        var key = PackCell(LatCell(position.Latitude), LonCell(normalizedLon));
        var hasBucket = _cells.TryGetValue(key, out var bucket) && bucket.Length > 0;
        var hasOverflow = _overflow.Length > 0;
        if (!hasBucket && !hasOverflow)
        {
            return [];
        }

        List<ComplianceZone>? result = null;

        if (bucket is { Length: > 0 } cellBucket && !hasOverflow)
        {
            for (var i = 0; i < cellBucket.Length; i++)
            {
                TestAndAdd(_zones[cellBucket[i]], position, time, ref result);
            }
        }
        else if (bucket is not { Length: > 0 } activeBucket)
        {
            for (var i = 0; i < _overflow.Length; i++)
            {
                TestAndAdd(_zones[_overflow[i]], position, time, ref result);
            }
        }
        else
        {
            // Both activeBucket and _overflow contain disjoint, strictly ascending zone indices;
            // two-pointer merge preserves original set order without extra allocations.
            var b = 0;
            var o = 0;
            while (b < activeBucket.Length && o < _overflow.Length)
            {
                var idx = activeBucket[b] < _overflow[o] ? activeBucket[b++] : _overflow[o++];
                TestAndAdd(_zones[idx], position, time, ref result);
            }

            while (b < activeBucket.Length)
            {
                TestAndAdd(_zones[activeBucket[b++]], position, time, ref result);
            }

            while (o < _overflow.Length)
            {
                TestAndAdd(_zones[_overflow[o++]], position, time, ref result);
            }
        }

        return result ?? (IReadOnlyList<ComplianceZone>)[];
    }

    private static void TestAndAdd(
        ComplianceZone zone,
        GeoPosition position,
        DateTimeOffset? time,
        ref List<ComplianceZone>? result)
    {
        if (zone.Contains(position) && (time is not { } t || zone.IsInForceAt(t)))
        {
            (result ??= []).Add(zone);
        }
    }

    private IReadOnlyList<ComplianceZone> NearLinear(BoundingBox extent)
    {
        List<ComplianceZone>? result = null;
        foreach (var zone in _zones)
        {
            if (Overlaps(zone.Bounds, extent))
            {
                (result ??= []).Add(zone);
            }
        }

        return result ?? (IReadOnlyList<ComplianceZone>)[];
    }

    private static void IndexZone(
        BoundingBox bounds,
        int zoneIndex,
        Dictionary<long, List<int>> cellLists,
        List<int> overflow)
    {
        if (CountCoveredCells(bounds) > MaxCellsPerZone)
        {
            overflow.Add(zoneIndex);
            return;
        }

        var minLat = LatCell(bounds.SouthLatitude - BoundaryEpsilon);
        var maxLat = LatCell(bounds.NorthLatitude + BoundaryEpsilon);
        foreach (var (west, east) in LongitudeIntervals(bounds))
        {
            var minLon = LonCell(west - BoundaryEpsilon);
            var maxLon = LonCell(east + BoundaryEpsilon);
            for (var lat = minLat; lat <= maxLat; lat++)
            {
                for (var lon = minLon; lon <= maxLon; lon++)
                {
                    var key = PackCell(lat, lon);
                    if (!cellLists.TryGetValue(key, out var list))
                    {
                        cellLists[key] = list = [];
                    }

                    if (list.Count == 0 || list[^1] != zoneIndex)
                    {
                        list.Add(zoneIndex);
                    }
                }
            }
        }
    }

    private static long CountCoveredCells(BoundingBox bounds)
    {
        var latCount = (long)LatCell(bounds.NorthLatitude + BoundaryEpsilon)
            - LatCell(bounds.SouthLatitude - BoundaryEpsilon)
            + 1;
        long lonCount = 0;
        foreach (var (west, east) in LongitudeIntervals(bounds))
        {
            lonCount += (long)LonCell(east + BoundaryEpsilon)
                - LonCell(west - BoundaryEpsilon)
                + 1;
        }

        return latCount * lonCount;
    }

    private static double NormalizeLongitude(double longitude) =>
        longitude - 360.0 * Math.Floor((longitude + 180.0) / 360.0);

    private static int LatCell(double latitude) =>
        Math.Clamp((int)Math.Floor(latitude * CellsPerDegree), MinLatCell, MaxLatCell);

    private static int LonCell(double longitude) =>
        Math.Clamp((int)Math.Floor(longitude * CellsPerDegree), MinLonCell, MaxLonCell);

    private static long PackCell(int latCell, int lonCell) =>
        ((long)latCell << 32) | (uint)lonCell;

    // Antimeridian-safe bounding box overlap.
    private static bool Overlaps(BoundingBox a, BoundingBox b)
    {
        if (a.SouthLatitude > b.NorthLatitude || a.NorthLatitude < b.SouthLatitude)
        {
            return false;
        }

        foreach (var x in LongitudeIntervals(a))
        {
            foreach (var y in LongitudeIntervals(b))
            {
                if (x.West <= y.East && x.East >= y.West)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static IEnumerable<(double West, double East)> LongitudeIntervals(BoundingBox box)
    {
        if (box.WestLongitude <= box.EastLongitude)
        {
            yield return (box.WestLongitude, box.EastLongitude);
        }
        else
        {
            yield return (box.WestLongitude, 180);
            yield return (-180, box.EastLongitude);
        }
    }
}
