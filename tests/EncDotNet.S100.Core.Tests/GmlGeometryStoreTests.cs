using System.Xml.Linq;
using EncDotNet.S100.Features;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Core.Tests;

/// <summary>
/// Tests for <see cref="GmlGeometryStore"/>: geometry given by reference
/// (S-100 Part 10b §10b-10.1.4) and inline-wins (§10b-11.3.1).
/// </summary>
public class GmlGeometryStoreTests
{
    private const string Header =
        """
        <X:Dataset xmlns:X="http://example.org/app"
                   xmlns:S100="http://www.iho.int/s100gml/5.0"
                   xmlns:gml="http://www.opengis.net/gml/3.2"
                   xmlns:xlink="http://www.w3.org/1999/xlink" gml:id="DS">
        """;

    private static XElement Parse(string members) =>
        XElement.Parse(Header + members + "</X:Dataset>");

    private static XElement Feature(XElement root, string id) =>
        root.Descendants().Single(e => (string?)e.Attribute(GmlNamespaces.Gml + "id") == id);

    private const string PointA =
        """
        <X:member><X:Buoy gml:id="f1"><X:geometry>
          <S100:pointProperty><S100:Point gml:id="p1"><gml:pos>10 20</gml:pos></S100:Point></S100:pointProperty>
        </X:geometry></X:Buoy></X:member>
        """;

    [Fact]
    public void Build_IndexesGmlAndS100GeometryById()
    {
        var root = Parse(PointA +
            """
            <X:member><X:Line gml:id="f2"><X:geometry>
              <S100:curveProperty><gml:Curve gml:id="c1"><gml:segments><gml:LineStringSegment>
                <gml:posList>1 2 3 4</gml:posList></gml:LineStringSegment></gml:segments></gml:Curve></S100:curveProperty>
            </X:geometry></X:Line></X:member>
            """);

        var store = GmlGeometryStore.Build(root);

        Assert.Equal(2, store.Count);
        Assert.True(store.TryGetGeometry("p1", out var point));
        Assert.Equal("Point", point.Name.LocalName);
        Assert.True(store.TryGetGeometry("c1", out _));
        Assert.False(store.TryGetGeometry("f1", out _));
    }

    [Fact]
    public void ResolveReferences_CopiesReferencedGeometryIntoProperty()
    {
        var root = Parse(PointA +
            """
            <X:member><X:Light gml:id="f2"><X:geometry>
              <S100:pointProperty xlink:href="#p1"/>
            </X:geometry></X:Light></X:member>
            """);

        var unresolved = GmlGeometryStore.ResolveGeometryReferences(root);

        Assert.Empty(unresolved);
        var position = GmlCoordinateParser.ParsePointElement(
            Feature(root, "f2").Descendants().Single(e => e.Name.LocalName == "pointProperty"), null);
        Assert.Equal(new DataModel.GeoPosition(10, 20), position);
    }

    [Fact]
    public void ResolveReferences_InlineGeometryWins()
    {
        var root = Parse(PointA +
            """
            <X:member><X:Light gml:id="f2"><X:geometry>
              <S100:pointProperty xlink:href="#p1"><S100:Point gml:id="p2"><gml:pos>30 40</gml:pos></S100:Point></S100:pointProperty>
            </X:geometry></X:Light></X:member>
            """);

        var unresolved = GmlGeometryStore.ResolveGeometryReferences(root);

        Assert.Empty(unresolved);
        var property = Feature(root, "f2").Descendants().Single(e => e.Name.LocalName == "pointProperty");
        var point = Assert.Single(property.Elements());
        Assert.Equal("p2", (string?)point.Attribute(GmlNamespaces.Gml + "id"));
    }

    [Fact]
    public void ResolveReferences_ResolvesReferencesInsideResolvedCopies()
    {
        var root = Parse(
            """
            <X:member><X:Line gml:id="f1"><X:geometry>
              <S100:curveProperty><gml:Curve gml:id="c1"><gml:segments><gml:LineStringSegment>
                <gml:posList>1 2 3 4</gml:posList></gml:LineStringSegment></gml:segments></gml:Curve></S100:curveProperty>
            </X:geometry></X:Line></X:member>
            <X:member><X:Line gml:id="f2"><X:geometry>
              <S100:curveProperty><gml:CompositeCurve gml:id="cc1"><gml:curveMember xlink:href="#c1"/></gml:CompositeCurve></S100:curveProperty>
            </X:geometry></X:Line></X:member>
            <X:member><X:Line gml:id="f3"><X:geometry>
              <S100:curveProperty xlink:href="#cc1"/>
            </X:geometry></X:Line></X:member>
            """);

        var unresolved = GmlGeometryStore.ResolveGeometryReferences(root);

        Assert.Empty(unresolved);
        var curve = Feature(root, "f3").Descendants().Single(e => e.Name.LocalName == "curveProperty");
        Assert.Equal(2, GmlCoordinateParser.ParseCurveCoordinates(curve).Count);
    }

    [Theory]
    [InlineData("#missing", "no geometry with gml:id 'missing'")]
    [InlineData("#f1", "no geometry with gml:id 'f1'")]
    [InlineData("other.gml#p1", "only same-document references")]
    public void ResolveReferences_ReportsUnresolvableReference(string href, string reason)
    {
        var root = Parse(PointA +
            $"""
            <X:member><X:Light gml:id="f2"><X:geometry>
              <S100:pointProperty xlink:href="{href}"/>
            </X:geometry></X:Light></X:member>
            """);

        var unresolved = GmlGeometryStore.ResolveGeometryReferences(root);

        var reference = Assert.Single(unresolved);
        Assert.Equal(href, reference.Href);
        Assert.Equal("pointProperty", reference.PropertyName);
        Assert.Equal("f2", reference.FeatureId);
        Assert.Equal("Light", reference.FeatureType);
        Assert.Contains(reason, reference.Reason.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveReferences_ReportsSelfReferenceInsteadOfLooping()
    {
        var root = Parse(
            """
            <X:member><X:Line gml:id="f1"><X:geometry>
              <S100:curveProperty><gml:CompositeCurve gml:id="cc1"><gml:curveMember xlink:href="#cc1"/></gml:CompositeCurve></S100:curveProperty>
            </X:geometry></X:Line></X:member>
            """);

        var reference = Assert.Single(GmlGeometryStore.ResolveGeometryReferences(root));

        Assert.Equal("curveMember", reference.PropertyName);
        Assert.Contains("contains the reference", reference.Reason.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Rule_ReportsEachUnresolvedReferenceAsError()
    {
        GmlUnresolvedGeometryReference[] unresolved =
        [
            new("#a", "surfaceProperty", "f1", "RestrictedArea", $"no geometry with gml:id 'a' in the dataset"),
        ];
        var rule = GmlGeometryReferenceRules.UnresolvedReferences<GmlUnresolvedGeometryReference[]>(
            "S-127", model => model, _ => "DS");

        var finding = Assert.Single(rule.Evaluate(unresolved, ValidationContext.Default));

        Assert.Equal("S127-GML-GEOM-REF", rule.RuleId);
        Assert.Equal("S127-GML-GEOM-REF", finding.RuleId);
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
        Assert.Equal("f1", finding.RelatedFeatureId);
        Assert.Equal("RestrictedArea", finding.FeatureType);
        Assert.Equal("DS", finding.DatasetId);
        Assert.Contains("#a", finding.Message, StringComparison.Ordinal);
    }
}
