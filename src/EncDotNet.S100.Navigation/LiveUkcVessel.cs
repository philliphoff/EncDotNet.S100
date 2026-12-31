using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// A vessel's live kinematic and dimensional snapshot evaluated by
/// <see cref="ChartLookAheadEvaluator"/> and <see cref="LiveUkcMonitor"/>.
/// </summary>
public sealed record LiveUkcVessel
{
    /// <summary>Unique identifier of the vessel (for example <c>"ownship"</c> or an AIS target id).</summary>
    public required string Id { get; init; }

    /// <summary>The vessel's current WGS-84 position.</summary>
    public required GeoPosition Position { get; init; }

    /// <summary>Timestamp of the vessel's position report.</summary>
    public required DateTimeOffset ReportedAt { get; init; }

    /// <summary>
    /// The vessel's deepest draught, or <see langword="null"/> when unknown.
    /// Vessels with a <see langword="null"/> or non-positive draught are
    /// skipped during UKC evaluation.
    /// </summary>
    public Depth? Draft { get; init; }

    /// <summary>True heading, or <see langword="null"/> when unavailable.</summary>
    public Angle? Heading { get; init; }

    /// <summary>True course over ground, or <see langword="null"/> when unavailable.</summary>
    public Angle? CourseOverGround { get; init; }

    /// <summary>Speed over ground, or <see langword="null"/> when unavailable.</summary>
    public Speed? SpeedOverGround { get; init; }

    /// <summary>Rate of turn in degrees per minute, positive to starboard.</summary>
    public double TurnRateDegreesPerMinute { get; init; }

    /// <summary>Distance from <see cref="Position"/> forward to the bow.</summary>
    public Length BowOffset { get; init; }

    /// <summary>Vessel beam (breadth).</summary>
    public Length Beam { get; init; }

    /// <summary>Overall vessel length.</summary>
    public Length Length { get; init; }

    /// <summary>Fixed squat allowance used when no speed-based squat estimate applies.</summary>
    public Depth Squat { get; init; }

    /// <summary>
    /// Optional speed-based squat estimate for this vessel; takes precedence
    /// over <see cref="LiveUkcOptions.DefaultSquatEstimate"/> and fixed
    /// <see cref="Squat"/> when moving.
    /// </summary>
    public SquatEstimate? SquatEstimate { get; init; }

    /// <summary>
    /// Optional vessel-specific required under-keel clearance override; when
    /// <see langword="null"/>, the evaluator computes
    /// <c>max(options.RequiredUkc, draft × options.RequiredUkcDraftPercent)</c>.
    /// </summary>
    public Depth? RequiredUkc { get; init; }

    /// <summary>
    /// Optional charted safety contour depth; when set, charted depth and
    /// dredged areas shallower than this contour intersecting the corridor
    /// raise <see cref="LiveUkcFindingKind.LookAheadSafetyContour"/>.
    /// </summary>
    public Depth? SafetyContour { get; init; }
}
