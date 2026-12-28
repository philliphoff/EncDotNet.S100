namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>Display and capability metadata exposed by an <see cref="IPositionSource"/>.</summary>
public sealed record PositionSourceMetadata
{
    /// <summary>Human-readable display name (e.g. "NMEA 0183 (tcp://boat:10110)", "gpsd").</summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// Whether its fixes are real and current. A fix can also say that it's
    /// simulated; see <see cref="PositionProviderStatus.Kind"/>.
    /// </summary>
    public required DynamicSourceKind Kind { get; init; }

    /// <summary>Optional longer description.</summary>
    public string? Description { get; init; }

    /// <summary>Whether this source can provide geographic position fixes.</summary>
    public bool ProvidesPosition { get; init; } = true;

    /// <summary>Whether this source can provide independent vessel heading / ROT readings.</summary>
    public bool ProvidesHeading { get; init; }

    /// <summary>Whether this source supports a native one-shot query without a persistent stream.</summary>
    public bool SupportsOneShotQuery { get; init; }
}
