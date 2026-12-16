using EncDotNet.S100.Portrayals;

namespace EncDotNet.S100.Datasets.S201;

/// <summary>
/// The portrayal workarounds of S-201 (encoding-independent portrayal design
/// note §6.1). The bundled IALA catalogue is byte-identical to the upstream.
/// </summary>
public static class S201PortrayalWorkarounds
{
    /// <summary>
    /// H3: producers encode listed values as their labels, while the upstream
    /// <c>main_PaperChart.xsl</c> matches the Feature Catalogue's numeric codes
    /// (S-201 Edition 2.0.0 Annex C2; S-100 Part 10b §10b-8.2.4), and give
    /// buoys and beacons no shape or colour. <see cref="S201ListedValueDataView"/>
    /// presents each label as its code and supplies the IALA-A shape and
    /// colour defaults. A producer defect rather than a catalogue one: the
    /// view checks each value, and a dataset that encodes codes reads
    /// unchanged.
    /// </summary>
    public static PortrayalWorkaround ListedValueCodes { get; } = new(
        "s201.listed-value-codes",
        "Producers encode listed values as labels; the IALA rules compare numeric codes.",
        null,
        CatalogueMatch.Any("S-201"),
        ["S-201 PC 2.0.0"],
        new DataViewDecoratorHook(static (view, _) => new S201ListedValueDataView(view)));

    /// <summary>Every S-201 workaround.</summary>
    public static IReadOnlyList<PortrayalWorkaround> All { get; } = [ListedValueCodes];
}
