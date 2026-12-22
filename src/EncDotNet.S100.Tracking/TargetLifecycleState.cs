namespace EncDotNet.S100.Tracking;

/// <summary>
/// Operational lifecycle state of a tracked target, aligned with IEC 62288 /
/// IMO MSC.191(79) target states.
/// </summary>
public enum TargetLifecycleState
{
    /// <summary>Target is receiving timely observations within its expected interval.</summary>
    Active = 0,

    /// <summary>
    /// No observation has arrived within the expected reporting interval;
    /// current position is extrapolated with growing uncertainty.
    /// </summary>
    Coasting = 1,

    /// <summary>
    /// Stationary or slow-moving target with longer quiet intervals between
    /// reports (e.g. anchored or moored vessels per ITU-R M.1371-5 §4.2.1).
    /// </summary>
    Sleeping = 2,

    /// <summary>
    /// Target has exceeded its lost-target timeout and is retained briefly for
    /// lost-target alerting before expiry.
    /// </summary>
    Lost = 3,

    /// <summary>
    /// Pinned target (for example a managed fleet vessel) that has exceeded its
    /// lost-target expiry window and is retained at its last-known position
    /// rather than evicted.
    /// </summary>
    Silent = 4,
}
