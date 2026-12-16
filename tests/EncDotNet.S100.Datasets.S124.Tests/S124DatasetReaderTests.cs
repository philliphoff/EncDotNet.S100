using EncDotNet.S100.Features;

namespace EncDotNet.S100.Datasets.S124.Tests;

/// <summary>
/// Tests for <see cref="S124DatasetReader"/> using synthetic S-124 GML datasets.
/// </summary>
public class S124DatasetReaderTests
{
    private const string TestDataDir = "TestData";

    private static S124Dataset LoadTestData(string fileName)
    {
        var path = Path.Combine(TestDataDir, fileName);
        Assert.True(File.Exists(path), $"Test data file not found: {path}");
        return S124Dataset.Open(path);
    }

    // ── Point dataset ────────────────────────────────────────────

    [Fact]
    public void PointDataset_ParsesProductIdentifier()
    {
        var ds = LoadTestData("navwarn_point.gml");
        Assert.Equal("S-124", ds.ProductIdentifier);
    }

    [Fact]
    public void PointDataset_ParsesDatasetId()
    {
        var ds = LoadTestData("navwarn_point.gml");
        Assert.Equal("DS_NavWarn_Point_Test", ds.DatasetIdentifier);
    }

    [Fact]
    public void PointDataset_HasThreeFeatures()
    {
        var ds = LoadTestData("navwarn_point.gml");
        Assert.Equal(3, ds.Features.Count);
    }

    [Fact]
    public void PointDataset_HasOneInformationType()
    {
        var ds = LoadTestData("navwarn_point.gml");
        Assert.Single(ds.InformationTypes);
        Assert.Equal("NavwarnPreamble", ds.InformationTypes[0].TypeCode);
    }

    [Fact]
    public void PointDataset_NavwarnPart_HasPointGeometry()
    {
        var ds = LoadTestData("navwarn_point.gml");
        var f1 = ds.Features.First(f => f.Id == "f1");

        Assert.Equal("NavwarnPart", f1.FeatureType);
        Assert.Equal(S100GeometryType.Point, f1.GeometryType);
        Assert.Single(f1.Points);
        Assert.Equal(36.95, f1.Points[0].Latitude, 4);
        Assert.Equal(-76.0133, f1.Points[0].Longitude, 4);
    }

    [Fact]
    public void PointDataset_NavwarnPart_HasAttributes()
    {
        var ds = LoadTestData("navwarn_point.gml");
        var f1 = ds.Features.First(f => f.Id == "f1");

        Assert.True(f1.Attributes.Contains("restriction"));
        Assert.Equal("7", f1.Attributes.GetValueOrDefault("restriction"));
    }

    [Fact]
    public void PointDataset_NavwarnPart_HasComplexAttribute()
    {
        var ds = LoadTestData("navwarn_point.gml");
        var f1 = ds.Features.First(f => f.Id == "f1");

        var warningInfo = f1.Attributes.FirstComplex("warningInformation");
        Assert.NotNull(warningInfo);
        Assert.True(warningInfo.SubAttributes.Contains("information"));
        Assert.Equal("Buoy reported off station", warningInfo.SubAttributes.GetValueOrDefault("information"));
    }

    [Fact]
    public void PointDataset_TextPlacement_HasPointGeometry()
    {
        var ds = LoadTestData("navwarn_point.gml");
        var f3 = ds.Features.First(f => f.Id == "f3");

        Assert.Equal("TextPlacement", f3.FeatureType);
        Assert.Equal(S100GeometryType.Point, f3.GeometryType);
        Assert.Single(f3.Points);
    }

    [Fact]
    public void PointDataset_InformationType_HasComplexAttributes()
    {
        var ds = LoadTestData("navwarn_point.gml");
        var preamble = ds.InformationTypes[0];

        Assert.Equal("NavwarnPreamble", preamble.TypeCode);
        var msi = preamble.Attributes.FirstComplex("messageSeriesIdentifier");
        Assert.NotNull(msi);
        Assert.Equal("42", msi.SubAttributes.GetValueOrDefault("warningNumber"));
        Assert.Equal("2026", msi.SubAttributes.GetValueOrDefault("year"));
    }

    // ── Curve dataset ────────────────────────────────────────────

    [Fact]
    public void CurveDataset_HasTwoFeatures()
    {
        var ds = LoadTestData("navwarn_curve.gml");
        Assert.Equal(2, ds.Features.Count);
    }

    [Fact]
    public void CurveDataset_NavwarnPart_HasCurveGeometry()
    {
        var ds = LoadTestData("navwarn_curve.gml");
        var f1 = ds.Features.First(f => f.Id == "f1");

        Assert.Equal(S100GeometryType.Curve, f1.GeometryType);
        Assert.Single(f1.Curves);
        Assert.Equal(4, f1.Curves[0].Count);
        Assert.Equal(29.31, f1.Curves[0][0].Latitude, 4);
        Assert.Equal(-94.78, f1.Curves[0][0].Longitude, 4);
    }

    [Fact]
    public void CurveDataset_SecondCurve_HasThreePoints()
    {
        var ds = LoadTestData("navwarn_curve.gml");
        var f2 = ds.Features.First(f => f.Id == "f2");

        Assert.Equal(S100GeometryType.Curve, f2.GeometryType);
        Assert.Single(f2.Curves);
        Assert.Equal(3, f2.Curves[0].Count);
    }

    // ── Surface dataset ──────────────────────────────────────────

    [Fact]
    public void SurfaceDataset_HasThreeFeatures()
    {
        var ds = LoadTestData("navwarn_surface.gml");
        Assert.Equal(3, ds.Features.Count);
    }

    [Fact]
    public void SurfaceDataset_HasTwoInformationTypes()
    {
        var ds = LoadTestData("navwarn_surface.gml");
        Assert.Equal(2, ds.InformationTypes.Count);
    }

    [Fact]
    public void SurfaceDataset_NavwarnAreaAffected_HasSurfaceGeometry()
    {
        var ds = LoadTestData("navwarn_surface.gml");
        var f1 = ds.Features.First(f => f.Id == "f1");

        Assert.Equal("NavwarnAreaAffected", f1.FeatureType);
        Assert.Equal(S100GeometryType.Surface, f1.GeometryType);
        Assert.Equal(5, f1.ExteriorRing.Count); // Closed ring: 5 coordinate pairs
        Assert.Equal(51.05, f1.ExteriorRing[0].Latitude, 4);
        Assert.Equal(1.20, f1.ExteriorRing[0].Longitude, 4);
    }

    [Fact]
    public void SurfaceDataset_SurfaceWithHole_HasInteriorRing()
    {
        var ds = LoadTestData("navwarn_surface.gml");
        var f3 = ds.Features.First(f => f.Id == "f3");

        Assert.Equal(S100GeometryType.Surface, f3.GeometryType);
        Assert.Equal(5, f3.ExteriorRing.Count);
        Assert.Single(f3.InteriorRings);
        Assert.Equal(5, f3.InteriorRings[0].Count);
    }

    [Fact]
    public void SurfaceDataset_PointInsideArea_ParsedCorrectly()
    {
        var ds = LoadTestData("navwarn_surface.gml");
        var f2 = ds.Features.First(f => f.Id == "f2");

        Assert.Equal("NavwarnPart", f2.FeatureType);
        Assert.Equal(S100GeometryType.Point, f2.GeometryType);
        Assert.Single(f2.Points);
        Assert.Equal(51.085, f2.Points[0].Latitude, 4);
    }

    // ── Mixed dataset ────────────────────────────────────────────

    [Fact]
    public void MixedDataset_HasFiveFeatures()
    {
        var ds = LoadTestData("navwarn_mixed.gml");
        Assert.Equal(5, ds.Features.Count);
    }

    [Fact]
    public void MixedDataset_HasThreeInformationTypes()
    {
        var ds = LoadTestData("navwarn_mixed.gml");
        Assert.Equal(3, ds.InformationTypes.Count);
    }

    [Fact]
    public void MixedDataset_ContainsAllGeometryTypes()
    {
        var ds = LoadTestData("navwarn_mixed.gml");

        Assert.Contains(ds.Features, f => f.GeometryType == S100GeometryType.Point);
        Assert.Contains(ds.Features, f => f.GeometryType == S100GeometryType.Curve);
        Assert.Contains(ds.Features, f => f.GeometryType == S100GeometryType.Surface);
        Assert.Contains(ds.Features, f => f.GeometryType == S100GeometryType.None);
    }

    [Fact]
    public void MixedDataset_ContainsAllFeatureTypes()
    {
        var ds = LoadTestData("navwarn_mixed.gml");

        var types = ds.Features.Select(f => f.FeatureType).Distinct().ToHashSet();
        Assert.Contains("NavwarnPart", types);
        Assert.Contains("NavwarnAreaAffected", types);
        Assert.Contains("TextPlacement", types);
    }

    [Fact]
    public void MixedDataset_ContainsAllInformationTypes()
    {
        var ds = LoadTestData("navwarn_mixed.gml");

        var types = ds.InformationTypes.Select(i => i.TypeCode).Distinct().ToHashSet();
        Assert.Contains("NavwarnPreamble", types);
        Assert.Contains("References", types);
        Assert.Contains("SpatialQuality", types);
    }

    [Fact]
    public void MixedDataset_NoGeometryFeature_HasNoPoints()
    {
        var ds = LoadTestData("navwarn_mixed.gml");
        var f5 = ds.Features.First(f => f.Id == "f5");

        Assert.Equal(S100GeometryType.None, f5.GeometryType);
        Assert.True(f5.Points.Count == 0);
        Assert.True(f5.Curves.Count == 0);
        Assert.True(f5.ExteriorRing.Count == 0);
    }

    // ── S-124 Ed 2.0 (S-100 GML 5.0), as published by the Canadian Coast Guard over SECOM (#804) ──

    [Fact]
    public void Edition2Dataset_ReadsMembersContainer()
    {
        var ds = LoadTestData("navwarn_ccg_ed2.gml");

        Assert.Equal("S-124", ds.ProductIdentifier);
        var part = Assert.Single(ds.Features);
        Assert.Equal("NavwarnPart", part.FeatureType);
        Assert.Equal(["NavwarnPreamble", "References"], ds.InformationTypes.Select(i => i.TypeCode).Order());
        Assert.Contains(part.References, r => r.Href.Contains("CCG.S124.CA01.P.0477.20.0", StringComparison.Ordinal));
    }

    [Fact]
    public void Edition2Dataset_GathersPointsFromRepeatedGeometry()
    {
        var part = Assert.Single(LoadTestData("navwarn_ccg_ed2.gml").Features);

        Assert.Equal(S100GeometryType.Point, part.GeometryType);
        Assert.Equal(2, part.Points.Count);
        Assert.Contains(part.Points, p => Math.Abs(p.Latitude - 49.305533) < 1e-6 && Math.Abs(p.Longitude - -122.978567) < 1e-6);
    }

    [Fact]
    public void Edition2Dataset_KeepsNestedWarningInformation()
    {
        // 2.0.0 nests the text a level deeper: warningInformation/information/text (#921).
        var part = Assert.Single(LoadTestData("navwarn_ccg_ed2.gml").Features);

        var info = Assert.Single(part.Attributes.Complex, c => c.Code == "warningInformation").SubAttributes;
        var information = Assert.Single(info.GetComplex("information")).SubAttributes;
        Assert.StartsWith("Wave monitoring buoys deployed in Burrard Inlet", information.GetValueOrDefault("text"), StringComparison.Ordinal);
        Assert.Equal("eng", information.GetValueOrDefault("language"));
        var details = Assert.Single(info, a => a.Code == "navwarnTypeDetails");
        Assert.Equal("208", details.Value);
        Assert.Equal("Presence of Scientific Equipment", details.Label);
    }

    [Fact]
    public void Edition2Dataset_KeepsEachRepeatedNestedAttribute()
    {
        // Every repeated information is kept, in encoded order (#932).
        var part = Assert.Single(LoadTestData("navwarn_ccg_ed2_bilingual.gml").Features);

        var info = Assert.Single(part.Attributes.Complex, c => c.Code == "warningInformation");
        Assert.Equal(["eng", "fra"], info.SubAttributes.GetComplex("information").Select(g => g.SubAttributes.GetValueOrDefault("language")));
        Assert.Equal("eng", info.SubAttributes.ResolvePath("information:1")?.GetValueOrDefault("language"));
    }

    [Fact]
    public void Edition2Dataset_ReportsItsExtent()
    {
        var metadata = S124Dataset.ReadMetadata(Path.Combine(TestDataDir, "navwarn_ccg_ed2.gml"));

        Assert.NotNull(metadata.Extent);
        Assert.Equal(49.301933, metadata.Extent!.SouthLatitude, 5);
        Assert.Equal(-122.978567, metadata.Extent.WestLongitude, 5);
    }
}
