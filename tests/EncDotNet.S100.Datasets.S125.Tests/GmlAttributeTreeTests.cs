using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Datasets.S125.Tests;

/// <summary>
/// Checks that the reader keeps the full attribute tree and every association
/// through the shared GML parsing routine (S-100 Part 3 §3-5.3, Part 10b
/// §10b-11.4.1), on a probe added to the <c>aton_chesapeake.gml</c> fixture.
/// </summary>
public class GmlAttributeTreeTests
{
    private static readonly string TestData = Path.Combine(AppContext.BaseDirectory, "TestData", "aton_chesapeake.gml");

    [Fact]
    public void Open_KeepsRepeatedNestedAndUnknownAttributesAndAssociationsOfFeatures()
    {
        using var stream = GmlAttributeTreeProbe.Augment(TestData, "lb_port_1", "lb_port_1", "status_temporary");

        var feature = S125Dataset.Open(stream).Features.Single(f => f.Id == "lb_port_1");

        GmlAttributeTreeProbe.AssertRead(feature.Attributes, feature.References, "lb_port_1");
    }

    [Fact]
    public void Open_KeepsRepeatedNestedAndUnknownAttributesAndAssociationsOfInformationTypes()
    {
        using var stream = GmlAttributeTreeProbe.Augment(TestData, "lb_port_1", "status_temporary");

        var info = S125Dataset.Open(stream).InformationTypes.Single(i => i.Id == "status_temporary");

        GmlAttributeTreeProbe.AssertRead(info.Attributes, info.References, "lb_port_1");
    }
}
