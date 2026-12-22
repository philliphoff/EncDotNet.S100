using EncDotNet.S100.Tracking.Fleet;

namespace EncDotNet.S100.Tracking.Tests.Fleet;

public sealed class VesselKeyTests
{
    private static readonly ImoNumber SampleImo = new(9074729);

    [Fact]
    public void For_imo_creates_imo_primary_key()
    {
        var key = VesselKey.ForImo(SampleImo);

        Assert.Equal("imo:9074729", key.Value);
        Assert.Equal("imo:9074729", key.ToString());
        Assert.True(key.IsImoKey);
        Assert.False(key.IsMmsiKey);
        Assert.Equal(SampleImo, key.Imo);
        Assert.Null(key.Mmsi);
    }

    [Fact]
    public void For_mmsi_creates_provisional_mmsi_key_and_rejects_zero()
    {
        var key = VesselKey.ForMmsi(366999111);

        Assert.Equal("mmsi:366999111", key.Value);
        Assert.Equal("mmsi:366999111", key.ToString());
        Assert.False(key.IsImoKey);
        Assert.True(key.IsMmsiKey);
        Assert.Null(key.Imo);
        Assert.Equal(366999111u, key.Mmsi);

        Assert.Throws<ArgumentOutOfRangeException>(() => VesselKey.ForMmsi(0));
    }

    [Fact]
    public void From_identity_prefers_imo_and_falls_back_to_mmsi()
    {
        var both = VesselKey.FromIdentity(SampleImo, 366999111);
        Assert.True(both.IsImoKey);
        Assert.Equal("imo:9074729", both.Value);

        var mmsiOnly = VesselKey.FromIdentity(null, 366999111);
        Assert.True(mmsiOnly.IsMmsiKey);
        Assert.Equal("mmsi:366999111", mmsiOnly.Value);

        Assert.Throws<ArgumentException>(() => VesselKey.FromIdentity(null, null));
    }

    [Theory]
    [InlineData("imo:9074729", "imo:9074729", true)]
    [InlineData("IMO:9074729", "imo:9074729", true)]
    [InlineData("  imo:9321483  ", "imo:9321483", true)]
    [InlineData("mmsi:366999111", "mmsi:366999111", false)]
    [InlineData("MMSI:244000111", "mmsi:244000111", false)]
    public void Parse_and_try_parse_normalize_canonical_keys(string input, string expectedValue, bool isImo)
    {
        Assert.True(VesselKey.TryParse(input, out var tried));
        Assert.Equal(expectedValue, tried.Value);
        Assert.Equal(isImo, tried.IsImoKey);
        Assert.Equal(!isImo, tried.IsMmsiKey);

        var parsed = VesselKey.Parse(input);
        Assert.Equal(tried, parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("imo:9074728")]
    [InlineData("mmsi:0")]
    [InlineData("mmsi:abc")]
    [InlineData("ais:366999111")]
    [InlineData("9074729")]
    public void Try_parse_rejects_invalid_keys(string? input)
    {
        Assert.False(VesselKey.TryParse(input, out var key));
        Assert.Equal(default, key);

        if (input is not null)
        {
            Assert.Throws<FormatException>(() => VesselKey.Parse(input));
        }
    }

    [Fact]
    public void Equality_and_ordering_follow_canonical_value()
    {
        var k1 = VesselKey.ForImo(new ImoNumber(9074729));
        var k1Copy = VesselKey.Parse("IMO:9074729");
        var k2 = VesselKey.ForImo(new ImoNumber(9321483));
        var k3 = VesselKey.ForMmsi(366999111);

        Assert.Equal(k1, k1Copy);
        Assert.Equal(k1.GetHashCode(), k1Copy.GetHashCode());
        Assert.True(k1.CompareTo(k2) < 0);
        Assert.True(k2.CompareTo(k3) < 0);
        Assert.True(k3.CompareTo(k1) > 0);
    }
}
