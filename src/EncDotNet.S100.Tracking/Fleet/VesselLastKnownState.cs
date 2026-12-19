using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Persisted last-known kinematic state for a managed fleet vessel so its
/// position can be surfaced as silent across restarts before fresh AIS reports
/// arrive.
/// </summary>
public sealed record VesselLastKnownState
{
    private readonly VesselKey _key;
    private readonly uint? _boundMmsi;

    /// <summary>Durable key of the vessel.</summary>
    /// <exception cref="ArgumentException">Thrown when initialized with an empty default <see cref="VesselKey"/>.</exception>
    public required VesselKey Key
    {
        get => _key;
        init
        {
            if (string.IsNullOrEmpty(value.Value))
            {
                throw new ArgumentException("Vessel key must not be empty.", nameof(value));
            }

            _key = value;
        }
    }

    /// <summary>MMSI bound to the vessel when this state was observed, if known.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when initialized to zero.</exception>
    public uint? BoundMmsi
    {
        get => _boundMmsi;
        init
        {
            if (value == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "MMSI must be greater than zero.");
            }

            _boundMmsi = value;
        }
    }

    /// <summary>Last observed WGS-84 geographic position.</summary>
    public required GeoPosition Position { get; init; }

    /// <summary>UTC timestamp when this position was observed.</summary>
    public required DateTimeOffset ObservedAt { get; init; }

    /// <summary>Last observed course over ground (true, clockwise from north), when available.</summary>
    public Angle? CourseOverGround { get; init; }

    /// <summary>Last observed true heading, when available.</summary>
    public Angle? Heading { get; init; }

    /// <summary>Last observed speed over ground, when available.</summary>
    public Speed? SpeedOverGround { get; init; }

    /// <summary>Feed or sensor identifier that supplied this observation, when known.</summary>
    public string? SourceId { get; init; }
}
