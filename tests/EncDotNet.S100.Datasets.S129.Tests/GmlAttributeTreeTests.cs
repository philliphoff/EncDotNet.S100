using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Datasets.S129.Tests;

/// <summary>
/// Checks that the reader keeps the full attribute tree and every association
/// through the shared GML parsing routine (S-100 Part 3 §3-5.3, Part 10b
/// §10b-11.4.1), on a probe added to the <c>12900MCTDS130TS.gml</c> fixture.
/// </summary>
public class GmlAttributeTreeTests
{
    private static readonly string TestData = Path.Combine(AppContext.BaseDirectory, "TestData", "12900MCTDS130TS.gml");

    [Fact]
    public void Open_KeepsRepeatedNestedAndUnknownAttributesAndAssociationsOfFeatures()
    {
        using var stream = GmlAttributeTreeProbe.Augment(TestData, "TEST_PLAN_TORRES_STRAIT", "TEST_PLAN_TORRES_STRAIT");

        var feature = S129Dataset.Open(stream).Features.Single(f => f.Id == "TEST_PLAN_TORRES_STRAIT");

        GmlAttributeTreeProbe.AssertRead(feature.Attributes, feature.References, "TEST_PLAN_TORRES_STRAIT");
    }
}
