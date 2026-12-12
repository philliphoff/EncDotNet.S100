using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.Portrayals.Application;

/// <summary>
/// Builds the S-100 Part 9 drawing instructions of a portrayal defined in
/// code: point symbols, text, simple and complex lines, and areas. The
/// builder carries what a catalogue rule would set before its drawing commands
/// (viewing group, drawing priority, display plane and scale limits) and
/// stamps them on every instruction it builds.
/// </summary>
/// <remarks>
/// The builder is immutable. Derive a variant with a <c>with</c> expression,
/// e.g. labels that share the symbols' plane and priority but are only shown
/// at larger scales:
/// <code>
/// var symbols = new InstructionBuilder { ViewingGroup = 31050, DrawingPriority = 15 };
/// var labels = symbols with { ScaleMinimum = 100_000 };
/// </code>
/// The instructions are ordinary <see cref="DrawingInstruction"/>s, so they
/// follow the same rules as a catalogue product's: viewing groups, SCAMIN,
/// symbol and text scale, label declutter and picking.
/// </remarks>
public sealed record InstructionBuilder
{
    /// <summary>The viewing group stamped on each instruction. Defaults to 0.</summary>
    public int ViewingGroup { get; init; }

    /// <summary>The drawing priority stamped on each instruction. Defaults to 0.</summary>
    public int DrawingPriority { get; init; }

    /// <summary>
    /// The display plane stamped on each instruction. Defaults to
    /// <see cref="EncDotNet.S100.Pipelines.Vector.DisplayPlane.UnderRadar"/>, as <see cref="DrawingInstruction.Plane"/> does.
    /// </summary>
    public EncDotNet.S100.Pipelines.Vector.DisplayPlane Plane { get; init; } =
        EncDotNet.S100.Pipelines.Vector.DisplayPlane.UnderRadar;

    /// <summary>
    /// The scale minimum (SCAMIN) stamped on each instruction: the largest
    /// scale denominator it is drawn at. <see langword="null"/> (the default)
    /// draws it at every scale.
    /// </summary>
    public double? ScaleMinimum { get; init; }

    /// <summary>
    /// The scale maximum stamped on each instruction: the smallest scale
    /// denominator it is drawn at. <see langword="null"/> (the default) sets no
    /// limit.
    /// </summary>
    public double? ScaleMaximum { get; init; }

    /// <summary>Builds a point-symbol instruction.</summary>
    /// <param name="featureReference">The feature the symbol is drawn at.</param>
    /// <param name="symbolReference">The symbol name, resolved by the sub-layer's symbol provider (see <see cref="SymbolSet"/>).</param>
    /// <param name="rotation">Clockwise rotation in degrees, or <see langword="null"/> for upright.</param>
    /// <param name="rotationCrs">The frame <paramref name="rotation"/> is measured in.</param>
    /// <param name="symbolScale">
    /// The symbol's size as a multiple of its own: 1 draws it as defined, 1.7
    /// draws one symbol set larger for emphasis.
    /// </param>
    public PointInstruction Point(
        string featureReference,
        string symbolReference,
        double? rotation = null,
        SymbolRotationCrs rotationCrs = SymbolRotationCrs.Portrayal,
        double symbolScale = 1.0)
    {
        ArgumentException.ThrowIfNullOrEmpty(featureReference);
        ArgumentException.ThrowIfNullOrEmpty(symbolReference);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(symbolScale);

        return new PointInstruction
        {
            FeatureReference = featureReference,
            SymbolReference = symbolReference,
            Rotation = rotation,
            RotationCrs = rotationCrs,
            SymbolScale = symbolScale,
            Plane = Plane,
            ViewingGroup = ViewingGroup,
            DrawingPriority = DrawingPriority,
            ScaleMinimum = ScaleMinimum,
            ScaleMaximum = ScaleMaximum,
        };
    }

    /// <summary>
    /// Builds a point symbol instruction drawn at <paramref name="position"/>
    /// rather than at the feature's own geometry (S-100 Part 9 §11.5
    /// <c>AugmentedPoint</c> in <c>GeographicCRS</c>), such as an arrowhead
    /// at the end of a vessel's course vector. Picking still resolves to
    /// <paramref name="featureReference"/>.
    /// </summary>
    /// <param name="featureReference">The feature the symbol belongs to.</param>
    /// <param name="symbolReference">The symbol name.</param>
    /// <param name="position">Where the symbol is drawn.</param>
    /// <param name="rotation">Clockwise rotation in degrees, or <see langword="null"/> for upright.</param>
    /// <param name="rotationCrs">The frame <paramref name="rotation"/> is measured in.</param>
    public PointInstruction PointAt(
        string featureReference,
        string symbolReference,
        EncDotNet.S100.DataModel.GeoPosition position,
        double? rotation = null,
        SymbolRotationCrs rotationCrs = SymbolRotationCrs.Portrayal)
    {
        var point = Point(featureReference, symbolReference, rotation, rotationCrs);
        return new PointInstruction
        {
            FeatureReference = point.FeatureReference,
            SymbolReference = point.SymbolReference,
            Rotation = point.Rotation,
            RotationCrs = point.RotationCrs,
            SymbolScale = point.SymbolScale,
            Plane = point.Plane,
            ViewingGroup = point.ViewingGroup,
            DrawingPriority = point.DrawingPriority,
            ScaleMinimum = point.ScaleMinimum,
            ScaleMaximum = point.ScaleMaximum,
            CoordinateOverride = position,
        };
    }

    /// <summary>
    /// Builds a simple line drawn along <paramref name="coordinates"/> rather
    /// than the feature's own geometry (S-100 Part 9 §11.5
    /// <c>AugmentedPath</c>), such as a vessel's course vector or true-scale
    /// outline. Close the outline by repeating its first position. Picking
    /// still resolves to <paramref name="featureReference"/>.
    /// </summary>
    /// <param name="featureReference">The feature the line belongs to.</param>
    /// <param name="coordinates">The line's positions, at least two.</param>
    /// <param name="colorToken">The palette token of the line colour.</param>
    /// <param name="width">The line width in millimetres.</param>
    /// <param name="dashLength">The dash length in millimetres; 0 for a solid line.</param>
    /// <param name="gapLength">The gap between dashes in millimetres; 0 for a solid line.</param>
    public LineInstruction Path(
        string featureReference,
        IReadOnlyList<EncDotNet.S100.DataModel.GeoPosition> coordinates,
        string colorToken,
        double width,
        double dashLength = 0,
        double gapLength = 0)
    {
        ArgumentNullException.ThrowIfNull(coordinates);
        ArgumentOutOfRangeException.ThrowIfLessThan(coordinates.Count, 2);
        var line = Line(featureReference, colorToken, width, dashLength, gapLength);
        return new LineInstruction
        {
            FeatureReference = line.FeatureReference,
            LineStyleReference = line.LineStyleReference,
            LineColor = line.LineColor,
            LineWidth = line.LineWidth,
            Dashes = line.Dashes,
            DashIntervalLength = line.DashIntervalLength,
            Plane = line.Plane,
            ViewingGroup = line.ViewingGroup,
            DrawingPriority = line.DrawingPriority,
            ScaleMinimum = line.ScaleMinimum,
            ScaleMaximum = line.ScaleMaximum,
            CoordinatesOverride = coordinates,
        };
    }

    /// <summary>Builds a text instruction.</summary>
    /// <param name="featureReference">The feature the text is anchored at.</param>
    /// <param name="text">The text.</param>
    /// <param name="style">The font, colours, halo, alignment and offset.</param>
    public TextInstruction Text(string featureReference, string text, TextInstructionStyle style) =>
        BuildText(featureReference, text, position: null, style);

    /// <summary>
    /// Builds a text instruction anchored at <paramref name="position"/> rather
    /// than at the feature's own geometry (S-100 Part 9 §11.5
    /// <c>AugmentedPoint</c>), such as a label on a line drawn with <see cref="Path"/>.
    /// </summary>
    /// <param name="featureReference">The feature the text belongs to.</param>
    /// <param name="text">The text.</param>
    /// <param name="position">Where the text is anchored.</param>
    /// <param name="style">The font, colours, halo, alignment and offset.</param>
    public TextInstruction TextAt(
        string featureReference,
        string text,
        EncDotNet.S100.DataModel.GeoPosition position,
        TextInstructionStyle style) =>
        BuildText(featureReference, text, position, style);

    private TextInstruction BuildText(
        string featureReference,
        string text,
        EncDotNet.S100.DataModel.GeoPosition? position,
        TextInstructionStyle style)
    {
        ArgumentException.ThrowIfNullOrEmpty(featureReference);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);

        return new TextInstruction
        {
            FeatureReference = featureReference,
            Text = text,
            FontSize = style.FontSize,
            FontColor = style.FontColor,
            FontWeight = style.FontWeight,
            FontProportion = style.FontProportion,
            FontSlant = style.FontSlant,
            HaloColor = style.HaloColor,
            HaloWidth = style.HaloWidth,
            HorizontalAlignment = style.HorizontalAlignment,
            VerticalAlignment = style.VerticalAlignment,
            OffsetX = style.OffsetX,
            OffsetY = style.OffsetY,
            CoordinateOverride = position,
            Plane = Plane,
            ViewingGroup = ViewingGroup,
            DrawingPriority = DrawingPriority,
            ScaleMinimum = ScaleMinimum,
            ScaleMaximum = ScaleMaximum,
        };
    }

    /// <summary>
    /// Builds a simple-line instruction (the
    /// <see cref="LineInstruction.SimpleLineStyleReference"/> style): one colour and
    /// width, solid or dashed.
    /// </summary>
    /// <param name="featureReference">The feature whose curve is stroked.</param>
    /// <param name="colorToken">The stroke's colour token.</param>
    /// <param name="width">The pen width in millimetres.</param>
    /// <param name="dashLength">The dash length in millimetres; 0 for a solid line.</param>
    /// <param name="gapLength">The gap between dashes in millimetres; 0 for a solid line.</param>
    public LineInstruction Line(
        string featureReference,
        string colorToken,
        double width,
        double dashLength = 0,
        double gapLength = 0)
    {
        ArgumentException.ThrowIfNullOrEmpty(featureReference);
        ArgumentException.ThrowIfNullOrEmpty(colorToken);
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(dashLength);
        ArgumentOutOfRangeException.ThrowIfNegative(gapLength);

        bool dashed = dashLength > 0 && gapLength > 0;
        return new LineInstruction
        {
            FeatureReference = featureReference,
            LineStyleReference = LineInstruction.SimpleLineStyleReference,
            LineColor = colorToken,
            LineWidth = width,
            // A dash at the start of each dash-plus-gap interval, as the S-101
            // Lua portrayal emits them (Dash:0,dash;LineStyle:_simple_,interval).
            Dashes = dashed ? [(0.0, dashLength)] : null,
            DashIntervalLength = dashed ? dashLength + gapLength : 0,
            Plane = Plane,
            ViewingGroup = ViewingGroup,
            DrawingPriority = DrawingPriority,
            ScaleMinimum = ScaleMinimum,
            ScaleMaximum = ScaleMaximum,
        };
    }

    /// <summary>
    /// Builds a complex-line instruction: the curve drawn with a named line
    /// style, such as a <see cref="ComplexLineStyle"/> in the portrayal's
    /// <see cref="LineStyleSet"/>, whose pen, dashes and symbols repeated
    /// along the line come from the style.
    /// </summary>
    /// <param name="featureReference">The feature whose curve is drawn.</param>
    /// <param name="lineStyleReference">
    /// The line style's name, resolved by the sub-layer's line style provider
    /// (see <see cref="LineStyleSet.Provider"/>).
    /// </param>
    public LineInstruction ComplexLine(string featureReference, string lineStyleReference)
    {
        ArgumentException.ThrowIfNullOrEmpty(featureReference);
        ArgumentException.ThrowIfNullOrEmpty(lineStyleReference);
        if (string.Equals(lineStyleReference, LineInstruction.SimpleLineStyleReference, StringComparison.Ordinal))
            throw new ArgumentException("Use Line for a simple line style.", nameof(lineStyleReference));

        return new LineInstruction
        {
            FeatureReference = featureReference,
            LineStyleReference = lineStyleReference,
            Plane = Plane,
            ViewingGroup = ViewingGroup,
            DrawingPriority = DrawingPriority,
            ScaleMinimum = ScaleMinimum,
            ScaleMaximum = ScaleMaximum,
        };
    }

    /// <summary>Builds a solid colour-fill area instruction.</summary>
    /// <param name="featureReference">The feature whose surface is filled.</param>
    /// <param name="fillColorToken">The fill's colour token.</param>
    /// <param name="transparency">
    /// The fill's transparency, 0 (opaque) to 1 (fully transparent), or
    /// <see langword="null"/> for opaque.
    /// </param>
    public AreaInstruction Area(string featureReference, string fillColorToken, double? transparency = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(featureReference);
        ArgumentException.ThrowIfNullOrEmpty(fillColorToken);
        if (transparency is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(transparency), transparency, "Transparency must be between 0 and 1.");

        return new AreaInstruction
        {
            FeatureReference = featureReference,
            FillColor = fillColorToken,
            Transparency = transparency,
            Plane = Plane,
            ViewingGroup = ViewingGroup,
            DrawingPriority = DrawingPriority,
            ScaleMinimum = ScaleMinimum,
            ScaleMaximum = ScaleMaximum,
        };
    }

    /// <summary>
    /// Builds a pattern-fill area instruction: the area tiled with an area
    /// fill's symbol, such as hatching. The fill is resolved by name through
    /// the sub-layer's area fill provider, and its symbol through the symbol
    /// provider (see <see cref="SymbolSet"/>).
    /// </summary>
    /// <param name="featureReference">The feature whose surface is filled.</param>
    /// <param name="areaFillReference">The area fill's name.</param>
    public AreaInstruction AreaPattern(string featureReference, string areaFillReference)
    {
        ArgumentException.ThrowIfNullOrEmpty(featureReference);
        ArgumentException.ThrowIfNullOrEmpty(areaFillReference);

        return new AreaInstruction
        {
            FeatureReference = featureReference,
            AreaFillReference = areaFillReference,
            Plane = Plane,
            ViewingGroup = ViewingGroup,
            DrawingPriority = DrawingPriority,
            ScaleMinimum = ScaleMinimum,
            ScaleMaximum = ScaleMaximum,
        };
    }
}

/// <summary>
/// How an <see cref="InstructionBuilder"/> draws text: font, colour tokens,
/// halo, alignment and offset. The defaults match a
/// <see cref="TextInstruction"/>'s.
/// </summary>
public sealed record TextInstructionStyle
{
    /// <summary>The font size, which the mariner's text scale multiplies. Defaults to 10.</summary>
    public double FontSize { get; init; } = 10.0;

    /// <summary>The text's colour token. Defaults to <c>CHBLK</c>.</summary>
    public string FontColor { get; init; } = "CHBLK";

    /// <summary>The font weight.</summary>
    public TextFontWeight FontWeight { get; init; } = TextFontWeight.Medium;

    /// <summary>The font proportion.</summary>
    public TextFontProportion FontProportion { get; init; } = TextFontProportion.Proportional;

    /// <summary>The font slant; <see cref="TextFontSlant.Upright"/> by default.</summary>
    public TextFontSlant FontSlant { get; init; } = TextFontSlant.Upright;

    /// <summary>The halo's colour token, or <see langword="null"/> (the default) for no halo.</summary>
    public string? HaloColor { get; init; }

    /// <summary>The halo's width in millimetres.</summary>
    public double HaloWidth { get; init; }

    /// <summary>Horizontal alignment relative to the anchor.</summary>
    public TextHorizontalAlignment HorizontalAlignment { get; init; } = TextHorizontalAlignment.Center;

    /// <summary>Vertical alignment relative to the anchor.</summary>
    public TextVerticalAlignment VerticalAlignment { get; init; } = TextVerticalAlignment.Center;

    /// <summary>Horizontal offset from the anchor in millimetres, or <see langword="null"/> for none.</summary>
    public double? OffsetX { get; init; }

    /// <summary>Vertical offset from the anchor in millimetres, or <see langword="null"/> for none.</summary>
    public double? OffsetY { get; init; }
}
