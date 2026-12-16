using EncDotNet.S100.Features;

namespace EncDotNet.S100.Datasets.S131.Tests;

public class S131DatasetReaderTests
{
    private static string GetTestDataPath(string filename)
    {
        var basePath = AppContext.BaseDirectory;
        return Path.Combine(basePath, "TestData", filename);
    }

    [Fact]
    public void Open_PointDataset_ReturnsPointFeaturesAndInfoTypes()
    {
        var path = GetTestDataPath("harbour_point.gml");
        Assert.True(File.Exists(path), $"Test fixture missing: {path}");

        var dataset = S131Dataset.Open(path);

        // Two point features (Bollard, MooringBuoy) and one info type (ContactDetails)
        Assert.Equal(2, dataset.Features.Count);
        Assert.Single(dataset.InformationTypes);

        // Verify Bollard feature
        var bollard = dataset.Features.Single(f => f.FeatureType == "Bollard");
        Assert.Equal("f1", bollard.Id);
        Assert.Equal(S100GeometryType.Point, bollard.GeometryType);
        Assert.Single(bollard.Points);
        Assert.Equal(44.6475, bollard.Points[0].Latitude, 4);
        Assert.Equal(-63.5713, bollard.Points[0].Longitude, 4);
        Assert.Equal("B-001", bollard.Attributes.GetValueOrDefault("bollardNumber"));
        Assert.Equal("50", bollard.Attributes.GetValueOrDefault("bollardPull"));

        // Verify MooringBuoy feature
        var buoy = dataset.Features.Single(f => f.FeatureType == "MooringBuoy");
        Assert.Equal("f2", buoy.Id);
        Assert.Equal(S100GeometryType.Point, buoy.GeometryType);

        // Verify ContactDetails is recognized as information type
        var info = Assert.Single(dataset.InformationTypes);
        Assert.Equal("ContactDetails", info.TypeCode);
        Assert.Equal("info1", info.Id);
        Assert.Equal("Call VHF Ch 12", info.Attributes.GetValueOrDefault("contactInstructions"));
    }

    [Fact]
    public void Open_PointDataset_ComplexAttributeParsed()
    {
        var dataset = S131Dataset.Open(GetTestDataPath("harbour_point.gml"));
        var buoy = dataset.Features.Single(f => f.FeatureType == "MooringBuoy");

        var featureName = Assert.Single(buoy.Attributes.Complex, c => c.Code == "featureName");
        Assert.Equal("Mooring Buoy Alpha", featureName.SubAttributes.GetValueOrDefault("name"));
        Assert.Equal("eng", featureName.SubAttributes.GetValueOrDefault("language"));
    }

    [Fact]
    public void Open_CurveDataset_ReturnsCurveFeature()
    {
        var dataset = S131Dataset.Open(GetTestDataPath("harbour_curve.gml"));

        var berth = Assert.Single(dataset.Features);
        Assert.Equal("Berth", berth.FeatureType);
        Assert.Equal(S100GeometryType.Curve, berth.GeometryType);
        var curve = Assert.Single(berth.Curves);
        Assert.Equal(3, curve.Count);
        Assert.Equal(44.6475, curve[0].Latitude, 4);
        Assert.Equal(-63.5713, curve[0].Longitude, 4);
        Assert.Equal("12.5", berth.Attributes.GetValueOrDefault("maximumPermittedDraught"));

        // Complex attribute featureName
        var featureName = Assert.Single(berth.Attributes.Complex, c => c.Code == "featureName");
        Assert.Equal("Berth 23", featureName.SubAttributes.GetValueOrDefault("name"));
    }

    [Fact]
    public void Open_SurfaceDataset_ReturnsClosedRing()
    {
        var dataset = S131Dataset.Open(GetTestDataPath("harbour_surface.gml"));

        var area = Assert.Single(dataset.Features);
        Assert.Equal("AnchorageArea", area.FeatureType);
        Assert.Equal(S100GeometryType.Surface, area.GeometryType);
        Assert.Equal(5, area.ExteriorRing.Count);
        Assert.Empty(area.InteriorRings);
    }

    [Fact]
    public void Open_XlinkDataset_ResolvesReferences()
    {
        var dataset = S131Dataset.Open(GetTestDataPath("harbour_xlink.gml"));

        // Berth is a feature; Applicability, ContactDetails, and Authority are info types
        Assert.Single(dataset.Features);
        Assert.Equal(3, dataset.InformationTypes.Count);

        // Authority is an information type (FC §B.1)
        Assert.Contains(dataset.InformationTypes, i => i.TypeCode == "Authority");

        // Berth feature has geometry
        var berth = Assert.Single(dataset.Features);
        Assert.Equal("Berth", berth.FeatureType);
        Assert.Equal(S100GeometryType.Point, berth.GeometryType);
        Assert.Single(berth.Points);
    }

    [Fact]
    public void Open_Stream_EquivalentToPath()
    {
        var path = GetTestDataPath("harbour_point.gml");
        var byPath = S131Dataset.Open(path);
        S131Dataset byStream;
        using (var stream = File.OpenRead(path))
        {
            byStream = S131Dataset.Open(stream);
        }

        Assert.Equal(byPath.Features.Count, byStream.Features.Count);
        Assert.Equal(byPath.InformationTypes.Count, byStream.InformationTypes.Count);
        Assert.Equal(byPath.Features[0].FeatureType, byStream.Features[0].FeatureType);
    }
}
