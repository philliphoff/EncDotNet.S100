using EncDotNet.S100.Datasets.S102.Writing;

namespace EncDotNet.S100.Datasets.S102.Tests.Writing;

/// <summary>
/// <see cref="S102VerticalDatumNames"/> resolves codes, register labels and
/// abbreviations to S-100 vertical datum codes S-102 allows, and nothing
/// ambiguous.
/// </summary>
public sealed class S102VerticalDatumNamesTests
{
    [Theory]
    [InlineData("12", 12)]
    [InlineData(" 44 ", 44)]
    [InlineData("MLLW", 12)]
    [InlineData("mllw", 12)]
    [InlineData("MLLW depth", 12)]
    [InlineData("Mean Lower Low Water", 12)]
    [InlineData("mean_lower_low_water", 12)]
    [InlineData("LAT", 23)]
    [InlineData("Lowest Astronomical Tide", 23)]
    [InlineData("MSL", 3)]
    [InlineData("IGLD 1985", 25)]
    [InlineData("Baltic Sea Chart Datum 2000", 44)]
    public void Resolves(string text, int expected)
    {
        Assert.True(S102VerticalDatumNames.TryResolve(text, out int code));
        Assert.Equal(expected, code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("31")]
    [InlineData("45")]
    [InlineData("-12")]
    [InlineData("Chart Datum")]
    [InlineData("CD")]
    [InlineData("LWD")]
    [InlineData("Local Datum")]
    [InlineData("NAVD88")]
    [InlineData("Sea Surface")]
    [InlineData("Ohio River Datum")]
    public void Refuses(string? text)
    {
        Assert.False(S102VerticalDatumNames.TryResolve(text, out _));
    }
}
