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

    /// <summary>The label's meaning in a sentence, or <see langword="null"/>.</summary>
    /// <param name="lead">The lead glyph.</param>
    public static string? Tip(LeadGlyph lead) => lead.Kind switch
    {
        LeadGlyphKind.NotDrawn => Strings.ChartReference_NotDrawnTip,
        LeadGlyphKind.TextOnly => Strings.ChartReference_TextOnlyTip,
        _ => null,
    };
}
