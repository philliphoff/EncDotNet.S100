using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>The kind of water a vessel runs in, for a <see cref="SquatEstimate"/>.</summary>
public enum SquatWaterway
{
    /// <summary>Open shallow water: wide enough that the hull doesn't block a significant part of the channel.</summary>
    OpenWater,

    /// <summary>
    /// A confined channel or canal, where the hull blocks a significant part
    /// of the cross section (Barrass: blockage factor of about 0.1 to 0.265).
    /// The estimate is twice the open-water one.
    /// </summary>
    Confined,
}

/// <summary>Where the squat a leg is judged with came from.</summary>
public enum SquatSource
{
    /// <summary>The leg's fixed allowance (<see cref="PassageLeg.Squat"/>): the default, and the fallback when there's no estimate.</summary>
    Fixed,

    /// <summary>Estimated from the leg's speed with its <see cref="PassageLeg.SquatEstimate"/>.</summary>
    Estimated,
}

/// <summary>
/// A speed-dependent estimate of a vessel's maximum squat (sinkage at the bow
/// or stern), using Barrass's simplified formula.
/// </summary>
/// <remarks>
/// <para>
/// Open shallow water: <c>squat (m) = Cb × V² / 100</c>; confined channel:
/// <c>squat (m) = Cb × V² / 50</c>, where <c>Cb</c> is the block coefficient
/// and <c>V</c> the speed through the water in knots (C. B. Barrass,
/// <i>Ship Squat and Interaction</i>, Witherby, 2009; also IMO/PIANC
/// guidance that cites it). It gives the maximum sinkage, at the bow when
/// <c>Cb</c> is above about 0.7 and at the stern below that; trim isn't
/// modelled.
/// </para>
/// <para>
/// It's an approximation for depth-to-draft ratios of about 1.1 to 1.4, the
/// range where squat matters; in deep water (ratio above about 1.5) it
/// overestimates. The passage checks apply it to the leg's entered speed,
/// which is over the ground unless the plan's speeds are through the water
/// (currents applied), so with a strong current the estimate is only
/// approximate.
/// </para>
/// </remarks>
public sealed record SquatEstimate
{
    /// <summary>Creates the estimate.</summary>
    /// <param name="blockCoefficient">The vessel's block coefficient Cb, greater than 0 and at most 1 (typically 0.5 to 0.85).</param>
    /// <param name="waterway">Open water or a confined channel.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="blockCoefficient"/> isn't in (0, 1].</exception>
    public SquatEstimate(double blockCoefficient, SquatWaterway waterway = SquatWaterway.OpenWater)
    {
        if (!double.IsFinite(blockCoefficient) || blockCoefficient <= 0 || blockCoefficient > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(blockCoefficient), blockCoefficient, "The block coefficient must be greater than 0 and at most 1.");
        }

        BlockCoefficient = blockCoefficient;
        Waterway = waterway;
    }

    /// <summary>The vessel's block coefficient Cb.</summary>
    public double BlockCoefficient { get; }

    /// <summary>Open water or a confined channel.</summary>
    public SquatWaterway Waterway { get; }

    /// <summary>The estimated maximum squat at a speed through the water.</summary>
    /// <param name="speed">The speed; a negative speed is taken as its magnitude.</param>
    /// <returns>The squat: <c>Cb × V² / 100</c> m in open water, twice that in a confined channel.</returns>
    public Depth At(Speed speed)
    {
        var knots = speed.TotalKnots;
        var metres = BlockCoefficient * knots * knots / 100.0;
        return Depth.FromMetres(Waterway == SquatWaterway.Confined ? 2 * metres : metres);
    }
}

/// <summary>The squat a leg is judged with, and where it came from.</summary>
/// <param name="Value">The squat.</param>
/// <param name="Source">Fixed allowance or speed-based estimate.</param>
/// <param name="Speed">With <see cref="SquatSource.Estimated"/>, the speed it was estimated at; otherwise <c>null</c>.</param>
/// <param name="Estimate">With <see cref="SquatSource.Estimated"/>, the estimate's inputs; otherwise <c>null</c>.</param>
public sealed record AppliedSquat(Depth Value, SquatSource Source, Speed? Speed = null, SquatEstimate? Estimate = null)
{
    /// <summary>
    /// The squat to use: estimated from <paramref name="speed"/> when there
    /// is an <paramref name="estimate"/> and a positive speed, otherwise the
    /// fixed <paramref name="allowance"/>.
    /// </summary>
    /// <param name="allowance">The fixed allowance.</param>
    /// <param name="estimate">The speed-based estimate, or <c>null</c> for the fixed allowance.</param>
    /// <param name="speed">The speed, or <c>null</c> when unknown.</param>
    /// <returns>The squat.</returns>
    public static AppliedSquat Resolve(Depth allowance, SquatEstimate? estimate, Speed? speed) =>
        estimate is not null && speed is { } s && s.TotalKnots > 0
            ? new AppliedSquat(estimate.At(s), SquatSource.Estimated, s, estimate)
            : new AppliedSquat(allowance, SquatSource.Fixed);
}
