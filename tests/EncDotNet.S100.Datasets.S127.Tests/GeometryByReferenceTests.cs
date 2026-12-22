using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S127.DataModel;
using EncDotNet.S100.Datasets.S127.Validation;
using EncDotNet.S100.Features;

namespace EncDotNet.S100.Datasets.S127.Tests;

/// <summary>
/// Geometry given by reference (S-100 Part 10b §10b-10.1.4): a geometry
/// property carrying only <c>xlink:href="#id"</c> takes the geometry instance
/// with that <c>gml:id</c>.
/// </summary>
public class GeometryByReferenceTests
{
    private static S127Dataset Load() =>
        S127Dataset.Open(Path.Combine("TestData", "marine_geometry_by_reference.gml"));

    private static S127Feature Feature(S127Dataset dataset, string id) =>
        dataset.Features.Single(f => f.Id == id);

    [Fact]
    public void ReferencingFeature_TakesReferencedExteriorRing()
    {
        var dataset = Load();
        var referenced = Feature(dataset, "a1");
        var referencing = Feature(dataset, "a2");

        Assert.Equal(S100GeometryType.Surface, referencing.GeometryType);
        Assert.Equal(5, referenced.ExteriorRing.Count);
        Assert.Equal(referenced.ExteriorRing, referencing.ExteriorRing);
    }

    [Fact]
    public void InlineGeometry_WinsOverReference()
    {
        var dataset = Load();
        var feature = Feature(dataset, "a3");

        Assert.Equal(S100GeometryType.Surface, feature.GeometryType);
        Assert.Equal(new GeoPosition(29.6, -94.4), feature.ExteriorRing[0]);
        Assert.NotEqual(Feature(dataset, "a1").ExteriorRing, feature.ExteriorRing);
    }

    [Fact]
    public void CompositeCurveMember_ByReference_IsResolved()
    {
        var dataset = Load();

        Assert.Equal(Feature(dataset, "c0").Curves, Feature(dataset, "c1").Curves);
    }

    [Fact]
    public void DanglingReference_IsReportedNotThrown()
    {
        var dataset = Load();

        var unresolved = Assert.Single(dataset.UnresolvedGeometryReferences);
        Assert.Equal("#s.missing", unresolved.Href);
        Assert.Equal("a4", unresolved.FeatureId);
        Assert.Empty(Feature(dataset, "a4").ExteriorRing);
    }

    [Fact]
    public void DanglingReference_ProducesValidationFinding()
    {
        var model = S127MarineServicesDataset.From(Load(), out _);

        var report = S127MarineServicesRules.Validate(model);

        var finding = Assert.Single(report.Findings, f => f.RuleId == "S127-GML-GEOM-REF");
        Assert.Equal("a4", finding.RelatedFeatureId);
        Assert.Contains("#s.missing", finding.Message, StringComparison.Ordinal);
    }
}
