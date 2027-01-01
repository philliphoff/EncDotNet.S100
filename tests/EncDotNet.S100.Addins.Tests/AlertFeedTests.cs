using System.Threading.Channels;
using EncDotNet.S100.Addins.Alerts;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol.Alerts.V1;
using EncDotNet.S100.Core;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Addins.Tests;

/// <summary>
/// <see cref="AddinAlertFeed"/> against an in-test <c>alerts.provider.v1</c>
/// service that sends what each test scripts.
/// </summary>
public sealed class AlertFeedTests : IAsyncLifetime
{
    private static readonly AddinAlertFeedOptions FastRetry = new()
    {
        FirstRetryDelay = TimeSpan.FromMilliseconds(50),
        MaxRetryDelay = TimeSpan.FromMilliseconds(100),
    };

    private readonly ScriptedAlerts _provider = new();
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "s100-alerts-" + Guid.NewGuid().ToString("N")[..8]);
    private WebApplication? _app;

    private string SocketPath => Path.Combine(_directory, "a.sock");

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(kestrel =>
            kestrel.ListenUnixSocket(SocketPath, listen => listen.Protocols = HttpProtocols.Http2));
        builder.Services.AddRoutingCore();
        builder.Services.AddGrpc();
        builder.Services.AddSingleton(_provider);
        _app = builder.Build();
        _app.UseRouting();
        _app.MapGrpcService<ScriptedAlerts>();
        await _app.StartAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task Raised_alerts_are_held_until_cleared_and_the_options_are_sent()
    {
        await using var feed = NewFeed(new Dictionary<string, string> { ["depth"] = "5" });
        feed.Start();

        var subscribe = await _provider.NextCommandAsync();
        Assert.Equal("5", subscribe.Subscribe.Config["depth"]);

        _provider.Send(new AlertsServerEvent { Status = new AlertsStreamStatus { State = AlertsStreamState.Watching } });
        _provider.Send(new AlertsServerEvent
        {
            Raised =
            {
                NewAlert("a", AlertSeverity.Warning, latitude: 50.1, longitude: -1.2, timeUnixMs: 1_700_000_000_000),
                NewAlert("b", AlertSeverity.Caution),
            },
        });
        await WaitForAsync(feed, () => feed.Alerts.Count == 2);

        Assert.Equal(AddinAlertFeedState.Watching, feed.State);
        var a = feed.Alerts[0];
        Assert.Equal(("a", AddinAlertSeverity.Warning, "Title a"), (a.Id, a.Severity, a.Title));
        Assert.Equal(50.1, a.Position?.Latitude);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000), a.Time);
        Assert.Null(feed.Alerts[1].Position);

        _provider.Send(new AlertsServerEvent { Cleared = { "a" } });
        await WaitForAsync(feed, () => feed.Alerts.Count == 1);
        Assert.Equal("b", feed.Alerts[0].Id);
    }

    [Fact]
    public async Task Acknowledging_tells_the_addin_and_a_higher_severity_needs_it_again()
    {
        await using var feed = NewFeed();
        feed.Start();
        await _provider.NextCommandAsync();
        _provider.Send(new AlertsServerEvent { Raised = { NewAlert("a", AlertSeverity.Caution) } });
        await WaitForAsync(feed, () => feed.Alerts.Count == 1);

        feed.Acknowledge("a");
        feed.Acknowledge("missing");
        Assert.True(feed.Alerts[0].IsAcknowledged);
        var ack = await _provider.NextCommandAsync();
        Assert.Equal("a", ack.Acknowledged.AlertId);

        // The same severity again keeps the acknowledgement.
        _provider.Send(new AlertsServerEvent { Raised = { NewAlert("a", AlertSeverity.Caution, title: "Changed") } });
        await WaitForAsync(feed, () => feed.Alerts[0].Title == "Changed");
        Assert.True(feed.Alerts[0].IsAcknowledged);

        // An alarm needs acknowledging again.
        _provider.Send(new AlertsServerEvent { Raised = { NewAlert("a", AlertSeverity.Alarm) } });
        await WaitForAsync(feed, () => feed.Alerts[0].Severity == AddinAlertSeverity.Alarm);
        Assert.False(feed.Alerts[0].IsAcknowledged);
    }

    [Fact]
    public async Task When_the_call_ends_the_alerts_are_cleared_and_the_feed_subscribes_again()
    {
        await using var feed = NewFeed();
        feed.Start();
        await _provider.NextCommandAsync();
        _provider.Send(new AlertsServerEvent { Raised = { NewAlert("a", AlertSeverity.Alarm) } });
        await WaitForAsync(feed, () => feed.Alerts.Count == 1);

        var waited = false;
        feed.Changed += (_, _) => waited |= feed.State == AddinAlertFeedState.Waiting && feed.Alerts.Count == 0;
        _provider.EndCall();

        var again = await _provider.NextCommandAsync();
        Assert.NotNull(again.Subscribe);
        Assert.True(waited);
        Assert.Empty(feed.Alerts);
        Assert.Equal(2, _provider.Calls);
    }

    [Fact]
    public async Task An_error_status_is_reported()
    {
        await using var feed = NewFeed();
        feed.Start();
        await _provider.NextCommandAsync();

        _provider.Send(new AlertsServerEvent { Status = new AlertsStreamStatus { State = AlertsStreamState.Error, Message = "No depth" } });
        await WaitForAsync(feed, () => feed.State == AddinAlertFeedState.Waiting);
        Assert.Equal(ConnectionErrors.ReportedBySource, feed.Error?.Code);
        Assert.Equal("No depth", feed.Error?.Detail);

        _provider.Send(new AlertsServerEvent { Status = new AlertsStreamStatus { State = AlertsStreamState.Watching } });
        await WaitForAsync(feed, () => feed.State == AddinAlertFeedState.Watching);
        Assert.Null(feed.Error);
    }

    [Fact]
    public async Task Bad_alerts_and_alerts_past_the_limit_are_refused()
    {
        await using var feed = NewFeed(options: FastRetry with { MaxAlerts = 2 });
        feed.Start();
        await _provider.NextCommandAsync();
        _provider.Send(new AlertsServerEvent
        {
            Raised =
            {
                NewAlert("bad", AlertSeverity.Unspecified),
                NewAlert("a", AlertSeverity.Caution),
                NewAlert("b", AlertSeverity.Caution),
                NewAlert("c", AlertSeverity.Caution),
            },
        });
        await WaitForAsync(feed, () => feed.Alerts.Count == 2);

        // An alert already held can still be updated at the limit.
        _provider.Send(new AlertsServerEvent { Raised = { NewAlert("b", AlertSeverity.Warning) } });
        await WaitForAsync(feed, () => feed.Alerts[1].Severity == AddinAlertSeverity.Warning);
        Assert.Equal(["a", "b"], feed.Alerts.Select(x => x.Id));
    }

    [Fact]
    public async Task Stopping_clears_the_alerts()
    {
        var feed = NewFeed();
        feed.Start();
        await _provider.NextCommandAsync();
        _provider.Send(new AlertsServerEvent { Raised = { NewAlert("a", AlertSeverity.Caution) } });
        await WaitForAsync(feed, () => feed.Alerts.Count == 1);

        await feed.StopAsync();

        Assert.Equal(AddinAlertFeedState.Stopped, feed.State);
        Assert.Empty(feed.Alerts);
        await feed.DisposeAsync();
    }

    [Theory]
    [InlineData("", "T", 0, null, null, "id")]
    [InlineData("a", "", 0, null, null, "title")]
    [InlineData("a", "T", 1001, null, null, "text")]
    [InlineData("a", "T", 0, 91.0, 0.0, "position")]
    [InlineData("a", "T", 0, 10.0, null, "position")]
    public void Decode_refuses_an_alert_that_is_not_one(string id, string title, int textLength, double? latitude, double? longitude, string problem)
    {
        var alert = NewAlert(id, AlertSeverity.Warning, title: title, latitude: latitude, longitude: longitude);
        alert.Text = new string('x', textLength);

        var (decoded, reason) = AddinAlertFeed.Decode(alert, DateTimeOffset.UnixEpoch);

        Assert.Null(decoded);
        Assert.Contains(problem, reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Decode_uses_the_time_it_was_received_when_the_alert_has_none()
    {
        var now = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        var (decoded, _) = AddinAlertFeed.Decode(NewAlert("a", AlertSeverity.Alarm, title: "  Shallow  "), now);

        Assert.NotNull(decoded);
        Assert.Equal(now, decoded.Time);
        Assert.Equal("Shallow", decoded.Title);
    }

    [Fact]
    public void An_endpoint_must_use_https_unless_it_is_on_this_computer()
    {
        Assert.Throws<ArgumentException>(() => AddinAlertFeed.ForEndpoint(new Uri("http://example.com:5000"), new Dictionary<string, string>(), TimeProvider.System));
        AddinAlertFeed.ForEndpoint(new Uri("http://localhost:5000"), new Dictionary<string, string>(), TimeProvider.System);
    }

    private static Alert NewAlert(string id, AlertSeverity severity, string? title = null, double? latitude = null, double? longitude = null, long timeUnixMs = 0)
    {
        var alert = new Alert { Id = id, Severity = severity, Title = title ?? "Title " + id, Text = "Text", TimeUnixMs = timeUnixMs };
        if (latitude is { } lat)
        {
            alert.Latitude = lat;
        }

        if (longitude is { } lon)
        {
            alert.Longitude = lon;
        }

        return alert;
    }

    private static async Task WaitForAsync(AddinAlertFeed feed, Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + SampleAddinCollection.WaitTimeout;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, $"Timed out; the feed is {feed.State} ({feed.Error}).");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    private AddinAlertFeed NewFeed(IReadOnlyDictionary<string, string>? config = null, AddinAlertFeedOptions? options = null) =>
        AddinAlertFeed.ForChannel(
            () => AddinChannelFactory.CreateUnixSocketChannel(SocketPath),
            config ?? new Dictionary<string, string>(),
            TimeProvider.System,
            options ?? FastRetry);

    /// <summary>Sends what the test queues; <see langword="null"/> ends the call.</summary>
    private sealed class ScriptedAlerts : AlertsProvider.AlertsProviderBase
    {
        private readonly Channel<AlertsClientCommand> _received = Channel.CreateUnbounded<AlertsClientCommand>();
        private Channel<AlertsServerEvent?> _outgoing = Channel.CreateUnbounded<AlertsServerEvent?>();
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public void Send(AlertsServerEvent message) => Volatile.Read(ref _outgoing).Writer.TryWrite(message);

        public void EndCall() => Volatile.Read(ref _outgoing).Writer.TryWrite(null);

        public async Task<AlertsClientCommand> NextCommandAsync()
        {
            using var timeout = new CancellationTokenSource(SampleAddinCollection.WaitTimeout);
            return await _received.Reader.ReadAsync(timeout.Token);
        }

        public override async Task Stream(IAsyncStreamReader<AlertsClientCommand> requestStream, IServerStreamWriter<AlertsServerEvent> responseStream, ServerCallContext context)
        {
            Interlocked.Increment(ref _calls);
            var outgoing = Volatile.Read(ref _outgoing);

            // The reader must end with the call: Kestrel reuses a finished call's
            // request stream, and a reader left over would take the next call's commands.
            using var stopReading = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
            var reading = Task.Run(async () =>
            {
                try
                {
                    await foreach (var command in requestStream.ReadAllAsync(stopReading.Token))
                    {
                        _received.Writer.TryWrite(command);
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidOperationException)
                {
                    // The call ended.
                }
            });

            try
            {
                await foreach (var message in outgoing.Reader.ReadAllAsync(context.CancellationToken))
                {
                    if (message is null)
                    {
                        // The next call gets a fresh queue.
                        Volatile.Write(ref _outgoing, Channel.CreateUnbounded<AlertsServerEvent?>());
                        break;
                    }

                    await responseStream.WriteAsync(message);
                }
            }
            finally
            {
                await stopReading.CancelAsync();
                await reading;
            }
        }
    }
}
