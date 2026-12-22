using EncDotNet.S100.Features;

namespace EncDotNet.S100.Datasets.S127.Tests;

/// <summary>
/// Tests for <see cref="S127DatasetReader"/> using synthetic S-127 GML datasets.
/// </summary>
public class S127DatasetReaderTests
{
    private const string TestDataDir = "TestData";

    private static S127Dataset LoadTestData(string fileName)
    {
        var path = Path.Combine(TestDataDir, fileName);
        Assert.True(File.Exists(path), $"Test data file not found: {path}");
        return S127Dataset.Open(path);
    }

    // ── Point dataset ────────────────────────────────────────────

    [Fact]
    public void PointDataset_ParsesProductIdentifier()
    {
        var ds = LoadTestData("marine_point.gml");
        Assert.Equal("S-127", ds.ProductIdentifier);
    }

    [Fact]
    public void PointDataset_ParsesDatasetId()
    {
        var ds = LoadTestData("marine_point.gml");
        Assert.Equal("DS_S127_Point_Test", ds.DatasetIdentifier);
    }

    [Fact]
    public void PointDataset_HasThreeFeatures()
    {
        var ds = LoadTestData("marine_point.gml");
        Assert.Equal(3, ds.Features.Count);
    }

    [Fact]
    public void PointDataset_PilotBoardingPlace_HasPointGeometry()
    {
        var ds = LoadTestData("marine_point.gml");
        var f1 = ds.Features.First(f => f.Id == "f1");

        Assert.Equal("PilotBoardingPlace", f1.FeatureType);
        Assert.Equal(S100GeometryType.Point, f1.GeometryType);
        Assert.Single(f1.Points);
        Assert.Equal(36.95, f1.Points[0].Latitude, 4);
        Assert.Equal(-76.0133, f1.Points[0].Longitude, 4);
    }

    [Fact]
    public void PointDataset_PilotBoardingPlace_HasSimpleAttribute()
    {
        var ds = LoadTestData("marine_point.gml");
        var f1 = ds.Features.First(f => f.Id == "f1");

        Assert.True(f1.Attributes.Contains("categoryOfPilotBoardingPlace"));
        Assert.Equal("1", f1.Attributes.GetValueOrDefault("categoryOfPilotBoardingPlace"));
    }

    [Fact]
    public void PointDataset_PilotBoardingPlace_HasComplexAttribute()
    {
        var ds = LoadTestData("marine_point.gml");
        var f1 = ds.Features.First(f => f.Id == "f1");

        var contact = f1.Attributes.FirstComplex("contactDetails");
        Assert.NotNull(contact);
        Assert.True(contact.SubAttributes.Contains("callName"));
        Assert.Equal("HAMPTON ROADS PILOT", contact.SubAttributes.GetValueOrDefault("callName"));
    }

    [Fact]
    public void PointDataset_HasNoInformationTypes()
    {
        var ds = LoadTestData("marine_point.gml");
        // S-127 Edition 2.0.0 has no information types.
        Assert.Empty(ds.InformationTypes);
    }

    // ── Curve dataset ────────────────────────────────────────────

    [Fact]
    public void CurveDataset_HasTwoFeatures()
    {
        var ds = LoadTestData("marine_curve.gml");
        Assert.Equal(2, ds.Features.Count);
    }

    [Fact]
    public void CurveDataset_RouteingMeasure_HasCurveGeometry()
    {
        var ds = LoadTestData("marine_curve.gml");
        var f1 = ds.Features.First(f => f.Id == "f1");

        Assert.Equal("RouteingMeasure", f1.FeatureType);
        Assert.Equal(S100GeometryType.Curve, f1.GeometryType);
        Assert.Single(f1.Curves);
        Assert.Equal(4, f1.Curves[0].Count);
        Assert.Equal(29.31, f1.Curves[0][0].Latitude, 4);
        Assert.Equal(-94.78, f1.Curves[0][0].Longitude, 4);
    }

    [Fact]
    public void CurveDataset_SecondCurve_HasThreePoints()
    {
        var ds = LoadTestData("marine_curve.gml");
        var f2 = ds.Features.First(f => f.Id == "f2");

        Assert.Equal(S100GeometryType.Curve, f2.GeometryType);
        Assert.Single(f2.Curves);
        Assert.Equal(3, f2.Curves[0].Count);
    }

    // ── Surface dataset ──────────────────────────────────────────

    [Fact]
    public void SurfaceDataset_HasThreeFeatures()
    {
        var ds = LoadTestData("marine_surface.gml");
        Assert.Equal(3, ds.Features.Count);
    }

    [Fact]
    public void SurfaceDataset_RestrictedArea_HasSurfaceGeometry()
    {
        var ds = LoadTestData("marine_surface.gml");
        var f1 = ds.Features.First(f => f.Id == "f1");

        Assert.Equal("RestrictedArea", f1.FeatureType);
        Assert.Equal(S100GeometryType.Surface, f1.GeometryType);
        Assert.Equal(5, f1.ExteriorRing.Count); // closed ring
        Assert.Equal(51.05, f1.ExteriorRing[0].Latitude, 4);
        Assert.Equal(1.20, f1.ExteriorRing[0].Longitude, 4);
    }

    [Fact]
    public void SurfaceDataset_VtsArea_HasInteriorRing()
    {
        var ds = LoadTestData("marine_surface.gml");
        var f3 = ds.Features.First(f => f.Id == "f3");

        Assert.Equal("VesselTrafficServiceArea", f3.FeatureType);
        Assert.Equal(S100GeometryType.Surface, f3.GeometryType);
        Assert.Equal(5, f3.ExteriorRing.Count);
        Assert.Single(f3.InteriorRings);
        Assert.Equal(5, f3.InteriorRings[0].Count);
    }

    [Fact]
    public void SurfaceDataset_PointInsideArea_ParsedCorrectly()
    {
        var ds = LoadTestData("marine_surface.gml");
        var f2 = ds.Features.First(f => f.Id == "f2");

        Assert.Equal("PilotBoardingPlace", f2.FeatureType);
        Assert.Equal(S100GeometryType.Point, f2.GeometryType);
        Assert.Single(f2.Points);
        Assert.Equal(51.085, f2.Points[0].Latitude, 4);
    }

    // ── Mixed dataset ────────────────────────────────────────────

    [Fact]
    public void MixedDataset_HasFourFeaturesAndOneInformationType()
    {
        var ds = LoadTestData("marine_mixed.gml");
        Assert.Equal(4, ds.Features.Count);
        Assert.Single(ds.InformationTypes);
    }

    [Fact]
    public void MixedDataset_ContainsAllGeometryTypes()
    {
        var ds = LoadTestData("marine_mixed.gml");

        Assert.Contains(ds.Features, f => f.GeometryType == S100GeometryType.Point);
        Assert.Contains(ds.Features, f => f.GeometryType == S100GeometryType.Curve);
        Assert.Contains(ds.Features, f => f.GeometryType == S100GeometryType.Surface);
    }

    [Fact]
    public void MixedDataset_ContainsExpectedFeatureTypes()
    {
        var ds = LoadTestData("marine_mixed.gml");

        var types = ds.Features.Select(f => f.FeatureType).Distinct().ToHashSet();
        Assert.Contains("PilotBoardingPlace", types);
        Assert.Contains("RouteingMeasure", types);
        Assert.Contains("RestrictedArea", types);
        Assert.Contains("SignalStationTraffic", types);
        Assert.DoesNotContain("Authority", types);
    }

    [Fact]
    public void MixedDataset_Authority_IsAnInformationType()
    {
        // Authority is an information type in FC 2.0.0 (S-127 Edition 2.0.0
        // Annex A), encoded in an imember.
        var ds = LoadTestData("marine_mixed.gml");
        var f5 = Assert.Single(ds.InformationTypes);

        Assert.Equal("f5", f5.Id);
        Assert.Equal("Authority", f5.TypeCode);
        Assert.Equal("Coast Guard", f5.Attributes.FirstComplex("featureName")?.SubAttributes.GetValueOrDefault("name"));
    }

    [Fact]
    public void RelationshipsDataset_KeepsInformationTypesAndTheirReferences()
    {
        var ds = LoadTestData("marine_relationships.gml");

        Assert.Equal(["auth1", "cd1", "sh1", "ni1"], ds.InformationTypes.Select(i => i.Id));
        Assert.Equal(["Authority", "ContactDetails", "ServiceHours", "NauticalInformation"], ds.InformationTypes.Select(i => i.TypeCode));

        var authority = ds.InformationTypes[0];
        Assert.Equal(["theContactDetails", "theServiceHours"], authority.References.Select(r => r.Role));

        var ps1 = ds.Features.Single(f => f.Id == "ps1");
        Assert.Equal(
            [("controlAuthority", "auth1"), ("theServiceHours", "sh1"), ("serviceArea", "pbp1")],
            ps1.References.Select(r => (r.Role, r.TargetId)));
    }

    [Theory]
    [InlineData("member")]
    [InlineData("imember")]
    public void InformationType_IsToldApartByTypeCode_WhateverItsWrapper(string wrapper)
    {
        // An information type in a <member> (as earlier drafts wrote it) is
        // still an information type: the FC's information-type set decides.
        var ds = Read($"""
            <S127:Dataset xmlns:S127="http://www.iho.int/S127/2.0" xmlns:gml="http://www.opengis.net/gml/3.2">
              <S127:{wrapper}><S127:ServiceHours gml:id="sh1"/></S127:{wrapper}>
              <S127:member><S127:PilotService gml:id="ps1"/></S127:member>
            </S127:Dataset>
            """);

        Assert.Equal("sh1", Assert.Single(ds.InformationTypes).Id);
        Assert.Equal("ps1", Assert.Single(ds.Features).Id);
    }

    [Fact]
    public void MembersAndImembersContainers_AreRead()
    {
        // S-100 Part 10b §10b-9.3 also allows <members> / <imembers> containers.
        var ds = Read("""
            <S127:Dataset xmlns:S127="http://www.iho.int/S127/2.0" xmlns:gml="http://www.opengis.net/gml/3.2">
              <S127:members>
                <S127:PilotService gml:id="ps1"/>
                <S127:RestrictedArea gml:id="ra1"/>
              </S127:members>
              <S127:imembers>
                <S127:Authority gml:id="a1"/>
              </S127:imembers>
            </S127:Dataset>
            """);

        Assert.Equal(["ps1", "ra1"], ds.Features.Select(f => f.Id));
        Assert.Equal("a1", Assert.Single(ds.InformationTypes).Id);
    }

    private static S127Dataset Read(string xml)
    {
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml));
        return S127Dataset.Open(stream);
    }

    // ── Legacy S-100 GML 1.0 namespace shape (Edition 1.0.1, 2019) ──

    [Fact]
    public void LegacyDataset_ParsesAllThreeGeometryKinds()
    {
        // The 2019 S-127 Edition 1.0.1 reference dataset declares the S-100
        // GML namespace as `http://www.iho.int/s100gml/1.0` (no `/profile/`)
        // and uses an unprefixed `<geometry>` wrapper. The reader must
        // tolerate both 5.0 and the two 1.0 spellings.
        var ds = LoadTestData("marine_legacy_s100gml1.gml");

        Assert.Equal(3, ds.Features.Count);
        Assert.Equal(
            S100GeometryType.Point,
            ds.Features.First(f => f.Id == "f1").GeometryType);
        Assert.Equal(
            S100GeometryType.Surface,
            ds.Features.First(f => f.Id == "f2").GeometryType);
        Assert.Equal(
            S100GeometryType.Curve,
            ds.Features.First(f => f.Id == "f3").GeometryType);
    }

    [Fact]
    public void MixedNamespaceDataset_ParsesFeaturesWithDifferentNamespaceFromRoot()
    {
        // The IIC test dataset (127IIC0GB4XTEST8.GML) declares the dataset
        // root in `http://www.iho.int/S127/gml/1.0` but uses a different
        // prefix bound to `http://www.iho.int/S127/gml/cs0/1.0` for the
        // feature children. Both are application schemas (not GML/S-100
        // infrastructure), so the reader must accept them.
        var ds = LoadTestData("marine_mixed_namespaces.gml");

        Assert.Equal(2, ds.Features.Count);
        Assert.Equal(
            S100GeometryType.Point,
            ds.Features.First(f => f.Id == "f1").GeometryType);
        Assert.Equal(
            S100GeometryType.Surface,
            ds.Features.First(f => f.Id == "f2").GeometryType);
    }

    [Fact]
    public void Repeated_simple_attributes_keep_every_value()
    {
        // S-127 FC 2.0.0: communicationChannel, categoryOfVessel and
        // orientationValue on a RadioCallingInPoint may repeat.
        var ds = LoadTestData("watch_vts.gml");
        var point = ds.Features.Single(f => f.Id == "rcp1");

        Assert.Equal(["14", "16"], point.Attributes.GetValues("communicationChannel"));
        Assert.Equal(["3", "5"], point.Attributes.GetValues("categoryOfVessel"));
        Assert.Equal(["45", "225"], point.Attributes.GetValues("orientationValue"));
        Assert.Equal(["SYNTH VTS"], point.Attributes.GetValues("callSign"));
        // The convenience accessor takes the first value; the old dictionary kept the last.
        Assert.Equal("14", point.Attributes.GetValueOrDefault("communicationChannel"));
        Assert.Empty(point.Attributes.GetValues("featureName"));
        Assert.NotNull(point.Attributes.FirstComplex("featureName"));
    }
}
