using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals;

namespace EncDotNet.S100.Datasets.S411;

/// <summary>
/// The portrayal workarounds of S-411 (encoding-independent portrayal design
/// note §6.1): the bundled S-411 1.2.1 portrayal catalogue stays
/// byte-identical, and these adapt it while its defects are present.
/// </summary>
public static class S411PortrayalWorkarounds
{
    /// <summary>The manifest-assigned resource name of the adapter stylesheet.</summary>
    internal const string AdapterResourceName = "EncDotNet.S100.Datasets.S411.Adapter.main.xsl";

    /// <summary>The upstream entry rule file the adapter replaces.</summary>
    internal const string MainRuleFileName = "main.xsl";

    /// <summary>
    /// The SHA-256 of the upstream S-411 1.2.1 <c>main.xsl</c>, whose
    /// templates are empty, whose ice namespace differs from the datasets' and
    /// whose output isn't the Part 9 display-list dialect. Any other
    /// <c>main.xsl</c> is drawn as shipped.
    /// </summary>
    internal const string UpstreamMainRuleSha256 = "42438476b78eaf5ed5fd37cd246763d32c16fcae0e537fd54b17179db132da1b";

    /// <summary>
    /// H0: the upstream rules match the encoding (<c>ice:IceDataSet</c>,
    /// <c>ice:seaice</c>) rather than the Part 9 §9-7 FeatureXML, so the XSLT
    /// input is the dataset's source GML, passed through unchanged
    /// (<see cref="SourceDocumentFeatureXmlSource"/>). Kept even though the
    /// adapter could be rewritten against FeatureXML, so a future upstream
    /// catalogue written against the encoding still drops in.
    /// </summary>
    public static PortrayalWorkaround SourceGmlInput { get; } = new(
        "s411.source-gml-input",
        "The S-411 rules match the ice GML encoding, not Part 9 FeatureXML; the source GML is passed through.",
        null,
        CatalogueMatch.Xslt("S-411"),
        ["S-411 PC 1.2.1"],
        new InputFormHook(
            static input => input.SourceDocument is { } document ? new SourceDocumentFeatureXmlSource(document, input.View) : null,
            PortrayalDefectChecks.RuleFileContains("xmlns:ice=", MainRuleFileName)));

    /// <summary>
    /// H1: the upstream <c>mainRule</c> (<c>main.xsl</c>) draws nothing usable,
    /// so the library's <c>Adapter/main.xsl</c> is served for it. The adapter
    /// holds the WMO concentration and stage-of-development colour tables
    /// inline, mirrored from the upstream <c>seaice_wmo_*.xsl</c> files
    /// (issue #416, guarded by <c>S411WmoColourParityTests</c>). Applies while
    /// the upstream <c>main.xsl</c> is the 1.2.1 file.
    /// </summary>
    public static PortrayalWorkaround AdapterMainRule { get; } = new(
        "s411.adapter-main-rule",
        "The upstream mainRule has empty templates, a different ice namespace and another output dialect.",
        null,
        CatalogueMatch.Xslt("S-411"),
        ["S-411 PC 1.2.1"],
        new CatalogueOverlayHook(
            [CatalogueOverlayEntry.FromResource(typeof(S411PortrayalWorkarounds).Assembly, AdapterResourceName, MainRuleFileName)],
            PortrayalDefectChecks.RuleFileHash(MainRuleFileName, UpstreamMainRuleSha256)));

    /// <summary>Every S-411 workaround.</summary>
    public static IReadOnlyList<PortrayalWorkaround> All { get; } = [SourceGmlInput, AdapterMainRule];
}
