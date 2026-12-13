namespace EncDotNet.S100.Datasets.S101.Tests;

/// <summary>
/// Unit tests for <see cref="S101LegacyFeatureNames"/>, the normalization of
/// feature class names from earlier S-101 editions to those of the catalogue in
/// use, which the Portrayal Catalogue Lua rules dispatch on (S-100 Part 9A).
/// </summary>
public class S101LegacyFeatureNamesTests
{
    [Theory]
    [InlineData("BuoyCardinal", "CardinalBuoy")]
    [InlineData("BuoyInstallation", "InstallationBuoy")]
    [InlineData("BuoyIsolatedDanger", "IsolatedDangerBuoy")]
    [InlineData("BuoyLateral", "LateralBuoy")]
    [InlineData("BuoySafeWater", "SafeWaterBuoy")]
    [InlineData("BuoySpecialPurposeGeneral", "SpecialPurposeGeneralBuoy")]
    [InlineData("BuoyNewDangerMarking", "EmergencyWreckMarkingBuoy")]
    [InlineData("BuoyEmergencyWreckMarking", "EmergencyWreckMarkingBuoy")]
    [InlineData("BeaconCardinal", "CardinalBeacon")]
    [InlineData("BeaconIsolatedDanger", "IsolatedDangerBeacon")]
    [InlineData("BeaconLateral", "LateralBeacon")]
    [InlineData("BeaconSafeWater", "SafeWaterBeacon")]
    [InlineData("BeaconSpecialPurposeGeneral", "SpecialPurposeGeneralBeacon")]
    public void Normalize_LegacyBuoyOrBeacon_ReturnsRenamed(string legacy, string expected)
    {
        Assert.Equal(expected, S101LegacyFeatureNames.Normalize(legacy));
    }

    [Theory]
    [InlineData("RestrictedAreaNavigational", "RestrictedArea")]
    [InlineData("RestrictedAreaRegulatory", "RestrictedArea")]
    [InlineData("TrafficSeparationZone", "SeparationZoneOrLine")]
    [InlineData("TrafficSeparationLine", "SeparationZoneOrLine")]
    [InlineData("restrictedareanavigational", "RestrictedArea")]
    [InlineData("TRAFFICSEPARATIONLINE", "SeparationZoneOrLine")]
    public void Normalize_LegacyMergedArea_ReturnsRenamed(string legacy, string expected)
    {
        Assert.Equal(expected, S101LegacyFeatureNames.Normalize(legacy));
    }

    [Theory]
    [InlineData("buoylateral", "LateralBuoy")]
    [InlineData("BUOYLATERAL", "LateralBuoy")]
    [InlineData("BeaconCARDINAL", "CardinalBeacon")]
    public void Normalize_IsCaseInsensitive(string legacy, string expected)
    {
        Assert.Equal(expected, S101LegacyFeatureNames.Normalize(legacy));
    }

    [Theory]
    [InlineData("LateralBuoy")]
    [InlineData("CardinalBeacon")]
    [InlineData("LightFloat")]
    [InlineData("RadarTransponderBeacon")]
    [InlineData("DepthArea")]
    [InlineData("SomeUnrelatedFeature")]
    public void Normalize_NonLegacyName_ReturnsUnchanged(string name)
    {
        Assert.Equal(name, S101LegacyFeatureNames.Normalize(name));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Normalize_NullOrEmpty_ReturnsInput(string? input)
    {
        Assert.Equal(input, S101LegacyFeatureNames.Normalize(input!));
    }

    [Theory]
    [InlineData("1", "Dolphin")]
    [InlineData("2", "Dolphin")]
    [InlineData("3", "Bollard")]
    [InlineData("5", "Pile")]
    [InlineData("7", "MooringBuoy")]
    public void Normalize_MooringWarpingFacility_MappedCategory_ReturnsTarget(string category, string expected)
    {
        var result = S101LegacyFeatureNames.Normalize(
            "MooringWarpingFacility",
            code => code == "categoryOfMooringWarpingFacility" ? category : null);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("4")]   // tie-up wall — no clean 2.0.0 equivalent
    [InlineData("6")]   // chain/wire/cable — no clean 2.0.0 equivalent
    [InlineData("99")]  // unknown enumerant
    [InlineData("")]    // present but empty
    public void Normalize_MooringWarpingFacility_UnmappedCategory_RoutesToDefault(string category)
    {
        var result = S101LegacyFeatureNames.Normalize(
            "MooringWarpingFacility",
            code => category);

        Assert.Equal("Default", result);
    }

    [Fact]
    public void Normalize_MooringWarpingFacility_NullLookupResult_RoutesToDefault()
    {
        var result = S101LegacyFeatureNames.Normalize(
            "MooringWarpingFacility",
            code => null);

        Assert.Equal("Default", result);
    }

    [Fact]
    public void Normalize_MooringWarpingFacility_NoLookup_RoutesToDefault()
    {
        Assert.Equal(
            "Default",
            S101LegacyFeatureNames.Normalize("MooringWarpingFacility"));
    }

    [Fact]
    public void Normalize_MooringWarpingFacility_LookupRequestsCategoryAttribute()
    {
        string? requested = null;
        S101LegacyFeatureNames.Normalize(
            "MooringWarpingFacility",
            code => { requested = code; return "3"; });

        Assert.Equal("categoryOfMooringWarpingFacility", requested);
    }

    // S-101 FC 2.1.0 replaces SweptArea and CollisionRegulationsLimit.
    private static readonly string[] Edition21Classes = ["HighConfidenceDepthArea", "CollisionRegulations"];
    private static readonly string[] Edition20Classes = ["SweptArea", "CollisionRegulationsLimit"];

    [Theory]
    [InlineData("SweptArea", "HighConfidenceDepthArea")]
    [InlineData("CollisionRegulationsLimit", "CollisionRegulations")]
    public void Normalize_Edition20Rename_MapsForwardUnder21Catalogue(string legacy, string expected)
    {
        Assert.Equal(expected, S101LegacyFeatureNames.Normalize(legacy, isDefined: Edition21Classes.Contains));
    }

    [Theory]
    [InlineData("SweptArea")]
    [InlineData("CollisionRegulationsLimit")]
    public void Normalize_Edition20Rename_KeepsNameUnder20Catalogue(string name)
    {
        Assert.Equal(name, S101LegacyFeatureNames.Normalize(name, isDefined: Edition20Classes.Contains));
    }

    [Theory]
    [InlineData("HighConfidenceDepthArea")]
    [InlineData("CollisionRegulations")]
    public void Normalize_Edition21Name_IsNeverMappedBackward(string name)
    {
        Assert.Equal(name, S101LegacyFeatureNames.Normalize(name, isDefined: Edition20Classes.Contains));
        Assert.Equal(name, S101LegacyFeatureNames.Normalize(name));
    }

    [Fact]
    public void Normalize_Edition20Rename_WithoutCatalogue_AssumesLatest()
    {
        Assert.Equal("HighConfidenceDepthArea", S101LegacyFeatureNames.Normalize("SweptArea"));
    }
}
