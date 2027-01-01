using EncDotNet.S100.Core;
using EncDotNet.S100.Pipelines;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters.Tests;

// The connect timeout and idle watchdog run on a FakeTimeProvider; each test
// moves the clock only once the loop is known to be waiting. Reconnect
// backoff is zero, so nothing waits on real time.
public class OpenWatersTimeoutTests
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(2);

    private const string Welcome = """
        {"type":"welcome","sub":"anon:192.0.2.1","role":"anonymous","limits":{"conns":2,"rate":20,"area":100,"mmsis":10,"publish":false}}
        """;

    private static OpenWatersOptions Options() => new()
    {
        Endpoint = new Uri("ws://test.invalid/v1/stream"),
        WelcomeTimeout = TimeSpan.FromSeconds(5),
        ConnectTimeout = ConnectTimeout,
        IdleTimeout = IdleTimeout,
        InitialReconnectBackoff = TimeSpan.Zero,
        MaxReconnectBackoff = TimeSpan.Zero,
    };

    [Fact]
    public async Task A_connect_that_never_completes_times_out_and_reconnects()
    {
        var time = new FakeTimeProvider();
        var factory = new FakeWebSocketTextTransportFactory { HangingConnects = 1 };
        var source = new OpenWatersMessageSource(Options(), factory.Create, timeProvider: time);
        await using var sub = source.Subscribe(new AisSubscriptionRequest { Areas = [new BoundingBox(55, 5, 60, 10)] });

        sub.Start();
        var hung = await factory.NextAsync();
        await hung.WaitForConnectStartedAsync();

        time.Advance(ConnectTimeout);

        await hung.WaitForDisposedAsync();
        var next = await factory.NextAsync();
        next.EnqueueInbound(Welcome);
        var frames = await next.WaitForOutboundFramesAsync(1);
        Assert.Contains("\"bbox\"", frames[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_quiet_connection_is_dropped_and_resubscribed()
    {
        var time = new FakeTimeProvider();
        var factory = new FakeWebSocketTextTransportFactory();
        var source = new OpenWatersMessageSource(Options(), factory.Create, timeProvider: time);
        await using var sub = source.Subscribe(new AisSubscriptionRequest { Areas = [new BoundingBox(55, 5, 60, 10)] });
        var retry = new TaskCompletionSource<AisConnectionStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        sub.ConnectionStatusChanged += (_, _) =>
        {
            if (sub.ConnectionStatus is { State: AisConnectionState.WaitingToRetry } status)
                retry.TrySetResult(status);
        };

        sub.Start();
        var first = await factory.NextAsync();
        first.EnqueueInbound(Welcome);
        await first.WaitForOutboundFramesAsync(1);
        await first.WaitForReceiveCallsAsync(2);

        time.Advance(IdleTimeout);

        var status = await retry.Task.WaitAsync(FakeWebSocketTextTransport.WaitTimeout, TestContext.Current.CancellationToken);
        Assert.Equal(ConnectionErrors.TimedOut, status.Failure?.Code);
        await first.WaitForDisposedAsync();
        var second = await factory.NextAsync();
        second.EnqueueInbound(Welcome);
        var frames = await second.WaitForOutboundFramesAsync(1);
        Assert.Contains("\"bbox\"", frames[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Disposing_during_a_hung_connect_shuts_down_without_reconnecting()
    {
        var time = new FakeTimeProvider();
        var factory = new FakeWebSocketTextTransportFactory { HangingConnects = 1 };
        var source = new OpenWatersMessageSource(Options(), factory.Create, timeProvider: time);
        var sub = source.Subscribe(new AisSubscriptionRequest());

        sub.Start();
        var hung = await factory.NextAsync();
        await hung.WaitForConnectStartedAsync();

        await sub.DisposeAsync().AsTask().WaitAsync(FakeWebSocketTextTransport.WaitTimeout, TestContext.Current.CancellationToken);

        Assert.True(hung.Disposed);
        Assert.False(factory.TryNext(out _));
    }

    [Fact]
    public void A_timeout_that_is_not_positive_is_refused()
    {
        var factory = new FakeWebSocketTextTransportFactory();

        Assert.Throws<ArgumentException>(() => new OpenWatersMessageSource(Options() with { ConnectTimeout = TimeSpan.Zero }, factory.Create));
        Assert.Throws<ArgumentException>(() => new OpenWatersMessageSource(Options() with { IdleTimeout = TimeSpan.FromSeconds(-1) }, factory.Create));
    }
}
