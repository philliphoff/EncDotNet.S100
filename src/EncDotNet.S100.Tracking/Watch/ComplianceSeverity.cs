namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// Urgency level of a <see cref="ComplianceViolation"/>.
/// </summary>
/// <remarks>
/// Members are declared in ascending order so severities compare directly with
/// <c>&lt;</c> and <c>&gt;</c>: <see cref="Caution"/> &lt; <see cref="Warning"/>
/// &lt; <see cref="Critical"/>.
/// </remarks>
public enum ComplianceSeverity
{
    /// <summary>
    /// Advisory or lower-urgency compliance condition (for example oblique TSS
    /// crossing, opt-in entry-restricted area, or non-closure S-124 warning).
    /// </summary>
    Caution,

    /// <summary>
    /// Active regulatory or traffic violation warranting operator attention
    /// (for example speed limit exceeded, separation zone incursion, prohibited
    /// entry, anchoring/fishing where prohibited, dimension limit exceeded, or
    /// closure navigational warning).
    /// </summary>
    Warning,

    /// <summary>
    /// High-severity compliance violation requiring immediate operator
    /// intervention (for example proceeding against established traffic flow
    /// in a TSS lane).
    /// </summary>
    Critical,
}
