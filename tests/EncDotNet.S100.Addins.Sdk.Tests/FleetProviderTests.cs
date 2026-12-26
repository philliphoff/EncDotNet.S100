using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Fleet.V1;
using EncDotNet.S100.Addins.Sdk.Fleet;
using EncDotNet.S100.Addins.Sdk.Streaming;
using EncDotNet.S100.Addins.Sdk.Testing;

namespace EncDotNet.S100.Addins.Sdk.Tests;

public sealed class FleetProviderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_provider_conforms()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddFleetProvider<ScriptedFleetProvider>(), cancellationToken: Ct);

        var report = await FleetProviderConformance.RunAsync(host.Channel, AisProviderTests.Quick, Ct);

        report.ThrowIfFailed();
        Assert.Equal(6, report.Checks.Count);
    }

    [Fact]
    public async Task Registering_a_provider_registers_its_capability()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddFleetProvider<ScriptedFleetProvider>(), cancellationToken: Ct);

        Assert.Contains(AddinCapabilities.FleetProviderV1, host.Application?.Manifest.Capabilities ?? []);
    }

    [Fact]
    public async Task Capabilities_snapshot_incremental_delta_and_refresh_flow_end_to_end()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddFleetProvider<ScriptedFleetProvider>(), cancellationToken: Ct);
        var client = host.CreateFleetClient();

        var caps = await client.GetCapabilitiesAsync(Ct);
        Assert.Equal("Scripted Fleet", caps.ProviderName);
        Assert.True(caps.IsSimulated);
        Assert.True(caps.SupportsVoyageRoutes);
        Assert.True(caps.SupportsRefreshCommand);
        Assert.Equal(300, caps.RecommendedSyncIntervalSeconds);

        await using var stream = await client.SubscribeAsync(cancellationToken: Ct);
        var initial = await AisProviderTests.ReadUntilAsync(stream, read => read.Any(e => e.IsFullSnapshot));
        var snapshot = Assert.Single(initial, e => e.IsFullSnapshot);
        Assert.Equal(FleetStreamState.Synced, snapshot.Status?.State);
        Assert.Equal("fleet-a", Assert.Single(snapshot.Fleets).Id);
        Assert.Equal("imo:9074729", Assert.Single(snapshot.Voyages).VesselKey);

        await FleetTestClient.RefreshAsync(stream, "manual", Ct);
        var refreshed = await AisProviderTests.ReadUntilAsync(stream, read => read.Any(e => !e.IsFullSnapshot && e.Fleets.Count > 0));
        var delta = Assert.Single(refreshed, e => !e.IsFullSnapshot && e.Fleets.Count > 0);
        Assert.Equal("fleet-b", Assert.Single(delta.Fleets).Id);
        Assert.Equal(["fleet-a"], delta.RemovedFleetIds);
    }

    [Fact]
    public async Task A_provider_that_fails_sends_an_error_status()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddFleetProvider<FailingFleetProvider>(), cancellationToken: Ct);
        await using var stream = await host.CreateFleetClient().SubscribeAsync(cancellationToken: Ct);

        var events = await AisProviderTests.ReadUntilAsync(stream, read => read.Any(e => e.Status?.State == FleetStreamState.Error));

        Assert.Equal("Upstream unavailable.", events.Last().Status?.Message);
    }

    [Fact]
    public async Task Session_validates_fleets_vessels_and_voyages()
    {
        var session = new FleetSession<AddinNoOptions>(AddinNoOptions.Instance, new FleetSubscribeRequest(), new AddinStreamOptions());

        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await session.PublishSnapshotAsync([new FleetDefinition { Id = "", Name = "No Id" }], cancellationToken: Ct));
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await session.PublishSnapshotAsync([new FleetDefinition { Id = "f", Name = "Valid", Vessels = [new FleetVesselProfile()] }], cancellationToken: Ct));
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await session.PublishSnapshotAsync([new FleetDefinition { Id = "f", Name = "Valid", Vessels = [new FleetVesselProfile { Imo = 1234568 }] }], cancellationToken: Ct));
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await session.PublishSnapshotAsync(
                [new FleetDefinition { Id = "f", Name = "Valid" }],
                [new FleetVoyageAssignment { VesselKey = "invalid", RouteId = "r1" }],
                cancellationToken: Ct));
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await session.PublishSnapshotAsync(
                [new FleetDefinition { Id = "f", Name = "Valid" }],
                [new FleetVoyageAssignment { VesselKey = "imo:9074729", RouteId = "r1", Waypoints = [new FleetWaypoint(91, 0)] }],
                cancellationToken: Ct));
    }

    [Fact]
    public void Session_delivers_refresh_events_and_callbacks()
    {
        var session = new FleetSession<AddinNoOptions>(AddinNoOptions.Instance, new FleetSubscribeRequest(), new AddinStreamOptions());
        string? eventReason = null;
        string? callbackReason = null;
        session.RefreshRequested += (_, e) => eventReason = e.Reason;
        session.OnRefreshRequested(r => callbackReason = r);

        session.Apply(new FleetClientCommand { Refresh = new FleetRefreshRequest { Reason = "operator" } });

        Assert.Equal("operator", eventReason);
        Assert.Equal("operator", callbackReason);
    }
}

internal sealed class ScriptedFleetProvider : FleetProvider<AddinNoOptions>
{
    public override string ProviderName => "Scripted Fleet";

    public override bool IsSimulated => true;

    public override bool SupportsVoyageRoutes => true;

    public override bool SupportsRefreshCommand => true;

    public override TimeSpan? RecommendedSyncInterval => TimeSpan.FromMinutes(5);

    protected override async Task RunAsync(IFleetSession<AddinNoOptions> session, CancellationToken cancellationToken)
    {
        await session.PublishSnapshotAsync(
            [
                new FleetDefinition
                {
                    Id = "fleet-a",
                    Name = "Fleet Alpha",
                    Vessels =
                    [
                        new FleetVesselProfile { Imo = 9074729, BoundMmsi = 366999111, Name = "MV ALPHA", LengthOverallMetres = 100 },
                    ],
                },
            ],
            [
                new FleetVoyageAssignment
                {
                    VesselKey = "imo:9074729",
                    RouteId = "r-1",
                    Waypoints = [new FleetWaypoint(47.6, -122.3), new FleetWaypoint(47.7, -122.4) { PlannedSpeedKnots = 12 }],
                },
            ],
            cancellationToken: cancellationToken);

        while (!cancellationToken.IsCancellationRequested)
        {
            await session.WaitForRefreshAsync(cancellationToken);
            await session.PublishUpdateAsync(
                new FleetDelta
                {
                    RemovedFleetIds = ["fleet-a"],
                    UpsertedFleets =
                    [
                        new FleetDefinition
                        {
                            Id = "fleet-b",
                            Name = "Fleet Bravo",
                            Vessels = [new FleetVesselProfile { Imo = 9321483, Name = "MV BRAVO" }],
                        },
                    ],
                },
                cancellationToken: cancellationToken);
        }
    }
}

internal sealed class FailingFleetProvider : FleetProvider<AddinNoOptions>
{
    public override string ProviderName => "Failing Fleet";

    protected override Task RunAsync(IFleetSession<AddinNoOptions> session, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Upstream unavailable.");
}
