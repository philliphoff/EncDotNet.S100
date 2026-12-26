namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// Compliance rules that a <see cref="ComplianceZone"/> can enforce or that a
/// compliance evaluation can report. Declared as <see cref="FlagsAttribute"/>
/// so zones and policies can combine multiple active rules in one bitmask.
/// </summary>
[Flags]
public enum ComplianceRuleKind
{
    /// <summary>No compliance rules.</summary>
    None = 0,

    /// <summary>Proceeding against the established direction of traffic flow in a TSS lane (COLREGs Rule 10(b)).</summary>
    TssWrongWay = 1 << 0,

    /// <summary>Crossing a TSS lane at an oblique angle rather than as nearly as practicable at right angles (COLREGs Rule 10(c)).</summary>
    TssObliqueCrossing = 1 << 1,

    /// <summary>Entering a traffic separation zone (COLREGs Rule 10(e)).</summary>
    SeparationZoneIncursion = 1 << 2,

    /// <summary>Exceeding a charted vessel speed limit.</summary>
    SpeedLimit = 1 << 3,

    /// <summary>Entering an entry-prohibited area, area to be avoided, or closure warning.</summary>
    EntryProhibited = 1 << 4,

    /// <summary>Anchoring or stopping where prohibited.</summary>
    AnchoringOrStoppingProhibited = 1 << 5,

    /// <summary>Fishing or trawling where prohibited.</summary>
    FishingProhibited = 1 << 6,

    /// <summary>Operating within a restricted or marine protected area.</summary>
    RestrictedArea = 1 << 7,

    /// <summary>Entering an active navigational warning area.</summary>
    NavigationalWarning = 1 << 8,
}
