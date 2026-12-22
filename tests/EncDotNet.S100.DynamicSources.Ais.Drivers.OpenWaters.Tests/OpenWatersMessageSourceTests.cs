using System.Text.Json;
using System.Threading.Channels;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters.Tests;

// The subscription's receive loop runs on a thread-pool thread, so these
// tests await signals from the fake transport or a channel fed by the
// subscription's events, each bounded by FakeWebSocketTextTransport.WaitTimeout.
public class OpenWatersMessageSourceTests
{
    private const string Welcome = """
        {"type":"welcome","sub":"anon:192.0.2.1","role":"anonymous","limits":{"conns":2,"rate":20,"area":100,"mmsis":10,"publish":false}}
        """;

    // A class A position report from MMSI 244810323 at 58.76155° N, 9.87073° E.
    private const string PositionEvent = """
        {"type":"event","id":"1","time":"2026-12-14T05:46:24Z","source":"barentswatch",
         "nmea":["!AIVDM,1,1,,A,13aN2Dh2iO0e;l@QWrHPVP`h0000,0*21"],"mmsi":244810323,"msg_type":"PositionReport"}
        """;

    private static OpenWatersOptions Options() => new()
    {
        Endpoint = new Uri("ws://test.invalid/v1/stream"),
        WelcomeTimeout = TimeSpan.FromSeconds(30),
        InitialReconnectBackoff = TimeSpan.FromMilliseconds(10),
        MaxReconnectBackoff = TimeSpan.FromMilliseconds(50),
    };

    private static ChannelReader<AisPositionReport> CapturePositions(IAisSubscription sub)
    {
        var positions = Channel.CreateUnbounded<AisPositionReport>();
        sub.PositionReportReceived += (_, p) => positions.Writer.TryWrite(p);
        return positions.Reader;
    }

    private static Task<AisPositionReport> NextAsync(ChannelReader<AisPositionReport> reader) =>
        reader.ReadAsync().AsTask().WaitAsync(FakeWebSocketTextTransport.WaitTimeout);

    [Fact]
    public async Task It_subscribes_after_the_welcome_fitted_to_its_limits_and_decodes_events()
    {
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new OpenWatersMessageSource(Options(), factory.Create);
        await using var sub = source.Subscribe(new AisSubscriptionRequest { Areas = [new BoundingBox(50, 0, 70, 20)] });
        var positions = CapturePositions(sub);

        sub.Start();
        var transport = await factory.NextAsync();
        Assert.Empty(transport.OutboundFrames);
        transport.EnqueueInbound(Welcome);
        var frames = await transport.WaitForOutboundFramesAsync(1);

        Assert.Equal(new Uri("ws://test.invalid/v1/stream"), transport.Endpoint);
        Assert.Empty(transport.Headers ?? throw new InvalidOperationException("Not connected."));
        using (var doc = JsonDocument.Parse(frames[0]))
        {
            var box = doc.RootElement.GetProperty("bbox")[0];
            var area = (box[2].GetDouble() - box[0].GetDouble()) * (box[3].GetDouble() - box[1].GetDouble());
            Assert.InRange(area, 90, 100);
        }

        transport.EnqueueInbound(PositionEvent);
        var position = await NextAsync(positions);

        Assert.Equal(244810323u, position.Mmsi);
        Assert.Equal(58.76155, position.Latitude, 4);
        Assert.Equal(9.87073, position.Longitude, 4);
        Assert.Equal(new DateTimeOffset(2026, 12, 14, 5, 46, 24, TimeSpan.Zero), position.Timestamp);
        Assert.Equal(AisConnectionState.Connected, sub.ConnectionStatus.State);
    }

    [Fact]
    public async Task A_token_is_sent_as_a_bearer_header_never_in_a_frame()
    {
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new OpenWatersMessageSource(Options() with { Token = "ak1-secret" }, factory.Create);
        await using var sub = source.Subscribe(new AisSubscriptionRequest { Areas = [new BoundingBox(58, 9, 60, 11)] });

        sub.Start();
        var transport = await factory.NextAsync();
        transport.EnqueueInbound(Welcome);
        var frames = await transport.WaitForOutboundFramesAsync(1);

        Assert.Equal("Bearer ak1-secret", transport.Headers?["Authorization"]);
        Assert.DoesNotContain("ak1-secret", frames[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task It_subscribes_without_a_welcome_once_the_wait_is_over()
    {
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new OpenWatersMessageSource(Options() with { WelcomeTimeout = TimeSpan.FromMilliseconds(10) }, factory.Create);
        await using var sub = source.Subscribe(new AisSubscriptionRequest { Areas = [new BoundingBox(50, 0, 70, 20)] });

        sub.Start();
        var transport = await factory.NextAsync();
        var frames = await transport.WaitForOutboundFramesAsync(1);

        // No limits are known, so the area goes as asked.
        using var doc = JsonDocument.Parse(frames[0]);
        Assert.Equal("[[50,0,70,20]]", doc.RootElement.GetProperty("bbox").GetRawText());
    }

    [Fact]
    public async Task New_areas_are_sent_on_the_same_connection()
    {
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new OpenWatersMessageSource(Options(), factory.Create);
        await using var sub = source.Subscribe(new AisSubscriptionRequest { Areas = [new BoundingBox(58, 9, 60, 11)] });
        sub.Start();
        var transport = await factory.NextAsync();
        transport.EnqueueInbound(Welcome);
        await transport.WaitForOutboundFramesAsync(1);

        Assert.True(sub.TryUpdateAreas([new BoundingBox(40, -75, 42, -72)]));
        var frames = await transport.WaitForOutboundFramesAsync(2);

        using var doc = JsonDocument.Parse(frames[1]);
        Assert.Equal("[[40,-75,42,-72]]", doc.RootElement.GetProperty("bbox").GetRawText());
    }

    [Fact]
    public async Task A_refused_token_is_an_authentication_failure()
    {
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new OpenWatersMessageSource(
            Options() with { Token = "ak1-bogus", InitialReconnectBackoff = TimeSpan.FromMinutes(1), MaxReconnectBackoff = TimeSpan.FromMinutes(1) },
            factory.Create);
        await using var sub = source.Subscribe(new AisSubscriptionRequest { Areas = [new BoundingBox(58, 9, 60, 11)] });
        var refused = new TaskCompletionSource<AisConnectionStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        sub.ConnectionStatusChanged += (_, _) =>
        {
            if (sub.ConnectionStatus is { State: AisConnectionState.WaitingToRetry } status)
                refused.TrySetResult(status);
        };

        sub.Start();
        var transport = await factory.NextAsync();
        transport.EnqueueInbound("""{"error":"invalid token","type":"error"}""");

        var status = await refused.Task.WaitAsync(FakeWebSocketTextTransport.WaitTimeout, TestContext.Current.CancellationToken);
        Assert.True(status.IsAuthenticationFailure);
        Assert.Equal("invalid token", status.Error);
        await transport.WaitForDisposedAsync();
    }

    [Fact]
    public void An_area_that_is_not_allowed_is_not_an_authentication_failure()
    {
        Assert.False(OpenWatersSubscription.IsAuthenticationError("bbox not allowed for this key"));
        Assert.True(OpenWatersSubscription.IsAuthenticationError("Api Key Is Not Valid"));
        Assert.False(OpenWatersSubscription.IsAuthenticationError(null));
    }

    [Fact]
    public async Task A_reporting_station_own_vessel_is_not_this_one()
    {
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new OpenWatersMessageSource(Options(), factory.Create);
        await using var sub = source.Subscribe(new AisSubscriptionRequest { Areas = [new BoundingBox(58, 9, 60, 11)] });
        var positions = CapturePositions(sub);
        sub.Start();
        var transport = await factory.NextAsync();
        transport.EnqueueInbound(Welcome);
        await transport.WaitForOutboundFramesAsync(1);

        transport.EnqueueInbound(PositionEvent.Replace("!AIVDM", "!AIVDO", StringComparison.Ordinal).Replace("*21", "*23", StringComparison.Ordinal));
        var position = await NextAsync(positions);

        Assert.False(position.IsOwnVessel);
    }

    [Fact]
    public async Task Vessels_outside_the_mmsi_filter_are_dropped()
    {
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new OpenWatersMessageSource(
            Options() with { InitialReconnectBackoff = TimeSpan.FromMinutes(1), MaxReconnectBackoff = TimeSpan.FromMinutes(1) },
            factory.Create);
        await using var sub = source.Subscribe(new AisSubscriptionRequest { Areas = [new BoundingBox(58, 9, 60, 11)], Mmsis = [1u] });
        var positions = CapturePositions(sub);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sub.ConnectionStatusChanged += (_, _) =>
        {
            if (sub.ConnectionStatus.State == AisConnectionState.WaitingToRetry)
                ended.TrySetResult();
        };
        sub.Start();
        var transport = await factory.NextAsync();
        transport.EnqueueInbound(Welcome);
        await transport.WaitForOutboundFramesAsync(1);

        // Frames are handled in order, so once the error has ended the connection the event has been handled.
        transport.EnqueueInbound(PositionEvent);
        transport.EnqueueInbound("""{"error":"closing","type":"error"}""");
        await ended.Task.WaitAsync(FakeWebSocketTextTransport.WaitTimeout, TestContext.Current.CancellationToken);

        Assert.False(positions.TryRead(out _));
    }

    [Fact]
    public void Constructor_rejects_an_endpoint_that_is_not_a_websocket()
    {
        Assert.Throws<ArgumentException>(() => new OpenWatersMessageSource(
            new OpenWatersOptions { Endpoint = new Uri("https://ais.openwaters.io/v1/stream") },
            () => new ClientWebSocketTextTransport()));
    }

    [Fact]
    public async Task Live_stream_delivers_targets_without_a_token()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("ENCDOTNET_OPENWATERS_LIVE") == "1",
            "Set ENCDOTNET_OPENWATERS_LIVE=1 to test against wss://ais.openwaters.io.");

        var source = new OpenWatersMessageSource(new OpenWatersOptions(), () => new ClientWebSocketTextTransport());
        // The Oslofjord, which Norway's open AIS covers.
        await using var sub = source.Subscribe(new AisSubscriptionRequest { Areas = [new BoundingBox(58.5, 9.5, 60, 11)] });
        var positions = CapturePositions(sub);

        sub.Start();
        var position = await NextAsync(positions);

        Assert.InRange(position.Latitude, 58.5, 60);
        Assert.InRange(position.Longitude, 9.5, 11);
    }
}
