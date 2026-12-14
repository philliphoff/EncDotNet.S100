using System.Collections.ObjectModel;
using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// The sectors an operator covers ("My sectors"), and the rule that decides
/// whether a place in the watch is theirs.
/// </summary>
/// <remarks>
/// <para>
/// The rule, per area (design note <c>vts-watch-ux.md</c>, Decisions,
/// "Sectors"): when none of an area's sectors is ticked, the whole area is
/// the operator's, and so is an area with no sectors. When at least one is
/// ticked, only the ticked sectors are; the rest of that area, in other
/// sectors or in none, belongs to a colleague. Items outside the operator's
/// part are still shown, quietly, and aren't counted.
/// </para>
/// <para>
/// Ticks are kept by <see cref="WatchSectorKey"/>, so they survive an edit
/// that replaces the area. A tick on a sector the area no longer has is
/// ignored.
/// </para>
/// </remarks>
public sealed class WatchSectorSelection
{
    private readonly HashSet<WatchSectorKey> _ticked;

    /// <summary>A selection of the ticked sectors.</summary>
    /// <param name="ticked">The ticked sectors.</param>
    public WatchSectorSelection(IEnumerable<WatchSectorKey> ticked)
    {
        ArgumentNullException.ThrowIfNull(ticked);
        _ticked = [.. ticked];
        Ticked = new ReadOnlySet<WatchSectorKey>(_ticked);
    }

    /// <summary>Nothing ticked: every watch area is wholly the operator's.</summary>
    public static WatchSectorSelection None { get; } = new([]);

    /// <summary>The ticked sectors.</summary>
    public IReadOnlySet<WatchSectorKey> Ticked { get; }

    /// <summary>A selection with a sector ticked or unticked.</summary>
    /// <param name="key">The sector.</param>
    /// <param name="ticked">Whether to tick it.</param>
    /// <returns>The new selection.</returns>
    public WatchSectorSelection With(WatchSectorKey key, bool ticked)
    {
        var next = new HashSet<WatchSectorKey>(_ticked);
        if (ticked)
        {
            next.Add(key);
        }
        else
        {
            next.Remove(key);
        }

        return new WatchSectorSelection(next);
    }

    /// <summary>Whether a sector is ticked.</summary>
    /// <param name="area">The area.</param>
    /// <param name="sector">One of its sectors.</param>
    /// <returns><see langword="true"/> when ticked.</returns>
    public bool IsTicked(WatchArea area, WatchSector sector)
    {
        ArgumentNullException.ThrowIfNull(area);
        ArgumentNullException.ThrowIfNull(sector);
        return _ticked.Contains(new WatchSectorKey(area.Id, sector.Id));
    }

    /// <summary>Whether any sector the area has is ticked; when none is, the whole area is the operator's.</summary>
    /// <param name="area">The area.</param>
    /// <returns><see langword="true"/> when the operator covers only part of the area.</returns>
    public bool HasTicksIn(WatchArea area)
    {
        ArgumentNullException.ThrowIfNull(area);
        foreach (var sector in area.Sectors)
        {
            if (_ticked.Contains(new WatchSectorKey(area.Id, sector.Id)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a place in the watch is the operator's.</summary>
    /// <param name="location">The area, and the sector or none, from <see cref="WatchArea.Locate"/>.</param>
    /// <returns><see langword="true"/> when no sector of the area is ticked, or the location's sector is.</returns>
    public bool IsOperators(WatchLocation location)
    {
        ArgumentNullException.ThrowIfNull(location.Area);
        if (!HasTicksIn(location.Area))
        {
            return true;
        }

        return location.Sector is { } sector && IsTicked(location.Area, sector);
    }

    /// <summary>Whether a position is in the operator's part of an area.</summary>
    /// <param name="area">The area.</param>
    /// <param name="position">The position.</param>
    /// <returns><see langword="true"/> when the area contains the position and that place is the operator's.</returns>
    public bool IsOperators(WatchArea area, GeoPosition position)
    {
        ArgumentNullException.ThrowIfNull(area);
        return area.Locate(position) is { } location && IsOperators(location);
    }
}
