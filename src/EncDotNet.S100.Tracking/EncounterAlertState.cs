namespace EncDotNet.S100.Tracking;

/// <summary>
/// Hysteresis state of a tracked encounter alert managed by
/// <see cref="EncounterAlertTracker"/>.
/// </summary>
public enum EncounterAlertState
{
    /// <summary>Encounter is safe and no alert is active.</summary>
    Clear = 0,

    /// <summary>Encounter has entered the danger zone and is awaiting debounce confirmation.</summary>
    PendingAlert = 1,

    /// <summary>Alert is confirmed and active.</summary>
    Alerting = 2,

    /// <summary>Encounter has left the exit threshold and is awaiting debounce before clearing.</summary>
    PendingClear = 3,
}
