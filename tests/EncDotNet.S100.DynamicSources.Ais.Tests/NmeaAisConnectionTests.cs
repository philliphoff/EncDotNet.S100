using System.Net;
using System.Net.Sockets;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Timing;

namespace EncDotNet.S100.DynamicSources.Ais.Tests;

public sealed class NmeaAisConnectionTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task A_quiet_server_is_connected_and_a_closed_one_is_retried()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var source = new NmeaAisMessageSource(new NmeaTcpLineSource("127.0.0.1", TimeProvider.System, port, TimeSpan.FromMinutes(1)));
        await using var subscription = source.Subscribe(new AisSubscriptionRequest());
        subscription.Start();

        using (await listener.AcceptTcpClientAsync(TestContext.Current.CancellationToken))
        {
            // It sends nothing.
            await WaitForAsync(subscription, AisConnectionState.Connected);
        }

        var status = await WaitForAsync(subscription, AisConnectionState.WaitingToRetry);
        Assert.NotNull(status.RetryAt);
    }

    [Fact]
    public async Task A_refused_connection_reports_why()
    {
        int port;
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        var source = new NmeaAisMessageSource(new NmeaTcpLineSource("127.0.0.1", TimeProvider.System, port, TimeSpan.FromMinutes(1)));
        await using var subscription = source.Subscribe(new AisSubscriptionRequest());
        subscription.Start();

        Assert.NotNull((await WaitForAsync(subscription, AisConnectionState.WaitingToRetry)).Error);
    }

    [Fact]
    public async Task A_paused_clock_does_not_hold_up_reconnecting()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var clock = new AdjustableTimeProvider(TimeProvider.System);
        clock.Pause();
        var source = new NmeaAisMessageSource(
            new NmeaTcpLineSource("127.0.0.1", clock, port, TimeSpan.FromMilliseconds(20)), timeProvider: clock);
        await using var subscription = source.Subscribe(new AisSubscriptionRequest());
        subscription.Start();

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        stop.CancelAfter(Timeout);
        (await listener.AcceptTcpClientAsync(stop.Token)).Dispose();
        (await listener.AcceptTcpClientAsync(stop.Token)).Dispose();
    }

    [Theory]
    [InlineData("!AIVDM", false)]
    [InlineData("!AIVDO", true)]
    public void Only_VDO_reports_the_own_vessel(string talker, bool expected)
    {
        var body = talker[1..] + ",1,1,,A,15M67FC000G?ufbE`FepT@3n00Sa,0";
        var checksum = body.Aggregate(0, (sum, c) => sum ^ c);

        Assert.True(new NmeaAisDecoder().TryFeedLine($"!{body}*{checksum:X2}", DateTimeOffset.UnixEpoch, out var message));

        Assert.Equal(expected, message?.IsOwnVessel);
    }

    private static async Task<AisConnectionStatus> WaitForAsync(IAisSubscription subscription, AisConnectionState state)
    {
        var reached = new TaskCompletionSource<AisConnectionStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check(object? sender, EventArgs e)
        {
            if (subscription.ConnectionStatus is { } status && status.State == state)
                reached.TrySetResult(status);
        }

        subscription.ConnectionStatusChanged += Check;
        try
        {
            Check(null, EventArgs.Empty);
            return await reached.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        }
        finally
        {
            subscription.ConnectionStatusChanged -= Check;
        }
    }
}
