using EncDotNet.S100.Portrayals;

namespace EncDotNet.S100.Datasets.S128;

/// <summary>
/// The portrayal workarounds of S-128 (encoding-independent portrayal design
/// note §6.1). The bundled catalogue is byte-identical to the IHO upstream.
/// </summary>
public static class S128PortrayalWorkarounds
{
    /// <summary>The manifest-assigned resource name of the adapter stylesheet.</summary>
    internal const string AdapterResourceName = "EncDotNet.S100.Datasets.S128.Adapter.outlineOnly.xsl";

    /// <summary>The file name the adapter is served under.</summary>
    internal const string AdapterFileName = "outlineOnly.xsl";

    /// <summary>The upstream rules that fill product coverages.</summary>
    internal static readonly string[] FillingRuleFiles = ["ElectronicProduct.xsl", "PhysicalProduct.xsl", "S100Service.xsl"];

    /// <summary>
    /// H1: the upstream rules fill each product coverage 70 % opaque on
    /// <c>OVERRADAR</c>. Over an ENC, nested products stack to near-opaque and
    /// hide the chart, which S-98 Main §9.2.1 forbids. Upstream issue #51 and
    /// the upstream Lua port (pull request #56) drop the fills; until the
    /// bundled catalogue has them, the <c>main</c> rule is served as
    /// <c>Adapter/outlineOnly.xsl</c>, which imports the upstream
    /// <c>main.xsl</c> and draws coverages as outlines only. Applies while any
    /// of the product rules still has an area instruction.
    /// </summary>
    public static PortrayalWorkaround OutlineOnly { get; } = new(
        "s128.outline-only",
        "Product coverages are filled 70% opaque and stack to hide the chart (S-98 Main §9.2.1).",
        new Uri("https://github.com/iho-ohi/S-128-Product-Specification-Development/issues/51"),
        CatalogueMatch.Xslt("S-128"),
        ["S-128 PC 2.0.0"],
        new CatalogueOverlayHook(
            [CatalogueOverlayEntry.FromResource(typeof(S128PortrayalWorkarounds).Assembly, AdapterResourceName, AdapterFileName, ruleId: "main")],
            PortrayalDefectChecks.RuleFileContains("<areaInstruction>", FillingRuleFiles)));

    /// <summary>Every S-128 workaround.</summary>
    public static IReadOnlyList<PortrayalWorkaround> All { get; } = [OutlineOnly];
}
