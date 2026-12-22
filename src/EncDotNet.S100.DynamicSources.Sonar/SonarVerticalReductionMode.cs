namespace EncDotNet.S100.DynamicSources.Sonar;

/// <summary>
/// Controls how <see cref="ForwardSonarSource"/> reconciles raw instantaneous
/// sonar depths against chart vertical datums and water-level fields.
/// </summary>
public enum SonarVerticalReductionMode
{
    /// <summary>
    /// Keep depths as instantaneous water depth below the waterline
    /// (<c>depthBelowTransducer + transducerDepthBelowWaterline - heave</c>).
    /// Consumers compare these directly against water-level-adjusted chart
    /// depths (<c>d_charted + h</c>) and vessel draft/UKC.
    /// </summary>
    InstantaneousWaterline,

    /// <summary>
    /// Reduce instantaneous depths to <see cref="ForwardSonarSourceOptions.TargetVerticalDatumCode"/>
    /// by subtracting the water level <c>h</c> from an <c>IWaterLevelField</c>
    /// (<c>d_reduced = d_instantaneous - h</c>) when the water-level datum is
    /// compatible. When no compatible water level covers the vessel, soundings
    /// are ingested as <see cref="DynamicCoverageVerticalReferenceKind.Unreduced"/>
    /// rather than silently mixing datums.
    /// </summary>
    ReduceToChartDatum,
}
