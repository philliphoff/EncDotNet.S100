using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking;

/// <summary>
/// A single kinematic observation reported for a target by a named feed or
/// sensor (AIS provider, NMEA receiver, radar, simulator, etc.).
/// </summary>
public sealed record TargetObservation
{
    /// <summary>Stable identifier of the observed target.</summary>
    public required TargetId Id { get; init; }

    /// <summary>Identifier of the feed or sensor that produced this observation.</summary>
    public required string SourceId { get; init; }

    /// <summary>UTC timestamp of the observation.</summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>WGS-84 geographic position of the observation.</summary>
    public required GeoPosition Position { get; init; }

    /// <summary>Course over ground (true, clockwise from north), when reported.</summary>
    public Angle? CourseOverGround { get; init; }

    /// <summary>True heading (clockwise from north), when reported.</summary>
    public Angle? Heading { get; init; }

    /// <summary>Speed over ground, when reported.</summary>
    public Speed? SpeedOverGround { get; init; }

    /// <summary>
    /// Rate of turn in degrees per minute (positive starboard, negative port),
    /// when reported.
    /// </summary>
    public double? RateOfTurnDegPerMin { get; init; }

    /// <summary>Optional reported horizontal position accuracy radius.</summary>
    public Length? PositionAccuracy { get; init; }

    /// <summary>
    /// Whether the target explicitly reports a stationary operational status
    /// (such as AIS at anchor or moored).
    /// </summary>
    public bool IsStationaryStatus { get; init; }
}
