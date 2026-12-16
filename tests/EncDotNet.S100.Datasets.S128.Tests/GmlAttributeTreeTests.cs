using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Datasets.S128.Tests;

/// <summary>
/// Checks that the reader keeps the full attribute tree and every association
/// through the shared GML parsing routine (S-100 Part 3 §3-5.3, Part 10b
/// §10b-11.4.1), on a probe added to the <c>S128_TDS_sample.gml</c> fixture.
/// </summary>
public class GmlAttributeTreeTests
{
    private static readonly string TestData = Path.Combine(AppContext.BaseDirectory, "TestData", "S128_TDS_sample.gml");

    [Fact]
    public void Open_KeepsRepeatedNestedAndUnknownAttributesAndAssociationsOfFeatures()
    {
        using var stream = GmlAttributeTreeProbe.Augment(TestData, "ID0002", "ID0002");

        var feature = S128Dataset.Open(stream).Features.Single(f => f.Id == "ID0002");

        GmlAttributeTreeProbe.AssertRead(feature.Attributes, feature.References, "ID0002");
    }
}
