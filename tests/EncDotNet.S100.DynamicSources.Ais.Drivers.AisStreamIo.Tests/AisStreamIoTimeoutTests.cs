using System.Threading.Channels;
using EncDotNet.S100.Core;
using EncDotNet.S100.Pipelines;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo.Tests;

// The connect timeout and idle watchdog run on a FakeTimeProvider, so each
// test moves the clock only once the loop is known to be waiting (connect
// called, or receive called). Reconnect backoff is zero, so no test waits
// on real time beyond the fakes' WaitTimeout bounds.
public class AisStreamIoTimeoutTests
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(60);

    private static AisStreamIoOptions Options() => new()
    {
        ApiKey = "TEST-KEY",
        Endpoint = new Uri("ws://test.invalid/v0/stream"),
        ConnectTimeout = ConnectTimeout,
        IdleTimeout = IdleTimeout,
        InitialReconnectBackoff = TimeSpan.Zero,
        MaxReconnectBackoff = TimeSpan.Zero,
    };

    private const string Position = """
        {"MessageType":"PositionReport","MetaData":{"MMSI":111,"time_utc":"2026-01-01 00:00:00 +0000 UTC"},
        "Message":{"PositionReport":{"Latitude":35,"Longitude":-115,"Cog":90,"TrueHeading":92,"Sog":10,"NavigationalStatus":0}}}
        """;

    [Fact]
    public async Task A_connect_that_never_completes_times_out_and_reconnects()
    {
        var time = new FakeTimeProvider();
        var factory = new FakeWebSocketTextTransportFactory { HangingConnects = 1 };
        var source = new AisStreamIoMessageSource(Options(), factory.Create, timeProvider: time);
        await using var sub = source.Subscribe(new AisSubscriptionRequest { Areas = [new BoundingBox(30, -120, 40, -110)] });
        var timedOut = WaitForRetry(sub);

        sub.Start();
        var hung = await factory.NextAsync();
        await hung.WaitForConnectStartedAsync();
        Assert.Empty(hung.OutboundFrames);

        time.Advance(ConnectTimeout);

        var status = await timedOut;
        Assert.Equal(ConnectionErrors.TimedOut, status.Failure?.Code);
        await hung.WaitForDisposedAsync();
        var next = await factory.NextAsync();
        var frames = await next.WaitForOutboundFramesAsync(1);
        Assert.Contains("\"BoundingBoxes\":[[[30,-120],[40,-110]]]", frames[0]);
        Assert.Empty(hung.OutboundFrames);
    }

    [Fact]
    public async Task A_quiet_connection_is_dropped_and_the_current_areas_are_resubscribed()
    {
        var time = new FakeTimeProvider();
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new AisStreamIoMessageSource(Options(), factory.Create, timeProvider: time);
        await using var sub = source.Subscribe(new AisSubscriptionRequest { Areas = [new BoundingBox(0, 0, 1, 1)] });
        var timedOut = WaitForRetry(sub);

        sub.Start();
        var first = await factory.NextAsync();
        await first.WaitForOutboundFramesAsync(1);
        Assert.True(sub.TryUpdateAreas([new BoundingBox(10, 20, 30, 40)]));
        await first.WaitForOutboundFramesAsync(2);
        await first.WaitForReceiveCallsAsync(1);

        time.Advance(IdleTimeout);

        var status = await timedOut;
        Assert.Equal(ConnectionErrors.TimedOut, status.Failure?.Code);
        Assert.Contains("60 s", status.Error, StringComparison.Ordinal);
        await first.WaitForDisposedAsync();
        var second = await factory.NextAsync();
        var frames = await second.WaitForOutboundFramesAsync(1);
        Assert.Contains("\"BoundingBoxes\":[[[10,20],[30,40]]]", frames[0]);
        Assert.Contains("\"APIKey\":\"TEST-KEY\"", frames[0]);
    }

    [Fact]
    public async Task Each_frame_puts_off_the_idle_timeout()
    {
        var time = new FakeTimeProvider();
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new AisStreamIoMessageSource(Options(), factory.Create, timeProvider: time);
        await using var sub = source.Subscribe(new AisSubscriptionRequest());
        var positions = CapturePositions(sub);

        sub.Start();
        var first = await factory.NextAsync();
        await first.WaitForReceiveCallsAsync(1);

        time.Advance(IdleTimeout - TimeSpan.FromSeconds(1));
        first.EnqueueInbound(Position);
        await NextAsync(positions);
        await first.WaitForReceiveCallsAsync(2);
        time.Advance(IdleTimeout - TimeSpan.FromSeconds(1));
        first.EnqueueInbound(Position);
        await NextAsync(positions);

        Assert.False(first.Disposed);
        Assert.False(factory.TryNext(out _));

        // A full quiet period after the last frame trips it.
        await first.WaitForReceiveCallsAsync(3);
        time.Advance(IdleTimeout);
        await first.WaitForDisposedAsync();
        await factory.NextAsync();
    }

    [Fact]
    public async Task A_pinned_vessel_subscription_may_stay_quiet_and_reconnects_with_its_mmsis()
    {
        var time = new FakeTimeProvider();
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new AisStreamIoMessageSource(Options(), factory.Create, timeProvider: time);
        await using var sub = source.Subscribe(new AisSubscriptionRequest { Areas = null, Mmsis = [111u] });
        var positions = CapturePositions(sub);

        sub.Start();
        var first = await factory.NextAsync();
        await first.WaitForReceiveCallsAsync(1);

        time.Advance(IdleTimeout * 3);
        first.EnqueueInbound(Position);
        Assert.Equal(111u, (await NextAsync(positions)).Mmsi);
        Assert.False(first.Disposed);
        Assert.False(factory.TryNext(out _));

        // When the connection does drop, the reconnect carries the pinned MMSIs.
        Assert.True(sub.TryUpdateMmsis([222u, 333u]));
        await first.WaitForOutboundFramesAsync(2);
        first.ScriptClose();
        var second = await factory.NextAsync();
        var frames = await second.WaitForOutboundFramesAsync(1);
        Assert.Contains("\"FiltersShipMMSI\":[\"222\",\"333\"]", frames[0]);
    }

    [Fact]
    public async Task Without_an_idle_timeout_a_quiet_connection_stays_open()
    {
        var time = new FakeTimeProvider();
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new AisStreamIoMessageSource(Options() with { IdleTimeout = null }, factory.Create, timeProvider: time);
        await using var sub = source.Subscribe(new AisSubscriptionRequest());
        var positions = CapturePositions(sub);

        sub.Start();
        var first = await factory.NextAsync();
        await first.WaitForReceiveCallsAsync(1);
        time.Advance(TimeSpan.FromHours(1));
        first.EnqueueInbound(Position);
        await NextAsync(positions);

        Assert.False(first.Disposed);
        Assert.False(factory.TryNext(out _));
    }

    [Fact]
    public async Task Disposing_during_a_hung_connect_shuts_down_without_reconnecting()
    {
        var time = new FakeTimeProvider();
        var factory = new FakeWebSocketTextTransportFactory { HangingConnects = 1 };
        var source = new AisStreamIoMessageSource(Options(), factory.Create, timeProvider: time);
        var sub = source.Subscribe(new AisSubscriptionRequest());

        sub.Start();
        var hung = await factory.NextAsync();
        await hung.WaitForConnectStartedAsync();

        await sub.DisposeAsync().AsTask().WaitAsync(FakeWebSocketTextTransport.WaitTimeout, TestContext.Current.CancellationToken);

        Assert.True(hung.Disposed);
        Assert.False(factory.TryNext(out _));
    }

    [Fact]
    public async Task Disposing_during_a_quiet_receive_shuts_down_without_reconnecting()
    {
        var time = new FakeTimeProvider();
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new AisStreamIoMessageSource(Options(), factory.Create, timeProvider: time);
        var sub = source.Subscribe(new AisSubscriptionRequest());

        sub.Start();
        var first = await factory.NextAsync();
        await first.WaitForReceiveCallsAsync(1);

        await sub.DisposeAsync().AsTask().WaitAsync(FakeWebSocketTextTransport.WaitTimeout, TestContext.Current.CancellationToken);
        time.Advance(IdleTimeout);

        Assert.True(first.Disposed);
        Assert.False(factory.TryNext(out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_timeout_that_is_not_positive_is_refused(int seconds)
    {
        var timeout = TimeSpan.FromSeconds(seconds);
        var factory = new FakeWebSocketTextTransportFactory();

        Assert.Throws<ArgumentException>(() => new AisStreamIoMessageSource(Options() with { ConnectTimeout = timeout }, factory.Create));
        Assert.Throws<ArgumentException>(() => new AisStreamIoMessageSource(Options() with { IdleTimeout = timeout }, factory.Create));
    }

    private static Task<AisConnectionStatus> WaitForRetry(IAisSubscription sub)
    {
        var retry = new TaskCompletionSource<AisConnectionStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        sub.ConnectionStatusChanged += (_, _) =>
        {
            if (sub.ConnectionStatus is { State: AisConnectionState.WaitingToRetry } status)
                retry.TrySetResult(status);
        };
        return retry.Task.WaitAsync(FakeWebSocketTextTransport.WaitTimeout);
    }

    private static ChannelReader<AisPositionReport> CapturePositions(IAisSubscription sub)
    {
        var positions = Channel.CreateUnbounded<AisPositionReport>();
        sub.PositionReportReceived += (_, p) => positions.Writer.TryWrite(p);
        return positions.Reader;
    }

    private static Task<AisPositionReport> NextAsync(ChannelReader<AisPositionReport> reader) =>
        reader.ReadAsync().AsTask().WaitAsync(FakeWebSocketTextTransport.WaitTimeout);
}
