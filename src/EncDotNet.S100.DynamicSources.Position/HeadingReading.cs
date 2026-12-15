using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>
/// A standalone vessel heading / rate-of-turn reading emitted by a gyro,
/// compass, or NMEA instrument bus independently of position fixes.
/// </summary>
public sealed record HeadingReading
{
    /// <summary>UTC instant the reading was observed.</summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>Host-clock UTC instant when the reading was received.</summary>
    public DateTimeOffset? ReceivedAt { get; init; }

    /// <summary>True vessel heading (degrees true, 0–360), or <see langword="null"/> if only rate of turn was reported.</summary>
    public Angle? Heading { get; init; }

    /// <summary>Rate of turn in degrees per minute (positive starboard, negative port), or <see langword="null"/>.</summary>
    public double? RateOfTurnDegPerMin { get; init; }

    /// <summary>Magnetic variation (east positive), or <see langword="null"/>.</summary>
    public Angle? MagneticVariation { get; init; }

    /// <summary>Identifier of the provider that produced this reading.</summary>
    public string? ProviderId { get; init; }
}
