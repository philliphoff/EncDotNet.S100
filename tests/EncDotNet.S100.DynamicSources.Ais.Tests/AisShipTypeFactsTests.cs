using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.DynamicSources.Ais.Tests;

public class AisShipTypeFactsTests
{
    [Theory]
    [InlineData(0, AisHazardCategory.None)]
    [InlineData(15, AisHazardCategory.None)]
    [InlineData(20, AisHazardCategory.None)]
    [InlineData(21, AisHazardCategory.X)]
    [InlineData(44, AisHazardCategory.OS)]
    [InlineData(61, AisHazardCategory.X)]
    [InlineData(72, AisHazardCategory.Y)]
    [InlineData(80, AisHazardCategory.None)]
    [InlineData(81, AisHazardCategory.X)]
    [InlineData(83, AisHazardCategory.Z)]
    [InlineData(84, AisHazardCategory.OS)]
    [InlineData(85, AisHazardCategory.None)]
    [InlineData(89, AisHazardCategory.None)]
    [InlineData(92, AisHazardCategory.Y)]
    [InlineData(99, AisHazardCategory.None)]
    [InlineData(255, AisHazardCategory.None)]
    public void HazardCategory_IsTheSecondDigitOfHazardBearingTypes(int code, AisHazardCategory expected)
        => Assert.Equal(expected, AisShipTypeFacts.HazardCategory(code));

    [Theory]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(51)]
    [InlineData(52)]
    [InlineData(53)]
    [InlineData(54)]
    public void HazardCategory_IgnoresSecondDigitOfTypesThreeAndFive(int code)
    {
        Assert.Equal(AisHazardCategory.None, AisShipTypeFacts.HazardCategory(code));
        Assert.False(AisShipTypeFacts.IsHazardous(code));
    }

    [Fact]
    public void IsHazardous_OnEnum_ReadsTheCode()
    {
        Assert.True(((AisShipType)81).IsHazardous());
        Assert.Equal(AisHazardCategory.Y, ((AisShipType)72).HazardCategory());
        Assert.False(AisShipType.Tanker.IsHazardous());
    }

    [Theory]
    [InlineData(31, AisServiceCraft.Towing)]
    [InlineData(32, AisServiceCraft.Towing)]
    [InlineData(50, AisServiceCraft.Pilot)]
    [InlineData(51, AisServiceCraft.None)]
    [InlineData(52, AisServiceCraft.Tug)]
    [InlineData(53, AisServiceCraft.PortTender)]
    [InlineData(30, AisServiceCraft.None)]
    [InlineData(70, AisServiceCraft.None)]
    public void ServiceCraft_NamesTugPilotTenderAndTowing(int code, AisServiceCraft expected)
    {
        Assert.Equal(expected, AisShipTypeFacts.ServiceCraft(code));
        Assert.Equal(expected, ((AisShipType)code).ServiceCraft());
    }

    [Theory]
    [InlineData(AisShipTypeClass.Tug, true)]
    [InlineData(AisShipTypeClass.PilotVessel, true)]
    [InlineData(AisShipTypeClass.Cargo, false)]
    [InlineData(AisShipTypeClass.SearchAndRescue, false)]
    public void IsServiceCraft_CoversTugAndPilotClasses(AisShipTypeClass cls, bool expected)
        => Assert.Equal(expected, cls.IsServiceCraft());

    [Fact]
    public void IsTowing_FromTypeOrNavigationStatus()
    {
        Assert.True(AisShipTypeFacts.IsTowing(31, null));
        Assert.True(AisShipTypeFacts.IsTowing(32, AisNavigationStatus.UnderWayUsingEngine));
        Assert.True(AisShipTypeFacts.IsTowing(70, AisNavigationStatus.PowerDrivenTowingAstern));
        Assert.True(AisShipTypeFacts.IsTowing(null, AisNavigationStatus.PowerDrivenPushingAhead));
        Assert.False(AisShipTypeFacts.IsTowing(52, AisNavigationStatus.UnderWayUsingEngine));
        Assert.False(AisShipTypeFacts.IsTowing(null, null));
    }

    [Fact]
    public void IsDeepDraught_ComparesAgainstTheThreshold()
    {
        var threshold = Length.FromMetres(12);
        Assert.True(AisShipTypeFacts.IsDeepDraught(Length.FromMetres(12), threshold));
        Assert.True(AisShipTypeFacts.IsDeepDraught(Length.FromMetres(14.2), threshold));
        Assert.False(AisShipTypeFacts.IsDeepDraught(Length.FromMetres(11.9), threshold));
        Assert.False(AisShipTypeFacts.IsDeepDraught(null, threshold));
        Assert.False(AisShipTypeFacts.IsDeepDraught(Length.FromMetres(0), Length.FromMetres(0)));
    }
}
