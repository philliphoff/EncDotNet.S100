using EncDotNet.S100.Portrayals;

namespace EncDotNet.S100.Datasets.S123;

/// <summary>
/// The portrayal workarounds of S-123 (encoding-independent portrayal design
/// note §6.1). The bundled Portrayal Catalogue 2.0.0 is byte-identical to the
/// upstream commit recorded in <c>content/S123/README.md</c>.
/// </summary>
public static class S123PortrayalWorkarounds
{
    /// <summary>The id of the catalogue's single viewing-group layer, which every display mode lists.</summary>
    internal const string LayerId = "1";

    /// <summary>
    /// H1: the catalogue's display modes leave out the viewing groups its rules
    /// draw in. Every feature rule draws in 31020, labels add text groups 11
    /// and 32, the fallback rule draws in 21010 and the shared scripts add
    /// 90020, 90021 and 90022; but <c>portrayal_catalogue.xml</c> declares
    /// only 11 and 38010, and its one viewing-group layer (id <c>1</c>), which
    /// DisplayBase, StandardDisplay and OtherInformation all list, holds only
    /// 38010 (S-100 Part 9 §9-13.3.12 to §9-13.3.18). A drawing instruction
    /// is shown only when all its groups are (Part 9 §9-11.1.3), so S-123
    /// drew nothing except under the All category. The overlay serves the
    /// upstream document with every unshown group the rules emit added to
    /// layer 1, and declared, so S-123 draws in every display mode alike, as
    /// the catalogue's single layer intends. Applies while a group the rules
    /// emit is in no display mode (<see cref="PortrayalDefectChecks.ViewingGroupsOutsideDisplayModes"/>).
    /// Reported upstream as iho-ohi/S-123-Product-Specification-Development#45.
    /// </summary>
    public static PortrayalWorkaround ViewingGroupLayer { get; } = new(
        "s123.viewing-group-layer",
        "The rules draw in viewing groups (31020, 21010, 11, 32, 9002x) that no display mode of portrayal_catalogue.xml lists (iho-ohi/S-123-Product-Specification-Development#45).",
        new Uri("https://github.com/iho-ohi/S-123-Product-Specification-Development/issues/45"),
        CatalogueMatch.Any("S-123"),
        ["S-123 PC 2.0.0"],
        new CatalogueOverlayHook(
            [ViewingGroupCoverage.AddUnshownGroupsToLayer(LayerId)],
            PortrayalDefectChecks.ViewingGroupsOutsideDisplayModes()));

    /// <summary>Every S-123 workaround.</summary>
    public static IReadOnlyList<PortrayalWorkaround> All { get; } = [ViewingGroupLayer];
}
