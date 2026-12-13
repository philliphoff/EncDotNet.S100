namespace EncDotNet.S100.Datasets.S102.Tests;

/// <summary>
/// <see cref="S102HorizontalCrs"/> holds exactly the CRSs of S-102 Ed 3.0.0
/// Table 5-1 and maps NAD83 and ETRS89 to the WGS 84 CRS with the same zone.
/// </summary>
public sealed class S102HorizontalCrsTests
{
    [Theory]
    [InlineData(4326)]
    [InlineData(32601)]
    [InlineData(32618)]
    [InlineData(32660)]
    [InlineData(32701)]
    [InlineData(32760)]
    [InlineData(5041)]
    [InlineData(5042)]
    public void Table51Crs_IsAllowed(int epsg) => Assert.True(S102HorizontalCrs.IsAllowed(epsg));

    [Theory]
    [InlineData(32600)]
    [InlineData(32661)]
    [InlineData(32700)]
    [InlineData(32761)]
    [InlineData(4269)]
    [InlineData(4258)]
    [InlineData(4979)]
    [InlineData(26918)]
    [InlineData(25832)]
    [InlineData(3857)]
    [InlineData(3995)]
    public void OtherCrs_IsNotAllowed(int epsg) => Assert.False(S102HorizontalCrs.IsAllowed(epsg));

    [Theory]
    [InlineData(26901, 32601)]
    [InlineData(26918, 32618)]
    [InlineData(26923, 32623)]
    [InlineData(25828, 32628)]
    [InlineData(25838, 32638)]
    [InlineData(4269, 4326)]
    [InlineData(4258, 4326)]
    public void Wgs84Equivalent_HasTheSameZone(int epsg, int expected)
    {
        Assert.Equal(expected, S102HorizontalCrs.Wgs84Equivalent(epsg));
        Assert.True(S102HorizontalCrs.IsAllowed(expected));
    }

    [Theory]
    [InlineData(32618)]
    [InlineData(4326)]
    [InlineData(3857)]
    [InlineData(26924)]
    [InlineData(25839)]
    public void Wgs84Equivalent_IsNullForOtherCrs(int epsg) => Assert.Null(S102HorizontalCrs.Wgs84Equivalent(epsg));

    [Theory]
    [InlineData(26918, "NAD83 / UTM zone 18N")]
    [InlineData(25832, "ETRS89 / UTM zone 32N")]
    [InlineData(32618, "WGS 84 / UTM zone 18N")]
    [InlineData(32756, "WGS 84 / UTM zone 56S")]
    [InlineData(5041, "WGS 84 / UPS North (E,N)")]
    [InlineData(4326, "WGS 84")]
    public void Name_IsTheEpsgName(int epsg, string expected) => Assert.Equal(expected, S102HorizontalCrs.Name(epsg));

    [Fact]
    public void Name_IsNullForAnUnknownCrs() => Assert.Null(S102HorizontalCrs.Name(3857));
}
