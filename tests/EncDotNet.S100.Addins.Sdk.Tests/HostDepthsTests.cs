using EncDotNet.S100.Addins.Protocol.Host.V1;
using EncDotNet.S100.Addins.Sdk.Testing;

namespace EncDotNet.S100.Addins.Sdk.Tests;

public sealed class HostDepthsTests
{
    private static readonly GeoPoint Point = new() { Latitude = 50, Longitude = -1 };

    [Fact]
    public void Choose_takes_the_preferred_charted_value()
    {
        var sample = new DepthSample { Point = Point, WaterMask = WaterMask.Water };
        sample.Values.Add(new DepthValue { Kind = DepthKind.LiveSonar, DepthMetres = 2, Preferred = true });
        sample.Values.Add(new DepthValue { Kind = DepthKind.Bathymetry, DepthMetres = 9 });
        sample.Values.Add(new DepthValue { Kind = DepthKind.DepthArea, DepthMetres = 5, Preferred = true });

        var choice = HostDepths.Choose(sample);

        Assert.Equal(5, choice?.DepthMetres);
        Assert.Equal(DepthKind.DepthArea, choice?.Value.Kind);
        Assert.False(choice?.IsWaterLevelApplied);
    }

    [Fact]
    public void Choose_adds_the_water_level_only_when_applied()
    {
        var applied = HostDepths.Choose(FakeHostEnvironment.ChartedDepth(Point, 4, waterLevelMetres: 1.5));
        var sample = FakeHostEnvironment.ChartedDepth(Point, 4);
        sample.Values[0].WaterLevel = new WaterLevel { Status = WaterLevelStatus.DatumMismatch, HeightMetres = 1.5 };
        sample.Values[0].DepthWithWaterLevelMetres = 5.5;

        Assert.Equal(5.5, applied?.DepthMetres);
        Assert.True(applied?.IsWaterLevelApplied);
        Assert.Equal(4, HostDepths.Choose(sample)?.DepthMetres);
    }

    [Fact]
    public void Without_a_preferred_value_Choose_takes_the_first_charted_one()
    {
        var sample = new DepthSample { Point = Point };
        sample.Values.Add(new DepthValue { Kind = DepthKind.LiveSonar, DepthMetres = 2 });
        sample.Values.Add(new DepthValue { Kind = DepthKind.Sounding, DepthMetres = 7 });

        Assert.Equal(7, HostDepths.Choose(sample)?.DepthMetres);
        Assert.Equal(2, HostDepths.Sonar(sample)?.DepthMetres);
    }

    [Fact]
    public void Choose_is_null_where_nothing_is_charted()
    {
        var sample = new DepthSample { Point = Point, WaterMask = WaterMask.Uncharted };
        sample.Values.Add(new DepthValue { Kind = DepthKind.LiveSonar, DepthMetres = 2 });

        Assert.Null(HostDepths.Choose(sample));
        Assert.Null(HostDepths.Sonar(new DepthSample()));
    }
}
