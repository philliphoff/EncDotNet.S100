using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking;

/// <summary>
/// Kinematic state and optional hull dimensions of a vessel participating in
/// an encounter calculation.
/// </summary>
public sealed record EncounterParticipant
{
    /// <summary>Stable identifier of the vessel.</summary>
    public required TargetId Id { get; init; }

    /// <summary>Current WGS-84 position at evaluation time.</summary>
    public required GeoPosition Position { get; init; }

    /// <summary>Course over ground (true, clockwise from north), when known.</summary>
    public Angle? CourseOverGround { get; init; }

    /// <summary>True heading (clockwise from north), when known.</summary>
    public Angle? Heading { get; init; }

    /// <summary>Speed over ground, when known.</summary>
    public Speed? SpeedOverGround { get; init; }

    /// <summary>Optional rate of turn in degrees per minute (enables curved CTRV refinement).</summary>
    public double? RateOfTurnDegPerMin { get; init; }

    /// <summary>Optional true-scale hull dimensions used for hull-clearance CPA adjustment.</summary>
    public DynamicVesselGeometry? VesselGeometry { get; init; }

    /// <summary>Creates a participant from a <see cref="ProjectedTargetState"/>.</summary>
    /// <param name="state">The projected target state.</param>
    /// <param name="vesselGeometry">Optional hull dimensions.</param>
    public static EncounterParticipant FromProjected(
        ProjectedTargetState state,
        DynamicVesselGeometry? vesselGeometry = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new EncounterParticipant
        {
            Id = state.Id,
            Position = state.Position,
            CourseOverGround = state.CourseOverGround,
            Heading = state.Heading,
            SpeedOverGround = state.SpeedOverGround,
            RateOfTurnDegPerMin = state.RateOfTurnDegPerMin,
            VesselGeometry = vesselGeometry,
        };
    }
}
