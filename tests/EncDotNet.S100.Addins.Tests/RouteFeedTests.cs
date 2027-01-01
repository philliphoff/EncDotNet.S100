using System.Threading.Channels;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol.Routes.V1;
using EncDotNet.S100.Addins.Routes;
using EncDotNet.S100.Core;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Addins.Tests;

/// <summary>
/// <see cref="AddinRouteFeed"/> against an in-test <c>routes.provider.v1</c>
/// service that sends what each test scripts.
/// </summary>
public sealed class RouteFeedTests : IAsyncLifetime
{
    private static readonly AddinRouteFeedOptions FastRetry = new()
    {
        FirstRetryDelay = TimeSpan.FromMilliseconds(50),
        MaxRetryDelay = TimeSpan.FromMilliseconds(100),
    };

    /// <summary>Longest a test waits for something: a busy CI machine can take over 5 seconds to connect.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly ScriptedRoutes _provider = new();
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "s100-routes-" + Guid.NewGuid().ToString("N")[..8]);
    private WebApplication? _app;

    private string SocketPath => Path.Combine(_directory, "r.sock");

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
        _app.MapGrpcService<ScriptedRoutes>();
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
    public async Task Full_snapshot_and_incremental_updates_merge_into_immutable_snapshots()
    {
        await using var feed = NewFeed(new Dictionary<string, string> { ["FleetFilter"] = "pse" });
        feed.Start();

        var subscribe = await _provider.NextCommandAsync();
        Assert.Equal("pse", subscribe.Subscribe.Config["FleetFilter"]);

        var syncedAt = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        _provider.Send(new RouteServerEvent
        {
            IsFullSnapshot = true,
            Status = new RouteStreamStatusProto
            {
                State = RouteStreamState.Synced,
                LastSyncedUnixMs = syncedAt.ToUnixTimeMilliseconds(),
            },
            Routes =
            {
                NewRouteProto("r-1", "Seattle – Bainbridge", "Standard Passages", edition: 3, isBidirectional: true),
                NewRouteProto("r-2", "Seattle – Bremerton", "Standard Passages", edition: 2, isBidirectional: true),
            },
        });
        await WaitForAsync(feed, () => feed.Snapshot.Routes.Count == 2);

        Assert.Equal(AddinRouteFeedState.Synced, feed.State);
        Assert.NotNull(feed.Capabilities);
        Assert.Equal("Scripted Routes", feed.Capabilities.ProviderName);
        Assert.True(feed.Capabilities.SupportsRefreshCommand);
        Assert.Equal(TimeSpan.FromSeconds(120), feed.Capabilities.RecommendedSyncInterval);

        var firstSnapshot = feed.Snapshot;
        Assert.Equal(syncedAt, firstSnapshot.LastSyncedAt);
        var first = firstSnapshot.Routes.Single(r => r.RouteId == "r-1");
        Assert.Equal("Seattle – Bainbridge", first.Name);
        Assert.Equal("Standard Passages", first.Group);
        Assert.Equal(3, first.Edition);
        Assert.True(first.IsBidirectional);
        Assert.Equal(AddinRouteCategory.Standard, first.Category);
        Assert.Equal(2, first.Waypoints.Count);
        Assert.Single(first.Legs);
        Assert.Equal(15.0, first.Defaults?.PlannedSpeedKnots);

        // Incremental delta: remove r-2, upsert r-3 (RTZ-only payload) and update r-1 to Ed. 4.
        _provider.Send(new RouteServerEvent
        {
            IsFullSnapshot = false,
            RemovedRouteIds = { "r-2" },
            Routes =
            {
                NewRouteProto("r-1", "Seattle – Bainbridge", "Standard Passages", edition: 4, isBidirectional: true),
                new ContributedRouteProto
                {
                    RouteId = "r-3",
                    Name = "RTZ Route",
                    RtzXml = "<route version=\"1.2\"/>",
                    S421Payload = ByteString.CopyFrom([1, 2, 3]),
                },
            },
        });
        await WaitForAsync(feed, () => feed.Snapshot.Routes.Any(r => r.RouteId == "r-3"));

        // Previous snapshot stayed immutable.
        Assert.Equal(2, firstSnapshot.Routes.Count);
        Assert.Contains(firstSnapshot.Routes, r => r.RouteId == "r-2");

        var secondSnapshot = feed.Snapshot;
        Assert.Equal(2, secondSnapshot.Routes.Count);
        Assert.DoesNotContain(secondSnapshot.Routes, r => r.RouteId == "r-2");
        Assert.Equal(4, secondSnapshot.Routes.Single(r => r.RouteId == "r-1").Edition);
        var r3 = secondSnapshot.Routes.Single(r => r.RouteId == "r-3");
        Assert.Equal("<route version=\"1.2\"/>", r3.RtzXml);
        Assert.Equal(3, r3.S421Payload.Length);

        // Refresh command reaches the provider.
        Assert.True(await feed.RequestRefreshAsync("user", TestContext.Current.CancellationToken));
        var refresh = await _provider.NextCommandAsync();
        Assert.Equal(RouteClientCommand.CommandOneofCase.Refresh, refresh.CommandCase);
        Assert.Equal("user", refresh.Refresh.Reason);

        // Stop clears state and snapshot.
        await feed.StopAsync();
        Assert.Equal(AddinRouteFeedState.Stopped, feed.State);
        Assert.Empty(feed.Snapshot.Routes);
    }

    [Fact]
    public async Task Error_status_retains_last_synced_routes_and_invalid_routes_are_refused()
    {
        var options = FastRetry with { MaxRoutes = 2 };
        await using var feed = NewFeed(new Dictionary<string, string>(), options);
        feed.Start();
        await _provider.NextCommandAsync();

        _provider.Send(new RouteServerEvent
        {
            IsFullSnapshot = true,
            Status = new RouteStreamStatusProto { State = RouteStreamState.Synced },
            Routes =
            {
                NewRouteProto("r-1", "Valid 1", "Group"),
                new ContributedRouteProto { RouteId = "", Name = "No Id" }, // refused
                new ContributedRouteProto { RouteId = "bad-wp", Name = "Bad WP", Waypoints = { new RouteWaypointProto { Latitude = 95, Longitude = 0 }, new RouteWaypointProto { Latitude = 47, Longitude = -122 } } }, // refused
                NewRouteProto("r-2", "Valid 2", "Group"),
                NewRouteProto("r-3", "Over Cap", "Group"), // refused by MaxRoutes=2
            },
        });
        await WaitForAsync(feed, () => feed.Snapshot.Routes.Count == 2);
        Assert.DoesNotContain(feed.Snapshot.Routes, r => r.RouteId == "r-3");

        _provider.Send(new RouteServerEvent
        {
            Status = new RouteStreamStatusProto { State = RouteStreamState.Error, Message = "Upstream timeout" },
        });
        await WaitForAsync(feed, () => feed.State == AddinRouteFeedState.Waiting);

        Assert.Equal(ConnectionErrors.ReportedBySource, feed.Error?.Code);
        Assert.Equal("Upstream timeout", feed.Error?.Detail);
        // Cached routes remain available while waiting/error.
        Assert.Equal(2, feed.Snapshot.Routes.Count);
    }

    private AddinRouteFeed NewFeed(IReadOnlyDictionary<string, string> config, AddinRouteFeedOptions? options = null) =>
        AddinRouteFeed.ForChannel(
            () => AddinChannelFactory.CreateUnixSocketChannel(SocketPath),
            config,
            TimeProvider.System,
            options ?? FastRetry);

    private static ContributedRouteProto NewRouteProto(string id, string name, string group, int edition = 1, bool isBidirectional = false) => new()
    {
        RouteId = id,
        Name = name,
        Edition = edition,
        Group = group,
        Category = RouteCategoryProto.RouteCategoryStandard,
        IsBidirectional = isBidirectional,
        Defaults = new RoutePassageDefaultsProto { PlannedSpeedKn = 15.0, PortXtdM = 90.0, StarboardXtdM = 90.0 },
        Waypoints =
        {
            new RouteWaypointProto { Latitude = 47.60, Longitude = -122.34, Name = "Start" },
            new RouteWaypointProto { Latitude = 47.62, Longitude = -122.51, Name = "End" },
        },
        Legs =
        {
            new RouteLegProto { Geometry = RouteLegGeometryProto.RouteLegGeometryLoxodrome, PlannedSpeedKn = 15.0 },
        },
    };

    private static async Task WaitForAsync(AddinRouteFeed feed, Func<bool> condition)
    {
        if (condition()) return;
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? s, EventArgs e)
        {
            if (condition()) tcs.TrySetResult();
        }
        feed.Changed += OnChanged;
        try
        {
            if (condition()) return;
            await tcs.Task.WaitAsync(Patience, TestContext.Current.CancellationToken);
        }
        finally
        {
            feed.Changed -= OnChanged;
        }
    }

    private sealed class ScriptedRoutes : RouteProvider.RouteProviderBase
    {
        private readonly Channel<RouteClientCommand> _commands = Channel.CreateUnbounded<RouteClientCommand>();
        private Channel<RouteServerEvent> _outbound = Channel.CreateUnbounded<RouteServerEvent>();

        public Task<RouteClientCommand> NextCommandAsync() =>
            _commands.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(Patience);

        public void Send(RouteServerEvent evt) => _outbound.Writer.TryWrite(evt);

        public override Task<RouteProviderCapabilities> GetCapabilities(GetRouteCapabilitiesRequest request, ServerCallContext context) =>
            Task.FromResult(new RouteProviderCapabilities
            {
                ProviderName = "Scripted Routes",
                IsSimulated = true,
                SupportsRefreshCommand = true,
                RecommendedSyncIntervalSeconds = 120,
            });

        public override async Task Stream(
            IAsyncStreamReader<RouteClientCommand> requestStream,
            IServerStreamWriter<RouteServerEvent> responseStream,
            ServerCallContext context)
        {
            var outbound = _outbound;
            var reader = Task.Run(async () =>
            {
                while (await requestStream.MoveNext(context.CancellationToken))
                {
                    await _commands.Writer.WriteAsync(requestStream.Current, context.CancellationToken);
                }
            }, context.CancellationToken);

            try
            {
                await foreach (var evt in outbound.Reader.ReadAllAsync(context.CancellationToken))
                {
                    await responseStream.WriteAsync(evt, context.CancellationToken);
                }
            }
            catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
            {
            }

            try { await reader; } catch { }
        }
    }
}
