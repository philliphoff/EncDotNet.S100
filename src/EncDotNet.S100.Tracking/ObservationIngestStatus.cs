namespace EncDotNet.S100.Tracking;

/// <summary>
/// Outcome of ingesting a <see cref="TargetObservation"/> into a
/// <see cref="TargetTracker"/>.
/// </summary>
public enum ObservationIngestStatus
{
    /// <summary>The observation created a new tracked target.</summary>
    Added = 0,

    /// <summary>The observation updated the target's latest kinematic state.</summary>
    Updated = 1,

    /// <summary>
    /// The observation was suppressed because a higher- or equal-priority feed
    /// already supplied a fix within the deduplication window.
    /// </summary>
    Deduplicated = 2,

    /// <summary>
    /// The observation carried an earlier timestamp than the latest accepted
    /// fix and was inserted into historical track storage without regressing
    /// current state.
    /// </summary>
    BackfilledHistory = 3,

    /// <summary>
    /// The observation failed plausibility gating (invalid coordinate,
    /// implausible jump, or stale out-of-window timestamp) and was rejected.
    /// </summary>
    Rejected = 4,
}
