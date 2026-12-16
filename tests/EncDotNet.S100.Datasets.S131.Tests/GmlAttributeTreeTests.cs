using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Datasets.S131.Tests;

/// <summary>
/// Checks that the reader keeps the full attribute tree and every association
/// through the shared GML parsing routine (S-100 Part 3 §3-5.3, Part 10b
/// §10b-11.4.1), on a probe added to the <c>harbour_curve.gml</c> fixture.
/// </summary>
public class GmlAttributeTreeTests
{
    private static readonly string TestData = Path.Combine(AppContext.BaseDirectory, "TestData", "harbour_curve.gml");

    [Fact]
    public void Open_KeepsRepeatedNestedAndUnknownAttributesAndAssociationsOfFeatures()
    {
        using var stream = GmlAttributeTreeProbe.Augment(TestData, "f1", "f1");

        var feature = S131Dataset.Open(stream).Features.Single(f => f.Id == "f1");

        GmlAttributeTreeProbe.AssertRead(feature.Attributes, feature.References, "f1");
    }
}
