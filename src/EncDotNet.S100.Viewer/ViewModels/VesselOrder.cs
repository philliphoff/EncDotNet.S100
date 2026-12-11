namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>Which vessels the Vessels panel lists.</summary>
internal enum VesselFilter
{
    /// <summary>Every vessel.</summary>
    All,

    /// <summary>Those that aren't at anchor, moored or stopped.</summary>
    UnderWay,

    /// <summary>Those with a close approach alert, whatever the user did about it.</summary>
    Close,
}

/// <summary>The order of the Vessels panel.</summary>
internal enum VesselSort
{
    /// <summary>Nearest first.</summary>
    Distance,

    /// <summary>Alerts by soonest, then approaching vessels by closest approach, then the rest by range.</summary>
    ClosestApproach,

    /// <summary>By name; vessels without one last.</summary>
    Name,
}

/// <summary>Orders vessels, and tells how far one order is from another.</summary>
internal static class VesselOrder
{
    /// <summary>The vessels in order.</summary>
    /// <param name="vessels">The vessels.</param>
    /// <param name="sort">The order.</param>
    public static IReadOnlyList<VesselListItem> Sort(IEnumerable<VesselListItem> vessels, VesselSort sort)
    {
        ArgumentNullException.ThrowIfNull(vessels);
        return sort switch
        {
            VesselSort.Distance => [.. vessels.OrderBy(Range).ThenBy(v => v.Id, StringComparer.Ordinal)],
            VesselSort.ClosestApproach =>
            [
                .. vessels
                    .OrderBy(v => v.HasAlert ? 0 : v.Approach is not null ? 1 : 2)
                    .ThenBy(ClosestKey)
                    .ThenBy(Range)
                    .ThenBy(v => v.Id, StringComparer.Ordinal),
            ],
            _ =>
            [
                .. vessels
                    .OrderBy(v => v.Vessel.Name is null)
                    .ThenBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(v => v.Id, StringComparer.Ordinal),
            ],
        };
    }

    /// <summary>
    /// How many rows have to move or leave for <paramref name="current"/> to
    /// become <paramref name="desired"/>: all but the longest run of rows that
    /// are already in the right order.
    /// </summary>
    /// <param name="current">The rows as they are. All of <paramref name="desired"/> is among them.</param>
    /// <param name="desired">The rows as they would be.</param>
    public static int CountMoves(IReadOnlyList<VesselListItem> current, IReadOnlyList<VesselListItem> desired)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(desired);
        var positions = new Dictionary<VesselListItem, int>(desired.Count);
        for (var i = 0; i < desired.Count; i++)
            positions[desired[i]] = i;

        // The longest increasing subsequence: tails[n] is the smallest
        // position that ends a run of n + 1 rows.
        var tails = new List<int>();
        foreach (var item in current)
        {
            if (!positions.TryGetValue(item, out var position))
                continue;
            var index = ~tails.BinarySearch(position);
            if (index == tails.Count)
                tails.Add(position);
            else
                tails[index] = position;
        }

        return current.Count - tails.Count;
    }

    // Alerts sort by time, which a lost vessel doesn't have; it goes first,
    // because nothing says it's clear.
    private static double ClosestKey(VesselListItem vessel)
    {
        if (vessel.HasAlert)
            return vessel.Approach?.TimeToClosest.TotalSeconds ?? double.NegativeInfinity;
        return vessel.Approach?.ClosestMetres ?? 0;
    }

    private static double Range(VesselListItem vessel) => vessel.Vessel.RangeMetres ?? double.PositiveInfinity;
}
