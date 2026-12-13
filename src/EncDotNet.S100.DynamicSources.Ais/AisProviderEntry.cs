namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>
/// A named, prioritized AIS provider registered with an
/// <see cref="AggregatedAisFeatureSource"/>.
/// </summary>
public sealed record AisProviderEntry
{
    /// <summary>Stable identifier for this provider instance (for example <c>"vhf-local"</c> or <c>"aisstream"</c>).</summary>
    public required string ProviderId { get; init; }

    /// <summary>Underlying message source supplying decoded AIS messages.</summary>
    public required IAisMessageSource MessageSource { get; init; }

    /// <summary>
    /// Relative trust/priority rank (higher value wins during multi-source
    /// deduplication). Defaults to 0.
    /// </summary>
    public int Priority { get; init; }

    /// <summary>What the provider does with the area in view. Defaults to <see cref="AisAreaUse.Filter"/>.</summary>
    public AisAreaUse AreaUse { get; init; }
}
