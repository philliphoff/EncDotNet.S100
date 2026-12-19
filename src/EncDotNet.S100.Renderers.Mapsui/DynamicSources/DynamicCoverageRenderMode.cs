namespace EncDotNet.S100.Renderers.Mapsui.DynamicSources;

/// <summary>
/// Visualization mode for a <see cref="MapsuiDynamicCoverageLayer"/>.
/// </summary>
public enum DynamicCoverageRenderMode
{
    /// <summary>
    /// Renders observed depths using a depth-band
    /// <see cref="EncDotNet.S100.Pipelines.Coverage.CoverageColorScheme"/>
    /// (compatible with S-102 Day/Dusk/Night palettes and mariner safety
    /// contours), with optional hillshade relief and age fade.
    /// </summary>
    Bathymetry,

    /// <summary>
    /// Renders the difference <c>Δ = d_observed - d_reference</c> against a
    /// charted or tide-adjusted reference depth provider, highlighting
    /// shoaler-than-charted discrepancies (negative <c>Δ</c>) with both colour
    /// and a diagonal hatch pattern so anomalies never rely on colour alone.
    /// </summary>
    ChartDifference,
}
