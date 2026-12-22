using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>The charted areas an <see cref="AnchorWatch"/> checks anchored vessels against.</summary>
/// <remarks>
/// A host takes them from its charts: from S-101 (and S-57 through it),
/// <c>AnchorageArea</c>, <c>Fairway</c>, the traffic separation scheme parts,
/// <c>Berth</c> and <c>MooringArea</c>. S-127 has none of them.
/// </remarks>
public sealed class AnchorGrounds
{
    /// <summary>No charted areas: nothing is outside an anchorage, in a fairway or at a berth.</summary>
    public static AnchorGrounds Empty { get; } = new();

    /// <summary>The anchorages.</summary>
    public IReadOnlyList<AnchorGround> Anchorages { get; init; } = [];

    /// <summary>The fairways and the parts of traffic separation schemes.</summary>
    public IReadOnlyList<AnchorGround> Fairways { get; init; } = [];

    /// <summary>The berths and mooring areas.</summary>
    public IReadOnlyList<AnchorBerth> Berths { get; init; } = [];

    /// <summary>
    /// Whether an anchorage reaches into a watch area. Where none does, the
    /// charts don't say where to anchor, so no vessel counts as outside one.
    /// </summary>
    /// <param name="area">The watch area.</param>
    /// <returns><see langword="true"/> when one does.</returns>
    public bool HasAnchorageIn(WatchArea area)
    {
        ArgumentNullException.ThrowIfNull(area);
        return Anchorages.Any(a => a.Reaches(area));
    }

    /// <summary>The anchorage at a position: one with a name, if there is any.</summary>
    /// <param name="position">The position.</param>
    /// <returns>The anchorage, or <see langword="null"/>.</returns>
    public AnchorGround? AnchorageAt(GeoPosition position) => At(Anchorages, position);

    /// <summary>The fairway or traffic separation scheme part at a position: one with a name, if there is any.</summary>
    /// <param name="position">The position.</param>
    /// <returns>The fairway, or <see langword="null"/>.</returns>
    public AnchorGround? FairwayAt(GeoPosition position) => At(Fairways, position);

    /// <summary>Whether a position is at a berth.</summary>
    /// <param name="position">The position.</param>
    /// <param name="margin">How far from a berth still counts.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public bool IsAtBerth(GeoPosition position, Length margin) => Berths.Any(b => b.IsNear(position, margin));

    private static AnchorGround? At(IReadOnlyList<AnchorGround> grounds, GeoPosition position)
    {
        AnchorGround? unnamed = null;
        foreach (var ground in grounds)
        {
            if (!ground.Contains(position))
            {
                continue;
            }

            if (ground.Name is not null)
            {
                return ground;
            }

            unnamed ??= ground;
        }

        return unnamed;
    }
}
