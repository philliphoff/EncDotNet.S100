using System.Threading.Channels;
using EncDotNet.S100.Addins.Fleet;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol.Fleet.V1;
using EncDotNet.S100.Core;
using EncDotNet.S100.Tracking.Fleet;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Addins.Tests;

/// <summary>
/// <see cref="AddinFleetFeed"/> against an in-test <c>fleet.provider.v1</c>
/// service that sends what each test scripts.
/// </summary>
public sealed class FleetFeedTests : IAsyncLifetime
{
    private static readonly AddinFleetFeedOptions FastRetry = new()
    {
        FirstRetryDelay = TimeSpan.FromMilliseconds(50),
        MaxRetryDelay = TimeSpan.FromMilliseconds(100),
    };

    private readonly ScriptedFleet _provider = new();
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "s100-fleet-" + Guid.NewGuid().ToString("N")[..8]);
    private WebApplication? _app;

    private string SocketPath => Path.Combine(_directory, "f.sock");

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
        _app.MapGrpcService<ScriptedFleet>();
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
        await using var feed = NewFeed(new Dictionary<string, string> { ["FleetName"] = "North" });
        feed.Start();

        var subscribe = await _provider.NextCommandAsync();
        Assert.Equal("North", subscribe.Subscribe.Config["FleetName"]);

        var syncedAt = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        _provider.Send(new FleetServerEvent
        {
            IsFullSnapshot = true,
            Status = new FleetStreamStatusProto
            {
                State = FleetStreamState.Synced,
                LastSyncedUnixMs = syncedAt.ToUnixTimeMilliseconds(),
            },
            Fleets =
            {
                NewFleetProto("fleet-1", "Pacific Fleet", NewVesselProto(9074729, 366999111, "MV ONE")),
                NewFleetProto("fleet-2", "Atlantic Fleet", NewVesselProto(9321483, 366999222, "MV TWO")),
            },
            Voyages =
            {
                NewVoyageProto("imo:9074729", "route-1", "Seattle Express"),
            },
        });
        await WaitForAsync(feed, () => feed.Snapshot.Fleets.Count == 2);

        Assert.Equal(AddinFleetFeedState.Synced, feed.State);
        Assert.NotNull(feed.Capabilities);
        Assert.Equal("Scripted Fleet", feed.Capabilities.ProviderName);
        Assert.True(feed.Capabilities.SupportsVoyageRoutes);
        Assert.True(feed.Capabilities.SupportsRefreshCommand);
        Assert.Equal(TimeSpan.FromSeconds(120), feed.Capabilities.RecommendedSyncInterval);

        var firstSnapshot = feed.Snapshot;
        Assert.Equal(syncedAt, firstSnapshot.LastSyncedAt);
        Assert.All(firstSnapshot.Fleets, f => Assert.True(f.IsReadOnly));
        var vessel = Assert.Single(firstSnapshot.Fleets[0].Vessels);
        Assert.Equal(VesselKey.ForImo(new ImoNumber(9074729)), vessel.Key);
        Assert.Equal(366999111u, vessel.BoundMmsi);
        Assert.Equal(120.0, vessel.Length?.TotalMetres);
        Assert.Equal("70", vessel.Metadata["shipType"]);

        var voyage = Assert.Single(firstSnapshot.Voyages);
        Assert.Equal("route-1", voyage.RouteId);
        var assignment = voyage.TryToVoyageAssignment();
        Assert.NotNull(assignment);
        Assert.Single(assignment.Legs);

        // Incremental delta: remove fleet-2, upsert fleet-3, clear voyage for imo:9074729.
        _provider.Send(new FleetServerEvent
        {
            IsFullSnapshot = false,
            RemovedFleetIds = { "fleet-2" },
            Fleets = { NewFleetProto("fleet-3", "Arctic Fleet", NewVesselProto(9454436, 366999333, "MV THREE")) },
            RemovedVoyageVesselKeys = { "imo:9074729" },
        });
        await WaitForAsync(feed, () => feed.Snapshot.Fleets.Any(f => f.Id == "fleet-3"));

        Assert.Equal(["fleet-1", "fleet-3"], feed.Snapshot.Fleets.Select(f => f.Id));
        Assert.Empty(feed.Snapshot.Voyages);
        // The previously captured snapshot remains immutable.
        Assert.Equal(["fleet-1", "fleet-2"], firstSnapshot.Fleets.Select(f => f.Id));
        Assert.Single(firstSnapshot.Voyages);
    }

    [Fact]
    public async Task RequestRefreshAsync_sends_a_refresh_command_on_the_active_stream()
    {
        await using var feed = NewFeed();
        Assert.False(await feed.RequestRefreshAsync("before-start", TestContext.Current.CancellationToken));

        feed.Start();
        await _provider.NextCommandAsync();
        _provider.Send(new FleetServerEvent
        {
            IsFullSnapshot = true,
            Status = new FleetStreamStatusProto { State = FleetStreamState.Synced },
        });
        await WaitForAsync(feed, () => feed.State == AddinFleetFeedState.Synced);

        Assert.True(await feed.RequestRefreshAsync("user", TestContext.Current.CancellationToken));
        var refresh = await _provider.NextCommandAsync();
        Assert.Equal(FleetClientCommand.CommandOneofCase.Refresh, refresh.CommandCase);
        Assert.Equal("user", refresh.Refresh.Reason);
    }

    [Fact]
    public async Task When_the_call_ends_the_feed_waits_and_subscribes_again()
    {
        await using var feed = NewFeed();
        feed.Start();
        await _provider.NextCommandAsync();
        _provider.Send(new FleetServerEvent
        {
            IsFullSnapshot = true,
            Fleets = { NewFleetProto("f1", "Fleet 1", NewVesselProto(9074729, 366999111, "MV ONE")) },
            Status = new FleetStreamStatusProto { State = FleetStreamState.Synced },
        });
        await WaitForAsync(feed, () => feed.Snapshot.Fleets.Count == 1);

        var waited = false;
        feed.Changed += (_, _) => waited |= feed.State == AddinFleetFeedState.Waiting;
        _provider.EndCall();

        var again = await _provider.NextCommandAsync();
        Assert.Equal(FleetClientCommand.CommandOneofCase.Subscribe, again.CommandCase);
        Assert.True(waited);
        Assert.Equal(2, _provider.Calls);
        // Last synced fleet is retained during transient reconnect.
        Assert.Single(feed.Snapshot.Fleets);
    }

    [Fact]
    public async Task Error_status_transitions_to_waiting_and_recovers_on_synced()
    {
        await using var feed = NewFeed();
        feed.Start();
        await _provider.NextCommandAsync();

        _provider.Send(new FleetServerEvent
        {
            Status = new FleetStreamStatusProto { State = FleetStreamState.Error, Message = "Upstream timeout" },
        });
        await WaitForAsync(feed, () => feed.State == AddinFleetFeedState.Waiting);
        Assert.Equal(ConnectionErrors.ReportedBySource, feed.Error?.Code);
        Assert.Equal("Upstream timeout", feed.Error?.Detail);

        _provider.Send(new FleetServerEvent
        {
            Status = new FleetStreamStatusProto { State = FleetStreamState.Synced },
        });
        await WaitForAsync(feed, () => feed.State == AddinFleetFeedState.Synced);
        Assert.Null(feed.Error);
    }

    [Fact]
    public async Task Limits_refuse_excess_fleets_and_clamp_vessels_and_strings()
    {
        var limited = FastRetry with { MaxFleets = 2, MaxVesselsPerFleet = 1, MaxMetadataEntries = 1 };
        await using var feed = NewFeed(options: limited);
        feed.Start();
        await _provider.NextCommandAsync();

        var fleet1 = NewFleetProto("f1", "Fleet 1", NewVesselProto(9074729, 366999111, "MV ONE"));
        fleet1.Vessels.Add(NewVesselProto(9321483, 366999222, "MV CLAMPED"));
        fleet1.Vessels[0].Notes = new string('n', AddinFleetFeed.MaxNotesLength + 50);
        fleet1.Vessels[0].Metadata["k1"] = "v1";
        fleet1.Vessels[0].Metadata["k2"] = "v2";

        _provider.Send(new FleetServerEvent
        {
            IsFullSnapshot = true,
            Fleets =
            {
                new FleetDefinitionProto { Id = "", Name = "Bad" },
                fleet1,
                NewFleetProto("f2", "Fleet 2", NewVesselProto(9321483, 366999222, "MV TWO")),
                NewFleetProto("f3", "Fleet 3", NewVesselProto(9454436, 366999333, "MV THREE")),
            },
        });
        await WaitForAsync(feed, () => feed.Snapshot.Fleets.Count == 2);

        Assert.Equal(["f1", "f2"], feed.Snapshot.Fleets.Select(f => f.Id));
        var keptVessel = Assert.Single(feed.Snapshot.Fleets[0].Vessels);
        Assert.Equal(AddinFleetFeed.MaxNotesLength, keptVessel.Notes?.Length);
        Assert.Single(keptVessel.Metadata);
    }

    [Fact]
    public async Task Stopping_clears_the_snapshot()
    {
        var feed = NewFeed();
        feed.Start();
        await _provider.NextCommandAsync();
        _provider.Send(new FleetServerEvent
        {
            IsFullSnapshot = true,
            Fleets = { NewFleetProto("f1", "Fleet 1", NewVesselProto(9074729, 366999111, "MV ONE")) },
        });
        await WaitForAsync(feed, () => feed.Snapshot.Fleets.Count == 1);

        await feed.StopAsync();

        Assert.Equal(AddinFleetFeedState.Stopped, feed.State);
        Assert.Empty(feed.Snapshot.Fleets);
        Assert.Null(feed.Snapshot.LastSyncedAt);
        await feed.DisposeAsync();
    }

    [Fact]
    public void DecodeVoyage_validates_keys_coordinates_and_payload_limits()
    {
        var options = new AddinFleetFeedOptions { MaxWaypointsPerVoyage = 2, MaxRtzXmlLength = 10, MaxS421PayloadBytes = 4 };

        Assert.Null(AddinFleetFeed.DecodeVoyage(new FleetVoyageAssignmentProto { VesselKey = "bad", RouteId = "r1" }, options).Voyage);
        Assert.Null(AddinFleetFeed.DecodeVoyage(new FleetVoyageAssignmentProto { VesselKey = "imo:9074729", RouteId = "" }, options).Voyage);

        var badCoord = NewVoyageProto("imo:9074729", "r1", "Bad");
        badCoord.Waypoints[0].Latitude = 95;
        Assert.Null(AddinFleetFeed.DecodeVoyage(badCoord, options).Voyage);

        var tooManyWaypoints = NewVoyageProto("imo:9074729", "r1", "Many");
        tooManyWaypoints.Waypoints.Add(new FleetWaypointProto { Latitude = 48.0, Longitude = -123.0 });
        Assert.Null(AddinFleetFeed.DecodeVoyage(tooManyWaypoints, options).Voyage);

        var tooBigRtz = new FleetVoyageAssignmentProto { VesselKey = "imo:9074729", RouteId = "r1", RtzXml = new string('x', 11) };
        Assert.Null(AddinFleetFeed.DecodeVoyage(tooBigRtz, options).Voyage);

        var tooBigS421 = new FleetVoyageAssignmentProto
        {
            VesselKey = "imo:9074729",
            RouteId = "r1",
            S421Payload = ByteString.CopyFrom(new byte[5]),
        };
        Assert.Null(AddinFleetFeed.DecodeVoyage(tooBigS421, options).Voyage);

        var validRtz = new FleetVoyageAssignmentProto
        {
            VesselKey = "imo:9074729",
            RouteId = "r1",
            RtzXml = "<route/>",
            S421Payload = ByteString.CopyFrom([1, 2, 3]),
        };
        var (decoded, problem) = AddinFleetFeed.DecodeVoyage(validRtz, options);
        Assert.Null(problem);
        Assert.NotNull(decoded);
        Assert.Equal("<route/>", decoded.RtzXml);
        Assert.Equal([1, 2, 3], decoded.S421Payload.ToArray());
        Assert.Null(decoded.TryToVoyageAssignment());
    }

    [Fact]
    public void An_endpoint_must_use_https_unless_it_is_on_this_computer()
    {
        Assert.Throws<ArgumentException>(() => AddinFleetFeed.ForEndpoint(new Uri("http://example.com:5000"), new Dictionary<string, string>(), TimeProvider.System));
        AddinFleetFeed.ForEndpoint(new Uri("http://localhost:5000"), new Dictionary<string, string>(), TimeProvider.System);
    }

    [Fact]
    public async Task ForAddin_reads_the_out_of_proc_sample_fleet_addin()
    {
        var folder = Path.GetDirectoryName(OutOfProcGrpcAisAddinTests.FindSampleAddinDll("EncDotNet.S100.Addins.Fleet.Sample"));
        Assert.NotNull(folder);

        await using var manager = new AddinHostManager(
            [folder],
            new InMemoryAddinTrustStore(),
            hostOptions: SampleAddinCollection.HostOptions,
            dataRootDirectory: Path.Combine(_directory, "addin-data"));
        var discovered = Assert.Single(manager.GetByCapability(Protocol.AddinCapabilities.FleetProviderV1));
        manager.Allow(discovered.Id);

        await using var feed = AddinFleetFeed.ForAddin(
            manager,
            discovered.Id,
            _ => new Dictionary<string, string> { ["FleetName"] = "Custom Harbor Fleet" },
            TimeProvider.System,
            FastRetry);

        feed.Start();
        await WaitForAsync(feed, () => feed.Snapshot.Fleets.Count == 1 && feed.Snapshot.Voyages.Count == 1);

        Assert.Equal(AddinFleetFeedState.Synced, feed.State);
        Assert.Equal("Sample Fleet", feed.Capabilities?.ProviderName);
        var fleet = Assert.Single(feed.Snapshot.Fleets);
        Assert.Equal("Custom Harbor Fleet", fleet.Name);
        Assert.Equal(2, fleet.Vessels.Count);
        Assert.True(fleet.IsReadOnly);
        var voyage = Assert.Single(feed.Snapshot.Voyages);
        Assert.NotNull(voyage.TryToVoyageAssignment());
    }

    private static FleetDefinitionProto NewFleetProto(string id, string name, params FleetVesselProfileProto[] vessels)
    {
        var proto = new FleetDefinitionProto { Id = id, Name = name, ShortLabel = "FL", ColourKey = "blue" };
        proto.Vessels.Add(vessels);
        return proto;
    }

    private static FleetVesselProfileProto NewVesselProto(int imo, int mmsi, string name) => new()
    {
        Imo = imo,
        BoundMmsi = mmsi,
        Name = name,
        CallSign = "WDF1",
        ShipType = 70,
        LengthOverallM = 120.0,
        BeamM = 20.0,
        DesignDraughtM = 6.0,
        RequiredUkcM = 1.5,
    };

    private static FleetVoyageAssignmentProto NewVoyageProto(string vesselKey, string routeId, string routeName) => new()
    {
        VesselKey = vesselKey,
        RouteId = routeId,
        RouteName = routeName,
        Waypoints =
        {
            new FleetWaypointProto { Latitude = 47.6062, Longitude = -122.3425, Name = "Start" },
            new FleetWaypointProto { Latitude = 47.7000, Longitude = -122.4500, Name = "End", PlannedSpeedKn = 12.0, LegXtdPortM = 200, LegXtdStbdM = 200 },
        },
    };

    private static async Task WaitForAsync(AddinFleetFeed feed, Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + SampleAddinCollection.WaitTimeout;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, $"Timed out; the feed is {feed.State} ({feed.Error}).");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    private AddinFleetFeed NewFeed(IReadOnlyDictionary<string, string>? config = null, AddinFleetFeedOptions? options = null) =>
        AddinFleetFeed.ForChannel(
            () => AddinChannelFactory.CreateUnixSocketChannel(SocketPath),
            config ?? new Dictionary<string, string>(),
            TimeProvider.System,
            options ?? FastRetry);

    private sealed class ScriptedFleet : FleetProvider.FleetProviderBase
    {
        private readonly Channel<FleetClientCommand> _received = Channel.CreateUnbounded<FleetClientCommand>();
        private Channel<FleetServerEvent?> _outgoing = Channel.CreateUnbounded<FleetServerEvent?>();
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public void Send(FleetServerEvent message) => Volatile.Read(ref _outgoing).Writer.TryWrite(message);

        public void EndCall() => Volatile.Read(ref _outgoing).Writer.TryWrite(null);

        public async Task<FleetClientCommand> NextCommandAsync()
        {
            using var timeout = new CancellationTokenSource(SampleAddinCollection.WaitTimeout);
            return await _received.Reader.ReadAsync(timeout.Token);
        }

        public override Task<FleetProviderCapabilities> GetCapabilities(GetFleetCapabilitiesRequest request, ServerCallContext context) =>
            Task.FromResult(new FleetProviderCapabilities
            {
                ProviderName = "Scripted Fleet",
                IsSimulated = true,
                SupportsVoyageRoutes = true,
                SupportsRefreshCommand = true,
                RecommendedSyncIntervalSeconds = 120,
            });

        public override async Task Stream(
            IAsyncStreamReader<FleetClientCommand> requestStream,
            IServerStreamWriter<FleetServerEvent> responseStream,
            ServerCallContext context)
        {
            Interlocked.Increment(ref _calls);
            var outgoing = Volatile.Read(ref _outgoing);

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
                        Volatile.Write(ref _outgoing, Channel.CreateUnbounded<FleetServerEvent?>());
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
