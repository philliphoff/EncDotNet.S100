namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>
/// Controls when <see cref="AggregatedPositionProvider"/> subscribes to a
/// registered <see cref="IPositionSource"/>.
/// </summary>
public enum PositionStandbyMode
{
    /// <summary>
    /// Stays subscribed whenever the aggregator is started, even when a higher-priority
    /// source is active. Best for passive network streams (NMEA 0183, <c>gpsd</c>, remote gRPC)
    /// so failover is instantaneous and live accuracy/status are always visible.
    /// </summary>
    HotStandby = 0,

    /// <summary>
    /// Remains dormant while a higher-priority source is healthy, and wakes only when
    /// it is the highest-priority source or all higher-priority sources have failed, lost fix,
    /// or gone stale. Best for battery- or process-heavy sources (local out-of-proc add-ins,
    /// OS Device Location).
    /// </summary>
    WakeOnFailover = 1,
}
