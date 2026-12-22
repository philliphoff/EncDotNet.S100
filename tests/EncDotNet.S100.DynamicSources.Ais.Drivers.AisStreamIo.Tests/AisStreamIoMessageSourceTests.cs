using System.Threading.Channels;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo.Tests;

// The subscription's receive loop runs on a thread-pool thread, so these
// tests never poll state it writes. They await signals from the fake
// transport/factory (or a channel fed by the subscription's events), each
// bounded by FakeWebSocketTextTransport.WaitTimeout.
public class AisStreamIoMessageSourceTests
{
    private const string Key = "TEST-KEY";

    private static AisStreamIoOptions Options() => new()
    {
        ApiKey = Key,
        Endpoint = new Uri("ws://test.invalid/v0/stream"),
        SubscribeDeadline = TimeSpan.FromSeconds(5),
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
    public async Task Subscribe_sends_subscribe_frame_and_dispatches_position()
    {
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new AisStreamIoMessageSource(Options(), factory.Create);

        await using var sub = source.Subscribe(new AisSubscriptionRequest
        {
            Areas = [new BoundingBox(30, -120, 40, -110)],
        });
        var positions = CapturePositions(sub);

        sub.Start();
        var transport = await factory.NextAsync();
        var frames = await transport.WaitForOutboundFramesAsync(1);
        Assert.Contains("\"APIKey\":\"TEST-KEY\"", frames[0]);

        transport.EnqueueInbound("""
        {"MessageType":"PositionReport","MetaData":{"MMSI":1,"time_utc":"2026-01-01 00:00:00 +0000 UTC"},
        "Message":{"PositionReport":{"Latitude":35,"Longitude":-115,"Cog":90,"TrueHeading":92,"Sog":10,"NavigationalStatus":0}}}
        """);

        var position = await NextAsync(positions);
        Assert.Equal(1u, position.Mmsi);
    }

    [Fact]
    public async Task A_refused_key_is_reported_without_the_key()
    {
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new AisStreamIoMessageSource(
            Options() with { InitialReconnectBackoff = TimeSpan.FromMinutes(1), MaxReconnectBackoff = TimeSpan.FromMinutes(1) },
            factory.Create);
        await using var sub = source.Subscribe(new AisSubscriptionRequest());
        var refused = new TaskCompletionSource<AisConnectionStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        sub.ConnectionStatusChanged += (_, _) =>
        {
            if (sub.ConnectionStatus is { State: AisConnectionState.WaitingToRetry } status)
                refused.TrySetResult(status);
        };

        sub.Start();
        var transport = await factory.NextAsync();
        await transport.WaitForOutboundFramesAsync(1);
        transport.EnqueueInbound("""{"error":"Api Key TEST-KEY Is Not Valid"}""");
        transport.ScriptClose();

        var status = await refused.Task.WaitAsync(FakeWebSocketTextTransport.WaitTimeout, TestContext.Current.CancellationToken);
        Assert.True(status.IsAuthenticationFailure);
        Assert.Equal("Api Key ***REDACTED*** Is Not Valid", status.Error);
        Assert.NotNull(status.RetryAt);
    }

    [Fact]
    public async Task TryUpdateAreas_resends_subscribe_at_once_while_the_old_areas_are_quiet()
    {
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new AisStreamIoMessageSource(Options(), factory.Create);

        await using var sub = source.Subscribe(new AisSubscriptionRequest
        {
            Areas = [new BoundingBox(0, 0, 1, 1)],
        });
        sub.Start();
        var transport = await factory.NextAsync();
        await transport.WaitForOutboundFramesAsync(1);

        Assert.True(sub.TryUpdateAreas([new BoundingBox(10, 20, 30, 40)]));

        var frames = await transport.WaitForOutboundFramesAsync(2);
        var second = frames[1];
        Assert.Contains("\"APIKey\":\"TEST-KEY\"", second);
        Assert.Contains("10", second);
        Assert.Contains("40", second);

        // The receive that was waiting still delivers.
        var positions = CapturePositions(sub);
        transport.EnqueueInbound("""
        {"MessageType":"PositionReport","MetaData":{"MMSI":1,"time_utc":"2026-01-01 00:00:00 +0000 UTC"},
        "Message":{"PositionReport":{"Latitude":15,"Longitude":25,"Cog":90,"TrueHeading":92,"Sog":10,"NavigationalStatus":0}}}
        """);
        Assert.Equal(1u, (await NextAsync(positions)).Mmsi);
    }

    [Fact]
    public async Task TryUpdateMmsis_resends_subscribe_frame_in_place_with_world_box_when_areas_null()
    {
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new AisStreamIoMessageSource(Options(), factory.Create);

        await using var sub = source.Subscribe(new AisSubscriptionRequest
        {
            Areas = null,
            Mmsis = [111u],
        });
        sub.Start();
        var transport = await factory.NextAsync();
        var initialFrames = await transport.WaitForOutboundFramesAsync(1);
        Assert.Contains("\"BoundingBoxes\":[[[-90,-180],[90,180]]]", initialFrames[0]);
        Assert.Contains("\"FiltersShipMMSI\":[\"111\"]", initialFrames[0]);

        Assert.True(sub.TryUpdateMmsis([222u, 333u]));

        var frames = await transport.WaitForOutboundFramesAsync(2);
        var second = frames[1];
        Assert.Contains("\"BoundingBoxes\":[[[-90,-180],[90,180]]]", second);
        Assert.Contains("\"FiltersShipMMSI\":[\"222\",\"333\"]", second);

        var positions = CapturePositions(sub);
        transport.EnqueueInbound("""
        {"MessageType":"PositionReport","MetaData":{"MMSI":111,"time_utc":"2026-01-01 00:00:00 +0000 UTC"},
        "Message":{"PositionReport":{"Latitude":15,"Longitude":25,"Cog":90,"TrueHeading":92,"Sog":10,"NavigationalStatus":0}}}
        """);
        transport.EnqueueInbound("""
        {"MessageType":"PositionReport","MetaData":{"MMSI":222,"time_utc":"2026-01-01 00:00:00 +0000 UTC"},
        "Message":{"PositionReport":{"Latitude":16,"Longitude":26,"Cog":90,"TrueHeading":92,"Sog":10,"NavigationalStatus":0}}}
        """);

        // MMSI 111 is filtered out after the live update; MMSI 222 arrives first.
        Assert.Equal(222u, (await NextAsync(positions)).Mmsi);
    }

    [Fact]
    public async Task Driver_reconnects_after_peer_close()
    {
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new AisStreamIoMessageSource(Options(), factory.Create);

        await using var sub = source.Subscribe(new AisSubscriptionRequest());
        sub.Start();
        var first = await factory.NextAsync();
        await first.WaitForOutboundFramesAsync(1);

        // First transport closes; loop should dispose it and reconnect via
        // the factory, re-sending the subscribe frame on the new transport.
        first.ScriptClose();
        await first.WaitForDisposedAsync();

        var second = await factory.NextAsync();
        var frames = await second.WaitForOutboundFramesAsync(1);
        Assert.Contains("\"APIKey\":\"TEST-KEY\"", frames[0]);
        Assert.False(second.Disposed);
    }

    [Fact]
    public async Task Subscribe_filters_messages_by_mmsi_allowlist()
    {
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new AisStreamIoMessageSource(Options(), factory.Create);
        await using var sub = source.Subscribe(new AisSubscriptionRequest
        {
            Mmsis = new uint[] { 7 },
        });
        var positions = CapturePositions(sub);

        sub.Start();
        var transport = await factory.NextAsync();
        await transport.WaitForOutboundFramesAsync(1);

        transport.EnqueueInbound("""
        {"MessageType":"PositionReport","MetaData":{"MMSI":1,"time_utc":"2026-01-01 00:00:00 +0000 UTC"},
        "Message":{"PositionReport":{"Latitude":1,"Longitude":1,"Cog":0,"TrueHeading":0,"Sog":0,"NavigationalStatus":0}}}
        """);
        transport.EnqueueInbound("""
        {"MessageType":"PositionReport","MetaData":{"MMSI":7,"time_utc":"2026-01-01 00:00:00 +0000 UTC"},
        "Message":{"PositionReport":{"Latitude":2,"Longitude":2,"Cog":0,"TrueHeading":0,"Sog":0,"NavigationalStatus":0}}}
        """);

        // Frames dispatch in order, so the first report through the filter
        // must be MMSI 7 — MMSI 1 would have arrived before it otherwise.
        var position = await NextAsync(positions);
        Assert.Equal(7u, position.Mmsi);
    }

    [Fact]
    public async Task DisposeAsync_stops_loop_and_cleans_up_transport()
    {
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new AisStreamIoMessageSource(Options(), factory.Create);
        var sub = source.Subscribe(new AisSubscriptionRequest());
        sub.Start();
        var transport = await factory.NextAsync();
        await transport.WaitForOutboundFramesAsync(1);

        await sub.DisposeAsync();

        Assert.True(transport.Disposed);
    }

    [Fact]
    public void Constructor_rejects_an_endpoint_that_is_not_a_websocket()
    {
        Assert.Throws<ArgumentException>(() => new AisStreamIoMessageSource(new AisStreamIoOptions
        {
            Endpoint = new Uri("https://ais.example/v0/stream"),
        }, transportFactory: () => new ClientWebSocketTextTransport()));
    }

    [Fact]
    public async Task Without_a_key_it_subscribes_to_another_endpoint_without_one()
    {
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new AisStreamIoMessageSource(
            Options() with { ApiKey = null, Endpoint = new Uri("wss://ais.example/v0/stream") },
            factory.Create);
        await using var sub = source.Subscribe(new AisSubscriptionRequest
        {
            Areas = [new BoundingBox(30, -120, 40, -110)],
        });

        sub.Start();
        var transport = await factory.NextAsync();
        var frames = await transport.WaitForOutboundFramesAsync(1);

        Assert.Equal(new Uri("wss://ais.example/v0/stream"), transport.Endpoint);
        Assert.DoesNotContain("APIKey", frames[0], StringComparison.Ordinal);
        Assert.Equal("ais.example", source.Metadata.DisplayName);
    }

    [Fact]
    public void Its_name_is_aisstream_io_at_the_default_endpoint()
    {
        var source = new AisStreamIoMessageSource(new AisStreamIoOptions(), () => new ClientWebSocketTextTransport());

        Assert.Equal("aisstream.io", source.Metadata.DisplayName);
    }

    [Fact]
    public async Task Outgoing_frames_never_log_api_key_in_redacted_form()
    {
        // Sanity test paralleling docs/design/ais-source.md §15: the redactor must hide the key.
        var factory = new FakeWebSocketTextTransportFactory();
        var options = Options();
        var source = new AisStreamIoMessageSource(options, factory.Create);
        await using var sub = source.Subscribe(new AisSubscriptionRequest());
        sub.Start();
        var transport = await factory.NextAsync();
        var frames = await transport.WaitForOutboundFramesAsync(1);

        var raw = frames[0];
        Assert.Contains(Key, raw, StringComparison.Ordinal);

        var redacted = AisStreamIoJson.RedactApiKey(raw, Key);
        Assert.DoesNotContain(Key, redacted, StringComparison.Ordinal);
    }
}
