namespace EncDotNet.S100.Navigation;

/// <summary>
/// Urgency level of a <see cref="LiveUkcFinding"/> or <see cref="LiveUkcAlert"/>.
/// </summary>
/// <remarks>
/// Members are declared in ascending order so severities compare directly with
/// <c>&lt;</c> and <c>&gt;</c>: <see cref="Caution"/> &lt; <see cref="Warning"/>
/// &lt; <see cref="Critical"/>.
/// </remarks>
public enum LiveUkcSeverity
{
    /// <summary>
    /// Advisory condition, such as tight under-keel clearance ahead in the
    /// look-ahead corridor.
    /// </summary>
    Caution,

    /// <summary>
    /// Active safety warning requiring operator attention, such as tight
    /// under-hull clearance, a look-ahead UKC breach beyond two minutes, a
    /// safety contour crossing, or an unknown-depth / within-UKC hazard.
    /// </summary>
    Warning,

    /// <summary>
    /// Immediate grounding or strike risk requiring urgent action, such as an
    /// under-hull UKC breach, a look-ahead UKC breach within two minutes, land
    /// or drying ground ahead, or a drying/keel-depth hazard in the corridor.
    /// </summary>
    Critical,
}
