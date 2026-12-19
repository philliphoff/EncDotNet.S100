namespace EncDotNet.S100.Tracking.Voyage;

/// <summary>
/// Operational adherence status of a vessel relative to an assigned planned
/// voyage evaluated by <see cref="VoyageMonitor"/>.
/// </summary>
public enum VoyageStatus
{
    /// <summary>
    /// The vessel has not yet entered the planned route and is waiting at or
    /// approaching the departure waypoint.
    /// </summary>
    BeforeStart,

    /// <summary>
    /// The vessel is following the planned route within its active cross-track
    /// and course limits.
    /// </summary>
    OnTrack,

    /// <summary>
    /// The vessel has remained outside the active port or starboard cross-track
    /// limit (or off leg course) for at least <see cref="VoyageThresholds.OffTrackDwell"/>.
    /// </summary>
    OffTrack,

    /// <summary>
    /// The vessel has departed beyond <see cref="VoyageThresholds.DiversionCrossTrack"/>
    /// or proceeded away from the planned leg by at least
    /// <see cref="VoyageThresholds.DiversionCourseDifference"/> for at least
    /// <see cref="VoyageThresholds.DiversionDwell"/>.
    /// </summary>
    Diverted,

    /// <summary>
    /// The vessel has arrived within <see cref="VoyageThresholds.ArrivalRadius"/>
    /// of the final waypoint or passed the end of the final leg.
    /// </summary>
    Arrived,

    /// <summary>
    /// No recent target observation is available: the target is untracked, in
    /// <see cref="TargetLifecycleState.Lost"/> or <see cref="TargetLifecycleState.Silent"/>,
    /// or has exceeded <see cref="VoyageThresholds.SignalLostAfter"/>.
    /// </summary>
    SignalLost,
}
