using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using Mapsui;
using Mapsui.Layers;

namespace EncDotNet.S100.Renderers.Mapsui;

/// <summary>
/// Result of converting a dataset processor's Mapsui-free portrayal output
/// (<c>IVectorPortrayalSource</c> / <c>ICoveragePortrayalSource</c>) into
/// Mapsui layers. Produced by <see cref="MapsuiDatasetRenderer"/>.
/// </summary>
/// <remarks>
/// This type is owned by the Mapsui renderer because it carries Mapsui
/// <see cref="ILayer"/> and <see cref="MRect"/> types.
/// </remarks>
public sealed class MapsuiDatasetResult
{
    /// <summary>The Mapsui layers to draw, in paint order.</summary>
    public required IReadOnlyList<ILayer> Layers { get; init; }

    /// <summary>The dataset's EPSG:3857 extent.</summary>
    public required MRect Extent { get; init; }

    /// <summary>Human-readable status line describing the dataset.</summary>
    public required string Info { get; init; }

    /// <summary>The product specification (name + edition) of the rendered dataset.</summary>
    public required SpecRef Spec { get; init; }

    /// <summary>
    /// Optional stable per-layer keys for the viewer's per-sub-layer
    /// disclosure UI, parallel by index to <see cref="Layers"/>. Processors
    /// that emit more than one sub-layer (e.g. S-101 areas + line work,
    /// S-111 colour band + arrows) populate this so the UI can show
    /// per-sub-layer toggles; single-layer products leave it null. When
    /// non-null, the list length must match <see cref="Layers"/>.
    /// </summary>
    public IReadOnlyList<string>? LayerNames { get; init; }

    /// <summary>
    /// S-98 cross-dataset stack metadata, parallel by index to
    /// <see cref="Layers"/> when supplied (every entry's
    /// <see cref="LayerStackEntry.Layer"/> appears in <see cref="Layers"/>
    /// exactly once and at the same index). A host compositor can pump every
    /// loaded dataset's entries through
    /// <see cref="LayerStackBuilder"/> to compute the global paint order
    /// across products (S-98 Annex A §4.4.1; S-98 Main §9.2.1).
    /// </summary>
    public IReadOnlyList<LayerStackEntry>? StackEntries { get; init; }

    /// <summary>
    /// The rendered dataset's coarsest intended display-scale denominator when
    /// derived from the dataset's own content rather than an exchange-set
    /// <c>CATALOG.XML</c> (S-101 in-file <c>DataCoverage.minimumDisplayScale</c>,
    /// FC §3.1.1; S-57 compilation scale or largest feature <c>SCAMIN</c>). The
    /// map session uses this as the whole-cell zoom-out window
    /// (<c>ApplyCellScaleWindow</c>) when no catalogue value is available, so a
    /// standalone-loaded cell hides — with its extent border — when zoomed out
    /// past its scale band, matching the exchange-set behaviour. Null when the
    /// product carries no cell-wide scale.
    /// </summary>
    public int? CellMinimumDisplayScale { get; init; }

    /// <summary>
    /// The rendered cell's compilation (optimum) scale denominator, used to rank
    /// it against overlapping cells for overlap suppression (S-57 DSPM
    /// compilation scale, Appendix B.1 §7.3.1.1). Null ranks the cell by
    /// <see cref="CellMinimumDisplayScale"/> (or the catalogue window) instead.
    /// Mirrors <c>VectorPortrayalResult.CellCompilationScale</c>.
    /// </summary>
    public int? CellCompilationScale { get; init; }

    /// <summary>
    /// The rendered cell's finest intended display scale denominator (S-101
    /// <c>DataCoverage.maximumDisplayScale</c>), the tie-break between
    /// overlapping cells of the same minimum display scale. Mirrors
    /// <c>VectorPortrayalResult.CellMaximumDisplayScale</c>.
    /// </summary>
    public int? CellMaximumDisplayScale { get; init; }

    /// <summary>
    /// The rendered cell's optimum display scale denominator (S-101
    /// <c>DataCoverage.optimumDisplayScale</c>, FC §3.1.1), which ranks a cell
    /// that has neither a compilation scale nor a minimum display scale, such
    /// as an S-101 cell converted from S-57 (S-65 Annex B §2.2.6). Mirrors
    /// <c>VectorPortrayalResult.CellOptimumDisplayScale</c>.
    /// </summary>
    public int? CellOptimumDisplayScale { get; init; }

    /// <summary>
    /// How far out (scale denominator) a cell with no
    /// <see cref="CellMinimumDisplayScale"/> keeps hiding coarser overlapping
    /// cells. Mirrors <c>VectorPortrayalResult.CellOverlapCutoffScale</c>.
    /// </summary>
    public int? CellOverlapCutoffScale { get; init; }

    /// <summary>
    /// The rendered cell's declared data-coverage footprint in EPSG:3857
    /// (Web Mercator), projected from the processor's EPSG:4326
    /// <c>DataCoverage</c> polygons (S-101 FC §3.1.1; S-57 <c>M_COVR</c>). The
    /// map session unions the footprints of finer, overlapping
    /// in-band cells and clips this cell to its coverage minus that union,
    /// suppressing coarse-under-fine overdraw for overlapping multi-scale ENC
    /// cells (issue #438 Phase 2). Null when the cell declares no usable
    /// coverage geometry.
    /// </summary>
    public NetTopologySuite.Geometries.Geometry? CoverageGeometry { get; init; }

    /// <summary>
    /// For a vector cell drawn through tiled layers, each layer's scene and
    /// tile disk namespace, in <see cref="Layers"/> order, so the host can
    /// store the cell's scene (map rendering slice 11; see
    /// <see cref="StoredCellScene.TryCreate"/>). Null when a layer can't be
    /// stored, or when every layer was reused from a stored scene.
    /// </summary>
    public IReadOnlyList<StoredSceneLayer>? SceneLayers { get; init; }

    /// <summary>
    /// The number of <see cref="Layers"/> reused from layers a stored scene
    /// put on the map, rather than built from the portrayal.
    /// </summary>
    public int ReusedStoredLayers { get; init; }

    /// <summary>
    /// The pick report of the features as this render drew them
    /// (<see cref="Datasets.Pipelines.Portrayal.VectorPortrayalResult.DrawnFeatures"/>).
    /// The map session picks through it, so a pick reports what its own map
    /// drew. Null when the product's report doesn't depend on the render, or
    /// the layers came from a stored scene.
    /// </summary>
    public Datasets.Pipelines.Portrayal.IDrawnFeatureInfoSource? DrawnFeatures { get; init; }
}
