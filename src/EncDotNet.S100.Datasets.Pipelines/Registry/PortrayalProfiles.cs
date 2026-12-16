using EncDotNet.S100.Datasets.S128;
using EncDotNet.S100.Datasets.S129;
using EncDotNet.S100.Datasets.S201;
using EncDotNet.S100.Datasets.S411;
using EncDotNet.S100.Datasets.S412;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// The <see cref="PortrayalProfile"/> of each built-in vector product. A
/// product without an entry here uses <see cref="PortrayalProfile.Default"/>.
/// The registrations in <see cref="S100Products"/> carry the same instances
/// (<see cref="ProductRegistration.PortrayalProfile"/>).
/// </summary>
public static class PortrayalProfiles
{
    /// <summary>
    /// S-128: wraps the upstream <c>main</c> rule in
    /// <c>Adapter/outlineOnly.xsl</c> so product coverages draw as outlines
    /// (S-98 Main §9.2.1).
    /// </summary>
    public static PortrayalProfile S128 { get; } = new()
    {
        CreateCatalogue = static provider => new S128PortrayalCatalogue(provider),
    };

    /// <summary>S-129: resolves the catalogue's <c>templates/</c> include paths.</summary>
    public static PortrayalProfile S129 { get; } = new()
    {
        CreateCatalogue = static provider => new S129PortrayalCatalogue(provider),
    };

    /// <summary>
    /// S-201: the IALA catalogue's single top-level rule is
    /// <c>main_PaperChart.xsl</c> (S-201 Annex D), and listed values encoded
    /// as labels reach the rules as their FC codes
    /// (<see cref="S201ListedValueDataView"/>).
    /// </summary>
    public static PortrayalProfile S201 { get; } = new()
    {
        EntryRule = "main_PaperChart",
        DecorateDataView = static view => new S201ListedValueDataView(view),
    };

    /// <summary>
    /// S-411: substitutes <c>Adapter/main.xsl</c> for the upstream
    /// <c>mainRule</c> and loads only explicitly named palettes.
    /// </summary>
    public static PortrayalProfile S411 { get; } = new()
    {
        CreateCatalogue = static provider => new S411PortrayalCatalogue(provider),
    };

    /// <summary>S-412: corrects the draft catalogue's wave-height rule include.</summary>
    public static PortrayalProfile S412 { get; } = new()
    {
        CreateCatalogue = static provider => new S412PortrayalCatalogue(provider),
    };

    /// <summary>
    /// S-421: the IEC 63173-1 catalogue's top-level rule is
    /// <c>main_Simplified.xsl</c>.
    /// </summary>
    public static PortrayalProfile S421 { get; } = new()
    {
        EntryRule = "main_Simplified",
    };
}
