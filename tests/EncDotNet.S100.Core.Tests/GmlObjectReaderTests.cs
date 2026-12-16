using System.Xml.Linq;
using EncDotNet.S100.Features;

namespace EncDotNet.S100.Core.Tests;

/// <summary>
/// Tests for <see cref="GmlObjectReader"/>: the shared GML parsing routine for
/// feature and information type content (S-100 Part 10b §10b-8.2, §10b-11).
/// </summary>
public class GmlObjectReaderTests
{
    private const string Namespaces =
        """
        xmlns:X="http://example.org/app"
        xmlns:S100="http://www.iho.int/s100gml/5.0"
        xmlns:gml="http://www.opengis.net/gml/3.2"
        xmlns:xlink="http://www.w3.org/1999/xlink"
        """;

    private static GmlObject Read(string body, string type = "Buoy", string id = "f1") =>
        GmlObjectReader.Read(XElement.Parse($"""<X:{type} {Namespaces} gml:id="{id}">{body}</X:{type}>"""));

    [Fact]
    public void Read_TakesIdAndCodeFromTheElement()
    {
        var gml = Read("", type: "LateralBuoy", id: "lb1");

        Assert.Equal("lb1", gml.Id);
        Assert.Equal("LateralBuoy", gml.Code);
        Assert.Empty(gml.Attributes);
        Assert.Empty(gml.References);
        Assert.Empty(gml.SpatialAttributes);
    }

    [Fact]
    public void Read_KeepsEveryValueOfARepeatedSimpleAttributeInOrder()
    {
        var gml = Read("<X:colour>1</X:colour><X:height>12</X:height><X:colour>3</X:colour><X:colour>4</X:colour>");

        Assert.Equal(["colour", "height", "colour", "colour"], gml.Attributes.Select(a => a.Code));
        Assert.Equal(["1", "3", "4"], gml.Attributes.GetValues("colour"));
        Assert.Equal("1", gml.Attributes.GetValueOrDefault("colour"));
    }

    [Fact]
    public void Read_NestsComplexAttributesToAnyDepthAndKeepsRepeats()
    {
        var gml = Read(
            """
            <X:sectorCharacteristics>
              <X:lightCharacteristic>2</X:lightCharacteristic>
              <X:lightSector><X:colour>1</X:colour><X:sectorLimit><X:sectorBearing>10</X:sectorBearing></X:sectorLimit></X:lightSector>
              <X:lightSector><X:colour>3</X:colour></X:lightSector>
            </X:sectorCharacteristics>
            """);

        var sector = Assert.Single(gml.Attributes.Complex);
        Assert.Equal("sectorCharacteristics", sector.Code);
        Assert.True(sector.IsComplex);
        Assert.Null(sector.Value);
        Assert.Equal("2", sector.SubAttributes.GetValueOrDefault("lightCharacteristic"));
        var lightSectors = sector.SubAttributes.GetComplex("lightSector");
        Assert.Equal(["1", "3"], lightSectors.Select(s => s.SubAttributes.GetValueOrDefault("colour")));
        Assert.Equal("10", lightSectors[0].SubAttributes.FirstComplex("sectorLimit")?.SubAttributes.GetValueOrDefault("sectorBearing"));
    }

    [Fact]
    public void Read_CapturesAttributesNoTypedModelKnows()
    {
        var gml = Read("<X:producerExtension>kept</X:producerExtension><X:vendorBlock><X:anything>also kept</X:anything></X:vendorBlock>");

        Assert.Equal("kept", gml.Attributes.GetValueOrDefault("producerExtension"));
        Assert.Equal("also kept", gml.Attributes.FirstComplex("vendorBlock")?.SubAttributes.GetValueOrDefault("anything"));
    }

    [Fact]
    public void Read_KeepsEmptyValuesButTheConvenienceAccessorsSkipThem()
    {
        var gml = Read("<X:status></X:status><X:status>1</X:status><X:emptyComplex><gml:name>a</gml:name><gml:name>b</gml:name></X:emptyComplex>");

        Assert.Equal(2, gml.Attributes.Count);
        Assert.Equal("", gml.Attributes[0].Value);
        Assert.Equal("1", gml.Attributes.GetValueOrDefault("status"));
        Assert.Equal(["1"], gml.Attributes.GetValues("status"));
        Assert.Null(gml.Attributes.FirstComplex("emptyComplex"));
    }

    [Fact]
    public void Read_AnEnumerationWithCodeAndLabelHasTheCodeAsItsValue()
    {
        // S-100 Part 10b §10b-8.2.4.
        var gml = Read("""<X:windWarningThreshold code="3">storm force</X:windWarningThreshold>""");

        var attribute = Assert.Single(gml.Attributes);
        Assert.Equal("3", attribute.Value);
        Assert.Equal("storm force", attribute.Label);
        Assert.Equal("3", gml.Attributes.GetValueOrDefault("windWarningThreshold"));
        Assert.Equal("storm force", gml.Attributes.GetLabelOrValue("windWarningThreshold"));
    }

    [Fact]
    public void Read_FoldsATruncatedDateWrapperIntoItsValue()
    {
        var gml = Read("<X:fixedDateRange><X:dateStart><S100:date> 2026-03-01 </S100:date></X:dateStart></X:fixedDateRange>");

        var range = Assert.Single(gml.Attributes.Complex);
        var dateStart = Assert.Single(range.SubAttributes);
        Assert.False(dateStart.IsComplex);
        Assert.Equal("2026-03-01", dateStart.Value);
    }

    [Fact]
    public void Read_SkipsGmlAndS100Infrastructure()
    {
        var gml = Read("<gml:boundedBy/><gml:name>n</gml:name><S100:featureObjectIdentifier/><X:height>3</X:height>");

        Assert.Equal(["height"], gml.Attributes.Select(a => a.Code));
    }

    [Fact]
    public void Read_KeepsEveryAssociationWithItsRoleArcroleAndTitle()
    {
        // S-100 Part 10b §10b-11.4.1 and Table 10b-3.
        var gml = Read(
            """
            <X:theAuthority xlink:href="#auth1" xlink:arcrole="urn:x:role" xlink:title="AuthorityAssociation"/>
            <X:consistsOf xlink:href="#p1"/>
            <X:consistsOf xlink:href="#p2"/>
            """);

        Assert.Equal(["theAuthority", "consistsOf", "consistsOf"], gml.References.Select(r => r.Role));
        Assert.Equal(["auth1", "p1", "p2"], gml.References.Select(r => r.TargetId));
        Assert.Equal("urn:x:role", gml.References[0].ArcRole);
        Assert.Equal("AuthorityAssociation", gml.References[0].Title);
        Assert.Empty(gml.Attributes);
    }

    [Fact]
    public void Read_AnAssociationClassIsBothAReferenceAndAComplexAttribute()
    {
        // S-100 Part 10b §10b-8.4.1: the role element carries the intermediate type inline.
        var gml = Read(
            """
            <X:theReference xlink:href="#A">
              <X:ProductMapping><X:categoryOfProductMapping code="1">Higher Priority Alternative</X:categoryOfProductMapping></X:ProductMapping>
            </X:theReference>
            """);

        var reference = Assert.Single(gml.References);
        Assert.Equal("theReference", reference.Role);
        Assert.Equal("A", reference.TargetId);
        var payload = Assert.Single(gml.Attributes.Complex);
        Assert.Equal("theReference", payload.Code);
        Assert.Equal("1", payload.SubAttributes.ResolvePath("ProductMapping:1")?.GetValueOrDefault("categoryOfProductMapping"));
    }

    [Fact]
    public void Read_SpatialAttributesKeepScaleMasksAndInformationAssociations()
    {
        // S-100 Part 10b §10b-10.1.7 (masks) and §10b-11.3 (spatial information associations).
        var gml = Read(
            """
            <X:geometry>
              <S100:curveProperty scaleMinimum="50000" scaleMaximum="5000">
                <S100:Curve gml:id="c1">
                  <S100:informationAssociation xlink:href="#q1" xlink:arcrole="data:theQualityInformation"/>
                  <gml:segments/>
                </S100:Curve>
                <S100:maskReference xlink:href="#c1" xlink:role="truncated"/>
              </S100:curveProperty>
              <S100:pointProperty xlink:href="#p9"/>
            </X:geometry>
            """);

        Assert.Equal(2, gml.SpatialAttributes.Count);
        var curve = gml.SpatialAttributes[0];
        Assert.Equal("curveProperty", curve.PropertyName);
        Assert.Equal("Curve", curve.GeometryType);
        Assert.Equal("c1", curve.GeometryId);
        Assert.Equal(50000, curve.ScaleMinimum);
        Assert.Equal(5000, curve.ScaleMaximum);
        var mask = Assert.Single(curve.Masks);
        Assert.Equal("c1", mask.TargetId);
        Assert.Equal("truncated", mask.MaskType);
        var association = Assert.Single(curve.InformationAssociations);
        Assert.Equal("theQualityInformation", association.Role);
        Assert.Equal("q1", association.TargetId);

        var byReference = gml.SpatialAttributes[1];
        Assert.Equal("#p9", byReference.Href);
        Assert.Null(byReference.GeometryType);
        Assert.Empty(gml.Attributes);
    }
}

/// <summary>
/// Tests for <see cref="S100AttributeSet"/>: the ordered attribute tree and
/// its "first value of code X" accessors (S-100 Part 3 §3-5.3).
/// </summary>
public class S100AttributeSetTests
{
    private static readonly S100AttributeSet Tree = new(
    [
        S100Attribute.CreateSimple("colour", "1"),
        S100Attribute.CreateComplex("sectorCharacteristics", new S100AttributeSet(
        [
            S100Attribute.CreateComplex("lightSector", new S100AttributeSet([S100Attribute.CreateSimple("colour", "1")])),
            S100Attribute.CreateComplex("lightSector", new S100AttributeSet([S100Attribute.CreateSimple("colour", "3")])),
        ])),
        S100Attribute.CreateSimple("colour", "4"),
    ]);

    [Fact]
    public void FirstValues_TakesTheFirstNonEmptyValueOfEachTopLevelSimpleAttribute()
    {
        var set = S100AttributeSet.FromValues([new("a", ""), new("a", "x"), new("a", "y"), new("b", "z")]);

        Assert.Equal(new Dictionary<string, string> { ["a"] = "x", ["b"] = "z" }, set.FirstValues);
        Assert.True(set.Contains("a"));
        Assert.False(set.Contains("c"));
        Assert.Null(set.GetValueOrDefault("c"));
    }

    [Fact]
    public void Complex_ListsOnlyTopLevelComplexAttributes()
    {
        Assert.Equal(["sectorCharacteristics"], Tree.Complex.Select(c => c.Code));
        Assert.Equal(["1", "4"], Tree.GetValues("colour"));
        Assert.Empty(Tree.GetComplex("lightSector"));
    }

    [Theory]
    [InlineData("", 3)]
    [InlineData(null, 3)]
    [InlineData("sectorCharacteristics:1", 2)]
    [InlineData("sectorCharacteristics:1;lightSector:2", 1)]
    public void ResolvePath_FollowsPart13AttributePaths(string? path, int expectedCount)
    {
        var scope = Tree.ResolvePath(path);

        Assert.NotNull(scope);
        Assert.Equal(expectedCount, scope.Count);
    }

    [Theory]
    [InlineData("sectorCharacteristics:2")]
    [InlineData("sectorCharacteristics")]
    [InlineData("sectorCharacteristics:0")]
    [InlineData("sectorCharacteristics:x")]
    [InlineData("colour:1")]
    public void ResolvePath_ReturnsNullForAMissingOrMalformedPath(string path) =>
        Assert.Null(Tree.ResolvePath(path));

    [Fact]
    public void ResolvePath_ReachesTheAddressedInstance() =>
        Assert.Equal("3", Tree.ResolvePath("sectorCharacteristics:1;lightSector:2")?.GetValueOrDefault("colour"));

    [Fact]
    public void CreateSimple_RejectsAnEmptyCode() =>
        Assert.Throws<ArgumentException>(() => S100Attribute.CreateSimple("", "1"));
}
