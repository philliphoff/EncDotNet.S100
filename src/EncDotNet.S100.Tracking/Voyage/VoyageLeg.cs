using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Voyage;

/// <summary>
/// One planned leg of a monitored voyage, combining an
/// <see cref="EncounterRouteLeg"/> geometry and cross-track corridor with
/// optional planned speed, waypoint ETA, and display name.
/// </summary>
public sealed class VoyageLeg
{
    private readonly double _lengthMetres;

    /// <summary>Creates a planned voyage leg.</summary>
    /// <param name="leg">The underlying route-leg geometry and cross-track limits.</param>
    /// <param name="plannedSpeed">Optional planned speed over ground for this leg; must be positive when specified.</param>
    /// <param name="plannedArrival">Optional planned UTC arrival time at <see cref="End"/>.</param>
    /// <param name="name">Optional human-readable leg or destination waypoint name.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="leg"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="plannedSpeed"/> is specified and is not finite and positive.
    /// </exception>
    public VoyageLeg(
        EncounterRouteLeg leg,
        Speed? plannedSpeed = null,
        DateTimeOffset? plannedArrival = null,
        string? name = null)
    {
        ArgumentNullException.ThrowIfNull(leg);
        if (plannedSpeed is { } speed
            && (!double.IsFinite(speed.TotalMetresPerSecond) || speed.TotalMetresPerSecond <= 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(plannedSpeed), plannedSpeed, "Planned speed must be positive.");
        }

        Leg = leg;
        PlannedSpeed = plannedSpeed;
        PlannedArrival = plannedArrival;
        Name = name;
        _lengthMetres = leg.LengthMetres;
    }

    /// <summary>The underlying route-leg geometry and cross-track corridor.</summary>
    public EncounterRouteLeg Leg { get; }

    /// <summary>The waypoint where this leg starts.</summary>
    public GeoPosition Start => Leg.Start;

    /// <summary>The waypoint where this leg ends.</summary>
    public GeoPosition End => Leg.End;

    /// <summary>Whether the leg follows a great circle (WGS-84 geodesic) rather than a rhumb line.</summary>
    public bool IsGreatCircle => Leg.IsGreatCircle;

    /// <summary>Cross-track limit to port of the leg, or <see langword="null"/> to use the threshold default.</summary>
    public Length? PortLimit => Leg.PortLimit;

    /// <summary>Cross-track limit to starboard of the leg, or <see langword="null"/> to use the threshold default.</summary>
    public Length? StarboardLimit => Leg.StarboardLimit;

    /// <summary>Length of the leg in metres along its configured geometry (rhumb line or geodesic).</summary>
    public double LengthMetres => _lengthMetres;

    /// <summary>Optional planned speed over ground along this leg.</summary>
    public Speed? PlannedSpeed { get; }

    /// <summary>Optional planned UTC arrival time at <see cref="End"/>.</summary>
    public DateTimeOffset? PlannedArrival { get; }

    /// <summary>Optional descriptive name for the leg or its destination waypoint.</summary>
    public string? Name { get; }

    /// <summary>Adapts an <see cref="EncounterRouteLeg"/> into a <see cref="VoyageLeg"/>.</summary>
    /// <param name="leg">The route leg to wrap.</param>
    /// <param name="plannedArrival">Optional planned UTC arrival time at the end of the leg.</param>
    /// <param name="name">Optional descriptive name for the leg.</param>
    /// <param name="plannedSpeed">Optional planned speed over ground along the leg.</param>
    /// <returns>A new <see cref="VoyageLeg"/> wrapping <paramref name="leg"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="leg"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="plannedSpeed"/> is specified and is not finite and positive.
    /// </exception>
    public static VoyageLeg FromEncounterLeg(
        EncounterRouteLeg leg,
        DateTimeOffset? plannedArrival = null,
        string? name = null,
        Speed? plannedSpeed = null) =>
        new(leg, plannedSpeed, plannedArrival, name);
}
