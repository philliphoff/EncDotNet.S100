using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.Datasets.Pipelines.Portrayal;

/// <summary>
/// A Mapsui-free feature tag attached to a built vector feature so the
/// S-98 cross-dataset suppression rules can filter without re-running
/// portrayal (R-101-102-B, S-98 Annex A §8.4.1). The Mapsui renderer
/// copies these onto each <c>IFeature</c> after building the layer.
/// </summary>
/// <param name="FeatureType">The S-100 Part 5 feature-type code.</param>
/// <param name="DepthContourValue">
/// For <c>DepthContour</c> features, the numeric VALDCO depth value
/// (preserves the safety-contour exception); otherwise <see langword="null"/>.
/// </param>
public readonly record struct VectorFeatureTag(string FeatureType, object? DepthContourValue);

/// <summary>
/// The Mapsui-free result of building a vector dataset's portrayal —
/// everything the Mapsui renderer needs to construct the dataset's
/// layers and place them in the S-98 cross-dataset stack, with no
/// Mapsui type crossing the seam.
/// </summary>
/// <remarks>
/// Produced under the processor's render gate as an immutable snapshot:
/// the resolver delegates close over a pre-warmed, palette-resolved asset
/// snapshot, and the instruction slices, palette, and geometry provider do
/// not read mutable portrayal-catalogue state. The result is therefore safe
/// to convert to Mapsui layers in another assembly.
/// </remarks>
public sealed class VectorPortrayalResult
{
    /// <summary>The vector sub-layers to build, in producer order.</summary>
    public required IReadOnlyList<VectorSubLayer> SubLayers { get; init; }

    /// <summary>The resolved colour palette (immutable snapshot).</summary>
    public required ColorPalette Palette { get; init; }

    /// <summary>The geometry provider resolving feature references to geometry.</summary>
    public required IFeatureGeometryProvider GeometryProvider { get; init; }

    /// <summary>The product specification name (e.g. <c>"S-101"</c>).</summary>
    public required string Product { get; init; }

    /// <summary>The product specification (name + edition) of the dataset.</summary>
    public required SpecRef Spec { get; init; }

    /// <summary>
    /// Stable identifier for the source dataset (typically the file name).
    /// Used as the S-98 stack tiebreaker and suppression join key.
    /// </summary>
    public required string SourceDatasetId { get; init; }

    /// <summary>
    /// A content identity of everything that shapes this dataset's portrayal
    /// beyond the drawing instructions themselves: at least a hash of the
    /// dataset's bytes (with any applied updates), plus the catalogue identity
    /// where the processor knows it. Unlike <see cref="SourceDatasetId"/>, it
    /// changes when a dataset is re-issued under the same name, and differs
    /// between same-named or same-shaped datasets.
    /// </summary>
    /// <remarks>
    /// The Mapsui renderer folds it into the warm tile disk-cache namespace.
    /// The drawing instructions carry feature references and styles but not
    /// geometry, so this is what keeps two datasets with structurally
    /// identical instructions from sharing tiles. When <see langword="null"/>,
    /// the dataset's layers bypass the disk cache.
    /// </remarks>
    public string? ContentScope { get; init; }

    /// <summary>Human-readable status line describing the dataset.</summary>
    public required string Info { get; init; }

    /// <summary>Symbol scale factor applied by the renderer.</summary>
    public double SymbolScale { get; init; } = 1.0;

    /// <summary>Text scale factor applied by the renderer.</summary>
    public double TextScale { get; init; } = 1.0;

    /// <summary>
    /// Resolves an SVG symbol name to its SVG content (or null). Closes over
    /// the pre-warmed, palette-resolved symbol snapshot.
    /// </summary>
    public Func<string, string?>? SymbolProvider { get; init; }

    /// <summary>
    /// Resolves an SVG symbol name to what it shows, from the portrayal
    /// catalogue's description (<see cref="SvgSymbol.Title"/>), or null. A
    /// legend of the symbols drawn labels its rows with it.
    /// </summary>
    public Func<string, string?>? SymbolTitleProvider { get; init; }

    /// <summary>
    /// Resolves an SVG symbol name to the symbol as parsed vector geometry
    /// (<see cref="SvgSymbol.Geometry"/>: paths, circles and palette-token
    /// colours), or null. Covers the same symbols as
    /// <see cref="SymbolProvider"/>, from the same catalogue records, so a
    /// renderer that draws symbols natively need not parse SVG.
    /// </summary>
    public Func<string, SymbolGeometry?>? SymbolGeometryProvider { get; init; }

    /// <summary>
    /// Every symbol the portrayal catalogue defines, not only those this
    /// dataset uses (which <see cref="SymbolProvider"/> and
    /// <see cref="SymbolGeometryProvider"/> cover), so a renderer can build
    /// one complete symbol style and reuse it across datasets. Symbols load
    /// only when asked for; the normal render path never touches it. Null
    /// for products without a symbol catalogue.
    /// </summary>
    public CatalogueSymbolSet? CatalogueSymbols { get; init; }

    /// <summary>Resolves a line-style name to its resolved style (or null).</summary>
    public Func<string, LineStyle?>? LineStyleProvider { get; init; }

    /// <summary>Resolves an area-fill name to its resolved fill (or null).</summary>
    public Func<string, AreaFill?>? AreaFillProvider { get; init; }

    /// <summary>
    /// Optional stable per-sub-layer keys for the viewer's disclosure UI,
    /// parallel by index to <see cref="SubLayers"/>. When null the renderer
    /// derives them from each sub-layer's <see cref="VectorSubLayer.LayerKey"/>.
    /// </summary>
    public IReadOnlyList<string>? LayerNames { get; init; }

    /// <summary>
    /// S-101 feature tags keyed by feature id, copied onto built features so
    /// S-98 depth-feature suppression can run without re-portrayal. Null /
    /// empty for products that need no tagging.
    /// </summary>
    public IReadOnlyDictionary<long, VectorFeatureTag>? FeatureTags { get; init; }

    /// <summary>
    /// The pick report of the features as this render drew them: drawing
    /// priorities and any change the render made, such as an S-101 water
    /// level adjustment (S-98 Appendix D-3). Null when the product's pick
    /// report doesn't depend on the render; a host then asks the processor.
    /// </summary>
    public IDrawnFeatureInfoSource? DrawnFeatures { get; init; }

    /// <summary>
    /// The distinct time intervals of this render's drawing instructions
    /// before the time filter (S-100 Part 9 <c>timeValid</c>); empty when none
    /// is date-dependent.
    /// </summary>
    public IReadOnlyList<PortrayalTimeInterval> PortrayalTimeIntervals { get; init; } = [];

    /// <summary>
    /// The most-permissive (largest) <c>DataCoverage.minimumDisplayScale</c>
    /// denominator across the cell, or null when no out-of-scale-band cap
    /// applies (e.g. the mariner's IgnoreScaleMinimum is set, or no usable
    /// value is present). The Mapsui renderer multiplies this by its
    /// denominator-to-resolution constant and clamps the styles of any
    /// sub-layer with <see cref="VectorSubLayer.ApplyOutOfBandCap"/> set.
    /// </summary>
    public int? OutOfBandMinDisplayScale { get; init; }

    /// <summary>
    /// Whether the product's datasets are sparse overlays, such as S-421
    /// routes, that a renderer may draw directly every frame rather than
    /// through cached tiles. Many such datasets are often shown at once, so the
    /// per-dataset cost of tiling outweighs the drawing. A hint: a renderer
    /// still tiles a dataset too dense to draw each frame.
    /// </summary>
    public bool PreferLiveDrawing { get; init; }

    /// <summary>
    /// The cell's coarsest (largest-denominator) intended display scale, used
    /// as the whole-cell zoom-out window when no exchange-set
    /// <c>CATALOG.XML</c> supplied one (S-101 FC §3.1.1
    /// <c>DataCoverage.minimumDisplayScale</c>). Unlike
    /// <see cref="OutOfBandMinDisplayScale"/> — which is mariner-gated and
    /// applied per-feature to line-work only — this value is left ungated so
    /// the viewer can apply its own <c>IgnoreScaleMinimum</c> gate and clamp
    /// the <em>whole</em> cell (area fills included). S-101 populates it from
    /// the coarsest in-file <c>DataCoverage.minimumDisplayScale</c> (FC §3.1.1);
    /// S-57 populates it from the larger of the DSPM compilation scale (CSCL,
    /// S-57 Appendix B.1 §7.3.1.1) and the cell's largest feature
    /// <c>SCAMIN</c>. Null when the dataset carries no usable cell-wide scale
    /// (e.g. no <c>DataCoverage</c> band or no CSCL present).
    /// </summary>
    public int? CellMinimumDisplayScale { get; init; }

    /// <summary>
    /// The cell's compilation (optimum) scale denominator, used to rank it
    /// against overlapping cells — a smaller denominator is the finer cell,
    /// which suppresses coarser overlaps and paints above them. S-57
    /// populates it from the DSPM compilation scale (CSCL, S-57 Appendix B.1
    /// §7.3.1.1; the S-101 optimum display scale per S-65 Annex B §2.1.6).
    /// When <see langword="null"/>, consumers rank by
    /// <see cref="CellMinimumDisplayScale"/> instead (the S-101 behaviour).
    /// </summary>
    public int? CellCompilationScale { get; init; }

    /// <summary>
    /// The cell's finest (smallest-denominator) intended display scale (S-101
    /// FC §3.1.1 <c>DataCoverage.maximumDisplayScale</c>). Breaks ties between
    /// overlapping cells ranked by the same <see cref="CellMinimumDisplayScale"/>
    /// (see <c>CellScaleRanking</c>). Null when the cell declares none or is
    /// ranked by <see cref="CellCompilationScale"/>.
    /// </summary>
    public int? CellMaximumDisplayScale { get; init; }

    /// <summary>
    /// The cell's optimum display scale denominator: the smallest
    /// <c>DataCoverage.optimumDisplayScale</c> it declares (S-101 FC §3.1.1).
    /// Consumers rank the cell by it only when it has neither a
    /// <see cref="CellCompilationScale"/> nor a <see cref="CellMinimumDisplayScale"/>
    /// (see <c>CellScaleRanking</c>): an S-101 cell converted from S-57 carries
    /// its compilation scale here and no minimum display scale (S-65 Annex B
    /// §2.2.6), so it ranks against overlapping cells as its S-57 original
    /// does. Null when the cell declares none.
    /// </summary>
    public int? CellOptimumDisplayScale { get; init; }

    /// <summary>
    /// The coarsest scale denominator at which the cell still hides coarser
    /// overlapping cells, for a cell with no <see cref="CellMinimumDisplayScale"/>
    /// (whose cutoff is that window). An S-101 cell converted from S-57 has no
    /// window and keeps drawing at every scale, so it sets this to the larger
    /// of its optimum display scale and its largest feature <c>scaleMinimum</c>:
    /// the window its S-57 original has (S-65 Annex B §2.2.6). Past it the
    /// cell's own detail is gone, and the coarser cell shows in full. Null
    /// falls back to the cell's rank scale (see <c>OverlapSuppressionCell</c>).
    /// It never hides the cell itself.
    /// </summary>
    public int? CellOverlapCutoffScale { get; init; }

    /// <summary>
    /// The cell's declared data-coverage polygons in EPSG:4326 (lat/lon),
    /// resolved from its <c>DataCoverage</c> surface features (S-101 FC §3.1.1;
    /// the S-57 <c>M_COVR</c> meta-object translated to <c>DataCoverage</c>).
    /// Drives cross-cell scale-band overlap suppression (issue #438 Phase 2):
    /// the renderer projects these to EPSG:3857 so a coarser cell can be
    /// clipped to its coverage minus the union of finer overlapping cells'
    /// coverage. Empty when the cell declares no usable coverage geometry.
    /// </summary>
    public IReadOnlyList<CoverageArea> CoverageAreas { get; init; } = [];

    /// <summary>
    /// Optional pre-padded geographic extent (lat / lon) that is used
    /// <em>verbatim</em> as the dataset's extent — taking precedence over the
    /// built layers' union. Products that compute their extent from raw feature
    /// geometry rather than the rendered layer (e.g. the GML XSLT products via
    /// <c>ComputeGeographicExtent</c>) set this. When null the renderer derives
    /// the extent from the built layers' union (falling back to
    /// <see cref="FallbackGeographicExtent"/> if that union is empty).
    /// </summary>
    public GeographicBounds? GeographicExtent { get; init; }

    /// <summary>
    /// Optional pre-padded geographic extent (lat / lon) used only as a
    /// <em>fallback</em> when the built layers' union is empty. Products that
    /// prefer the rendered layer's own extent but still need a padded geometry
    /// extent when the layer reports none (e.g. S-131, whose base behaviour was
    /// <c>layer.Extent ?? ComputeExtent()</c>) set this instead of
    /// <see cref="GeographicExtent"/>.
    /// </summary>
    public GeographicBounds? FallbackGeographicExtent { get; init; }
}
