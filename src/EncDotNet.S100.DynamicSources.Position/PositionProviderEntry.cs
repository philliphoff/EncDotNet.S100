namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>
/// Registration descriptor binding an <see cref="IPositionSource"/> into
/// <see cref="AggregatedPositionProvider"/> with an explicit priority and standby policy.
/// </summary>
public sealed record PositionProviderEntry
{
    /// <summary>Stable identifier of this provider within the aggregator.</summary>
    public required string ProviderId { get; init; }

    /// <summary>The underlying position source.</summary>
    public required IPositionSource Source { get; init; }

    /// <summary>
    /// Arbitration rank; a higher value wins when multiple providers have fresh valid fixes.
    /// </summary>
    public int Priority { get; init; }

    /// <summary>Whether this provider stays subscribed in standby or wakes only on failover.</summary>
    public PositionStandbyMode StandbyMode { get; init; } = PositionStandbyMode.HotStandby;
}
