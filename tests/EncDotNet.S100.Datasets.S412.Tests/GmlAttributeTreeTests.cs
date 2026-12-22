using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Datasets.S412.Tests;

/// <summary>
/// Checks that the reader keeps the full attribute tree and every association
/// through the shared GML parsing routine (S-100 Part 3 §3-5.3, Part 10b
/// §10b-11.4.1), on a probe added to the <c>synthetic_all_warnings.gml</c> fixture.
/// </summary>
public class GmlAttributeTreeTests
{
    private static readonly string TestData = Path.Combine(AppContext.BaseDirectory, "TestData", "synthetic_all_warnings.gml");

    [Fact]
    public void Open_KeepsRepeatedNestedAndUnknownAttributesAndAssociationsOfFeatures()
    {
        using var stream = GmlAttributeTreeProbe.Augment(TestData, "WIND1", "WIND1", "DP1");

        var feature = S412Dataset.Open(stream).Features.Single(f => f.Id == "WIND1");

        GmlAttributeTreeProbe.AssertRead(feature.Attributes, feature.References, "WIND1");
    }

    [Fact]
    public void Open_KeepsRepeatedNestedAndUnknownAttributesAndAssociationsOfInformationTypes()
    {
        using var stream = GmlAttributeTreeProbe.Augment(TestData, "WIND1", "DP1");

        var info = S412Dataset.Open(stream).InformationTypes.Single(i => i.Id == "DP1");

        GmlAttributeTreeProbe.AssertRead(info.Attributes, info.References, "WIND1");
    }
}
