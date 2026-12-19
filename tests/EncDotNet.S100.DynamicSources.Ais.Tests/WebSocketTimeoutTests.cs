using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.DynamicSources.Ais.Tests;

public class WebSocketTimeoutTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static readonly Uri Endpoint = new("ws://test.invalid/stream");
    private static readonly IReadOnlyDictionary<string, string> NoHeaders = new Dictionary<string, string>();

    [Fact]
    public void The_watchdog_expires_after_a_quiet_timeout()
    {
        var time = new FakeTimeProvider();
        using var watchdog = new ReceiveIdleWatchdog(Timeout, time);

        time.Advance(Timeout - TimeSpan.FromTicks(1));
        Assert.False(watchdog.Expired.IsCompleted);
        time.Advance(TimeSpan.FromTicks(1));
        Assert.True(watchdog.Expired.IsCompleted);
    }

    [Fact]
    public void A_frame_puts_off_expiry_by_a_full_timeout()
    {
        var time = new FakeTimeProvider();
        using var watchdog = new ReceiveIdleWatchdog(Timeout, time);

        time.Advance(TimeSpan.FromSeconds(50));
        watchdog.FrameReceived();
        time.Advance(TimeSpan.FromSeconds(50));
        Assert.False(watchdog.Expired.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(10));
        Assert.True(watchdog.Expired.IsCompleted);
    }

    [Fact]
    public void Restart_counts_again_with_a_new_task()
    {
        var time = new FakeTimeProvider();
        using var watchdog = new ReceiveIdleWatchdog(Timeout, time);
        time.Advance(Timeout);
        var first = watchdog.Expired;
        Assert.True(first.IsCompleted);

        watchdog.Restart();

        Assert.NotSame(first, watchdog.Expired);
        Assert.False(watchdog.Expired.IsCompleted);
        time.Advance(Timeout);
        Assert.True(watchdog.Expired.IsCompleted);
    }

    [Fact]
    public void A_disposed_watchdog_never_expires()
    {
        var time = new FakeTimeProvider();
        var watchdog = new ReceiveIdleWatchdog(Timeout, time);

        watchdog.Dispose();
        time.Advance(Timeout * 2);

        Assert.False(watchdog.Expired.IsCompleted);
    }

    [Fact]
    public void A_timeout_that_is_not_positive_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReceiveIdleWatchdog(TimeSpan.Zero));
    }

    [Fact]
    public async Task A_connect_that_ignores_cancellation_still_times_out()
    {
        var time = new FakeTimeProvider();
        var transport = new HangingTransport();

        var connect = transport.ConnectWithTimeoutAsync(Endpoint, NoHeaders, TimeSpan.FromSeconds(15), time, TestContext.Current.CancellationToken);
        Assert.False(connect.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(15));

        await Assert.ThrowsAsync<TimeoutException>(() => connect);
    }

    [Fact]
    public async Task Cancelling_a_connect_is_not_a_timeout()
    {
        var time = new FakeTimeProvider();
        var transport = new HangingTransport();
        using var cts = new CancellationTokenSource();

        var connect = transport.ConnectWithTimeoutAsync(Endpoint, NoHeaders, TimeSpan.FromSeconds(15), time, cts.Token);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect);
    }

    [Fact]
    public async Task Without_a_timeout_a_connect_waits()
    {
        var time = new FakeTimeProvider();
        var transport = new HangingTransport();

        var connect = transport.ConnectWithTimeoutAsync(Endpoint, NoHeaders, timeout: null, time, TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromHours(1));

        Assert.False(connect.IsCompleted);
        transport.Complete();
        await connect;
    }

    [Fact]
    public void The_default_socket_fails_a_connection_whose_peer_stops_answering_pings()
    {
        using var socket = ClientWebSocketTextTransport.CreateDefaultSocket();

        Assert.Equal(ClientWebSocketTextTransport.DefaultKeepAliveTimeout, socket.Options.KeepAliveTimeout);
        Assert.True(socket.Options.KeepAliveInterval > TimeSpan.Zero);
    }

    /// <summary>A transport whose connect ignores its cancellation token until <see cref="Complete"/>.</summary>
    private sealed class HangingTransport : IWebSocketTextTransport
    {
        private readonly TaskCompletionSource _connect = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Complete() => _connect.TrySetResult();

        public Task ConnectAsync(Uri endpoint, IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken) => _connect.Task;

        public Task SendTextAsync(string payload, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<string?> ReceiveTextAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
