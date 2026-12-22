using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>
/// One own-ship position fix emitted by an <see cref="IPositionSource"/> or
/// arbitrated by <see cref="AggregatedPositionProvider"/>.
/// </summary>
public sealed record PositionFix
{
    /// <summary>WGS-84 latitude in decimal degrees (−90 to +90).</summary>
    public required double Latitude { get; init; }

    /// <summary>WGS-84 longitude in decimal degrees (−180 to +180).</summary>
    public required double Longitude { get; init; }

    /// <summary>UTC instant the fix was observed by the sensor or GNSS receiver.</summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>
    /// Host-clock UTC instant when the fix was received. Used for staleness and
    /// failover timing so replayed logs are not treated as immediately stale.
    /// </summary>
    public DateTimeOffset? ReceivedAt { get; init; }

    /// <summary>Course over ground (degrees true, 0–360), or <see langword="null"/> when unavailable.</summary>
    public Angle? CourseOverGround { get; init; }

    /// <summary>Speed over ground, or <see langword="null"/> when unavailable.</summary>
    public Speed? SpeedOverGround { get; init; }

    /// <summary>True vessel heading (degrees true, 0–360) from a gyro or compass, or <see langword="null"/>.</summary>
    public Angle? Heading { get; init; }

    /// <summary>Rate of turn in degrees per minute (positive starboard, negative port), or <see langword="null"/>.</summary>
    public double? RateOfTurnDegPerMin { get; init; }

    /// <summary>Magnetic variation (east positive, west negative), or <see langword="null"/>.</summary>
    public Angle? MagneticVariation { get; init; }

    /// <summary>Reported quality or origin class of the fix.</summary>
    public PositionFixQuality Quality { get; init; }

    /// <summary>Estimated horizontal accuracy radius, or <see langword="null"/> when unknown.</summary>
    public Length? HorizontalAccuracy { get; init; }

    /// <summary>Altitude above mean sea level / WGS-84, or <see langword="null"/> when unknown.</summary>
    public Length? Altitude { get; init; }

    /// <summary>Estimated vertical accuracy, or <see langword="null"/> when unknown.</summary>
    public Length? VerticalAccuracy { get; init; }

    /// <summary>Horizontal dilution of precision, or <see langword="null"/> when unknown.</summary>
    public double? Hdop { get; init; }

    /// <summary>Number of GNSS satellites used in the fix, or <see langword="null"/> when unknown.</summary>
    public int? SatellitesInUse { get; init; }

    /// <summary>Identifier of the provider that produced this fix, stamped by <see cref="AggregatedPositionProvider"/>.</summary>
    public string? ProviderId { get; init; }
}
