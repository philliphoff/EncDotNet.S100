using System.Globalization;
using EncDotNet.S100.Tracking.Fleet;

namespace EncDotNet.S100.Tracking.Tests.Fleet;

public sealed class ImoNumberTests
{
    [Theory]
    [InlineData(9074729)]
    [InlineData(9321483)]
    [InlineData(9454436)]
    [InlineData(9241061)]
    [InlineData(1000007)]
    [InlineData(9999993)]
    public void Valid_imo_numbers_pass_validation_and_construction(int value)
    {
        Assert.True(ImoNumber.IsValid(value));
        Assert.True(ImoNumber.TryCreate(value, out var created));

        var imo = new ImoNumber(value);
        Assert.Equal(value, imo.Value);
        Assert.Equal(imo, created);
        Assert.Equal(value.ToString("D7", CultureInfo.InvariantCulture), imo.ToString());
        Assert.Equal($"IMO {imo}", imo.ToPrefixedString());
    }

    [Theory]
    [InlineData(9074728)]
    [InlineData(9321480)]
    [InlineData(9999999)]
    [InlineData(999999)]
    [InlineData(10000000)]
    [InlineData(0)]
    [InlineData(-9074729)]
    public void Invalid_imo_numbers_fail_validation_and_throw_on_construction(int value)
    {
        Assert.False(ImoNumber.IsValid(value));
        Assert.False(ImoNumber.TryCreate(value, out var created));
        Assert.Equal(default, created);
        Assert.Throws<ArgumentOutOfRangeException>(() => new ImoNumber(value));
    }

    [Theory]
    [InlineData("9074729", 9074729)]
    [InlineData("IMO9074729", 9074729)]
    [InlineData("IMO 9074729", 9074729)]
    [InlineData("imo 9321483", 9321483)]
    [InlineData("  IMO   9454436  ", 9454436)]
    public void Parse_and_try_parse_accept_bare_and_prefixed_forms(string text, int expected)
    {
        Assert.True(ImoNumber.TryParse(text, out var tried));
        Assert.Equal(expected, tried.Value);

        var parsed = ImoNumber.Parse(text);
        Assert.Equal(expected, parsed.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("9074728")]
    [InlineData("IMO 9074728")]
    [InlineData("123456")]
    [InlineData("12345678")]
    [InlineData("IMO 907472A")]
    [InlineData("MMSI 9074729")]
    public void Try_parse_rejects_malformed_or_invalid_strings(string? text)
    {
        Assert.False(ImoNumber.TryParse(text, out var imo));
        Assert.Equal(default, imo);

        if (text is not null)
        {
            Assert.Throws<FormatException>(() => ImoNumber.Parse(text));
        }
    }

    [Fact]
    public void Compare_to_orders_numerically()
    {
        var smaller = new ImoNumber(9074729);
        var larger = new ImoNumber(9321483);

        Assert.True(smaller.CompareTo(larger) < 0);
        Assert.True(larger.CompareTo(smaller) > 0);
        Assert.Equal(0, smaller.CompareTo(new ImoNumber(9074729)));
    }
}
