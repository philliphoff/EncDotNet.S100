using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// An immutable collection of <see cref="ComplianceZone"/> instances with
/// unique identifiers and spatial/temporal lookup helpers.
/// </summary>
public sealed class ComplianceZoneSet
{
    private readonly ComplianceZone[] _zones;

    /// <summary>Creates a set from the given compliance zones.</summary>
    /// <param name="zones">The zones, in caller order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="zones"/> or any element is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Two zones share the same <see cref="ComplianceZone.Id"/>.</exception>
    public ComplianceZoneSet(IEnumerable<ComplianceZone> zones)
    {
        ArgumentNullException.ThrowIfNull(zones);
        _zones = zones.ToArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var zone in _zones)
        {
            ArgumentNullException.ThrowIfNull(zone, nameof(zones));
            if (!ids.Add(zone.Id))
            {
                throw new ArgumentException($"Two compliance zones share the id '{zone.Id}'.", nameof(zones));
            }
        }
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
        foreach (var zone in _zones)
        {
            if (string.Equals(zone.Id, zoneId, StringComparison.Ordinal))
            {
                return zone;
            }
        }

        return null;
    }

    /// <summary>Returns every zone whose bounding box overlaps <paramref name="extent"/>.</summary>
    /// <param name="extent">The WGS-84 query box.</param>
    /// <returns>The overlapping zones, in set order.</returns>
    public IReadOnlyList<ComplianceZone> Near(BoundingBox extent)
    {
        ArgumentNullException.ThrowIfNull(extent);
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

    /// <summary>Returns every zone that geometrically contains <paramref name="position"/>.</summary>
    /// <param name="position">The WGS-84 position to test.</param>
    /// <returns>The containing zones, in set order.</returns>
    public IReadOnlyList<ComplianceZone> At(GeoPosition position)
    {
        List<ComplianceZone>? result = null;
        foreach (var zone in _zones)
        {
            if (zone.Contains(position))
            {
                (result ??= []).Add(zone);
            }
        }

        return result ?? (IReadOnlyList<ComplianceZone>)[];
    }

    /// <summary>Returns every zone that contains <paramref name="position"/> and is in force at <paramref name="time"/>.</summary>
    /// <param name="position">The WGS-84 position to test.</param>
    /// <param name="time">The instant at which temporal validity is evaluated.</param>
    /// <returns>The containing, in-force zones, in set order.</returns>
    public IReadOnlyList<ComplianceZone> At(GeoPosition position, DateTimeOffset time)
    {
        List<ComplianceZone>? result = null;
        foreach (var zone in _zones)
        {
            if (zone.Contains(position) && zone.IsInForceAt(time))
            {
                (result ??= []).Add(zone);
            }
        }

        return result ?? (IReadOnlyList<ComplianceZone>)[];
    }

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
