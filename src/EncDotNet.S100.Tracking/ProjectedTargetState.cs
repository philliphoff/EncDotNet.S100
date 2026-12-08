using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking;

/// <summary>
/// Kinematic state of a tracked target evaluated at a specific UTC timestamp,
/// either interpolated along retained history or dead-reckoned forward.
/// </summary>
public sealed record ProjectedTargetState
{
    /// <summary>Identifier of the target.</summary>
    public required TargetId Id { get; init; }

    /// <summary>UTC timestamp at which this state was evaluated.</summary>
    public required DateTimeOffset Time { get; init; }

    /// <summary>Projected or interpolated WGS-84 position.</summary>
    public required GeoPosition Position { get; init; }

    /// <summary>Projected or observed course over ground (degrees true), when known.</summary>
    public Angle? CourseOverGround { get; init; }

    /// <summary>Projected or observed true heading, when known.</summary>
    public Angle? Heading { get; init; }

    /// <summary>Speed over ground used for projection, when known.</summary>
    public Speed? SpeedOverGround { get; init; }

    /// <summary>Effective rate of turn in degrees per minute at <see cref="Time"/>, when active.</summary>
    public double? RateOfTurnDegPerMin { get; init; }

    /// <summary>Lifecycle state at <see cref="Time"/>.</summary>
    public required TargetLifecycleState LifecycleState { get; init; }

    /// <summary>
    /// Time elapsed since the target's last accepted observation;
    /// <see cref="TimeSpan.Zero"/> when <see cref="Time"/> is at or before the
    /// last observation.
    /// </summary>
    public required TimeSpan CoastingDuration { get; init; }

    /// <summary>Estimated horizontal position uncertainty radius at <see cref="Time"/>.</summary>
    public required Length UncertaintyRadius { get; init; }

    /// <summary>
    /// <see langword="true"/> when <see cref="Position"/> was dead-reckoned
    /// forward past the last observed fix.
    /// </summary>
    public required bool IsExtrapolated { get; init; }

    /// <summary>
    /// <see langword="true"/> when curved constant-turn-rate (CTRV) projection
    /// was applied rather than straight constant-velocity projection.
    /// </summary>
    public required bool IsTurnProjected { get; init; }
}
