using System.Globalization;
using System.Text;
using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Pipelines.Vector;

/// <summary>
/// Writes <see cref="DrawingInstruction"/> lists as stable, line-oriented
/// text: one instruction a line, in list order, so two display lists can be
/// compared with an ordinary text diff.
/// </summary>
/// <remarks>
/// <para>
/// A line starts with the instruction kind (<c>Point</c>, <c>Line</c>,
/// <c>Area</c> or <c>Text</c>) and the quoted feature reference, followed by
/// <c>key=value</c> fields. A field is written only when it differs from its
/// default, so a new property that keeps its default leaves existing text
/// unchanged. Strings are quoted with backslash escapes; numbers use the
/// invariant culture, rounded to <see cref="NumberDecimals"/> decimal places,
/// so last-digit differences in platform maths (for example the trigonometry
/// behind light-sector arcs on x64 and Arm64) do not change the text; enums use
/// their member names.
/// </para>
/// <para>
/// The text is for comparison only and is not read back. The binary
/// <see cref="Caching.DrawingInstructionSerializer"/> is the persisted form.
/// Portrayal snapshot tests use this writer to record each product's display
/// list after rule execution and post-processing (S-100 Edition 5.2.1 Part 9
/// §9-11, drawing instructions).
/// </para>
/// </remarks>
public static class DrawingInstructionTextWriter
{
    /// <summary>
    /// The number of decimal places numbers are rounded to: 1e-10 degrees is
    /// about 0.01 mm on the ground, far below any portrayal change.
    /// </summary>
    public const int NumberDecimals = 10;

    /// <summary>Writes each instruction on its own line, in list order.</summary>
    /// <param name="instructions">The display list to write.</param>
    /// <returns>The text, one instruction a line, each line ending in <c>\n</c>.</returns>
    public static string Write(IEnumerable<DrawingInstruction> instructions)
    {
        ArgumentNullException.ThrowIfNull(instructions);

        var sb = new StringBuilder();
        foreach (var instruction in instructions)
        {
            Append(sb, instruction);
            sb.Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>Formats one instruction as a single line, without a line terminator.</summary>
    /// <param name="instruction">The instruction to format.</param>
    /// <returns>The instruction's line.</returns>
    public static string Format(DrawingInstruction instruction)
    {
        var sb = new StringBuilder();
        Append(sb, instruction);
        return sb.ToString();
    }

    private static void Append(StringBuilder sb, DrawingInstruction instruction)
    {
        ArgumentNullException.ThrowIfNull(instruction);

        sb.Append(instruction switch
        {
            PointInstruction => "Point",
            LineInstruction => "Line",
            AreaInstruction => "Area",
            TextInstruction => "Text",
            _ => instruction.GetType().Name,
        });
        sb.Append(' ');
        AppendString(sb, instruction.FeatureReference);

        AppendBase(sb, instruction);
        switch (instruction)
        {
            case PointInstruction point:
                AppendPoint(sb, point);
                break;
            case LineInstruction line:
                AppendLine(sb, line);
                break;
            case AreaInstruction area:
                AppendArea(sb, area);
                break;
            case TextInstruction text:
                AppendText(sb, text);
                break;
        }
    }

    private static void AppendBase(StringBuilder sb, DrawingInstruction i)
    {
        if (i.Plane != DisplayPlane.UnderRadar)
            Field(sb, "plane", i.Plane.ToString());
        if (i.ViewingGroup != 0)
            Field(sb, "vg", i.ViewingGroup);
        if (i.AdditionalViewingGroups.Count > 0)
            Field(sb, "vgMore", string.Join(',', i.AdditionalViewingGroups.Select(v => v.ToString(CultureInfo.InvariantCulture))));
        if (i.DrawingPriority != 0)
            Field(sb, "priority", i.DrawingPriority);
        Field(sb, "scaleMin", i.ScaleMinimum);
        Field(sb, "scaleMax", i.ScaleMaximum);
        if (i.TimeValid.Count > 0)
        {
            sb.Append(" time=[");
            for (var n = 0; n < i.TimeValid.Count; n++)
            {
                var t = i.TimeValid[n];
                if (n > 0)
                    sb.Append(';');
                sb.Append(t.Kind).Append(',').Append(t.Closure).Append(',');
                AppendOptionalString(sb, t.Begin);
                sb.Append(',');
                AppendOptionalString(sb, t.End);
            }

            sb.Append(']');
        }

        if (i.AlertReference is { } alert)
        {
            sb.Append(" alert=");
            AppendString(sb, alert.Reference);
            sb.Append(',').Append(Number(alert.PlanViewingGroup)).Append(',').Append(Number(alert.MonitorViewingGroup));
        }
    }

    private static void AppendPoint(StringBuilder sb, PointInstruction p)
    {
        Field(sb, "symbol", p.SymbolReference);
        if (p.SymbolScale != 1.0)
            Field(sb, "scale", p.SymbolScale);
        Field(sb, "rotation", p.Rotation);
        if (p.RotationCrs != SymbolRotationCrs.Portrayal)
            Field(sb, "rotationCrs", p.RotationCrs.ToString());
        if (p.LocalOffsetX != 0)
            Field(sb, "offsetX", p.LocalOffsetX);
        if (p.LocalOffsetY != 0)
            Field(sb, "offsetY", p.LocalOffsetY);
        Field(sb, "linePosition", p.LinePlacementPosition);
        Field(sb, "at", p.CoordinateOverride);
        if (p.AreaPlacement != AreaPlacementMode.VisibleParts)
            Field(sb, "areaPlacement", p.AreaPlacement.ToString());
    }

    private static void AppendLine(StringBuilder sb, LineInstruction l)
    {
        Field(sb, "style", l.LineStyleReference);
        if (l.LineWidth != 0)
            Field(sb, "width", l.LineWidth);
        Field(sb, "color", l.LineColor);
        if (l.Dashes is { } dashes)
        {
            Field(sb, "dashes", string.Join(',', dashes.Select(d => Number(d.Offset) + ":" + Number(d.Length))));
        }

        if (l.DashIntervalLength != 0)
            Field(sb, "dashInterval", l.DashIntervalLength);
        if (l.CoordinatesOverride is { } coordinates)
        {
            Field(sb, "coordinates", string.Join(';', coordinates.Select(Position)));
        }

        if (!l.Suppression)
            Field(sb, "suppression", "false");
    }

    private static void AppendArea(StringBuilder sb, AreaInstruction a)
    {
        Field(sb, "fill", a.AreaFillReference);
        Field(sb, "color", a.FillColor);
        Field(sb, "transparency", a.Transparency);
        Field(sb, "outline", a.OutlineStyleReference);
    }

    private static void AppendText(StringBuilder sb, TextInstruction t)
    {
        sb.Append(" text=");
        AppendString(sb, t.Text);
        Field(sb, "font", t.FontReference);
        if (t.FontSize != 10.0)
            Field(sb, "size", t.FontSize);
        if (t.FontColor != "CHBLK")
            Field(sb, "color", t.FontColor);
        Field(sb, "transparency", t.FontTransparency);
        Field(sb, "background", t.BackgroundColor);
        Field(sb, "backgroundTransparency", t.BackgroundTransparency);
        Field(sb, "rotation", t.Rotation);
        Field(sb, "linePosition", t.LinePlacementPosition);
        if (t.HorizontalAlignment != TextHorizontalAlignment.Center)
            Field(sb, "hAlign", t.HorizontalAlignment.ToString());
        if (t.VerticalAlignment != TextVerticalAlignment.Center)
            Field(sb, "vAlign", t.VerticalAlignment.ToString());
        Field(sb, "offsetX", t.OffsetX);
        Field(sb, "offsetY", t.OffsetY);
        Field(sb, "lineStart", t.LineStartOffset);
        Field(sb, "lineEnd", t.LineEndOffset);
        if (t.LineOffsetMode is { } mode)
            Field(sb, "lineOffsetMode", mode.ToString());
        Field(sb, "at", t.CoordinateOverride);
        if (t.AreaPlacement != AreaPlacementMode.VisibleParts)
            Field(sb, "areaPlacement", t.AreaPlacement.ToString());
        if (t.FontWeight != TextFontWeight.Medium)
            Field(sb, "weight", t.FontWeight.ToString());
        if (t.FontProportion != TextFontProportion.Proportional)
            Field(sb, "proportion", t.FontProportion.ToString());
        if (t.FontSlant != TextFontSlant.Upright)
            Field(sb, "slant", t.FontSlant.ToString());
        Field(sb, "halo", t.HaloColor);
        if (t.HaloWidth != 0)
            Field(sb, "haloWidth", t.HaloWidth);
        if (t.KnockoutLine)
            Field(sb, "knockoutLine", "true");
    }

    private static void Field(StringBuilder sb, string key, string? value)
    {
        if (value is null)
            return;
        sb.Append(' ').Append(key).Append('=');
        AppendString(sb, value);
    }

    private static void Field(StringBuilder sb, string key, double? value)
    {
        if (value is { } v)
            sb.Append(' ').Append(key).Append('=').Append(Number(v));
    }

    private static void Field(StringBuilder sb, string key, int value) =>
        sb.Append(' ').Append(key).Append('=').Append(value.ToString(CultureInfo.InvariantCulture));

    private static void Field(StringBuilder sb, string key, GeoPosition? value)
    {
        if (value is { } p)
            sb.Append(' ').Append(key).Append('=').Append(Position(p));
    }

    private static string Position(GeoPosition p) => Number(p.Latitude) + "," + Number(p.Longitude);

    // Adding 0.0 turns a rounded negative zero into zero.
    private static string Number(double value) =>
        (Math.Round(value, NumberDecimals, MidpointRounding.AwayFromZero) + 0.0).ToString("R", CultureInfo.InvariantCulture);

    private static string Number(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";

    private static void AppendOptionalString(StringBuilder sb, string? value)
    {
        if (value is not null)
            AppendString(sb, value);
    }

    private static void AppendString(StringBuilder sb, string value)
    {
        sb.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"':
                    sb.Append("\\\"");
                    break;
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\r':
                    sb.Append("\\r");
                    break;
                case '\t':
                    sb.Append("\\t");
                    break;
                default:
                    if (char.IsControl(c))
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        sb.Append(c);
                    break;
            }
        }

        sb.Append('"');
    }
}
