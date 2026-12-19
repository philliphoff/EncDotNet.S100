using EncDotNet.S100.Datasets.S102.Grids;

namespace EncDotNet.S100.DynamicSources.Sonar;

/// <summary>
/// Configuration for a <see cref="ForwardSonarSource"/>.
/// </summary>
public sealed record ForwardSonarSourceOptions
{
    /// <summary>Instance-unique source identifier. Defaults to <c>"sonar.forward"</c>.</summary>
    public string Id { get; init; } = "sonar.forward";

    /// <summary>Human-readable display name shown in layer stacks and panels.</summary>
    public string DisplayName { get; init; } = "Forward-Looking Sonar";

    /// <summary>Optional longer description shown in tooltips and settings.</summary>
    public string? Description { get; init; } = "Live forward-looking sonar bathymetry swath and ahead-of-bow sector.";

    /// <summary>
    /// Renderer key used by <see cref="IDynamicFeatureSource"/> hosts to resolve
    /// the sonar fan and hazard renderer. Defaults to <c>"sonar.forward"</c>.
    /// </summary>
    public string FeatureRendererKey { get; init; } = "sonar.forward";

    /// <summary>Transducer lever-arm offsets relative to the vessel CCRP and waterline.</summary>
    public SonarTransducerOffsets TransducerOffsets { get; init; } = new();

    /// <summary>Vertical reference handling mode. Defaults to instantaneous waterline depth.</summary>
    public SonarVerticalReductionMode VerticalReductionMode { get; init; } =
        SonarVerticalReductionMode.InstantaneousWaterline;

    /// <summary>
    /// S-100 vertical datum register code (S-102 Ed 3.0.0 §10.2.1) to validate
    /// water-level reduction against when <see cref="VerticalReductionMode"/> is
    /// <see cref="SonarVerticalReductionMode.ReduceToChartDatum"/>.
    /// </summary>
    public int? TargetVerticalDatumCode { get; init; }

    /// <summary>
    /// Whether to apply a water-level reading whose vertical datum is undeclared
    /// (<c>DatumAgreement.Unknown</c>). Defaults to <see langword="false"/>
    /// (refuse undeclared datums, matching S-98 Appendix D).
    /// </summary>
    public bool AllowUndeclaredWaterLevelDatum { get; init; }

    /// <summary>
    /// Optional depth threshold in metres below which returns are also emitted
    /// as discrete hazard point features on the <see cref="IDynamicFeatureSource"/>
    /// overlay, alongside any return explicitly marked
    /// <see cref="SonarBeamReturn.IsInWaterTarget"/>.
    /// </summary>
    public double? HazardDepthThresholdMetres { get; init; }

    /// <summary>
    /// Maximum number of discrete hazard point features emitted per ping to
    /// prevent clutter when steaming across shallow flats. Defaults to <c>32</c>.
    /// </summary>
    public int MaxHazardFeaturesPerPing { get; init; } = 32;

    /// <summary>
    /// Tiled rolling bathymetry grid options. <see cref="LiveBathymetryGridOptions.HorizontalCrs"/>
    /// is always normalized to <c>"EPSG:3857"</c> by <see cref="ForwardSonarSource"/>.
    /// </summary>
    public LiveBathymetryGridOptions GridOptions { get; init; } = new();
}
