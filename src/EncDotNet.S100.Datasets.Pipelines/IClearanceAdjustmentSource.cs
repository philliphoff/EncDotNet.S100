using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// A chart cell that applies a water level to the vertical clearances it
/// draws (<c>docs/design/clearance-water-level-adjustment.md</c> §2.5), and
/// can say how many it adjusted in a view, for the depth basis flyout (§2.7).
/// </summary>
public interface IClearanceAdjustmentSource
{
    /// <summary>
    /// The vertical clearances of the features in a view, in the last display
    /// list the cell drew with a water level adjustment: how many were
    /// adjusted, and why the rest weren't. <see cref="ClearanceAdjustmentCounts.None"/>
    /// when it last drew without one.
    /// </summary>
    /// <param name="view">The view, in WGS-84.</param>
    /// <returns>The counts.</returns>
    ClearanceAdjustmentCounts ClearancesIn(BoundingBox view);
}

/// <summary>How many vertical clearances in a view a water level adjusted, and why the rest weren't.</summary>
/// <param name="Adjusted">The clearances drawn at the water level.</param>
/// <param name="NotAdjusted">The clearances drawn charted, by the reason (never <see cref="ClearanceAdjustmentStatus.Adjusted"/>).</param>
public sealed record ClearanceAdjustmentCounts(int Adjusted, IReadOnlyDictionary<ClearanceAdjustmentStatus, int> NotAdjusted)
{
    /// <summary>No clearances.</summary>
    public static ClearanceAdjustmentCounts None { get; } = new(0, new Dictionary<ClearanceAdjustmentStatus, int>());

    /// <summary>Every clearance counted.</summary>
    public int Total => Adjusted + NotAdjusted.Values.Sum();

    /// <summary>The counts of two sets of clearances together.</summary>
    /// <param name="other">The other counts.</param>
    /// <returns>The sum.</returns>
    public ClearanceAdjustmentCounts Plus(ClearanceAdjustmentCounts other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var notAdjusted = new Dictionary<ClearanceAdjustmentStatus, int>(NotAdjusted);
        foreach (var (status, count) in other.NotAdjusted)
        {
            notAdjusted[status] = notAdjusted.GetValueOrDefault(status) + count;
        }

        return new ClearanceAdjustmentCounts(Adjusted + other.Adjusted, notAdjusted);
    }
}
