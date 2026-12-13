using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// An engine-telegraph order for the simulated own ship (own-ship UX design
/// P5a): the detents of the lever, slowest first. There are no astern orders.
/// <see cref="Stop"/> is the held state: Resume returns to the order left.
/// </summary>
internal enum EngineOrder
{
    /// <summary>Stopped: own ship is held.</summary>
    Stop,

    /// <summary>Dead slow ahead.</summary>
    DeadSlow,

    /// <summary>Slow ahead.</summary>
    Slow,

    /// <summary>Half ahead.</summary>
    Half,

    /// <summary>Full ahead.</summary>
    Full,
}

/// <summary>
/// The speed each <see cref="EngineOrder"/> gives, which belongs to the vessel
/// (own-ship UX design Q7) and is set in Settings › Vessels. Speeds are knots;
/// <see cref="EngineOrder.Stop"/> is always 0.
/// </summary>
/// <param name="DeadSlowKnots">The speed of <see cref="EngineOrder.DeadSlow"/>, in knots.</param>
/// <param name="SlowKnots">The speed of <see cref="EngineOrder.Slow"/>, in knots.</param>
/// <param name="HalfKnots">The speed of <see cref="EngineOrder.Half"/>, in knots.</param>
/// <param name="FullKnots">The speed of <see cref="EngineOrder.Full"/>, in knots.</param>
internal sealed record EngineOrderSpeeds(double DeadSlowKnots, double SlowKnots, double HalfKnots, double FullKnots)
{
    /// <summary>The defaults, 3, 6, 9 and 12 kn (own-ship UX design Q7).</summary>
    public static EngineOrderSpeeds Default { get; } = new(3.0, 6.0, 9.0, 12.0);

    /// <summary>The speed of <paramref name="order"/>, in knots.</summary>
    /// <param name="order">The order.</param>
    public double KnotsFor(EngineOrder order) => order switch
    {
        EngineOrder.DeadSlow => DeadSlowKnots,
        EngineOrder.Slow => SlowKnots,
        EngineOrder.Half => HalfKnots,
        EngineOrder.Full => FullKnots,
        _ => 0.0,
    };

    /// <summary>
    /// The order nearest a speed and the trim from it, so the order's speed
    /// plus the trim is <paramref name="knots"/>. Zero or less is
    /// <see cref="EngineOrder.Stop"/>; any other speed is the nearest ahead
    /// order (the slower on a tie).
    /// </summary>
    /// <param name="knots">The speed, in knots.</param>
    public (EngineOrder Order, double TrimKnots) Nearest(double knots)
    {
        if (!double.IsFinite(knots) || knots <= 0.0)
            return (EngineOrder.Stop, 0.0);
        var best = EngineOrder.DeadSlow;
        for (var order = EngineOrder.Slow; order <= EngineOrder.Full; order++)
        {
            if (Math.Abs(KnotsFor(order) - knots) < Math.Abs(KnotsFor(best) - knots))
                best = order;
        }
        return (best, knots - KnotsFor(best));
    }

    /// <summary>The speed of an order and a trim, in metres per second, never negative.</summary>
    /// <param name="order">The order.</param>
    /// <param name="trimKnots">The trim, in knots.</param>
    public double MetresPerSecond(EngineOrder order, double trimKnots) =>
        order == EngineOrder.Stop
            ? 0.0
            : Speed.FromKnots(Math.Max(0.0, KnotsFor(order) + trimKnots)).TotalMetresPerSecond;
}
