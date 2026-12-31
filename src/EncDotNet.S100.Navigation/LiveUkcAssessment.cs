using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// Complete instantaneous under-hull and look-ahead UKC assessment for one
/// vessel at a point in time, produced by <see cref="ChartLookAheadEvaluator"/>.
/// </summary>
public sealed class LiveUkcAssessment
{
    private readonly LiveUkcFinding[] _findings = [];

    /// <summary>Identifier of the evaluated vessel.</summary>
    public required string VesselId { get; init; }

    /// <summary>Timestamp at which the assessment was evaluated.</summary>
    public required DateTimeOffset EvaluatedAt { get; init; }

    /// <summary>Vessel draught used in the assessment.</summary>
    public required Depth Draft { get; init; }

    /// <summary>Effective required under-keel clearance applied to the vessel.</summary>
    public required Depth EffectiveRequiredUkc { get; init; }

    /// <summary>Squat allowance applied to the vessel.</summary>
    public required AppliedSquat AppliedSquat { get; init; }

    /// <summary>Under-hull depth, water-level, and clearance sample at the vessel's current position.</summary>
    public required LiveUkcSample UnderHull { get; init; }

    /// <summary>Look-ahead corridor projected ahead of the vessel, or <see langword="null"/> when stationary or heading/COG is unavailable.</summary>
    public LookAheadCorridor? Corridor { get; init; }

    /// <summary>Minimum under-keel clearance observed across sampled corridor points, or <see langword="null"/> when no corridor depths were sampled.</summary>
    public Length? MinimumCorridorClearance { get; init; }

    /// <summary>Corridor sample with the lowest under-keel clearance, or <see langword="null"/> when no corridor depths were sampled.</summary>
    public LiveUkcSample? WorstCorridorSample { get; init; }

    /// <summary>Merged under-hull and look-ahead findings, ordered worst-first.</summary>
    public IReadOnlyList<LiveUkcFinding> Findings
    {
        get => _findings;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _findings = value.ToArray();
        }
    }

    /// <summary>Highest severity among <see cref="Findings"/>, or <see langword="null"/> when there are no findings.</summary>
    public LiveUkcSeverity? WorstSeverity { get; init; }
}
