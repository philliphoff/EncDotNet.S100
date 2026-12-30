using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100;

/// <summary>
/// Options controlling a multi-layer composite render (the
/// <c>IReadOnlyList&lt;S100Layer&gt;</c> overload of
/// <see cref="IS100DatasetRenderer{TResult}"/>). Mirrors
/// <see cref="S100RendererOptions"/> but adds an optional explicit shared
/// viewport and mariner settings — the two cross-dataset concerns a composite
/// introduces over a single-dataset render.
/// </summary>
public sealed class S100CompositeOptions
{
    /// <summary>Output image width in pixels. Default 1024. Ignored when <see cref="Viewport"/> is set.</summary>
    public int Width { get; init; } = 1024;

    /// <summary>Output image height in pixels. Default 1024. Ignored when <see cref="Viewport"/> is set.</summary>
    public int Height { get; init; } = 1024;

    /// <summary>
    /// Image pixels per viewport pixel. <see cref="Width"/>, <see cref="Height"/>
    /// and the viewport are device-independent; a density of 2 renders the same
    /// view as an image twice as wide and tall, with symbols, text and lines
    /// twice as many pixels across, as a HiDPI display does. Default 1.
    /// </summary>
    public double PixelDensity { get; init; } = 1.0;

    /// <summary>Colour palette (Day/Dusk/Night). Default <see cref="PaletteType.Day"/>.</summary>
    public PaletteType Palette { get; init; } = PaletteType.Day;

    /// <summary>
    /// Visual portrayal theme for S-101 and S-57 charts (<see cref="Pipelines.ChartTheme.Ecdis"/>
    /// or <see cref="Pipelines.ChartTheme.PaperChart"/>). Default <see cref="Pipelines.ChartTheme.Ecdis"/>.
    /// </summary>
    public ChartTheme ChartTheme { get; init; } = ChartTheme.Ecdis;

    /// <summary>Global symbol scale factor. Default 1.0.</summary>
    public double SymbolScale { get; init; } = 1.0;

    /// <summary>Global text scale factor. Default 1.0.</summary>
    public double TextScale { get; init; } = 1.0;

    /// <summary>
    /// Zero-based time-step index for time-aware products (S-104, S-111); clamped
    /// to each dataset's available range and ignored by static products. Default 0.
    /// </summary>
    public int TimeStep { get; init; }

    /// <summary>
    /// Background fill colour. When <c>null</c>, an opaque white background is used.
    /// </summary>
    public RgbaColor? Background { get; init; }

    /// <summary>
    /// Drawing-instruction categories (areas, lines, points, text) to suppress
    /// from every layer in the composite. Applied globally — the same suppression
    /// is passed to each layer's portrayal pipeline. Default
    /// <see cref="DrawingInstructionCategory.None"/>.
    /// </summary>
    public DrawingInstructionCategory HiddenCategories { get; init; }
        = DrawingInstructionCategory.None;

    /// <summary>
    /// Explicit shared viewport for all layers. When <c>null</c> the compositor
    /// computes the union extent of every layer and fits a
    /// <see cref="Width"/> × <see cref="Height"/> viewport to it. When supplied,
    /// the viewport's own pixel dimensions win over <see cref="Width"/> /
    /// <see cref="Height"/>, and a non-zero
    /// <see cref="Pipelines.Viewport.RotationDegrees"/> turns the chart about the
    /// image centre with labels kept upright.
    /// </summary>
    public Viewport? Viewport { get; init; }

    /// <summary>
    /// Mariner settings fed both to each layer's portrayal pipeline and to the
    /// S-98 inter-product rule engine (e.g. the safety-contour used by the
    /// R-101-102-B depth-suppression exception, MSC.232(82) §5.8). When
    /// <c>null</c>, <see cref="MarinerSettings.Default"/> is used.
    /// </summary>
    public MarinerSettings? Mariner { get; init; }

    /// <summary>
    /// Basemap composited beneath every chart layer (issue #411). When
    /// <see cref="BasemapKind.Offline"/>, the bundled Natural Earth 1:10m land
    /// layer is drawn bottom-most against the shared viewport. Default
    /// <see cref="BasemapKind.None"/> (no basemap; output unchanged).
    /// </summary>
    public BasemapKind Basemap { get; init; } = BasemapKind.None;

    /// <summary>
    /// Optional spec-native portrayal display-mode id (S-100 Part 9 §11.7)
    /// applied to every layer in the composite; only catalogues declaring the
    /// mode react (e.g. an S-411 sea-ice layer selecting concentration,
    /// stage-of-development or navigational, issue #416). <c>null</c> keeps each
    /// catalogue's default mode.
    /// </summary>
    public string? DisplayModeId { get; init; }

    /// <summary>
    /// Cross-spec ECDIS display settings applied to every layer in the
    /// composite — the display <em>category</em> (DisplayBase / Standard /
    /// OtherInformation / All), per-spec hidden viewing groups, and hidden
    /// display planes (S-100 Part 9 §11.6-11.7). When <c>null</c> every layer
    /// renders unfiltered (equivalent to
    /// <see cref="EncDotNet.S100.Datasets.Pipelines.EcdisDisplayCategory.All"/>
    /// with nothing hidden). A per-spec entry in
    /// <see cref="EcdisDisplaySettings.ActiveDisplayModes"/> wins over
    /// <see cref="DisplayModeId"/> for the layer of that spec, matching the
    /// single-dataset <see cref="EncDotNet.S100.Datasets.Pipelines.MapPresentationState.ApplyTo"/>
    /// projection.
    /// </summary>
    public EcdisDisplaySettings? EcdisDisplay { get; init; }
}
