using EncDotNet.S100.Core;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.Pipelines.Portrayal;

/// <summary>
/// One row of a sub-layer's legend: a glyph and its label. A viewer shows a
/// sub-layer's legend (<see cref="CoverageSubLayerBase.Legend"/>,
/// <see cref="VectorSubLayer.Legend"/>) under its layer stack entry; the
/// renderers don't draw legends.
/// </summary>
/// <remarks>
/// <para>
/// A row is one of four kinds:
/// </para>
/// <list type="bullet">
///   <item><see cref="SwatchLegendEntry"/>: a colour swatch, optionally outlined (a colour band, an area).</item>
///   <item><see cref="SymbolLegendEntry"/>: a point symbol (a cyclone class symbol).</item>
///   <item><see cref="LineLegendEntry"/>: a sample of a line style, with any symbols along it (a front).</item>
///   <item><see cref="FillLegendEntry"/>: an area fill pattern tiled in a swatch (a dredged area).</item>
/// </list>
/// <para>
/// Every colour and symbol in a row is already resolved against the palette
/// the sub-layer was drawn in, so a viewer draws the row as it is and gets a
/// new legend when the palette changes. The portrayal toolkit's
/// <c>LegendBuilder</c> builds rows from the same tokens, symbols and line
/// styles the portrayal draws with.
/// </para>
/// </remarks>
/// <param name="Label">
/// The row's label in English, e.g. <c>"Cold front"</c>, which also names the row
/// to a tool; <see cref="LabelText"/> is what a user reads.
/// </param>
public abstract record LegendEntry(string Label)
{
    /// <summary>
    /// The label as a text that can be asked for in another language; also the
    /// row's accessible name. <see cref="Label"/> as it is for a row whose
    /// label comes from a catalogue or has no words of its own.
    /// </summary>
    public LocalizableText LabelText { get; init; } = LocalizableText.Literal(Label);

    /// <summary>
    /// The feature catalogue code of the feature type the row stands for
    /// (<c>"NavwarnPart"</c>), when the product's legend says it; the viewer
    /// makes the row a Chart reference term. <see langword="null"/> (the
    /// default) for a row that names no one feature type.
    /// </summary>
    public string? FeatureType { get; init; }

    /// <summary>
    /// The index of the band the row stands for in its sub-layer's colour or
    /// symbol scheme (<see cref="CoverageColorScheme.Bands"/>,
    /// <see cref="CoverageSymbolScheme.Bands"/>), lowest first, so a viewer
    /// finds a picked value's row by the band it falls in rather than by the
    /// row's text, which may add the band's range (S-102's "Shallow water,
    /// 0–30 m"). <see langword="null"/> (the default) for a row that is no
    /// band of a ramp.
    /// </summary>
    public int? Band { get; init; }

    /// <summary>
    /// The legend of a colour scheme: one swatch per band, lowest first, with
    /// its <see cref="Band"/>, or empty when any band has no <see cref="ColorBand.Label"/> (a legend with
    /// gaps would mislead).
    /// </summary>
    /// <param name="scheme">The colour scheme, with colours already resolved.</param>
    public static IReadOnlyList<LegendEntry> FromScheme(CoverageColorScheme scheme)
    {
        ArgumentNullException.ThrowIfNull(scheme);
        var entries = new LegendEntry[scheme.Bands.Count];
        for (int i = 0; i < entries.Length; i++)
        {
            var band = scheme.Bands[i];
            if (string.IsNullOrWhiteSpace(band.Label))
                return [];
            entries[i] = new SwatchLegendEntry(band.Color, band.LabelText ?? LocalizableText.Literal(band.Label)) { Band = i };
        }

        return entries;
    }

    /// <summary>A label's English, for a row made with a <see cref="LocalizableText"/>.</summary>
    /// <param name="label">The label.</param>
    private protected static string English(LocalizableText label)
    {
        ArgumentNullException.ThrowIfNull(label);
        return label.ToString();
    }
}

/// <summary>
/// A legend row with a colour swatch: a band of a colour fill, e.g.
/// <c>#BDB2E3</c> and <c>"2–2.5 m"</c>, or an area with its outline, e.g. a
/// cyclone's 34 kt wind area.
/// </summary>
/// <param name="Color">The fill colour as a hex string (<c>#RRGGBB</c> or <c>#AARRGGBB</c>).</param>
/// <param name="Label">The row's label, e.g. <c>"Force 3, 7–10 kn"</c>.</param>
public sealed record SwatchLegendEntry(string Color, string Label) : LegendEntry(Label)
{
    /// <summary>A swatch row with a translatable label.</summary>
    /// <param name="color">The fill colour as a hex string.</param>
    /// <param name="label">The row's label.</param>
    public SwatchLegendEntry(string color, LocalizableText label) : this(color, English(label)) => LabelText = label;

    /// <summary>
    /// The area's outline, drawn round the swatch, or <see langword="null"/>
    /// (the default) for a plain band swatch.
    /// </summary>
    public LegendLineSample? Outline { get; init; }
}

/// <summary>A legend row with a point symbol, e.g. a hurricane symbol and <c>"Hurricane, typhoon"</c>.</summary>
/// <param name="Svg">
/// The symbol's SVG with its palette classes already resolved to colours, as
/// <c>SvgProcessor.Process</c> leaves it. The viewer fits it to the glyph box.
/// </param>
/// <param name="Label">The row's label.</param>
public sealed record SymbolLegendEntry(string Svg, string Label) : LegendEntry(Label)
{
    /// <summary>A symbol row with a translatable label.</summary>
    /// <param name="svg">The symbol's SVG, palette classes resolved.</param>
    /// <param name="label">The row's label.</param>
    public SymbolLegendEntry(string svg, LocalizableText label) : this(svg, English(label)) => LabelText = label;

    /// <summary>
    /// The portrayal catalogue's name for the symbol (<c>"BOYCAN01"</c>), when
    /// the row shows one catalogue symbol, as a catalogue key's rows do; the
    /// viewer makes the row a Chart reference term. <see langword="null"/>
    /// (the default) for a symbol drawn for the legend alone.
    /// </summary>
    public string? SymbolName { get; init; }
}

/// <summary>A legend row with a short sample of a line style, e.g. a cold front's line and pips.</summary>
/// <param name="Line">The line sample.</param>
/// <param name="Label">The row's label.</param>
public sealed record LineLegendEntry(LegendLineSample Line, string Label) : LegendEntry(Label)
{
    /// <summary>A line row with a translatable label.</summary>
    /// <param name="line">The line sample.</param>
    /// <param name="label">The row's label.</param>
    public LineLegendEntry(LegendLineSample line, LocalizableText label) : this(line, English(label)) => LabelText = label;

    /// <summary>
    /// The portrayal catalogue's name for the line style
    /// (<c>"NavigationalWarningFeaturePartLine"</c>), when the row shows one
    /// catalogue line style; the viewer makes the row a Chart reference term.
    /// <see langword="null"/> (the default) for a line drawn for the legend alone.
    /// </summary>
    public string? LineStyleName { get; init; }
}

/// <summary>
/// A legend row with an area fill pattern, e.g. the dredged area pattern
/// (<c>DRGARE01</c>) and <c>"Dredged area"</c>: the pattern symbol tiled in a
/// swatch.
/// </summary>
/// <param name="Fill">The fill pattern.</param>
/// <param name="Label">The row's label.</param>
public sealed record FillLegendEntry(LegendFillPattern Fill, string Label) : LegendEntry(Label)
{
    /// <summary>A fill row with a translatable label.</summary>
    /// <param name="fill">The fill pattern.</param>
    /// <param name="label">The row's label.</param>
    public FillLegendEntry(LegendFillPattern fill, LocalizableText label) : this(fill, English(label)) => LabelText = label;

    /// <summary>
    /// The portrayal catalogue's name for the area fill (<c>"DRGARE01"</c>),
    /// when the row shows one catalogue area fill; the viewer makes the row a
    /// Chart reference term. <see langword="null"/> (the default) for a fill
    /// drawn for the legend alone.
    /// </summary>
    public string? AreaFillName { get; init; }

    /// <summary>
    /// The colour of an edge round the fill as a hex string, or
    /// <see langword="null"/> (the default). With an edge the glyph is an
    /// inset area patch, a rounded square with the pattern clipped inside it
    /// and edged in this colour, as Chart reference shows a colour-fill
    /// feature type (#1682); without one the fill fills the glyph box, as the
    /// Legend shows it.
    /// </summary>
    public string? Edge { get; init; }
}

/// <summary>
/// An area fill resolved for a legend (S-100 Part 9 area fills): a symbol
/// repeated over a lattice of two vectors, and any background colour, with
/// colours and the symbol resolved against one palette. Lengths are in
/// millimetres on the S-100 display surface.
/// </summary>
public sealed record LegendFillPattern
{
    /// <summary>
    /// The repeated symbol's SVG with its palette classes resolved, or
    /// <see langword="null"/> for a fill without a pattern.
    /// </summary>
    public string? Svg { get; init; }

    /// <summary>
    /// The fill's background colour as a hex string, or <see langword="null"/>
    /// for a pattern on a transparent background (the chart shows through).
    /// </summary>
    public string? Color { get; init; }

    /// <summary>The first lattice vector's x component: the spacing of the symbols along a row.</summary>
    public double V1X { get; init; }

    /// <summary>The first lattice vector's y component.</summary>
    public double V1Y { get; init; }

    /// <summary>The second lattice vector's x component: how far each row is shifted from the one before.</summary>
    public double V2X { get; init; }

    /// <summary>The second lattice vector's y component: the spacing of the rows.</summary>
    public double V2Y { get; init; }
}

/// <summary>
/// A line style resolved for a legend: pen, dashes and the symbols repeated
/// along it, all in millimetres on the S-100 display surface, with colours and
/// symbols resolved against one palette.
/// </summary>
public sealed record LegendLineSample
{
    /// <summary>The pen colour as a hex string.</summary>
    public required string Color { get; init; }

    /// <summary>The pen width in millimetres; 0 for a line drawn by its symbols only.</summary>
    public double Width { get; init; }

    /// <summary>
    /// The dashes as (start, length) pairs in millimetres within each
    /// <see cref="IntervalLength"/>, or empty for a solid line.
    /// </summary>
    public IReadOnlyList<(double Start, double Length)> Dashes { get; init; } = [];

    /// <summary>
    /// The length in millimetres of the pattern the dashes and symbols repeat
    /// over; 0 for a plain solid line.
    /// </summary>
    public double IntervalLength { get; init; }

    /// <summary>The symbols placed in each interval.</summary>
    public IReadOnlyList<LegendLineSymbol> Symbols { get; init; } = [];

    /// <summary>
    /// A plain line sample from a screen-space pen: width and dash pattern in
    /// device-independent pixels, converted to millimetres (one pixel is
    /// 0.32 mm, the S-100 display pixel).
    /// </summary>
    /// <param name="color">The pen colour.</param>
    /// <param name="width">The pen width in device-independent pixels.</param>
    /// <param name="dashPattern">Alternating dash and gap lengths in device-independent pixels; empty for a solid line.</param>
    public static LegendLineSample FromPixels(RgbaColor color, double width, IReadOnlyList<double> dashPattern)
    {
        ArgumentNullException.ThrowIfNull(dashPattern);
        const double millimetresPerPixel = 0.32;
        var dashes = new List<(double Start, double Length)>();
        double position = 0;
        for (int i = 0; i + 1 < dashPattern.Count; i += 2)
        {
            dashes.Add((position * millimetresPerPixel, dashPattern[i] * millimetresPerPixel));
            position += dashPattern[i] + dashPattern[i + 1];
        }

        return new LegendLineSample
        {
            Color = color.ToHex(),
            Width = width * millimetresPerPixel,
            Dashes = dashes,
            IntervalLength = dashes.Count == 0 ? 0 : position * millimetresPerPixel,
        };
    }
}

/// <summary>A symbol a <see cref="LegendLineSample"/> places along its line.</summary>
/// <param name="Svg">The symbol's SVG, palette classes resolved.</param>
/// <param name="Position">Its distance from the start of each interval, in millimetres.</param>
/// <param name="Rotation">Its clockwise rotation relative to the line, in degrees; 180 puts it on the other side.</param>
/// <param name="PivotRelativeX">
/// The pivot's offset from the symbol's centre as a fraction of its width (+x:
/// pivot left of centre), as a renderer's resolved symbol carries it.
/// </param>
/// <param name="PivotRelativeY">
/// The pivot's offset from the symbol's centre as a fraction of its height (+y:
/// pivot above centre).
/// </param>
public sealed record LegendLineSymbol(
    string Svg,
    double Position,
    double Rotation,
    double PivotRelativeX,
    double PivotRelativeY);
