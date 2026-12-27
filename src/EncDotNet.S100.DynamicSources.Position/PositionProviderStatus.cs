namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>Live runtime status snapshot of one provider registered with <see cref="AggregatedPositionProvider"/>.</summary>
public sealed record PositionProviderStatus
{
    /// <summary>Stable provider identifier.</summary>
    public required string ProviderId { get; init; }

    /// <summary>Human-readable display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// Whether its fixes are real and current: what the provider says it is, or
    /// <see cref="DynamicSourceKind.Simulated"/> when a live one's latest fix is
    /// <see cref="PositionFixQuality.Simulated"/>, as a GNSS simulator reports.
    /// </summary>
    public required DynamicSourceKind Kind { get; init; }

    /// <summary>Configured arbitration priority (higher wins).</summary>
    public int Priority { get; init; }

    /// <summary>Configured standby policy.</summary>
    public PositionStandbyMode StandbyMode { get; init; }

    /// <summary>Whether this provider is currently supplying the active own-ship fix.</summary>
    public bool IsActive { get; init; }

    /// <summary>Whether this provider currently has an open subscription.</summary>
    public bool IsSubscribed { get; init; }

    /// <summary>Latest reported connection and fix acquisition status.</summary>
    public required PositionConnectionStatus ConnectionStatus { get; init; }

    /// <summary>Most recent valid fix received from this provider, or <see langword="null"/>.</summary>
    public PositionFix? LastFix { get; init; }

    /// <summary>Host-clock UTC instant when the most recent fix or heading was received.</summary>
    public DateTimeOffset? LastReceivedAt { get; init; }

    /// <summary>Total valid position fixes received from this provider since it was added.</summary>
    public long FixCount { get; init; }
}
