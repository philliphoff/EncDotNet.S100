namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Urgency level of a <see cref="FleetAlert"/>.
/// </summary>
/// <remarks>
/// Members are declared in ascending order so severities compare directly with
/// <c>&lt;</c> and <c>&gt;</c>: <see cref="Info"/> &lt; <see cref="Warning"/>
/// &lt; <see cref="Critical"/>.
/// </remarks>
public enum FleetAlertSeverity
{
    /// <summary>Informational fleet or voyage event (for example voyage arrival or low-severity risk note).</summary>
    Info,

    /// <summary>Condition warranting operator attention (for example off-track, signal lost, or reflagging).</summary>
    Warning,

    /// <summary>High-priority condition requiring prompt operator review (for example voyage diversion or must-review hazard).</summary>
    Critical,
}
