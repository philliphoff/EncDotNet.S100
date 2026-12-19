using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Voyage;

/// <summary>
/// Cross-track, hysteresis dwell, diversion, arrival, schedule-slip, and
/// signal-loss thresholds governing <see cref="VoyageMonitor"/>.
/// </summary>
public sealed record VoyageThresholds
{
    /// <summary>
    /// Default voyage-monitoring thresholds (0.25 NM XTD, 30 s off-track dwell,
    /// 20 s clear dwell at 85% XTD, 2 NM / 110° / 2 min diversion, 0.5 NM
    /// start/arrival radii, 30 min schedule slip, 15 min signal loss).
    /// </summary>
    public static VoyageThresholds Default { get; } = new();

    /// <summary>
    /// Cross-track limit applied on a side of a leg that sets neither a port nor
    /// starboard limit. Defaults to 0.25 NM, matching
    /// <see cref="RouteProgress.DefaultCrossTrackLimit"/>.
    /// </summary>
    public Length DefaultCrossTrackLimit { get; init; } = RouteProgress.DefaultCrossTrackLimit;

    /// <summary>
    /// Continuous dwell time outside the active cross-track limit (or off leg
    /// course) required before transitioning to <see cref="VoyageStatus.OffTrack"/>.
    /// Defaults to 30 seconds.
    /// </summary>
    public TimeSpan OffTrackDwell { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Continuous dwell time inside the clear band required before clearing
    /// <see cref="VoyageStatus.OffTrack"/> or <see cref="VoyageStatus.Diverted"/>
    /// back to <see cref="VoyageStatus.OnTrack"/>. Defaults to 20 seconds.
    /// </summary>
    public TimeSpan OffTrackClearDwell { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Fraction of the active cross-track limit within which the vessel must
    /// return to begin clearing <see cref="VoyageStatus.OffTrack"/>
    /// (Schmitt-trigger hysteresis). Defaults to 0.85 (85%).
    /// </summary>
    public double OffTrackClearFactor { get; init; } = 0.85;

    /// <summary>
    /// Cross-track distance beyond which the vessel is considered potentially
    /// diverted. Defaults to 2.0 NM.
    /// </summary>
    public Length DiversionCrossTrack { get; init; } = Length.FromNauticalMiles(2.0);

    /// <summary>
    /// Minimum difference between vessel course and leg bearing (while moving)
    /// that indicates the vessel is heading away from the route. Defaults to 110°.
    /// </summary>
    public Angle DiversionCourseDifference { get; init; } = Angle.FromDegrees(110.0);

    /// <summary>
    /// Continuous dwell time in a diversion condition required before
    /// transitioning to <see cref="VoyageStatus.Diverted"/>. Defaults to 2 minutes.
    /// </summary>
    public TimeSpan DiversionDwell { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Radius around the final waypoint within which the vessel is considered
    /// <see cref="VoyageStatus.Arrived"/>. Defaults to 0.5 NM.
    /// </summary>
    public Length ArrivalRadius { get; init; } = Length.FromNauticalMiles(0.5);

    /// <summary>
    /// Radius around the departure waypoint within which a vessel that has not
    /// yet entered leg 0 is considered <see cref="VoyageStatus.BeforeStart"/>.
    /// Defaults to 0.5 NM.
    /// </summary>
    public Length StartRadius { get; init; } = Length.FromNauticalMiles(0.5);

    /// <summary>
    /// Schedule delay at or above which <see cref="VoyageAssessment.IsScheduleDelayed"/>
    /// becomes <see langword="true"/>. Defaults to 30 minutes.
    /// </summary>
    public TimeSpan ScheduleSlipThreshold { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Observation silence duration at or above which the voyage transitions to
    /// <see cref="VoyageStatus.SignalLost"/> (in addition to targets in
    /// <see cref="TargetLifecycleState.Lost"/> or <see cref="TargetLifecycleState.Silent"/>).
    /// Defaults to 15 minutes.
    /// </summary>
    public TimeSpan SignalLostAfter { get; init; } = TimeSpan.FromMinutes(15);
}
