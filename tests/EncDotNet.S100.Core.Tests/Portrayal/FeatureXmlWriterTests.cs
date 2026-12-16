using System.Xml;
using System.Xml.Linq;
using System.Xml.XPath;
using System.Xml.Xsl;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Core.Tests.Portrayal;

/// <summary>
/// Tests for <see cref="FeatureXmlWriter"/>, the Part 9 FeatureXML input
/// (S-100 Part 9 §9-7) written from a portrayal data view.
/// </summary>
public sealed class FeatureXmlWriterTests
{
    [Fact]
    public void Writes_points_features_and_information_types_in_order()
    {
        var root = Write(new GmlPortrayalDataView([Buoy(), Route()], [Status()]));

        Assert.Equal(["Points", "Features", "InformationTypes"], root.Elements().Select(e => e.Name.LocalName));
        var points = root.Element("Points")!.Elements("Point").ToList();
        Assert.Equal(["p1", "p2", "p3"], points.Select(p => p.Attribute("id")!.Value));
        Assert.Equal("36.95", points[0].Attribute("lat")!.Value);
        Assert.Equal("-76", points[0].Attribute("lon")!.Value);

        var buoy = root.Element("Features")!.Element("LateralBuoy")!;
        Assert.Equal("b1", buoy.Attribute("id")!.Value);
        Assert.Equal("Point", buoy.Attribute("primitive")!.Value);
        Assert.Equal("p1", buoy.Element("Point")!.Attribute("ref")!.Value);

        var route = root.Element("Features")!.Element("Route")!;
        Assert.Equal("Curve", route.Attribute("primitive")!.Value);
        Assert.Equal(["p2", "p3"], route.Elements("Point").Select(p => p.Attribute("ref")!.Value));

        var status = root.Element("InformationTypes")!.Element("AtonStatusInformation")!;
        Assert.Equal("i1", status.Attribute("id")!.Value);
        Assert.Equal("1", status.Element("changeTypes")!.Value);
    }

    [Fact]
    public void Writes_repeated_and_nested_attributes_and_leaves_out_empty_ones()
    {
        var buoy = Write(new GmlPortrayalDataView([Buoy()], [Status()])).Element("Features")!.Element("LateralBuoy")!;

        Assert.Equal(["3", "1"], buoy.Elements("colour").Select(e => e.Value));
        var name = Assert.Single(buoy.Elements("featureName"));
        Assert.Equal("Fairway", name.Element("name")!.Value);
        Assert.Equal("eng", name.Element("language")!.Value);
        Assert.Null(buoy.Element("emptyComplex"));
        Assert.Null(buoy.Element("emptySimple"));
    }

    [Fact]
    public void Writes_associations_by_role_with_feature_or_information_reference()
    {
        var buoy = Write(new GmlPortrayalDataView([Buoy(), Route()], [Status()])).Element("Features")!.Element("LateralBuoy")!;

        Assert.Equal("i1", buoy.Element("AtoNStatus")!.Attribute("informationRef")!.Value);
        Assert.Equal("r1", buoy.Element("peer")!.Attribute("featureRef")!.Value);
        Assert.Null(buoy.Element("missing"));
    }

    [Fact]
    public void Surface_writes_its_exterior_ring()
    {
        var area = new TestFeature
        {
            Id = "a1",
            FeatureType = "Area",
            GeometryType = S100GeometryType.Surface,
            ExteriorRing = [new(1, 1), new(1, 2), new(2, 2), new(1, 1)],
            InteriorRings = [[new(1.2, 1.2), new(1.2, 1.3), new(1.3, 1.3), new(1.2, 1.2)]],
        };

        var root = Write(new GmlPortrayalDataView([area], []));

        Assert.Equal("Surface", root.Element("Features")!.Element("Area")!.Attribute("primitive")!.Value);
        Assert.Equal(4, root.Element("Points")!.Elements().Count());
    }

    [Fact]
    public void Feature_without_geometry_is_no_geometry()
    {
        var root = Write(new GmlPortrayalDataView([new TestFeature { Id = "n1", FeatureType = "Route" }], []));

        Assert.Equal("NoGeometry", root.Element("Features")!.Element("Route")!.Attribute("primitive")!.Value);
        Assert.Empty(root.Element("Points")!.Elements());
    }

    [Fact]
    public void Composite_and_reversed_curves_are_written_in_traversal_order()
    {
        var view = new InMemoryPortrayalDataView();
        var a = new SpatialId(SpatialType.Point, 1);
        var b = new SpatialId(SpatialType.Point, 2);
        var c = new SpatialId(SpatialType.Point, 3);
        var first = new SpatialId(SpatialType.Curve, 10);
        var second = new SpatialId(SpatialType.Curve, 11);
        var composite = new SpatialId(SpatialType.CompositeCurve, 20);
        view.AddRecord(new SpatialPoint { Id = a, Position = new(0, 0) });
        view.AddRecord(new SpatialPoint { Id = b, Position = new(1, 1) });
        view.AddRecord(new SpatialPoint { Id = c, Position = new(2, 2) });
        view.AddRecord(new SpatialCurve { Id = first, StartPoint = a, EndPoint = b, ControlPoints = [new(0.5, 0.5)] });
        view.AddRecord(new SpatialCurve { Id = second, StartPoint = c, EndPoint = b, ControlPoints = [] });
        view.AddRecord(new SpatialCompositeCurve
        {
            Id = composite,
            Components = [new(first, SpatialOrientation.Forward), new(second, SpatialOrientation.Reverse)],
        });
        view.AddFeature("123", "1", new SpatialAssociation(composite, SpatialOrientation.Forward));

        var root = Write(view);

        Assert.Equal(["0", "0.5", "1", "1", "2"], root.Element("Points")!.Elements().Select(p => p.Attribute("lat")!.Value));
        var feature = Assert.Single(root.Element("Features")!.Elements());
        Assert.Equal("_x0031_23", feature.Name.LocalName);
        Assert.Equal("Curve", feature.Attribute("primitive")!.Value);
    }

    [Fact]
    public void FeatureTypesPresent_lists_each_code_once()
    {
        var writer = new FeatureXmlWriter(new GmlPortrayalDataView([Buoy(), Buoy(), Route()], []));

        Assert.Equal(["LateralBuoy", "Route"], writer.FeatureTypesPresent.Order());
    }

    [Fact]
    public void A_cancelled_token_stops_the_write()
    {
        var writer = new FeatureXmlWriter(new GmlPortrayalDataView([Buoy()], []));

        Assert.Throws<OperationCanceledException>(() => writer.GetFeatureXml(new CancellationToken(canceled: true)));
    }

    [Theory]
    [InlineData("count(//*)")]
    [InlineData("count(//@*)")]
    [InlineData("string(/Dataset/Features/LateralBuoy/featureName)")]
    [InlineData("string(/)")]
    [InlineData("count(/Dataset/Features/*[1]/following-sibling::*)")]
    [InlineData("name(/Dataset/Features/Route/preceding-sibling::*[1])")]
    [InlineData("count(//Point[@ref = /Dataset/Points/Point/@id])")]
    [InlineData("string(/Dataset/InformationTypes/*[@id = /Dataset/Features/LateralBuoy/AtoNStatus/@informationRef]/changeTypes)")]
    [InlineData("name(//changeTypes/ancestor::*[2])")]
    [InlineData("count(/Dataset/Features/LateralBuoy/descendant-or-self::node())")]
    [InlineData("string(/Dataset/Features/LateralBuoy/colour[last()])")]
    [InlineData("count(/Dataset/Features/*/preceding::Point)")]
    public void The_navigable_document_answers_XPath_as_an_XPathDocument_of_the_same_XML_does(string xpath)
    {
        var writer = new FeatureXmlWriter(new GmlPortrayalDataView([Buoy(), Route()], [Status()]));

        var expected = ParsedCopy(writer).CreateNavigator().Evaluate(xpath);
        var actual = writer.GetFeatureXml(TestContext.Current.CancellationToken).Evaluate(xpath);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void An_XSLT_transform_of_the_navigable_document_matches_one_of_an_XPathDocument()
    {
        // Sorting, keys, generate-id, axes and copy-of over every node kind.
        const string stylesheet = """
            <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
              <xsl:key name="point" match="Points/Point" use="@id"/>
              <xsl:template match="/">
                <out>
                  <xsl:for-each select="Dataset/Features/*">
                    <xsl:sort select="@id" order="descending"/>
                    <f code="{local-name()}" n="{count(Point)}" first="{key('point', Point[1]/@ref)/@lat}"
                       same="{generate-id(.) = generate-id(../*[@id = current()/@id])}">
                      <xsl:copy-of select="@*|*[not(self::Point)]"/>
                    </f>
                  </xsl:for-each>
                  <xsl:apply-templates select="//InformationTypes"/>
                </out>
              </xsl:template>
              <xsl:template match="InformationTypes/*">
                <i id="{@id}" refs="{count(//*[@informationRef = current()/@id])}"><xsl:value-of select="."/></i>
              </xsl:template>
            </xsl:stylesheet>
            """;
        var transform = new XslCompiledTransform();
        using (var reader = XmlReader.Create(new StringReader(stylesheet)))
            transform.Load(reader);
        var writer = new FeatureXmlWriter(new GmlPortrayalDataView([Buoy(), Route()], [Status()]));

        Assert.Equal(Transform(transform, ParsedCopy(writer)), Transform(transform, writer.GetFeatureXml(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public void The_navigable_document_compares_positions_in_document_order()
    {
        var navigator = new FeatureXmlWriter(new GmlPortrayalDataView([Buoy(), Route()], [Status()]))
            .GetFeatureXml(TestContext.Current.CancellationToken).CreateNavigator();
        var buoy = navigator.SelectSingleNode("/Dataset/Features/LateralBuoy");
        var route = navigator.SelectSingleNode("/Dataset/Features/Route");
        var buoyId = navigator.SelectSingleNode("/Dataset/Features/LateralBuoy/@id");
        Assert.NotNull(buoy);
        Assert.NotNull(route);
        Assert.NotNull(buoyId);

        Assert.Equal(XmlNodeOrder.Before, buoy.ComparePosition(route));
        Assert.Equal(XmlNodeOrder.After, route.ComparePosition(buoy));
        Assert.Equal(XmlNodeOrder.Same, buoy.ComparePosition(buoy.Clone()));
        Assert.Equal(XmlNodeOrder.Unknown, buoy.ComparePosition(ParsedCopy(new FeatureXmlWriter(new GmlPortrayalDataView([Buoy()], []))).CreateNavigator()));
        Assert.True(buoy.IsDescendant(buoyId));
        Assert.False(buoy.IsDescendant(route));
        Assert.False(buoyId.MoveToNext());
    }

    private static XPathDocument ParsedCopy(FeatureXmlWriter writer)
    {
        var text = new StringWriter();
        using (var xml = XmlWriter.Create(text, new XmlWriterSettings { OmitXmlDeclaration = true }))
            writer.Write(xml, TestContext.Current.CancellationToken);
        using var reader = XmlReader.Create(new StringReader(text.ToString()));
        return new XPathDocument(reader, XmlSpace.Preserve);
    }

    private static string Transform(XslCompiledTransform transform, IXPathNavigable input)
    {
        var output = new StringWriter();
        using (var xml = XmlWriter.Create(output, transform.OutputSettings))
            transform.Transform(input, null, xml);
        return output.ToString();
    }

    private static XElement Write(IPortrayalDataView view)
    {
        using var reader = new FeatureXmlWriter(view).GetFeatureXml(TestContext.Current.CancellationToken).ReadSubtree();
        return XDocument.Load(reader).Root!;
    }

    private static TestFeature Buoy() => new()
    {
        Id = "b1",
        FeatureType = "LateralBuoy",
        GeometryType = S100GeometryType.Point,
        Points = [new(36.95, -76.0)],
        Attributes = new S100AttributeSet(
        [
            S100Attribute.CreateSimple("colour", "3"),
            S100Attribute.CreateSimple("emptySimple", ""),
            S100Attribute.CreateComplex("featureName", new S100AttributeSet(
            [
                S100Attribute.CreateSimple("name", "Fairway"),
                S100Attribute.CreateSimple("language", "eng"),
            ])),
            S100Attribute.CreateComplex("emptyComplex", new S100AttributeSet([S100Attribute.CreateSimple("x", "")])),
            S100Attribute.CreateSimple("colour", "1"),
        ]),
        References =
        [
            new GmlReference { Role = "AtoNStatus", Href = "#i1" },
            new GmlReference { Role = "peer", Href = "#r1" },
            new GmlReference { Role = "missing", Href = "#nowhere" },
        ],
    };

    private static TestFeature Route() => new()
    {
        Id = "r1",
        FeatureType = "Route",
        GeometryType = S100GeometryType.Curve,
        Curves = [[new(10, 20), new(11, 21)]],
    };

    private static TestInformation Status() => new()
    {
        Id = "i1",
        TypeCode = "AtonStatusInformation",
        Attributes = S100AttributeSet.FromValues([new("changeTypes", "1")]),
    };

    private sealed class TestFeature : IS100Feature
    {
        public required string Id { get; init; }

        public required string FeatureType { get; init; }

        public S100GeometryType GeometryType { get; init; }

        public IReadOnlyList<GeoPosition> Points { get; init; } = [];

        public IReadOnlyList<IReadOnlyList<GeoPosition>> Curves { get; init; } = [];

        public IReadOnlyList<GeoPosition> ExteriorRing { get; init; } = [];

        public IReadOnlyList<IReadOnlyList<GeoPosition>> InteriorRings { get; init; } = [];

        public S100AttributeSet Attributes { get; init; } = S100AttributeSet.Empty;

        public IReadOnlyList<GmlReference> References { get; init; } = [];
    }

    private sealed class TestInformation : IS100InformationType
    {
        public required string Id { get; init; }

        public required string TypeCode { get; init; }

        public S100AttributeSet Attributes { get; init; } = S100AttributeSet.Empty;

        public IReadOnlyList<GmlReference> References { get; init; } = [];
    }
}
