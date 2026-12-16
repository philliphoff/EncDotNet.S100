using EncDotNet.S100.Features;
using EncDotNet.S100.Specifications;

namespace EncDotNet.S100.Datasets.S131.Tests;

/// <summary>
/// Tests for <see cref="S131LuaDataProvider.MatchesAssociation"/>: how a GML
/// reference, which carries only its role as the element name (S-100
/// Part 10b), is matched against the association and role named by a Part 13
/// host call.
/// </summary>
public class S131LuaDataProviderAssociationTests
{
    private static S131LuaDataProvider CreateProvider()
    {
        var dataset = S131Dataset.Open(Path.Combine(AppContext.BaseDirectory, "TestData", "harbour_point.gml"));
        using var stream = Specification.TryOpenFeatureCatalogue("S-131")
            ?? throw new InvalidOperationException("S-131 FC not bundled.");
        return new S131LuaDataProvider(dataset, FeatureCatalogueReader.Read(stream));
    }

    [Fact]
    public void RoleBoundOnSupertype_MatchesItsAssociation()
    {
        // S-131 FC 2.0.0 binds theInformation → AdditionalInformation on the
        // abstract FeatureType, which Berth inherits.
        var provider = CreateProvider();

        Assert.True(provider.MatchesAssociation("Berth", "theInformation", "AdditionalInformation", "theInformation"));
        Assert.True(provider.MatchesAssociation("Berth", "theInformation", "AdditionalInformation", null));
    }

    [Fact]
    public void RoleBoundToAnotherAssociation_DoesNotMatch()
    {
        var provider = CreateProvider();

        Assert.False(provider.MatchesAssociation("Berth", "theInformation", "TextAssociation", null));
    }

    [Fact]
    public void DifferentRole_DoesNotMatch()
    {
        var provider = CreateProvider();

        Assert.False(provider.MatchesAssociation("Berth", "theInformation", "AdditionalInformation", "theOrganisation"));
    }

    [Fact]
    public void ElementNamedAfterAssociation_StillMatches()
    {
        // Earlier fixtures and producers name the element after the association.
        var provider = CreateProvider();

        Assert.True(provider.MatchesAssociation("Berth", "AdditionalInformation", "AdditionalInformation", null));
    }

    [Fact]
    public void UnboundRole_MatchesOnlyWhenTheRuleNamesIt()
    {
        var provider = CreateProvider();

        Assert.True(provider.MatchesAssociation("Berth", "customRole", "SomeAssociation", "customRole"));
        Assert.False(provider.MatchesAssociation("Berth", "customRole", "SomeAssociation", null));
    }
}
