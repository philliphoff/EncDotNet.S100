using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer;

/// <summary>
/// How own ship handles, the vessel's (own-ship UX design Q7): the speed of
/// each engine order and the rates of turn of the Gentle, Standard and Hard
/// presets. Set in Settings › Vessels beside the dimensions.
/// </summary>
/// <param name="DeadSlowKnots">The speed of DEAD SLOW, in knots.</param>
/// <param name="SlowKnots">The speed of SLOW, in knots.</param>
/// <param name="HalfKnots">The speed of HALF, in knots.</param>
/// <param name="FullKnots">The speed of FULL, in knots.</param>
/// <param name="GentleTurnDegPerMin">The Gentle rate of turn, in degrees per minute.</param>
/// <param name="StandardTurnDegPerMin">The Standard rate of turn, in degrees per minute.</param>
/// <param name="HardTurnDegPerMin">The Hard rate of turn, in degrees per minute.</param>
internal sealed record OwnShipHandling(
    double DeadSlowKnots,
    double SlowKnots,
    double HalfKnots,
    double FullKnots,
    double GentleTurnDegPerMin,
    double StandardTurnDegPerMin,
    double HardTurnDegPerMin)
{
    /// <summary>The fastest engine-order speed accepted, in knots.</summary>
    public const double MaxKnots = 60.0;

    /// <summary>The slowest rate of turn accepted, in degrees per minute (the helm's 0.1°/s).</summary>
    public const double MinTurnDegPerMin = SteerableOwnShipPositionProvider.MinTurnRateDegPerSec * 60.0;

    /// <summary>The fastest rate of turn accepted, in degrees per minute (the helm's 30°/s).</summary>
    public const double MaxTurnDegPerMin = SteerableOwnShipPositionProvider.MaxTurnRateDegPerSec * 60.0;

    /// <summary>The defaults: 3, 6, 9 and 12 kn; 60, 180 and 600 °/min.</summary>
    public static OwnShipHandling Default { get; } = new(3.0, 6.0, 9.0, 12.0, 60.0, 180.0, 600.0);

    /// <summary>The engine-order speeds, as the helm takes them.</summary>
    public EngineOrderSpeeds Speeds => new(DeadSlowKnots, SlowKnots, HalfKnots, FullKnots);

    /// <summary>The handling saved in <paramref name="settings"/>.</summary>
    /// <param name="settings">The saved vessel settings.</param>
    public static OwnShipHandling From(OwnShipSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new OwnShipHandling(
            settings.DeadSlowKnots,
            settings.SlowKnots,
            settings.HalfKnots,
            settings.FullKnots,
            settings.GentleTurnDegreesPerMinute,
            settings.StandardTurnDegreesPerMinute,
            settings.HardTurnDegreesPerMinute).Clamped();
    }

    /// <summary>Writes the handling into <paramref name="settings"/>.</summary>
    /// <param name="settings">The saved vessel settings.</param>
    public void WriteTo(OwnShipSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.DeadSlowKnots = DeadSlowKnots;
        settings.SlowKnots = SlowKnots;
        settings.HalfKnots = HalfKnots;
        settings.FullKnots = FullKnots;
        settings.GentleTurnDegreesPerMinute = GentleTurnDegPerMin;
        settings.StandardTurnDegreesPerMinute = StandardTurnDegPerMin;
        settings.HardTurnDegreesPerMinute = HardTurnDegPerMin;
    }

    /// <summary>
    /// The handling with each speed in (0, <see cref="MaxKnots"/>] and each
    /// rate of turn in [<see cref="MinTurnDegPerMin"/>,
    /// <see cref="MaxTurnDegPerMin"/>]; a value that isn't a number takes its
    /// default.
    /// </summary>
    public OwnShipHandling Clamped() => new(
        Knots(DeadSlowKnots, Default.DeadSlowKnots),
        Knots(SlowKnots, Default.SlowKnots),
        Knots(HalfKnots, Default.HalfKnots),
        Knots(FullKnots, Default.FullKnots),
        Turn(GentleTurnDegPerMin, Default.GentleTurnDegPerMin),
        Turn(StandardTurnDegPerMin, Default.StandardTurnDegPerMin),
        Turn(HardTurnDegPerMin, Default.HardTurnDegPerMin));

    private static double Knots(double value, double fallback) =>
        double.IsFinite(value) && value > 0.0 ? Math.Min(value, MaxKnots) : fallback;

    private static double Turn(double value, double fallback) =>
        double.IsFinite(value) && value > 0.0 ? Math.Clamp(value, MinTurnDegPerMin, MaxTurnDegPerMin) : fallback;
}
