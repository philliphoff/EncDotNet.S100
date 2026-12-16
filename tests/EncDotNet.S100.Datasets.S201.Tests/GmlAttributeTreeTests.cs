using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Datasets.S201.Tests;

/// <summary>
/// Checks that the reader keeps the full attribute tree and every association
/// through the shared GML parsing routine (S-100 Part 3 §3-5.3, Part 10b
/// §10b-11.4.1), on a probe added to the <c>aton_ais.gml</c> fixture.
/// </summary>
public class GmlAttributeTreeTests
{
    private static readonly string TestData = Path.Combine(AppContext.BaseDirectory, "TestData", "aton_ais.gml");

    [Fact]
    public void Open_KeepsRepeatedNestedAndUnknownAttributesAndAssociationsOfFeatures()
    {
        using var stream = GmlAttributeTreeProbe.Augment(TestData, "hostBuoy", "hostBuoy");

        var feature = S201Dataset.Open(stream).Features.Single(f => f.Id == "hostBuoy");

        GmlAttributeTreeProbe.AssertRead(feature.Attributes, feature.References, "hostBuoy");
    }
}
