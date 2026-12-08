using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking;

/// <summary>
/// Pairwise encounter and cross-tracking assessment between a reference vessel
/// and a target vessel at a specific UTC evaluation time.
/// </summary>
public sealed record EncounterAssessment
{
    /// <summary>Reference vessel identifier (for example own-ship).</summary>
    public required TargetId ReferenceId { get; init; }

    /// <summary>Other vessel identifier.</summary>
    public required TargetId TargetId { get; init; }

    /// <summary>UTC timestamp at which the encounter was evaluated.</summary>
    public required DateTimeOffset EvaluatedAt { get; init; }

    /// <summary>Current geodesic range between reference and target.</summary>
    public required Length CurrentRange { get; init; }

    /// <summary>Current true bearing from reference to target (degrees clockwise from north).</summary>
    public required Angle TrueBearing { get; init; }

    /// <summary>
    /// Current relative bearing of the target clockwise from the reference
    /// vessel's bow (<c>[0°, 360°)</c>), when the reference vessel has a known
    /// heading or course.
    /// </summary>
    public Angle? RelativeBearing { get; init; }

    /// <summary>Centre-to-centre Closest Point of Approach (CPA) within the lookahead horizon.</summary>
    public required Length Cpa { get; init; }

    /// <summary>
    /// Conservative hull-to-hull clearance at CPA (centre CPA minus half-length
    /// envelope radii of any participants with <see cref="EncounterParticipant.VesselGeometry"/>,
    /// clamped at zero), or <see langword="null"/> when neither vessel supplied geometry.
    /// </summary>
    public Length? HullClearanceCpa { get; init; }

    /// <summary>
    /// Time to Closest Point of Approach (TCPA); <see cref="TimeSpan.Zero"/>
    /// when the vessels are already at closest approach or diverging.
    /// </summary>
    public required TimeSpan Tcpa { get; init; }

    /// <summary><see langword="true"/> when separation is decreasing toward a future CPA.</summary>
    public required bool IsApproaching { get; init; }

    /// <summary>Projected WGS-84 position of the reference vessel at CPA.</summary>
    public required GeoPosition ReferencePositionAtCpa { get; init; }

    /// <summary>Projected WGS-84 position of the target vessel at CPA.</summary>
    public required GeoPosition TargetPositionAtCpa { get; init; }

    /// <summary>
    /// Signed Bow Crossing Range (BCR): distance along the reference vessel's
    /// bow line when the target crosses it (positive ahead of the bow, negative
    /// astern), or <see langword="null"/> when no bow crossing occurs within the
    /// lookahead horizon.
    /// </summary>
    public Length? BowCrossingRange { get; init; }

    /// <summary>
    /// Time until the target crosses the reference vessel's projected bow line
    /// (TBCR), when within the lookahead horizon.
    /// </summary>
    public TimeSpan? TimeToBowCrossing { get; init; }

    /// <summary>
    /// Geographic intersection of the two forward projected ground tracks, when
    /// both vessels cross that point within the lookahead horizon.
    /// </summary>
    public GeoPosition? PathCrossingPoint { get; init; }

    /// <summary>Time until the reference vessel reaches <see cref="PathCrossingPoint"/>.</summary>
    public TimeSpan? ReferenceTimeToCrossing { get; init; }

    /// <summary>Time until the target vessel reaches <see cref="PathCrossingPoint"/>.</summary>
    public TimeSpan? TargetTimeToCrossing { get; init; }

    /// <summary>COLREGs Rules 13–15 encounter classification from the reference vessel's perspective.</summary>
    public required ColregsEncounterKind ColregsKind { get; init; }

    /// <summary>Whether the encounter breaches the configured danger thresholds.</summary>
    public required bool IsDangerous { get; init; }
}
