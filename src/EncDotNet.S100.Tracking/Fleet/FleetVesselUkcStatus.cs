using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Chart-neutral live under-keel clearance (UKC) and grounding-ahead status for
/// a single vessel, allowing navigation-layer evaluators to feed live UKC and
/// grounding observations into <see cref="FleetAlertMonitor"/> without coupling
/// <c>EncDotNet.S100.Tracking</c> to chart or navigation assemblies.
/// </summary>
public sealed record FleetVesselUkcStatus
{
    private readonly TimeSpan? _timeToReach;

    /// <summary>Durable key of the evaluated vessel.</summary>
    public required VesselKey VesselKey { get; init; }

    /// <summary>UTC timestamp at which the live UKC and grounding evaluation was performed.</summary>
    public required DateTimeOffset EvaluatedAt { get; init; }

    /// <summary>Under-hull under-keel clearance at the vessel's current position, when known.</summary>
    public Length? UnderHullUkc { get; init; }

    /// <summary>Minimum under-keel clearance along the vessel's look-ahead corridor, when evaluated.</summary>
    public Length? MinimumLookAheadUkc { get; init; }

    /// <summary>Vessel's required minimum under-keel clearance margin, when known.</summary>
    public Depth? RequiredUkc { get; init; }

    /// <summary>Controlling water depth (charted or water-level adjusted) at the breach or minimum-UKC point, when known.</summary>
    public Depth? WaterDepth { get; init; }

    /// <summary>
    /// Depth datum or water-level basis used for the evaluation (for example
    /// <c>"adjusted"</c>, <c>"charted_only"</c>, or <c>"datum_unverified"</c>),
    /// when known.
    /// </summary>
    public string? DepthBasis { get; init; }

    /// <summary>Whether live under-hull or look-ahead UKC is below the vessel's required margin.</summary>
    public bool IsUkcBreach { get; init; }

    /// <summary>
    /// Whether charted land, drying area, shoaler depth area, or isolated danger
    /// lies inside the vessel's projected look-ahead corridor.
    /// </summary>
    public bool IsGroundingAhead { get; init; }

    /// <summary>Estimated time until the vessel reaches the look-ahead breach or grounding hazard, when applicable.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when set to a negative duration.</exception>
    public TimeSpan? TimeToReach
    {
        get => _timeToReach;
        init
        {
            if (value is { } duration)
            {
                ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero, nameof(value));
            }

            _timeToReach = value;
        }
    }

    /// <summary>Optional concise human-readable description of the controlling hazard or shoal.</summary>
    public string? HazardSummary { get; init; }

    /// <summary>Optional WGS-84 position associated with the vessel or hazard when not supplied via fleet presence.</summary>
    public GeoPosition? Position { get; init; }
}
