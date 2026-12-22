namespace EncDotNet.S100.Nmea.Tests;

/// <summary>The echo sounder sentences, <c>DBT</c> and <c>DPT</c> (#2138).</summary>
public sealed class DepthSentenceTests
{
    private static T Decode<T>(string body) where T : NmeaMessage
    {
        Assert.True(NmeaDecoder.TryDecode(NmeaSentence.Format(body), out var message));
        return Assert.IsType<T>(message);
    }

    [Theory]
    [InlineData("SDDBT,36.4,f,11.1,M,6.0,F", 11.1)]
    [InlineData("SDDBT,36.4,f,,M,,F", 11.095)]
    [InlineData("SDDBT,,f,,M,6.0,F", 10.973)]
    public void Dbt_TakesTheMetres_OrWhateverIsThere(string body, double metres)
    {
        var dbt = Decode<DbtSentence>(body);

        Assert.Equal("SD", dbt.Talker);
        Assert.Equal(metres, dbt.BelowTransducer!.Value.TotalMetres, 3);
    }

    [Fact]
    public void Dbt_WithoutADepth_HasNone()
    {
        Assert.Null(Decode<DbtSentence>("SDDBT,,f,,M,,F").BelowTransducer);
        Assert.Null(Decode<DbtSentence>("SDDBT,,f,-1.0,M,,F").BelowTransducer);
    }

    [Fact]
    public void Dpt_OffsetSaysWhichWayItPoints()
    {
        var toWaterline = Decode<DptSentence>("SDDPT,10.5,1.5,100.0");
        Assert.Equal(10.5, toWaterline.BelowTransducer!.Value.TotalMetres, 6);
        Assert.Equal(100, toWaterline.MaximumRange!.Value.TotalMetres, 6);
        Assert.Equal(12, toWaterline.BelowSurface!.Value.TotalMetres, 6);
        Assert.Null(toWaterline.BelowKeel);

        var toKeel = Decode<DptSentence>("SDDPT,10.5,-1.5");
        Assert.Equal(9, toKeel.BelowKeel!.Value.TotalMetres, 6);
        Assert.Null(toKeel.BelowSurface);
        Assert.Null(toKeel.MaximumRange);
    }

    [Fact]
    public void Dpt_WithoutAnOffset_GivesOnlyTheDepthBelowTheTransducer()
    {
        var dpt = Decode<DptSentence>("SDDPT,10.5,");

        Assert.Equal(10.5, dpt.BelowTransducer!.Value.TotalMetres, 6);
        Assert.Null(dpt.Offset);
        Assert.Null(dpt.BelowSurface);
        Assert.Null(dpt.BelowKeel);
    }
}
