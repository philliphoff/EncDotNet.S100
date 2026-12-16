using EncDotNet.S100.Core;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.S123.Tests;

/// <summary>
/// The S-123 Edition 2.0.0 GML reader (S-123 PS §4.2, §4.6; S-100 Part 10b)
/// against the synthetic fixtures.
/// </summary>
public class S123DatasetReaderTests
{
    [Fact]
    public void Open_ReadsEveryConcreteFeatureType()
    {
        var dataset = TestData.Open("radio_services.gml");

        var codes = dataset.Features.Select(f => f.FeatureType).ToHashSet();
        foreach (var code in S123FeatureTypes.All)
        {
            Assert.Contains(code, codes);
        }
    }

    [Fact]
    public void Open_ReadsEveryConcreteInformationType()
    {
        var dataset = TestData.Open("radio_services.gml");

        var codes = dataset.InformationTypes.Select(i => i.TypeCode).ToHashSet();
        foreach (var code in S123InformationTypes.All)
        {
            Assert.Contains(code, codes);
        }
        Assert.DoesNotContain(dataset.Features, f => S123InformationTypes.IsInformationType(f.FeatureType));
    }

    [Fact]
    public void Open_ReadsDatasetIdentification()
    {
        var dataset = TestData.Open("radio_services.gml");

        Assert.Equal("S-123", dataset.ProductIdentifier);
        Assert.Equal("2.0.0", dataset.DeclaredEdition);
        Assert.Equal("Synthetic marine radio services", dataset.DatasetTitle);
        Assert.Equal("SYNTH123.RADIO", dataset.DatasetIdentifier);
    }

    [Fact]
    public void Open_ReadsPointGeometryLatitudeFirst()
    {
        var dataset = TestData.Open("radio_services.gml");

        var station = Assert.Single(dataset.Features, f => f.Id == "RS.1");
        Assert.Equal(S100GeometryType.Point, station.GeometryType);
        var point = Assert.Single(station.Points);
        Assert.Equal(43.0, point.Latitude, 6);
        Assert.Equal(-25.0, point.Longitude, 6);
    }

    [Fact]
    public void Open_ReadsSurfaceAndNoGeometryFeatures()
    {
        var dataset = TestData.Open("radio_services.gml");

        var navarea = Assert.Single(dataset.Features, f => f.Id == "NAV.1");
        Assert.Equal(S100GeometryType.Surface, navarea.GeometryType);
        Assert.True(navarea.ExteriorRing.Count >= 4);

        var aggregate = Assert.Single(dataset.Features, f => f.FeatureType == S123FeatureTypes.RadioServiceAreaAggregate);
        Assert.Equal(S100GeometryType.None, aggregate.GeometryType);
    }

    [Fact]
    public void Open_ReadsInformationReferences()
    {
        var dataset = TestData.Open("radio_services.gml");

        var station = Assert.Single(dataset.Features, f => f.Id == "RS.1");
        Assert.Contains(station.References, r => r.Role == "theTransmissionDetails" && r.TargetId == "TRAN.1");
        Assert.Contains(station.References, r => r.Role == "theContactDetails" && r.TargetId == "CONT.1");
    }

    [Fact]
    public void Open_AcceptsMemberAndImemberWrappers()
    {
        var dataset = TestData.Open("radio_member_wrappers.gml");

        var station = Assert.Single(dataset.Features);
        Assert.Equal(S123FeatureTypes.RadioStation, station.FeatureType);
        var contact = Assert.Single(dataset.InformationTypes);
        Assert.Equal(S123InformationTypes.ContactDetails, contact.TypeCode);
    }

    [Fact]
    public void ReadMetadata_ReportsProductAndExtent()
    {
        var metadata = S123Dataset.ReadMetadata(TestData.Path("radio_services.gml"));

        Assert.Equal("S-123", metadata.Spec.Name);
        var extent = Assert.IsType<BoundingBox>(metadata.Extent);
        Assert.Equal(new SpecVersion(2, 0, 0), metadata.Spec.Edition);
        Assert.InRange(extent.WestLongitude, -30.0, -20.0);
        Assert.InRange(extent.SouthLatitude, 40.0, 46.0);
    }
}
