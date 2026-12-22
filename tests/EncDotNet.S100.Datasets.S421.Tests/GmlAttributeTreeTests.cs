using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Datasets.S421.Tests;

/// <summary>
/// Checks that the reader keeps the full attribute tree and every association
/// through the shared GML parsing routine (S-100 Part 3 §3-5.3, Part 10b
/// §10b-11.4.1), on a probe added to the <c>RTE-TEST-GBASIC.s421.gml</c> fixture.
/// </summary>
public class GmlAttributeTreeTests
{
    private static readonly string TestData = Path.Combine(AppContext.BaseDirectory, "TestData", "RTE-TEST-GBASIC.s421.gml");

    [Fact]
    public void Open_KeepsRepeatedNestedAndUnknownAttributesAndAssociationsOfFeatures()
    {
        using var stream = GmlAttributeTreeProbe.Augment(TestData, "RTE.WPT.1", "RTE.WPT.1", "RTE.INFO");

        var feature = S421Dataset.Open(stream).Features.Single(f => f.Id == "RTE.WPT.1");

        GmlAttributeTreeProbe.AssertRead(feature.Attributes, feature.References, "RTE.WPT.1");
    }

    [Fact]
    public void Open_KeepsRepeatedNestedAndUnknownAttributesAndAssociationsOfInformationTypes()
    {
        using var stream = GmlAttributeTreeProbe.Augment(TestData, "RTE.WPT.1", "RTE.INFO");

        var info = S421Dataset.Open(stream).InformationTypes.Single(i => i.Id == "RTE.INFO");

        GmlAttributeTreeProbe.AssertRead(info.Attributes, info.References, "RTE.WPT.1");
    }
}
