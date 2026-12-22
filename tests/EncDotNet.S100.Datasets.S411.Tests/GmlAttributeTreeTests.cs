using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Datasets.S411.Tests;

/// <summary>
/// Checks that the reader keeps the full attribute tree and every association
/// through the shared GML parsing routine (S-100 Part 3 §3-5.3, Part 10b
/// §10b-11.4.1), on a probe added to the <c>iho_4112C00TDS001.gml</c> fixture.
/// </summary>
public class GmlAttributeTreeTests
{
    private static readonly string TestData = Path.Combine(AppContext.BaseDirectory, "TestData", "iho_4112C00TDS001.gml");

    [Fact]
    public void Open_KeepsRepeatedNestedAndUnknownAttributesAndAssociationsOfFeatures()
    {
        using var stream = GmlAttributeTreeProbe.Augment(TestData, "ID1", "ID1");

        var feature = S411Dataset.Open(stream).Features.Single(f => f.Id == "ID1");

        GmlAttributeTreeProbe.AssertRead(feature.Attributes, feature.References, "ID1");
    }
}
