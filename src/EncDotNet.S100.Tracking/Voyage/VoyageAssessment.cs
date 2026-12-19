using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Fleet;

namespace EncDotNet.S100.Tracking.Voyage;

/// <summary>
/// Point-in-time assessment of a vessel's adherence to an assigned
/// <see cref="VoyageAssignment"/>, including cross-track offset, remaining
/// distance, progress, ETA, and schedule variance.
/// </summary>
public sealed class VoyageAssessment
{
    /// <summary>Durable key of the monitored vessel.</summary>
    public required VesselKey VesselKey { get; init; }

    /// <summary>Identifier of the monitored voyage.</summary>
    public required string VoyageId { get; init; }

    /// <summary>Optional human-readable route name copied from the assignment.</summary>
    public string? RouteName { get; init; }

    /// <summary>UTC timestamp at which this assessment was evaluated.</summary>
    public required DateTimeOffset EvaluatedAt { get; init; }

    /// <summary>Current operational adherence status.</summary>
    public required VoyageStatus Status { get; init; }

    /// <summary>Zero-based index of the nearest or active leg in <see cref="VoyageAssignment.Legs"/>.</summary>
    public required int NearestLegIndex { get; init; }

    /// <summary>Closest projected WGS-84 position on the nearest leg.</summary>
    public required GeoPosition NearestPointOnRoute { get; init; }

    /// <summary>
    /// Signed cross-track distance from the nearest leg, positive to starboard
    /// and negative to port. Always populated, including when
    /// <see cref="VoyageStatus.OffTrack"/> or <see cref="VoyageStatus.Diverted"/>.
    /// </summary>
    public required Length CrossTrack { get; init; }

    /// <summary>
    /// Applicable port or starboard cross-track limit on <see cref="NearestLegIndex"/>
    /// (falling back to <see cref="VoyageThresholds.DefaultCrossTrackLimit"/>).
    /// </summary>
    public required Length ActiveCrossTrackLimit { get; init; }

    /// <summary>Remaining distance from the vessel to the end of the active leg and along remaining legs.</summary>
    public required Length DistanceToGo { get; init; }

    /// <summary>Total planned distance along all legs of the route.</summary>
    public required Length TotalRouteDistance { get; init; }

    /// <summary>Completed fraction of the voyage, clamped to <c>[0.0, 1.0]</c>.</summary>
    public required double ProgressFraction { get; init; }

    /// <summary>
    /// One-based waypoint index at the end of <see cref="NearestLegIndex"/>
    /// (or the final waypoint index when <see cref="VoyageStatus.Arrived"/>).
    /// </summary>
    public required int NextWaypointIndex { get; init; }

    /// <summary>Estimated UTC arrival time at <see cref="NextWaypointIndex"/>, when computable.</summary>
    public DateTimeOffset? EstimatedNextWaypointTime { get; init; }

    /// <summary>Estimated UTC arrival time at the final waypoint, when computable.</summary>
    public DateTimeOffset? EstimatedArrival { get; init; }

    /// <summary>Planned UTC arrival time from the assignment, when specified or derivable.</summary>
    public DateTimeOffset? PlannedArrival { get; init; }

    /// <summary>
    /// Difference <c>EstimatedArrival - PlannedArrival</c>: positive when behind
    /// schedule (delayed), negative when ahead of schedule.
    /// </summary>
    public TimeSpan? ScheduleVariance { get; init; }

    /// <summary>
    /// Whether <see cref="ScheduleVariance"/> meets or exceeds
    /// <see cref="VoyageThresholds.ScheduleSlipThreshold"/>.
    /// </summary>
    public bool IsScheduleDelayed { get; init; }

    /// <summary>
    /// Elapsed time since the target's last accepted observation, or
    /// <see langword="null"/> when no target snapshot is available.
    /// </summary>
    public TimeSpan? SilenceDuration { get; init; }
}
