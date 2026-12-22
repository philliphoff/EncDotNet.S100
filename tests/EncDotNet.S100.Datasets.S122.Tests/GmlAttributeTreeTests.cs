using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Datasets.S122.Tests;

/// <summary>
/// Checks that the reader keeps the full attribute tree and every association
/// through the shared GML parsing routine (S-100 Part 3 §3-5.3, Part 10b
/// §10b-11.4.1), on a probe added to the <c>122TESTDATASET.gml</c> fixture.
/// </summary>
public class GmlAttributeTreeTests
{
    private static readonly string TestData = Path.Combine(AppContext.BaseDirectory, "TestData", "122TESTDATASET.gml");

    [Fact]
    public void Open_KeepsRepeatedNestedAndUnknownAttributesAndAssociationsOfFeatures()
    {
        using var stream = GmlAttributeTreeProbe.Augment(TestData, "FEATURE_ID_0001", "FEATURE_ID_0001");

        var feature = S122Dataset.Open(stream).Features.Single(f => f.Id == "FEATURE_ID_0001");

        GmlAttributeTreeProbe.AssertRead(feature.Attributes, feature.References, "FEATURE_ID_0001");
    }
}
