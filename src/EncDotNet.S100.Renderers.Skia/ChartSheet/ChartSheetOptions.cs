using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Renderers.Skia.ChartSheet;

/// <summary>
/// Configuration options for composing a traditional nautical paper-chart
/// surround (<see cref="ChartSheetRenderer"/>): graduated neatline border,
/// INT 1 dual-ring magenta compass rose, linear scale bar, and chart title block.
/// </summary>
public sealed record ChartSheetOptions
{
    /// <summary>
    /// Primary chart title printed in the title block (for example a harbour
    /// name or dataset title). When <see langword="null"/> or blank, the title
    /// block falls back to <see cref="ChartNumber"/> or <c>"NAUTICAL CHART"</c>.
    /// </summary>
    public string? Title { get; init; }

    /// <summary>
    /// Optional secondary subtitle printed beneath <see cref="Title"/> (for
    /// example edition and update information).
    /// </summary>
    public string? Subtitle { get; init; }

    /// <summary>
    /// Optional chart or cell identifier printed above the title (for example
    /// <c>"101AA00DS0022"</c>).
    /// </summary>
    public string? ChartNumber { get; init; }

    /// <summary>
    /// Optional natural scale denominator printed in the title block (for
    /// example <c>20000</c> for <c>1 : 20,000</c>). When <see langword="null"/>,
    /// the layout computes the physical scale denominator at the map's
    /// mid-latitude from the inner viewport and <see cref="Dpi"/>.
    /// </summary>
    public double? ScaleDenominator { get; init; }

    /// <summary>
    /// Projection label shown in the metadata block. Defaults to
    /// <c>"Mercator (WGS 84)"</c>.
    /// </summary>
    public string ProjectionLabel { get; init; } = "Mercator (WGS 84)";

    /// <summary>
    /// Horizontal geodetic datum label shown in the metadata block. Defaults to
    /// <c>"WGS 84"</c>.
    /// </summary>
    public string HorizontalDatum { get; init; } = "WGS 84";

    /// <summary>
    /// Optional vertical / sounding datum label (for example
    /// <c>"Mean lower low water"</c> or <c>"Lowest astronomical tide"</c>).
    /// </summary>
    public string? VerticalDatum { get; init; }

    /// <summary>
    /// Depth unit label shown in the metadata block. Defaults to
    /// <c>"Metres"</c>.
    /// </summary>
    public string DepthUnit { get; init; } = "Metres";

    /// <summary>
    /// Optional source or attribution note rendered at the foot of the title
    /// block.
    /// </summary>
    public string? SourceNote { get; init; }

    /// <summary>
    /// Optional magnetic variation in decimal degrees (east positive, west
    /// negative). When specified, the compass rose draws an inner Magnetic North
    /// ring rotated by this angle with a central variation annotation.
    /// </summary>
    public double? MagneticVariationDegrees { get; init; }

    /// <summary>
    /// Optional reference year for <see cref="MagneticVariationDegrees"/> (for
    /// example <c>2025</c>).
    /// </summary>
    public int? MagneticVariationYear { get; init; }

    /// <summary>
    /// Optional annual change in magnetic variation in arc-minutes per year
    /// (east positive, west negative, matching S-101
    /// <c>valueOfAnnualChangeInMagneticVariation</c>).
    /// </summary>
    public double? MagneticAnnualChangeArcMinutes { get; init; }

    /// <summary>
    /// Whether to draw the double-line INT 1 graduated latitude/longitude
    /// neatline border and DMS labels. Defaults to <see langword="true"/>.
    /// </summary>
    public bool ShowNeatline { get; init; } = true;

    /// <summary>
    /// Whether to draw the INT 1 magenta compass rose. Defaults to
    /// <see langword="true"/>.
    /// </summary>
    public bool ShowCompassRose { get; init; } = true;

    /// <summary>
    /// Whether to draw the INT 1 linear scale bar (nautical miles and
    /// metres/kilometres). Defaults to <see langword="true"/>.
    /// </summary>
    public bool ShowScaleBar { get; init; } = true;

    /// <summary>
    /// Whether to draw the nautical chart title and metadata block. Defaults to
    /// <see langword="true"/>.
    /// </summary>
    public bool ShowTitleBlock { get; init; } = true;

    /// <summary>
    /// Target print resolution in dots per inch used to compute the physical
    /// natural scale and PDF page dimensions. Defaults to <c>150</c>.
    /// </summary>
    public float Dpi { get; init; } = 150f;

    /// <summary>
    /// S-100 ambient lighting palette used to style the sheet paper, neatline
    /// ink, compass rose, and metadata card. Defaults to
    /// <see cref="PaletteType.Day"/>.
    /// </summary>
    public PaletteType Palette { get; init; } = PaletteType.Day;

    /// <summary>
    /// Corner placement for the compass rose. Defaults to
    /// <see cref="CompassRosePosition.Auto"/>.
    /// </summary>
    public CompassRosePosition CompassRosePosition { get; init; } = CompassRosePosition.Auto;

    /// <summary>
    /// Corner placement for the title block. Defaults to
    /// <see cref="TitleBlockPosition.Auto"/>.
    /// </summary>
    public TitleBlockPosition TitleBlockPosition { get; init; } = TitleBlockPosition.Auto;
}
