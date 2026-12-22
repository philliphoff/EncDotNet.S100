namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>Tuning knobs for <see cref="AggregatedPositionProvider"/> failover, hysteresis, and heading supplementation.</summary>
public sealed record AggregatedPositionOptions
{
    /// <summary>Default options.</summary>
    public static AggregatedPositionOptions Default { get; } = new();

    /// <summary>
    /// Maximum age (measured on the host clock from <see cref="PositionFix.ReceivedAt"/>) before
    /// a provider's last fix is considered stale and triggers failover or lost-fix state.
    /// Defaults to 10 seconds.
    /// </summary>
    public TimeSpan StaleAfter { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Number of consecutive valid fixes required from a recovering higher-priority provider
    /// before failing back from a lower-priority provider. Defaults to 2.
    /// </summary>
    public int FailbackStabilityCount { get; init; } = 2;

    /// <summary>
    /// Cooldown duration after failing back to a higher-priority provider before disposing
    /// a woken <see cref="PositionStandbyMode.WakeOnFailover"/> provider's subscription.
    /// Prevents rapid process or hardware thrashing during brief dropouts. Defaults to 20 seconds.
    /// </summary>
    public TimeSpan WakeReleaseCooldown { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Maximum age of a standalone heading or rate-of-turn reading from another provider when
    /// supplementing a primary position fix that lacks heading. Defaults to 3 seconds.
    /// </summary>
    public TimeSpan HeadingSupplementMaxAge { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Interval at which the aggregator evaluates staleness, failover, and wake-release cooldowns.
    /// Defaults to 1 second.
    /// </summary>
    public TimeSpan SweepInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Whether to supplement missing heading/ROT on the active fix from another fresh provider.</summary>
    public bool SupplementHeading { get; init; } = true;
}
