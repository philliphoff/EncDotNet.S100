using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Routes.V1;
using EncDotNet.S100.Addins.Sdk.Routes;
using EncDotNet.S100.Addins.Sdk.Streaming;
using EncDotNet.S100.Addins.Sdk.Testing;

namespace EncDotNet.S100.Addins.Sdk.Tests;

public sealed class RouteProviderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_provider_conforms()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddRouteProvider<ScriptedRouteProvider>(), cancellationToken: Ct);

        var report = await RouteProviderConformance.RunAsync(host.Channel, AisProviderTests.Quick, Ct);

        report.ThrowIfFailed();
        Assert.Equal(6, report.Checks.Count);
    }

    [Fact]
    public async Task Registering_a_provider_registers_its_capability()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddRouteProvider<ScriptedRouteProvider>(), cancellationToken: Ct);

        Assert.Contains(AddinCapabilities.RouteProviderV1, host.Application?.Manifest.Capabilities ?? []);
    }

    [Fact]
    public async Task Capabilities_snapshot_incremental_delta_and_refresh_flow_end_to_end()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddRouteProvider<ScriptedRouteProvider>(), cancellationToken: Ct);
        var client = host.CreateRouteClient();

        var caps = await client.GetCapabilitiesAsync(Ct);
        Assert.Equal("Scripted Routes", caps.ProviderName);
        Assert.True(caps.IsSimulated);
        Assert.True(caps.SupportsRefreshCommand);
        Assert.Equal(300, caps.RecommendedSyncIntervalSeconds);

        await using var stream = await client.SubscribeAsync(cancellationToken: Ct);
        var initial = await AisProviderTests.ReadUntilAsync(stream, read => read.Any(e => e.IsFullSnapshot));
        var snapshot = Assert.Single(initial, e => e.IsFullSnapshot);
        Assert.Equal(RouteStreamState.Synced, snapshot.Status?.State);
        var route = Assert.Single(snapshot.Routes);
        Assert.Equal("route-a", route.RouteId);
        Assert.Equal("Standard Passages", route.Group);
        Assert.True(route.IsBidirectional);
        Assert.Equal(RouteCategoryProto.RouteCategoryStandard, route.Category);
        Assert.Equal(["ferry"], route.Tags);
        Assert.Equal(["fleet-1"], route.FleetIds);

        await RouteTestClient.RefreshAsync(stream, "manual", Ct);
        var refreshed = await AisProviderTests.ReadUntilAsync(stream, read => read.Any(e => !e.IsFullSnapshot && e.Routes.Count > 0));
        var delta = Assert.Single(refreshed, e => !e.IsFullSnapshot && e.Routes.Count > 0);
        Assert.Equal("route-b", Assert.Single(delta.Routes).RouteId);
        Assert.Equal(["route-a"], delta.RemovedRouteIds);
    }

    [Fact]
    public async Task A_provider_that_fails_sends_an_error_status()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddRouteProvider<FailingRouteProvider>(), cancellationToken: Ct);
        await using var stream = await host.CreateRouteClient().SubscribeAsync(cancellationToken: Ct);

        var events = await AisProviderTests.ReadUntilAsync(stream, read => read.Any(e => e.Status?.State == RouteStreamState.Error));

        Assert.Equal("Repository unavailable.", events.Last().Status?.Message);
    }

    [Fact]
    public async Task Session_validates_routes_waypoints_and_legs()
    {
        var session = new RouteSession<AddinNoOptions>(AddinNoOptions.Instance, new RouteSubscribeRequest(), new AddinStreamOptions());

        // Missing route id.
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await session.PublishSnapshotAsync([new ContributedRoute { RouteId = "", Name = "No Id", Waypoints = [new(47.6, -122.3), new(47.7, -122.4)] }], cancellationToken: Ct));
        // No payload at all.
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await session.PublishSnapshotAsync([new ContributedRoute { RouteId = "r1", Name = "Empty" }], cancellationToken: Ct));
        // Only 1 waypoint.
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await session.PublishSnapshotAsync([new ContributedRoute { RouteId = "r1", Name = "Short", Waypoints = [new(47.6, -122.3)] }], cancellationToken: Ct));
        // Mismatched leg count.
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await session.PublishSnapshotAsync([new ContributedRoute { RouteId = "r1", Name = "Bad Legs", Waypoints = [new(47.6, -122.3), new(47.7, -122.4)], Legs = [new(), new()] }], cancellationToken: Ct));
        // Out-of-range waypoint.
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await session.PublishSnapshotAsync([new ContributedRoute { RouteId = "r1", Name = "Bad Wp", Waypoints = [new(91, 0), new(47.7, -122.4)] }], cancellationToken: Ct));
        // Non-positive speed.
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await session.PublishSnapshotAsync([new ContributedRoute { RouteId = "r1", Name = "Bad Speed", Defaults = new RoutePassageDefaults { PlannedSpeedKnots = 0 }, Waypoints = [new(47.6, -122.3), new(47.7, -122.4)] }], cancellationToken: Ct));
    }

    [Fact]
    public void Session_delivers_refresh_events_and_callbacks()
    {
        var session = new RouteSession<AddinNoOptions>(AddinNoOptions.Instance, new RouteSubscribeRequest(), new AddinStreamOptions());
        string? eventReason = null;
        string? callbackReason = null;
        session.RefreshRequested += (_, e) => eventReason = e.Reason;
        session.OnRefreshRequested(r => callbackReason = r);

        session.Apply(new RouteClientCommand { Refresh = new RouteRefreshRequest { Reason = "operator" } });

        Assert.Equal("operator", eventReason);
        Assert.Equal("operator", callbackReason);
    }
}

internal sealed class ScriptedRouteProvider : RouteProvider<AddinNoOptions>
{
    public override string ProviderName => "Scripted Routes";

    public override bool IsSimulated => true;

    public override bool SupportsRefreshCommand => true;

    public override TimeSpan? RecommendedSyncInterval => TimeSpan.FromMinutes(5);

    protected override async Task RunAsync(IRouteSession<AddinNoOptions> session, CancellationToken cancellationToken)
    {
        await session.PublishSnapshotAsync(
            [
                new ContributedRoute
                {
                    RouteId = "route-a",
                    Name = "Seattle – Bainbridge",
                    Edition = 3,
                    Group = "Standard Passages",
                    Category = RouteCategory.Standard,
                    Tags = ["ferry"],
                    FleetIds = ["fleet-1"],
                    IsBidirectional = true,
                    Defaults = new RoutePassageDefaults { PlannedSpeedKnots = 15.0, PortCrossTrackMetres = 90.0, StarboardCrossTrackMetres = 90.0 },
                    Waypoints = [new(47.6025, -122.3387) { Name = "Seattle" }, new(47.6226, -122.5105) { Name = "Bainbridge" }],
                    Legs = [new RouteLeg { Geometry = RouteLegGeometry.Loxodrome, PlannedSpeedKnots = 15.0 }],
                },
            ],
            cancellationToken: cancellationToken);

        await session.WaitForRefreshAsync(cancellationToken);

        await session.PublishUpdateAsync(
            new RouteDelta
            {
                RemovedRouteIds = ["route-a"],
                UpsertedRoutes =
                [
                    new ContributedRoute
                    {
                        RouteId = "route-b",
                        Name = "Colvos Passage",
                        Group = "Contingency",
                        Category = RouteCategory.Contingency,
                        Waypoints = [new(47.5720, -122.4350), new(47.3420, -122.5360)],
                    },
                ],
            },
            cancellationToken: cancellationToken);

        await Task.Delay(Timeout.Infinite, cancellationToken);
    }
}

internal sealed class FailingRouteProvider : RouteProvider<AddinNoOptions>
{
    public override string ProviderName => "Failing Routes";

    protected override Task RunAsync(IRouteSession<AddinNoOptions> session, CancellationToken cancellationToken)
    {
        session.SetStatus(RouteProviderState.Error, "Repository unavailable.");
        return Task.Delay(Timeout.Infinite, cancellationToken);
    }
}
