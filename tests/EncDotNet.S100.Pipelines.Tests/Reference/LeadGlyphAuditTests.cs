using EncDotNet.S100.Datasets.Pipelines.Reference;

namespace EncDotNet.S100.Pipelines.Tests.Reference;

/// <summary>
/// An audit of every bundled S-101 feature type's lead glyph (#1750): each
/// one's lead part kind is listed in the test output, and the leads a reader
/// would take for a wrong or missing image are flagged.
/// </summary>
public sealed class LeadGlyphAuditTests
{
    [Fact]
    public async Task Every_S101_feature_type_has_a_plausible_lead()
    {
        var index = await ChartReferenceFixture.GetAsync("S-101");
        Assert.True(index.FeatureTypes.Count > 150, $"{index.FeatureTypes.Count} feature types");

        var flagged = new List<string>();
        var output = TestContext.Current.TestOutputHelper;
        foreach (var feature in index.FeatureTypes.OrderBy(f => f.Code, StringComparer.Ordinal))
        {
            var lead = LeadGlyph.For(feature, index, simplifiedSymbols: false);
            var kind = PartKind(lead);
            output?.WriteLine($"{feature.Code}: {kind} {lead.ItemId ?? lead.Pen?.Token ?? lead.AreaToken}");

            if (LeadGlyph.IsLineType(feature) && lead.IsFamilyMember)
                flagged.Add($"{feature.Code}: a line type leads with {kind} {lead.ItemId}");
            if (LeadGlyph.IsLineType(feature) && lead.Kind == LeadGlyphKind.Symbol
                && (feature.Pens.Count > 0 || feature.Uses.Any(u => u.ItemKind == ReferenceKind.LineStyle && !u.IsFamily)))
            {
                flagged.Add($"{feature.Code}: a line type leads with symbol {lead.ItemId} although it draws a line");
            }

            if (feature.IsPortrayed && !lead.HasGlyph)
                flagged.Add($"{feature.Code}: drawn, but leads with {kind}");
            if (!feature.IsPortrayed && !lead.ShowsLabel)
                flagged.Add($"{feature.Code}: draws no symbol, line or fill, but leads with {kind}");
        }

        Assert.True(flagged.Count == 0, string.Join(Environment.NewLine, flagged));
    }

    // The lead part kind; a family member is a sounding or a label's digits.
    private static string PartKind(LeadGlyph lead) =>
        lead.IsFamilyMember ? "Sounding/text" : lead.Kind.ToString();
}
