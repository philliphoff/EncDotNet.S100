using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>The watch areas of one watch, with the queries every slice of it asks.</summary>
/// <remarks>
/// Areas may overlap: a position can be in several, and
/// <see cref="Locate"/> lists each. Ids are unique within the set.
/// </remarks>
public sealed class WatchAreaSet
{
    private readonly WatchArea[] _areas;

    /// <summary>A set of areas.</summary>
    /// <param name="areas">The areas, in the operator's order.</param>
    /// <exception cref="ArgumentException">Two areas share an id.</exception>
    public WatchAreaSet(IEnumerable<WatchArea> areas)
    {
        ArgumentNullException.ThrowIfNull(areas);
        _areas = areas.ToArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var area in _areas)
        {
            ArgumentNullException.ThrowIfNull(area, nameof(areas));
            if (!ids.Add(area.Id))
            {
                throw new ArgumentException($"Two areas share the id '{area.Id}'.", nameof(areas));
            }
        }
    }

    /// <summary>No areas: nothing is watched.</summary>
    public static WatchAreaSet Empty { get; } = new([]);

    /// <summary>The areas, in the operator's order.</summary>
    public IReadOnlyList<WatchArea> Areas => _areas;

    /// <summary>The area with an id, or <see langword="null"/>.</summary>
    /// <param name="areaId">The area id.</param>
    /// <returns>The area, or <see langword="null"/>.</returns>
    public WatchArea? Find(string areaId)
    {
        ArgumentNullException.ThrowIfNull(areaId);
        foreach (var area in _areas)
        {
            if (string.Equals(area.Id, areaId, StringComparison.Ordinal))
            {
                return area;
            }
        }

        return null;
    }

    /// <summary>Every area a position is in, with its sector there, in the set's order.</summary>
    /// <param name="position">The position.</param>
    /// <returns>The places; empty when the position is outside every area.</returns>
    public IReadOnlyList<WatchLocation> Locate(GeoPosition position)
    {
        List<WatchLocation>? result = null;
        foreach (var area in _areas)
        {
            if (area.Locate(position) is { } location)
            {
                (result ??= []).Add(location);
            }
        }

        return result ?? (IReadOnlyList<WatchLocation>)[];
    }

    /// <summary>Whether a position is in any area.</summary>
    /// <param name="position">The position.</param>
    /// <returns><see langword="true"/> when some area contains it.</returns>
    public bool Contains(GeoPosition position)
    {
        foreach (var area in _areas)
        {
            if (area.Contains(position))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a position is in the operator's part of any area.</summary>
    /// <param name="position">The position.</param>
    /// <param name="selection">The operator's sectors.</param>
    /// <returns><see langword="true"/> when some area contains it and that place is the operator's.</returns>
    public bool IsOperators(GeoPosition position, WatchSectorSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        foreach (var area in _areas)
        {
            if (area.Locate(position) is { } location && selection.IsOperators(location))
            {
                return true;
            }
        }

        return false;
    }
}
