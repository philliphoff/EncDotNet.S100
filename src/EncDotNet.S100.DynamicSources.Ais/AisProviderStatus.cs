namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>
/// Runtime health and message-activity snapshot for one provider feeding an
/// <see cref="AggregatedAisFeatureSource"/>.
/// </summary>
public sealed record AisProviderStatus
{
    /// <summary>Provider instance identifier.</summary>
    public required string ProviderId { get; init; }

    /// <summary>Human-readable display name reported by the provider.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Whether the traffic it reports is real and current, as the provider says.</summary>
    public required DynamicSourceKind Kind { get; init; }

    /// <summary>Configured priority rank of the provider.</summary>
    public required int Priority { get; init; }

    /// <summary>Whether the provider currently holds an active subscription.</summary>
    public required bool IsSubscribed { get; init; }

    /// <summary>Total position and static messages received from this provider.</summary>
    public required long MessageCount { get; init; }

    /// <summary>
    /// Messages that arrived in the last 60 seconds. It falls as time passes,
    /// so read the statuses again to show it.
    /// </summary>
    public required int MessagesInLastMinute { get; init; }

    /// <summary>When the last message arrived here, whatever time it carries, if any did.</summary>
    public DateTimeOffset? LastReceivedAt { get; init; }

    /// <summary>What the provider's connection is doing, and its last failure.</summary>
    public required AisConnectionStatus Connection { get; init; }
}
