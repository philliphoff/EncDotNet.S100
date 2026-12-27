using EncDotNet.S100.Tracking.Fleet;

namespace EncDotNet.S100.Viewer.Services.Voyages;

/// <summary>
/// Evaluates and tracks proactive fleet and voyage alerts across managed
/// fleets, assigned voyages, voyage risk changes, and MMSI re-bindings (#2223).
/// </summary>
internal interface IFleetAlertService
{
    /// <summary>The latest immutable snapshot of active fleet alerts.</summary>
    FleetAlertSnapshot Current { get; }

    /// <summary>Raised on the UI thread whenever <see cref="Current"/> changes.</summary>
    event EventHandler<FleetAlertSnapshot>? Changed;

    /// <summary>Acknowledges an active alert by identifier.</summary>
    /// <param name="alertId">The <see cref="FleetAlert.AlertId"/> to acknowledge.</param>
    /// <returns><see langword="true"/> when the alert transitioned to acknowledged; otherwise <see langword="false"/>.</returns>
    bool Acknowledge(string alertId);

    /// <summary>Acknowledges every active alert currently in <see cref="FleetAlertState.New"/>.</summary>
    /// <returns>The number of alerts newly acknowledged.</returns>
    int AcknowledgeAll();

    /// <summary>Mutes an active alert for <paramref name="duration"/> (or the monitor default when <see langword="null"/>).</summary>
    /// <param name="alertId">The <see cref="FleetAlert.AlertId"/> to mute.</param>
    /// <param name="duration">Optional positive mute duration.</param>
    /// <returns><see langword="true"/> when the alert exists and is now muted; otherwise <see langword="false"/>.</returns>
    bool Mute(string alertId, TimeSpan? duration = null);

    /// <summary>Ends an active mute on an alert, restoring its prior state.</summary>
    /// <param name="alertId">The <see cref="FleetAlert.AlertId"/> to unmute.</param>
    /// <returns><see langword="true"/> when the alert existed and was muted; otherwise <see langword="false"/>.</returns>
    bool Unmute(string alertId);

    /// <summary>Dismisses an active alert until its underlying condition clears and recurs or escalates.</summary>
    /// <param name="alertId">The <see cref="FleetAlert.AlertId"/> to dismiss.</param>
    /// <returns><see langword="true"/> when the alert existed and was dismissed; otherwise <see langword="false"/>.</returns>
    bool Dismiss(string alertId);
}
