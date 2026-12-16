using EncDotNet.S100.Datasets.S127.DataModel;

namespace EncDotNet.S100.Datasets.S127.Tests;

/// <summary>
/// Tests for the strongly-typed S-127 data model
/// (<see cref="S127MarineServicesDataset"/> and friends).
/// </summary>
public class DataModelTests
{
    private static string GetTestDataPath(string filename) =>
        Path.Combine(AppContext.BaseDirectory, "TestData", filename);

    [Fact]
    public void From_MixedDataset_ProjectsTypedFeatures()
    {
        var dataset = S127Dataset.Open(GetTestDataPath("marine_mixed.gml"));

        var typed = S127MarineServicesDataset.From(dataset, out var diagnostics);

        Assert.Equal("S-127", typed.ProductIdentifier);
        Assert.Equal("DS_S127_Mixed_Test", typed.DatasetIdentifier);
        Assert.Equal(4, typed.Features.Count);
        Assert.Empty(diagnostics);

        var pbp = Assert.IsType<S127PilotBoardingPlace>(typed.Features.Single(f => f is S127PilotBoardingPlace));
        Assert.Equal(S127GeometryKind.Point, pbp.GeometryKind);
        Assert.Single(pbp.Coordinates);
        Assert.Equal(40.7000, pbp.Coordinates[0].Latitude, 4);
        Assert.Equal(-74.0500, pbp.Coordinates[0].Longitude, 4);
        Assert.Equal(1, pbp.CategoryOfPilotBoardingPlace);
        Assert.Null(pbp.Authority);

        var routeing = Assert.IsType<S127RouteingMeasure>(typed.Features.Single(f => f is S127RouteingMeasure));
        Assert.Equal(S127GeometryKind.Curve, routeing.GeometryKind);
        Assert.Equal(3, routeing.Coordinates.Count);

        var restricted = Assert.IsType<S127RegulatedArea>(typed.Features.Single(f => f is S127RegulatedArea));
        Assert.Equal(S127RegulatedAreaKind.RestrictedArea, restricted.Kind);
        Assert.Equal(S127GeometryKind.Surface, restricted.GeometryKind);
        Assert.Equal(14, restricted.CategoryCode);

        var signal = Assert.IsType<S127SignalStation>(typed.Features.Single(f => f is S127SignalStation));
        Assert.Equal(S127SignalStationKind.Traffic, signal.Kind);

        // Authority is an information type, named through featureName.
        var authority = Assert.Single(typed.Authorities);
        Assert.Equal("f5", authority.Id);
        Assert.Same(dataset.InformationTypes[0], authority.Source);
        Assert.Equal("Coast Guard", authority.AuthorityName);
    }

    [Fact]
    public void From_RelationshipsDataset_ResolvesControlAuthority()
    {
        var dataset = S127Dataset.Open(GetTestDataPath("marine_relationships.gml"));

        var typed = S127MarineServicesDataset.From(dataset, out var diagnostics);

        // Two valid controlAuthority bindings (vts1 → auth1, ps1 → auth1)
        // plus one unresolved (ra1 → #missing).
        var unresolved = diagnostics.Where(d => d.Code == "xlink.unresolved").ToList();
        Assert.Single(unresolved);
        Assert.Equal("ra1", unresolved[0].RelatedId);
        Assert.Equal("controlAuthority", unresolved[0].RelatedAttribute);

        var auth1 = Assert.Single(typed.Authorities);
        Assert.Equal("auth1", auth1.Id);
        Assert.Equal("Port Authority of New York", auth1.AuthorityName);
        Assert.Equal(4, auth1.CategoryOfAuthority);

        // A pilot boarding place has no controlAuthority in FC 2.0.0.
        var pbp = typed.Features.OfType<S127PilotBoardingPlace>().Single();
        Assert.Null(pbp.Authority);

        var vts = typed.Features.OfType<S127VesselTrafficServiceArea>().Single();
        Assert.Same(auth1, vts.Authority);
        Assert.Equal(S127GeometryKind.Surface, vts.GeometryKind);

        // Restricted area with the unresolved controlAuthority — Authority
        // property stays null but the typed object is still produced.
        var ra = typed.Features.OfType<S127RegulatedArea>().Single();
        Assert.Equal(S127RegulatedAreaKind.RestrictedArea, ra.Kind);
        Assert.Equal(14, ra.CategoryCode);
        Assert.Null(ra.Authority);

        // PilotService falls through to the catch-all and preserves its geometry.
        var other = Assert.Single(typed.OtherFeatures);
        Assert.Equal("PilotService", other.FeatureType);
        Assert.Equal(S127GeometryKind.Surface, other.GeometryKind);
    }

    [Fact]
    public void From_ResolvesTheEarlierTheAuthorityRole_AndAuthorityName()
    {
        // Earlier drafts wrote the authority in a <member> with authorityName
        // and bound it through theAuthority; both still project.
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""
            <S127:Dataset xmlns:S127="http://www.iho.int/S127/2.0" xmlns:gml="http://www.opengis.net/gml/3.2"
                          xmlns:xlink="http://www.w3.org/1999/xlink">
              <S127:member>
                <S127:Authority gml:id="a1"><S127:authorityName>Harbour Master</S127:authorityName></S127:Authority>
              </S127:member>
              <S127:member>
                <S127:RestrictedArea gml:id="ra1"><S127:theAuthority xlink:href="#a1"/></S127:RestrictedArea>
              </S127:member>
            </S127:Dataset>
            """));
        var typed = S127MarineServicesDataset.From(S127Dataset.Open(stream), out var diagnostics);

        Assert.Empty(diagnostics);
        var authority = Assert.Single(typed.Authorities);
        Assert.Equal("Harbour Master", authority.AuthorityName);
        Assert.Same(authority, typed.Features.OfType<S127RegulatedArea>().Single().Authority);
    }

    [Fact]
    public void From_PreservesSourceAndProductMetadata()
    {
        var dataset = S127Dataset.Open(GetTestDataPath("marine_relationships.gml"));

        var typed = S127MarineServicesDataset.From(dataset, out _);

        Assert.Same(dataset, typed.Source);
        Assert.Equal("S-127", typed.ProductIdentifier);
        Assert.Equal("DS_S127_Relationships_Test", typed.DatasetIdentifier);
    }

    [Fact]
    public void From_EmptyDataset_Throws()
    {
        var empty = new S127Dataset
        {
            ProductIdentifier = "S-127",
            DatasetIdentifier = "empty",
            Features = [],
            InformationTypes = [],
        };

        Assert.Throws<InvalidOperationException>(() =>
            S127MarineServicesDataset.From(empty, out _));
    }

    [Fact]
    public void From_PreservesExtraAttributes_OnPilotBoardingPlace()
    {
        var dataset = S127Dataset.Open(GetTestDataPath("marine_mixed.gml"));

        var typed = S127MarineServicesDataset.From(dataset, out _);
        var pbp = typed.Features.OfType<S127PilotBoardingPlace>().Single();

        // ExtraAttributes excludes categoryOfPilotBoardingPlace (consumed)
        // but keeps everything else. The mixed fixture carries only that
        // one attribute, so ExtraAttributes is empty.
        Assert.DoesNotContain("categoryOfPilotBoardingPlace", pbp.ExtraAttributes.Keys);
    }
}
