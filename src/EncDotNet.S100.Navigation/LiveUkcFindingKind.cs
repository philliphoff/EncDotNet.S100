namespace EncDotNet.S100.Navigation;

/// <summary>
/// What kind of grounding, shoal, or chart-hazard condition a
/// <see cref="LiveUkcFinding"/> reports.
/// </summary>
public enum LiveUkcFindingKind
{
    /// <summary>
    /// Under-keel clearance at the vessel's current position is below the
    /// effective required UKC.
    /// </summary>
    UnderHullUkcBreach,

    /// <summary>
    /// Under-keel clearance at the vessel's current position meets the
    /// required UKC but lies within <see cref="LiveUkcOptions.TightMargin"/>.
    /// </summary>
    UnderHullUkcTight,

    /// <summary>
    /// Water ahead inside the look-ahead corridor gives less than the
    /// effective required UKC.
    /// </summary>
    LookAheadUkcBreach,

    /// <summary>
    /// Water ahead inside the look-ahead corridor meets the required UKC but
    /// lies within <see cref="LiveUkcOptions.TightMargin"/>.
    /// </summary>
    LookAheadUkcTight,

    /// <summary>
    /// Charted land, coastline, or drying ground intersects the look-ahead
    /// corridor.
    /// </summary>
    LookAheadLand,

    /// <summary>
    /// A charted underwater danger (wreck, obstruction, or underwater/awash
    /// rock) inside the look-ahead corridor threatens the vessel's keel or has
    /// an unknown depth.
    /// </summary>
    LookAheadHazard,

    /// <summary>
    /// A charted depth or dredged area shallower than the vessel's configured
    /// safety contour intersects the look-ahead corridor.
    /// </summary>
    LookAheadSafetyContour,
}
