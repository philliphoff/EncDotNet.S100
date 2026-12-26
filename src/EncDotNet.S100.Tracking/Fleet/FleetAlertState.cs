namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Operator lifecycle state of an active <see cref="FleetAlert"/>.
/// </summary>
public enum FleetAlertState
{
    /// <summary>Unacknowledged alert requiring operator attention.</summary>
    New,

    /// <summary>Acknowledged by an operator; stays quiet unless the underlying condition escalates.</summary>
    Acknowledged,

    /// <summary>Temporarily muted until <see cref="FleetAlert.MutedUntil"/> or explicitly unmuted.</summary>
    Muted,
}
