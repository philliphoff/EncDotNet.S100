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

    /// <summary>Configured priority rank of the provider.</summary>
    public required int Priority { get; init; }

    /// <summary>Whether the provider currently holds an active subscription.</summary>
    public required bool IsSubscribed { get; init; }

    /// <summary>Total position and static messages received from this provider.</summary>
    public required long MessageCount { get; init; }

    /// <summary>UTC timestamp of the most recent message from this provider, if any.</summary>
    public DateTimeOffset? LastMessageAt { get; init; }

    /// <summary>Last error message encountered when subscribing or updating this provider, if any.</summary>
    public string? LastError { get; init; }
}
