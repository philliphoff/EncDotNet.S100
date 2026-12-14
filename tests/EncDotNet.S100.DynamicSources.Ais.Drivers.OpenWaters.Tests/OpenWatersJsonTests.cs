using System.Text.Json;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters.Tests;

public class OpenWatersJsonTests
{
    [Fact]
    public void Subscribe_frame_lists_boxes_as_min_lat_min_lon_max_lat_max_lon()
    {
        var frame = OpenWatersJson.BuildSubscribeFrame(
            new AisSubscriptionRequest { Areas = [new BoundingBox(58.5, 9.5, 60.5, 11.5), new BoundingBox(50, 179, 51, -179)] },
            OpenWatersLimits.None,
            snapshot: true);

        using var doc = JsonDocument.Parse(frame);
        Assert.Equal("subscribe", doc.RootElement.GetProperty("type").GetString());
        Assert.Equal(
            "[[58.5,9.5,60.5,11.5],[50,179,51,180],[50,-180,51,-179]]",
            doc.RootElement.GetProperty("bbox").GetRawText());
        Assert.True(doc.RootElement.GetProperty("snapshot").GetBoolean());
        Assert.False(doc.RootElement.TryGetProperty("mmsi", out _));
    }

    [Fact]
    public void Subscribe_frame_has_no_box_for_everywhere()
    {
        var frame = OpenWatersJson.BuildSubscribeFrame(new AisSubscriptionRequest(), OpenWatersLimits.None, snapshot: false);

        using var doc = JsonDocument.Parse(frame);
        Assert.False(doc.RootElement.TryGetProperty("bbox", out _));
        Assert.False(doc.RootElement.GetProperty("snapshot").GetBoolean());
    }

    [Fact]
    public void Subscribe_frame_names_mmsis_only_within_the_limit()
    {
        var request = new AisSubscriptionRequest { Areas = [new BoundingBox(0, 0, 1, 1)], Mmsis = [257090090, 244810323] };

        var within = OpenWatersJson.BuildSubscribeFrame(request, new OpenWatersLimits(null, 2), snapshot: true);
        var beyond = OpenWatersJson.BuildSubscribeFrame(request, new OpenWatersLimits(null, 1), snapshot: true);

        using var withinDoc = JsonDocument.Parse(within);
        Assert.Equal("[257090090,244810323]", withinDoc.RootElement.GetProperty("mmsi").GetRawText());
        using var beyondDoc = JsonDocument.Parse(beyond);
        Assert.False(beyondDoc.RootElement.TryGetProperty("mmsi", out _));
    }

    [Fact]
    public void Areas_within_the_limit_are_unchanged()
    {
        IReadOnlyList<BoundingBox> areas = [new BoundingBox(50, 0, 60, 10)];

        Assert.Same(areas, OpenWatersJson.FitAreas(areas, 100));
        Assert.Same(areas, OpenWatersJson.FitAreas(areas, null));
    }

    [Fact]
    public void Areas_beyond_the_limit_shrink_about_their_centres_to_fit()
    {
        var fitted = OpenWatersJson.FitAreas([new BoundingBox(40, 0, 60, 20), new BoundingBox(-10, 100, 10, 120)], 100);

        Assert.Equal(2, fitted.Count);
        var total = fitted.Sum(b => (b.NorthLatitude - b.SouthLatitude) * (b.EastLongitude - b.WestLongitude));
        Assert.InRange(total, 90, 100);
        Assert.Equal(50, (fitted[0].NorthLatitude + fitted[0].SouthLatitude) / 2, 6);
        Assert.Equal(10, (fitted[0].EastLongitude + fitted[0].WestLongitude) / 2, 6);
        Assert.Equal(0, (fitted[1].NorthLatitude + fitted[1].SouthLatitude) / 2, 6);
        Assert.Equal(110, (fitted[1].EastLongitude + fitted[1].WestLongitude) / 2, 6);
    }

    [Fact]
    public void Welcome_frame_gives_the_limits()
    {
        var frame = OpenWatersJson.ParseFrame("""
            {"type":"welcome","sub":"anon:192.0.2.1","role":"anonymous","limits":{"conns":2,"rate":20,"area":100,"mmsis":10,"publish":false}}
            """);

        var welcome = Assert.IsType<OpenWatersWelcome>(frame);
        Assert.Equal("anonymous", welcome.Role);
        Assert.Equal(new OpenWatersLimits(100, 10), welcome.Limits);
    }

    [Fact]
    public void Welcome_frame_without_an_area_limit_has_none()
    {
        var welcome = Assert.IsType<OpenWatersWelcome>(OpenWatersJson.ParseFrame("""
            {"type":"welcome","role":"contributor","limits":{"area":0}}
            """));

        Assert.Equal(OpenWatersLimits.None, welcome.Limits);
    }

    [Fact]
    public void Error_frame_gives_its_message()
    {
        var error = Assert.IsType<OpenWatersError>(OpenWatersJson.ParseFrame("""{"error":"invalid token","type":"error"}"""));

        Assert.Equal("invalid token", error.Message);
    }

    [Fact]
    public void Event_frame_gives_its_time_and_sentences()
    {
        var message = Assert.IsType<OpenWatersEvent>(OpenWatersJson.ParseFrame("""
            {"type":"event","id":"1","time":"2026-12-14T05:46:24Z","source":"barentswatch",
             "nmea":["!AIVDM,2,1,7,A,53aN2Dh2C4o50=ML00058dhuN084pd0000000016=0?78775NB21DSn@@000,0*5D","!AIVDM,2,2,7,A,00000000000,2*23"],
             "mmsi":244810323,"msg_type":"ShipStaticData","message":{}}
            """));

        Assert.Equal(new DateTimeOffset(2026, 12, 14, 5, 46, 24, TimeSpan.Zero), message.Time);
        Assert.Equal(2, message.Sentences.Count);
    }

    [Theory]
    [InlineData("""{"type":"ack"}""")]
    [InlineData("""{"type":"event","time":"2026-12-14T05:46:24Z","nmea":[]}""")]
    [InlineData("not json")]
    [InlineData("[]")]
    public void Other_frames_are_ignored(string json)
    {
        Assert.Null(OpenWatersJson.ParseFrame(json));
    }
}
