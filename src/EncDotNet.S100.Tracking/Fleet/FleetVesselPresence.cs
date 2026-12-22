namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Operational visibility state of a managed fleet vessel as evaluated by
/// <see cref="FleetMonitor"/>.
/// </summary>
public enum FleetVesselPresence
{
    /// <summary>The vessel is actively reporting (<see cref="TargetLifecycleState.Active"/> or <see cref="TargetLifecycleState.Sleeping"/>).</summary>
    Live,

    /// <summary>The vessel's reports are overdue (<see cref="TargetLifecycleState.Coasting"/> or <see cref="TargetLifecycleState.Lost"/>).</summary>
    Stale,

    /// <summary>
    /// The vessel is silent (retained in the tracker in <see cref="TargetLifecycleState.Silent"/>
    /// or restored from <see cref="IVesselLastKnownStore"/> before fresh reports arrive).
    /// </summary>
    Silent,

    /// <summary>The vessel has not been observed by the tracker and has no stored last-known state.</summary>
    Unheard,
}
