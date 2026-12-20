namespace EncDotNet.S100.Addins.Sdk.Ais;

/// <summary>What the host asked for when it subscribed, apart from the filter.</summary>
public sealed record AisSubscription
{
    /// <summary>Whether the host wants positions. The SDK drops them when it doesn't.</summary>
    public bool IncludePositions { get; init; }

    /// <summary>Whether the host wants static and voyage data. The SDK drops it when it doesn't.</summary>
    public bool IncludeStaticData { get; init; }
}
