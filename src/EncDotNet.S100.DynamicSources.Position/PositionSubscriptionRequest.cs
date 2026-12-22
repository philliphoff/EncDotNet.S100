namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>Parameters for subscribing to or querying an <see cref="IPositionSource"/>.</summary>
public sealed record PositionSubscriptionRequest
{
    /// <summary>Default request asking for high accuracy with no explicit throttling.</summary>
    public static PositionSubscriptionRequest Default { get; } = new();

    /// <summary>Desired accuracy / power trade-off.</summary>
    public PositionAccuracyPreference DesiredAccuracy { get; init; } = PositionAccuracyPreference.High;

    /// <summary>Optional minimum interval between emitted fixes.</summary>
    public TimeSpan? MinUpdateInterval { get; init; }

    /// <summary>Optional minimum movement distance in metres between emitted fixes.</summary>
    public double? MinDistanceMetres { get; init; }
}
