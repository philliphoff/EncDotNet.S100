using System.Globalization;
using EncDotNet.S100.Datasets.Pipelines.Reference;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.ViewModels.ChartReference;

/// <summary>
/// What a Chart reference tile says when a feature type's rules draw no
/// symbol, line or fill (#1750): "Not drawn" or "Text only".
/// </summary>
internal static class ReferenceTileLabels
{
    /// <summary>The tile's short label, or <see langword="null"/> when it shows a glyph.</summary>
    /// <param name="lead">The lead glyph.</param>
    public static string? Label(LeadGlyph lead) => lead.Kind switch
    {
        LeadGlyphKind.NotDrawn => Strings.ChartReference_NotDrawn,
        LeadGlyphKind.TextOnly => Strings.ChartReference_TextOnly,
        _ => null,
    };

    /// <summary>
    /// A plain line's name: "Line: Depth contour" by its colour's name, or
    /// "Line: DEPCN" by its token until the name is read (#1750).
    /// </summary>
    /// <param name="pen">The line's pen.</param>
    /// <param name="colourName">The colour's name from the colour profile, or <see langword="null"/>.</param>
    public static string Line(PenUse pen, string? colourName)
    {
        ArgumentNullException.ThrowIfNull(pen);
        if (colourName is { Length: > 0 })
            return string.Format(CultureInfo.CurrentCulture, Strings.Reference_LineNamed, char.ToUpper(colourName[0], CultureInfo.CurrentCulture) + colourName[1..]);
        return pen.Token.StartsWith('#')
            ? Strings.Reference_Line
            : string.Format(CultureInfo.CurrentCulture, Strings.Reference_LineNamed, pen.Token);
    }

    /// <summary>The label's meaning in a sentence, or <see langword="null"/>.</summary>
    /// <param name="lead">The lead glyph.</param>
    public static string? Tip(LeadGlyph lead) => lead.Kind switch
    {
        LeadGlyphKind.NotDrawn => Strings.ChartReference_NotDrawnTip,
        LeadGlyphKind.TextOnly => Strings.ChartReference_TextOnlyTip,
        _ => null,
    };
}
