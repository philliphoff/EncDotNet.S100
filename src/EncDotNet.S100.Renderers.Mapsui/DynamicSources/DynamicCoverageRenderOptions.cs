using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Renderers.Mapsui.DynamicSources;

/// <summary>
/// Rendering options controlling how <see cref="MapsuiDynamicCoverageLayer"/>
/// colours, shades, and annotates dirty tiles.
/// </summary>
public sealed class DynamicCoverageRenderOptions
{
    /// <summary>
    /// Depth colour scheme used in <see cref="DynamicCoverageRenderMode.Bathymetry"/>
    /// mode. Callers with an <c>S102PortrayalCatalogue</c> can pass
    /// <c>ResolveColorScheme(mariner)</c> directly; defaults to
    /// <see cref="DynamicCoverageColorSchemes.CreateBathymetryScheme"/>.
    /// </summary>
    public CoverageColorScheme ColorScheme { get; init; } =
        DynamicCoverageColorSchemes.CreateBathymetryScheme();

    /// <summary>
    /// Active visualization mode: bathymetry bands or chart-difference anomaly
    /// shading. Defaults to <see cref="DynamicCoverageRenderMode.Bathymetry"/>.
    /// </summary>
    public DynamicCoverageRenderMode Mode { get; init; } = DynamicCoverageRenderMode.Bathymetry;

    /// <summary>
    /// Active ECDIS colour palette used to adapt anomaly colours and boundary
    /// accents across Day, Dusk, and Night displays. Defaults to
    /// <see cref="PaletteType.Day"/>.
    /// </summary>
    public PaletteType Palette { get; init; } = PaletteType.Day;

    /// <summary>
    /// Optional hillshade relief parameters applied to bathymetry tiles.
    /// <see langword="null"/> disables relief shading (default).
    /// </summary>
    public ReliefShading? ReliefShading { get; init; }

    /// <summary>
    /// Optional maximum age over which trailing observations fade from full
    /// opacity down to <see cref="MinAgeOpacity"/>. <see langword="null"/>
    /// disables age fading.
    /// </summary>
    public TimeSpan? MaxObservationAge { get; init; }

    /// <summary>
    /// Minimum opacity multiplier in <c>[0, 1]</c> reached once a cell's age
    /// equals or exceeds <see cref="MaxObservationAge"/>. Defaults to <c>0.35</c>.
    /// </summary>
    public float MinAgeOpacity { get; init; } = 0.35f;

    /// <summary>
    /// Draws a 1-cell contrasting perimeter along the edge of observed cells so
    /// live sensor bathymetry stays visually distinct from official S-102.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool DrawSwathBoundary { get; init; } = true;

    /// <summary>
    /// Colour used for the swath boundary when <see cref="DrawSwathBoundary"/>
    /// is enabled.
    /// </summary>
    public RgbaColor SwathBoundaryColor { get; init; } = new(0x00, 0xB8, 0xD4, 0xD8);

    /// <summary>
    /// Optional safety-contour depth in metres. When set in
    /// <see cref="DynamicCoverageRenderMode.Bathymetry"/> mode, localized
    /// isolines are traced per dirty tile via <see cref="IsolineTracer"/>.
    /// </summary>
    public double? SafetyContourMetres { get; init; }

    /// <summary>
    /// Stroke colour of traced localized safety contours.
    /// </summary>
    public RgbaColor SafetyContourColor { get; init; } = new(0x18, 0x18, 0x18, 0xEE);

    /// <summary>
    /// Reference depth provider (typically <c>d_charted + h</c> in metres,
    /// positive down) used in
    /// <see cref="DynamicCoverageRenderMode.ChartDifference"/> mode to compute
    /// <c>Δ = d_observed - d_reference</c>.
    /// </summary>
    public Func<GeoPosition, float?>? ReferenceDepthProvider { get; init; }

    /// <summary>
    /// Magnitude in metres at which a shoaler-than-charted discrepancy
    /// (<c>Δ &lt;= -AnomalyThresholdMetres</c>) triggers non-colour diagonal
    /// hatching in <see cref="DynamicCoverageRenderMode.ChartDifference"/> mode.
    /// Defaults to <c>0.5</c> m.
    /// </summary>
    public float AnomalyThresholdMetres { get; init; } = 0.5f;

    /// <summary>
    /// Optional UTC clock delegate used to compute cell observation ages for
    /// deterministic testing. Defaults to <see cref="DateTimeOffset.UtcNow"/>.
    /// </summary>
    public Func<DateTimeOffset>? Clock { get; init; }
}
