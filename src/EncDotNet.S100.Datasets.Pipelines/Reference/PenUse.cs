using System.Globalization;
using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.Datasets.Pipelines.Reference;

/// <summary>
/// A plain line a feature type's rule draws without a catalogue line style:
/// Lua's <c>SimpleLineStyle</c> or <c>LineStyle:_simple_</c>, or an XSLT
/// <c>lineStyle</c> with a <c>pen</c>.
/// </summary>
public sealed class PenUse : RuleUse
{
    /// <summary>The dash style, such as <c>solid</c>, <c>dash</c> or <c>dot</c>.</summary>
    public required string Dash { get; init; }

    /// <summary>The pen width in millimetres.</summary>
    public double Width { get; init; }

    /// <summary>The colour token, such as <c>CHGRD</c>.</summary>
    public required string Token { get; init; }

    /// <summary>
    /// The colour a pen read from a <c>line:_simple_</c> part has: probe
    /// results written before #1750 recorded a plain line without its pen.
    /// </summary>
    public const string UnknownColour = "#808080";

    /// <summary>
    /// The plain line a probe part (<see cref="ProbeOutcome.Parts"/>) draws:
    /// <c>pen:DEPCN,0.32,solid</c> is a 0.32 mm solid line in <c>DEPCN</c>.
    /// A <c>line:_simple_</c> part from older probe results is a solid grey
    /// line (<see cref="UnknownColour"/>).
    /// </summary>
    /// <param name="part">The part.</param>
    /// <returns>The pen, or <see langword="null"/> when the part isn't a plain line.</returns>
    public static PenUse? FromPart(string part)
    {
        ArgumentNullException.ThrowIfNull(part);
        if (part == "line:" + LineInstruction.SimpleLineStyleReference)
            return new PenUse { Token = UnknownColour, Dash = "solid", RuleFile = string.Empty };
        if (!part.StartsWith("pen:", StringComparison.Ordinal))
            return null;
        var bits = part[4..].Split(',');
        if (bits[0].Length == 0)
            return null;
        return new PenUse
        {
            Token = bits[0],
            Width = bits.Length > 1 && double.TryParse(bits[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var width) ? width : 0,
            Dash = bits.Length > 2 && bits[2].Length > 0 ? bits[2] : "solid",
            RuleFile = string.Empty,
        };
    }
}
