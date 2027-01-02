using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// A single under-hull or look-ahead grounding, shoal, or chart-hazard finding
/// produced by <see cref="ChartLookAheadEvaluator"/>.
/// </summary>
public sealed record LiveUkcFinding
{
    /// <summary>Kind of condition reported.</summary>
    public required LiveUkcFindingKind Kind { get; init; }

    /// <summary>Urgency level of the finding.</summary>
    public required LiveUkcSeverity Severity { get; init; }

    /// <summary>WGS-84 position of the worst or nearest point of the finding.</summary>
    public required GeoPosition Position { get; init; }

    /// <summary>True bearing from the corridor origin (bow) to <see cref="Position"/>, or <see langword="null"/> for under-hull findings.</summary>
    public Angle? Bearing { get; init; }

    /// <summary>Straight-line distance from the corridor origin (bow) to <see cref="Position"/>, or zero for under-hull findings.</summary>
    public Length? Range { get; init; }

    /// <summary>Distance along the projected path from the bow to <see cref="Position"/>, or zero for under-hull findings.</summary>
    public Length? DistanceAlong { get; init; }

    /// <summary>Estimated time to reach <see cref="Position"/> at current speed, or <see langword="null"/> when unavailable.</summary>
    public TimeSpan? TimeToReach { get; init; }

    /// <summary>Effective water depth at <see cref="Position"/>, when applicable.</summary>
    public Depth? WaterDepth { get; init; }

    /// <summary>Underlying charted depth at <see cref="Position"/>, when applicable.</summary>
    public ChartedDepth? ChartedDepth { get; init; }

    /// <summary>Calculated under-keel clearance at <see cref="Position"/>, when known.</summary>
    public Length? Clearance { get; init; }

    /// <summary>Effective required under-keel clearance against which the finding was evaluated, when applicable.</summary>
    public Depth? RequiredUkc { get; init; }

    /// <summary>Data basis used when evaluating the finding.</summary>
    public required LiveUkcBasis Basis { get; init; }

    /// <summary>Identifier of the chart feature or grid cell reference responsible for this finding, when known.</summary>
    public string? FeatureId { get; init; }

    /// <summary>S-101 feature type name (for example <c>"LandArea"</c>, <c>"Wreck"</c>) or depth source kind, when known.</summary>
    public string? FeatureType { get; init; }

    /// <summary>Identifier of the dataset or chart cell that supplied the feature or depth, when known.</summary>
    public string? DatasetId { get; init; }

    /// <summary>
    /// Concise, human-readable summary of the finding, in English. Alert logic
    /// compares it, so it's the same whatever language a host shows.
    /// </summary>
    public required string Summary { get; init; }

    /// <summary><see cref="Summary"/> as a text a host can show in its user's language, when it has one.</summary>
    public LocalizableText? LocalizableSummary { get; init; }
}
