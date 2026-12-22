namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// Where a watch area's close-approach limits come from: one of the
/// presets of the AIS traffic design (Harbour, Standard, Coastal), or limits
/// the operator chose.
/// </summary>
public enum WatchLimitsPreset
{
    /// <summary>Confined waters: <see cref="EncounterThresholds.Harbour"/> (0.2 NM within 6 minutes).</summary>
    Harbour,

    /// <summary>The default: <see cref="EncounterThresholds.Default"/> (0.5 NM within 15 minutes).</summary>
    Standard,

    /// <summary>Coastal passages: <see cref="EncounterThresholds.Coastal"/> (1 NM within 20 minutes).</summary>
    Coastal,

    /// <summary>Limits the operator set.</summary>
    Custom,
}
