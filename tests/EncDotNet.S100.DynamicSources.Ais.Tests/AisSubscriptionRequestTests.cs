using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.DynamicSources.Ais.Tests;

public class AisSubscriptionRequestTests
{
    private static (double West, double East)[] Longitudes(params BoundingBox[] areas)
    {
        var request = new AisSubscriptionRequest { Areas = areas };
        Assert.NotNull(request.Areas);
        return [.. request.Areas.Select(a => (a.WestLongitude, a.EastLongitude))];
    }

    [Fact]
    public void An_area_within_180_degrees_is_kept() =>
        Assert.Equal([(-10, 20)], Longitudes(new BoundingBox(0, -10, 1, 20)));

    [Theory]
    [InlineData(179.5, -179.5)]
    [InlineData(179.5, 180.5)]
    [InlineData(-180.5, -179.5)]
    public void An_area_across_the_antimeridian_is_split(double west, double east) =>
        Assert.Equal([(179.5, 180), (-180, -179.5)], Longitudes(new BoundingBox(0, west, 1, east)));

    [Fact]
    public void An_area_wholly_beyond_the_antimeridian_is_wrapped() =>
        Assert.Equal([(-175, -170)], Longitudes(new BoundingBox(0, 185, 1, 190)));

    [Fact]
    public void An_area_wider_than_the_world_is_the_world() =>
        Assert.Equal([(-180, 180)], Longitudes(new BoundingBox(0, -300, 1, 300)));

    [Fact]
    public void No_areas_is_refused_rather_than_taken_as_everywhere() =>
        Assert.Throws<ArgumentException>(() => new AisSubscriptionRequest { Areas = [] });

    [Fact]
    public void Covers_is_any_area_or_everywhere()
    {
        var request = new AisSubscriptionRequest { Areas = [new(0, 179, 1, -179), new(50, -2, 51, -1)] };

        Assert.True(request.Covers(0.5, 179.5));
        Assert.True(request.Covers(0.5, -179.5));
        Assert.True(request.Covers(50.5, -1.5));
        Assert.False(request.Covers(0.5, 0));
        Assert.True(new AisSubscriptionRequest().Covers(0.5, 0));
    }
}
