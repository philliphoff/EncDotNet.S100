using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Core.Tests;

public class SpatialIdTests
{
    [Fact]
    public void ToString_WritesRcnmColonRcid()
    {
        Assert.Equal("120:42", new SpatialId(SpatialType.Curve, 42).ToString());
        Assert.Equal("130:7", new SpatialId(SpatialType.Surface, 7).ToString());
    }

    [Theory]
    [InlineData("110:1", SpatialType.Point, 1u)]
    [InlineData("115:4294967295", SpatialType.MultiPoint, uint.MaxValue)]
    [InlineData("125:0", SpatialType.CompositeCurve, 0u)]
    public void TryParse_ReadsWellFormedId(string text, SpatialType type, uint id)
    {
        Assert.True(SpatialId.TryParse(text, out var parsed));
        Assert.Equal(new SpatialId(type, id), parsed);
        Assert.Equal(text, parsed.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("120")]
    [InlineData(":5")]
    [InlineData("120:")]
    [InlineData("120:-1")]
    [InlineData("300:1")]
    [InlineData("120:1:2")]
    public void TryParse_RejectsMalformedId(string? text)
    {
        Assert.False(SpatialId.TryParse(text, out _));
    }
}
