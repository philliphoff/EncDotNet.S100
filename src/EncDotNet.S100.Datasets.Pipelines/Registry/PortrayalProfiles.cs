using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S123;
using EncDotNet.S100.Datasets.S125;
using EncDotNet.S100.Datasets.S128;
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
/// <remarks>
/// The workarounds each profile carries are listed, with the defect and hook
/// of each, in the encoding-independent portrayal design note §6.1.
/// </remarks>
public static class PortrayalProfiles
{
    /// <summary>
    /// S-101: the S-101 Lua portrayal workarounds
    /// (<see cref="S101PortrayalWorkarounds.All"/>).
    /// </summary>
    public static PortrayalProfile S101 { get; } = new()
    {
        Workarounds = S101PortrayalWorkarounds.All,
    };

    /// <summary>
    /// S-401: the S-101 Lua portrayal workarounds, which include the IEHG
    /// catalogue patches scoped to S-401 (<see cref="S101PortrayalWorkarounds.All"/>).
    /// </summary>
    public static PortrayalProfile S401 { get; } = new()
    {
        Workarounds = S101PortrayalWorkarounds.All,
    };

    /// <summary>S-57: drawn through the S-101 catalogue, so the S-101 workarounds.</summary>
    public static PortrayalProfile S57 { get; } = new()
    {
        Workarounds = S101PortrayalWorkarounds.All,
    };

    /// <summary>
    /// S-123: the catalogue's single viewing-group layer gains the viewing
    /// groups the rules draw in, so every display mode shows S-123
    /// (<see cref="S123PortrayalWorkarounds.ViewingGroupLayer"/>).
    /// </summary>
    public static PortrayalProfile S123 { get; } = new()
    {
        Workarounds = S123PortrayalWorkarounds.All,
    };

    /// <summary>
    /// S-125: the workarounds of the aids pass over the S-101 catalogue
    /// (<see cref="S125PortrayalWorkarounds.AidsPass"/>). They are scoped to
    /// the S-101 catalogue, so the S-125 catalogue's own pass draws unadapted.
    /// </summary>
    public static PortrayalProfile S125 { get; } = new()
    {
        Workarounds = S125PortrayalWorkarounds.AidsPass,
    };

    /// <summary>
    /// S-128: the <c>main</c> rule is served as <c>Adapter/outlineOnly.xsl</c>
    /// so product coverages draw as outlines (S-98 Main §9.2.1;
    /// <see cref="S128PortrayalWorkarounds.OutlineOnly"/>).
    /// </summary>
    public static PortrayalProfile S128 { get; } = new()
    {
        Workarounds = S128PortrayalWorkarounds.All,
    };

    /// <summary>
    /// S-201: the IALA catalogue's single top-level rule is
    /// <c>main_PaperChart.xsl</c> (S-201 Annex D), and listed values encoded
    /// as labels reach the rules as their FC codes
    /// (<see cref="S201PortrayalWorkarounds.ListedValueCodes"/>).
    /// </summary>
    public static PortrayalProfile S201 { get; } = new()
    {
        EntryRule = "main_PaperChart",
        Workarounds = S201PortrayalWorkarounds.All,
    };

    /// <summary>
    /// S-411: the source GML is the XSLT input and <c>Adapter/main.xsl</c>
    /// replaces the upstream <c>mainRule</c> (<see cref="S411PortrayalWorkarounds.All"/>).
    /// </summary>
    public static PortrayalProfile S411 { get; } = new()
    {
        Workarounds = S411PortrayalWorkarounds.All,
    };

    /// <summary>
    /// S-412: serves the wave-height rule <c>main.xsl</c> includes
    /// (<see cref="S412PortrayalWorkarounds.WaveHeightRule"/>).
    /// </summary>
    public static PortrayalProfile S412 { get; } = new()
    {
        Workarounds = S412PortrayalWorkarounds.All,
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
