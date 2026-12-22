using System.Xml.Linq;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Core.Tests.Validation;

/// <summary>
/// The S-158:100 Part 10b rules on small synthetic datasets: a clean one, one
/// edit per breach, and the same breaches in the older and non-S-100 forms.
/// </summary>
public class S158Part100GmlRulesTests
{
    private const string Crs = "http://www.opengis.net/def/crs/EPSG/0/4326";
    private const string PointGeometry = """<S100:pointProperty><S100:Point gml:id="p.1"><gml:pos>50.0 -1.0</gml:pos></S100:Point></S100:pointProperty>""";
    private const string CurveGeometry = """<S100:curveProperty><S100:Curve gml:id="c.1"><gml:segments><gml:LineStringSegment interpolation="linear"><gml:posList>50.0 -1.0 50.1 -1.1</gml:posList></gml:LineStringSegment></gml:segments></S100:Curve></S100:curveProperty>""";
    private const string Association = """<X:theAuthority xlink:href="#a.1" xlink:title="Control"/>""";
    private const string Mask = """<S100:maskReference xlink:href="#c.1" xlink:role="truncated"/>""";

    private const string Clean = $"""
        <X:Dataset xmlns:X="http://example.org/X/1.0" xmlns:S100="http://www.iho.int/s100gml/5.0"
                   xmlns:gml="http://www.opengis.net/gml/3.2" xmlns:xlink="http://www.w3.org/1999/xlink" gml:id="ds">
          <gml:boundedBy><gml:Envelope srsName="{Crs}"><gml:lowerCorner>49 -2</gml:lowerCorner><gml:upperCorner>51 0</gml:upperCorner></gml:Envelope></gml:boundedBy>
          <S100:DatasetIdentificationInformation>
            <S100:encodingSpecification>S-100 Part 10b</S100:encodingSpecification>
            <S100:encodingSpecificationEdition>5.2</S100:encodingSpecificationEdition>
            <S100:productIdentifier>S-999</S100:productIdentifier>
            <S100:productEdition>1.0.0</S100:productEdition>
            <S100:applicationProfile>1</S100:applicationProfile>
            <S100:datasetFileIdentifier>999XX00TEST.GML</S100:datasetFileIdentifier>
            <S100:datasetTitle>Test</S100:datasetTitle>
            <S100:datasetReferenceDate>2026-12-01</S100:datasetReferenceDate>
            <S100:datasetLanguage>eng</S100:datasetLanguage>
            <S100:datasetTopicCategory>oceans</S100:datasetTopicCategory>
            <S100:datasetPurpose>base</S100:datasetPurpose>
            <S100:updateNumber>0</S100:updateNumber>
          </S100:DatasetIdentificationInformation>
          <X:members>
            <X:Buoy gml:id="f.1"><X:geometry>{PointGeometry}</X:geometry>{Association}</X:Buoy>
            <X:Track gml:id="f.2"><X:geometry>{CurveGeometry}</X:geometry></X:Track>
            <X:Zone gml:id="f.3"><X:geometry><S100:surfaceProperty><S100:Surface gml:id="s.1"><gml:patches><gml:PolygonPatch interpolation="planar"><gml:exterior><gml:LinearRing><gml:posList>50 -1 50 0 51 0 50 -1</gml:posList></gml:LinearRing></gml:exterior></gml:PolygonPatch></gml:patches></S100:Surface>{Mask}</S100:surfaceProperty></X:geometry></X:Zone>
            <X:Authority gml:id="a.1"/>
          </X:members>
        </X:Dataset>
        """;

    private sealed record Model(GmlEncodingInspection? Encoding);

    private static readonly ValidationRuleSet<Model> Rules = new(S158Part100GmlRules.For<Model>(m => m.Encoding, _ => "ds"));

    private static ValidationReport Run(
        string gml,
        GmlAxisOrder axisOrder = GmlAxisOrder.LatitudeFirst,
        bool usesS100Profile = true,
        ValidationContext? context = null)
    {
        var root = XDocument.Parse(gml).Root;
        Assert.NotNull(root);
        return Rules.Run(new Model(GmlEncodingInspection.Inspect(root, axisOrder, usesS100Profile)), context);
    }

    // The dataset with one edit, which must apply.
    private static string Edit(string find, string replace, string source = Clean)
    {
        Assert.Contains(find, source, StringComparison.Ordinal);
        return source.Replace(find, replace, StringComparison.Ordinal);
    }

    // The same dataset in the S-100 Edition 4.0.0 form.
    private static string Older(string gml = Clean) => Edit("http://www.iho.int/s100gml/5.0", "http://www.iho.int/s100gml/1.0", gml);

    private static string[] Ids(ValidationReport report) => [.. report.Findings.Select(f => f.RuleId["S158-100-".Length..])];

    [Fact]
    public void CleanDataset_HasNoFindings()
    {
        Assert.Empty(Run(Clean).Findings);
        Assert.Empty(Run(Older()).Findings);
    }

    [Fact]
    public void ModelWithoutInspection_HasNoFindings() => Assert.Empty(Rules.Run(new Model(null)).Findings);

    [Theory]
    // Prohibited standard object properties, on a feature and a geometry.
    [InlineData("100_0163", "<X:Authority gml:id=\"a.1\"/>", "<X:Authority gml:id=\"a.1\"><gml:name>N</gml:name></X:Authority>")]
    [InlineData("100_0163", "<gml:pos>50.0 -1.0</gml:pos>", "<gml:description>D</gml:description><gml:pos>50.0 -1.0</gml:pos>")]
    [InlineData("100_0165", "interpolation=\"linear\"", "interpolation=\"clothoid\"")]
    [InlineData("100_0166", "<S100:pointProperty>", "<S100:pointProperty xlink:href=\"#p.1\">")]
    [InlineData("100_0167", "xlink:href=\"#c.1\"", "xlink:href=\"#c.404\"")]
    [InlineData("100_0168", "xlink:role=\"truncated\"", "xlink:role=\"hidden\"")]
    [InlineData("100_0168", " xlink:role=\"truncated\"", "")]
    [InlineData("100_0169", "xlink:role=\"truncated\"", "xlink:role=\"truncated\" xlink:title=\"T\"")]
    [InlineData("100_0170", "xlink:href=\"#c.1\"", "xlink:href=\"other.gml#c.1\"")]
    [InlineData("100_0170", "xlink:href=\"#c.1\" ", "")]
    [InlineData("100_0171", CurveGeometry, """<S100:curveProperty><S100:Curve gml:id="c.1"><gml:segments><gml:CircleByCenterPoint interpolation="circularArcCenterPointWithRadius" numArc="1"><gml:pos>50 -1</gml:pos><gml:radius uom="m">5</gml:radius></gml:CircleByCenterPoint></gml:segments></S100:Curve></S100:curveProperty>""")]
    [InlineData("100_0172", "xlink:href=\"#a.1\"", "xlink:href=\"a.1\"")]
    [InlineData("100_0172", "xlink:href=\"#a.1\"", "xlink:href=\"http://example.org/other.gml#a.1\"")]
    [InlineData("100_0173", "xlink:title=\"Control\"", "xlink:title=\"Control\" xlink:arcrole=\"roles/theAuthority\"")]
    [InlineData("100_0174", "xlink:title=\"Control\"", "xlink:title=\"Control\" xlink:type=\"simple\"")]
    [InlineData("100_0175", " xlink:title=\"Control\"", "")]
    [InlineData("100_0177", "<gml:pos>50.0 -1.0</gml:pos>", "<S100:informationAssociation xlink:href=\"#a.1\" xlink:title=\"Quality\"/><gml:pos>50.0 -1.0</gml:pos>")]
    [InlineData("100_0177", "<gml:pos>50.0 -1.0</gml:pos>", "<S100:informationAssociation xlink:href=\"#a.1\" xlink:title=\"Quality\" xlink:arcrole=\"http://example.org/theQuality\"/><gml:pos>50.0 -1.0</gml:pos>")]
    [InlineData("100_0178", "xlink:href=\"#a.1\"", "xlink:href=\"#a.404\"")]
    // A geometry isn't a feature or information type.
    [InlineData("100_0178", "xlink:href=\"#a.1\"", "xlink:href=\"#p.1\"")]
    [InlineData("100_0179", "<S100:datasetLanguage>eng</S100:datasetLanguage>", "")]
    [InlineData("100_0179", "2026-12-01", "20261201")]
    [InlineData("100_0179", ">oceans<", ">extraTerrestrial<")]
    [InlineData("100_0179", ">0</S100:updateNumber>", ">-1</S100:updateNumber>")]
    [InlineData("100_0180", " srsName=\"http://www.opengis.net/def/crs/EPSG/0/4326\"", "")]
    [InlineData("100_0181", "<S100:Point gml:id=\"p.1\">", "<S100:Point gml:id=\"p.1\" srsName=\"https://www.opengis.net/def/crs/EPSG/0/4326\">")]
    [InlineData("100_0182", "<gml:pos>50.0 -1.0</gml:pos>", "<gml:pos>50.0 -1.0 3.0</gml:pos>")]
    [InlineData("100_0182", "50.0 -1.0 50.1 -1.1", "50.0 -1.0 50.1")]
    [InlineData("100_0182", "50.0 -1.0 50.1 -1.1", "50.0 -1.0")]
    [InlineData("100_0182", "<gml:pos>50.0 -1.0</gml:pos>", "<gml:pos srsDimension=\"3\">50.0 -1.0 3.0</gml:pos>")]
    [InlineData("100_0183", "<gml:pos>50.0 -1.0</gml:pos>", "<gml:pos>95.0 -1.0</gml:pos>")]
    [InlineData("100_0183", "<gml:pos>50.0 -1.0</gml:pos>", "<gml:pos>50.0 west</gml:pos>")]
    [InlineData("100_0184", Crs, "EPSG:4326")]
    [InlineData("100_0184", Crs, "urn:ogc:def:crs:EPSG::4326")]
    [InlineData("100_0185", "X:Dataset", "X:DataSet")]
    public void Breach_IsReportedOnce(string checkId, string find, string replace)
    {
        var report = Run(Edit(find, replace));

        var finding = Assert.Single(report.Findings);
        Assert.Equal($"S158-100-{checkId}", finding.RuleId);
        Assert.Equal(S158Part100Checks.Get(checkId).Severity, finding.Severity);
        Assert.Equal("ds", finding.DatasetId);
    }

    [Fact]
    public void Finding_NamesTheObjectAndPlacesIt()
    {
        var finding = Assert.Single(Run(Edit("50.0 -1.0 50.1 -1.1", "50.0 -1.0 50.1 -190 50.2 -191")).Findings);

        Assert.Equal("f.2", finding.RelatedFeatureId);
        Assert.Equal("Track", finding.FeatureType);
        Assert.Equal(new EncDotNet.S100.DataModel.GeoPosition(50.1, -190), finding.Point);
        Assert.Contains("the first of 2", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingHeader_IsReported()
    {
        var root = XElement.Parse(Clean);
        root.Elements().Single(e => e.Name.LocalName == "DatasetIdentificationInformation").Remove();

        Assert.Equal(["100_0179"], Ids(Run(root.ToString())));
        // S-100 Edition 4.0.0 doesn't make it mandatory.
        Assert.Empty(Run(Older(root.ToString())).Findings);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("loxodromic")]
    [InlineData("geodesic")]
    public void PermittedInterpolation_IsNotReported(string interpolation) =>
        Assert.Empty(Run(Edit("interpolation=\"linear\"", $"interpolation=\"{interpolation}\"")).Findings);

    [Fact]
    public void HttpsCrsUri_IsAccepted() =>
        Assert.Empty(Run(Edit(Crs, "https://www.opengis.net/def/crs/EPSG/0/4326")).Findings);

    [Fact]
    public void S100CircleByCentrePoint_IsNotReported() =>
        Assert.Empty(Run(Edit(CurveGeometry, """<S100:curveProperty><S100:Curve gml:id="c.1"><gml:segments><S100:CircleByCenterPoint interpolation="circularArcCenterPointWithRadius"><gml:pos>50 -1</gml:pos><S100:radius uom="m">5</S100:radius></S100:CircleByCenterPoint></gml:segments></S100:Curve></S100:curveProperty>""")).Findings);

    [Fact]
    public void SpatialInformationAssociation_WithDataRole_IsNotReported() =>
        Assert.Empty(Run(Edit("<gml:pos>50.0 -1.0</gml:pos>", "<S100:informationAssociation xlink:href=\"#a.1\" xlink:title=\"Quality\" xlink:arcrole=\"data:theQuality\"/><gml:pos>50.0 -1.0</gml:pos>")).Findings);

    [Fact]
    public void SrsNameOnEveryGeometry_NeedsNoEnvelope()
    {
        var gml = Edit($" srsName=\"{Crs}\"", "");
        foreach (var id in new[] { "p.1", "c.1", "s.1" })
            gml = Edit($"gml:id=\"{id}\"", $"gml:id=\"{id}\" srsName=\"{Crs}\"", gml);

        Assert.Empty(Run(gml).Findings);
    }

    [Fact]
    public void ProjectedCoordinates_AreNotHeldToDegrees()
    {
        var gml = Edit("50.0 -1.0 50.1 -1.1", "500000 5600000 500100 5600100", Edit("EPSG/0/4326", "EPSG/0/32630"));

        Assert.Empty(Run(gml).Findings);
    }

    [Fact]
    public void Range_IsCheckedInTheOrderPositionsAreRead()
    {
        // Longitude first, which the reader has recognised and swaps.
        var gml = Edit("<gml:pos>50.0 -1.0</gml:pos>", "<gml:pos>-151.0 50.0</gml:pos>");

        Assert.Equal(["100_0183"], Ids(Run(gml)));
        Assert.Empty(Run(gml, GmlAxisOrder.LongitudeFirst).Findings);
    }

    [Fact]
    public void UpdateDataset_MayReferToTheBaseDataset()
    {
        var gml = Edit("xlink:href=\"#a.1\"", "xlink:href=\"#a.404\"", Edit("xlink:href=\"#c.1\"", "xlink:href=\"#c.404\""));
        Assert.Equal(["100_0167", "100_0178"], Ids(Run(gml)));

        var update = Edit(">base<", ">update<", Edit("<S100:applicationProfile>1", "<S100:applicationProfile>2", gml));
        Assert.Empty(Run(update).Findings);
    }

    // What S-100 Edition 4.0.0 Part 10b doesn't ask for isn't reported in its form.
    [Theory]
    [InlineData(" xlink:title=\"Control\"", "")]
    [InlineData(Crs, "EPSG:4326")]
    [InlineData(Crs, "urn:ogc:def:crs:EPSG::4326")]
    [InlineData("X:Dataset", "X:DataSet")]
    [InlineData("<S100:Point gml:id=\"p.1\">", "<S100:Point gml:id=\"p.1\" srsName=\"EPSG:4326\">")]
    [InlineData("<S100:datasetPurpose>base</S100:datasetPurpose>", "")]
    [InlineData(">eng<", ">en<")]
    [InlineData("<gml:pos>50.0 -1.0</gml:pos>", "<S100:informationAssociation xlink:href=\"#a.1\"/><gml:pos>50.0 -1.0</gml:pos>")]
    public void OlderForm_IsNotHeldToNewerRules(string find, string replace)
    {
        Assert.NotEmpty(Run(Edit(find, replace)).Findings);
        Assert.Empty(Run(Older(Edit(find, replace))).Findings);
    }

    [Theory]
    [InlineData("100_0163", "<X:Authority gml:id=\"a.1\"/>", "<X:Authority gml:id=\"a.1\"><gml:name>N</gml:name></X:Authority>")]
    [InlineData("100_0172", "xlink:href=\"#a.1\"", "xlink:href=\"a.1\"")]
    [InlineData("100_0178", "xlink:href=\"#a.1\"", "xlink:href=\"#a.404\"")]
    [InlineData("100_0179", "2026-12-01", "")]
    [InlineData("100_0180", " srsName=\"http://www.opengis.net/def/crs/EPSG/0/4326\"", "")]
    [InlineData("100_0181", "<S100:Point gml:id=\"p.1\">", "<S100:Point gml:id=\"p.1\" srsName=\"EPSG:4258\">")]
    [InlineData("100_0183", "<gml:pos>50.0 -1.0</gml:pos>", "<gml:pos>95.0 -1.0</gml:pos>")]
    public void OlderForm_IsHeldToTheRulesItShares(string checkId, string find, string replace) =>
        Assert.Equal([checkId], Ids(Run(Older(Edit(find, replace)))));

    [Theory]
    [InlineData("http://www.iho.int/s100gml/1.0", GmlEncodingForm.S100Edition4)]
    [InlineData("http://www.iho.int/S100/profile/s100gml/1.0", GmlEncodingForm.S100Edition4)]
    [InlineData("http://www.iho.int/s100gml/5.0", GmlEncodingForm.S100)]
    [InlineData("http://example.org/other", GmlEncodingForm.S100)]
    public void Form_ComesFromTheDeclaredProfileWhenNoElementUsesOne(string profile, GmlEncodingForm expected)
    {
        var root = new XElement("Dataset", new XAttribute(XNamespace.Xmlns + "S100", profile));

        Assert.Equal(expected, GmlEncodingInspection.Inspect(root, GmlAxisOrder.LatitudeFirst).Form);
    }

    [Fact]
    public void NonS100Form_IsCheckedForCoordinatesOnly()
    {
        const string ice = """
            <ice:IceDataSet xmlns:ice="http://www.jcomm.info/ice" xmlns:gml="http://www.opengis.net/gml/3.2" gml:id="d">
              <gml:name>Ice</gml:name>
              <ice:IceFeatureMember><ice:seaice gml:id="i.1">
                <ice:geom><gml:LineString><gml:posList>70 -60 71 -61</gml:posList></gml:LineString></ice:geom>
              </ice:seaice></ice:IceFeatureMember>
            </ice:IceDataSet>
            """;
        Assert.Empty(Run(ice, usesS100Profile: false).Findings);

        var report = Run(Edit("70 -60 71 -61", "70 -60 97 -61 5", ice), usesS100Profile: false);
        Assert.Equal(["100_0182", "100_0183"], Ids(report));
        Assert.All(report.Findings, f => Assert.Equal("i.1", f.RelatedFeatureId));
    }

    [Fact]
    public void UnboundAssociation_IsReportedWhenTheCatalogueIsSupplied()
    {
        Assert.Empty(Run(Clean, context: new ValidationContext { AssociationBindings = new Bindings(true) }).Findings);
        Assert.Empty(Run(Clean, context: new ValidationContext { AssociationBindings = new Bindings(null) }).Findings);

        var report = Run(Clean, context: new ValidationContext { AssociationBindings = new Bindings(false) });
        var finding = Assert.Single(report.Findings);
        Assert.Equal("S158-100-100_0176", finding.RuleId);
        Assert.Equal("f.1", finding.RelatedFeatureId);
        Assert.Contains("'Control' with role 'theAuthority' to Authority", finding.Message, StringComparison.Ordinal);

        Assert.Empty(Run(Older(), context: new ValidationContext { AssociationBindings = new Bindings(false) }).Findings);
    }

    private sealed class Bindings(bool? answer) : IAssociationBindingResolver
    {
        public string? ResolveAssociationCode(string? ownerTypeCode, string roleCode, string? targetTypeCode) => null;

        public bool? IsAssociationBound(string ownerTypeCode, string roleCode, string associationCode, string? targetTypeCode) =>
            (ownerTypeCode, roleCode, associationCode, targetTypeCode) == ("Buoy", "theAuthority", "Control", "Authority") ? answer : null;
    }

    [Fact]
    public void EveryPart10bCheck_IsImplementedOrExplained()
    {
        var scope = S158Part100Checks.ForParts("10b");
        var implemented = Rules.Rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().ToList();

        Assert.Equal(scope.Select(c => c.CheckId).Order(), implemented.Concat(S158Part100GmlRules.NotImplemented.Keys).Order());
        Assert.All(S158Part100GmlRules.NotImplemented.Values, Assert.NotEmpty);
        Assert.Equal(S158Part100GmlRules.RuleIds, Rules.Rules.Select(r => r.RuleId));
        Assert.Equal((22, 23), (S158Part100GmlRules.CheckCoverage.Implemented, S158Part100GmlRules.CheckCoverage.Total));
        Assert.Equal(["100_0164"], S158Part100GmlRules.CheckCoverage.NotImplemented);
    }
}
