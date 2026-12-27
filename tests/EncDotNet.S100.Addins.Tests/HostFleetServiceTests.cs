using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Host.HostServices;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Host.V1;
using Grpc.Core;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Addins.Tests;

/// <summary>
/// Covers <c>host.fleet.v1</c> (<see cref="FleetHostService"/> and
/// <see cref="AddinHostServiceDefinition.Fleet"/>) over the per-launch host
/// services endpoint.
/// </summary>
public sealed class HostFleetServiceTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("s100-hostfleet-");

    public void Dispose() => TestFolders.Delete(_temp.FullName);

    [Fact]
    public async Task Get_maps_fleets_members_voyages_and_alerts()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = new DateTimeOffset(2026, 12, 26, 20, 0, 0, TimeSpan.Zero);
        var source = new FakeFleetSource
        {
            Value = new HostFleetSnapshot
            {
                UpdatedAt = now,
                Fleets =
                [
                    new HostFleetSummaryInfo
                    {
                        Id = "fleet:alpha",
                        Name = "Alpha Fleet",
                        ShortLabel = "ALP",
                        ColourKey = "Teal",
                        IsReadOnly = true,
                        VesselCount = 3,
                        LiveCount = 2,
                        StaleCount = 1,
                        SilentCount = 0,
                        UnheardCount = 0,
                    },
                ],
                Members =
                [
                    new HostFleetMemberInfo
                    {
                        VesselKey = "imo:9074729",
                        FleetIds = ["fleet:alpha"],
                        Imo = 9074729,
                        Mmsi = 257123456,
                        Name = "MV Aurora",
                        CallSign = "LA1234",
                        Presence = HostFleetPresence.Live,
                        LastSeenAt = now.AddSeconds(-15),
                        SilenceDuration = TimeSpan.FromSeconds(15),
                        Latitude = 58.97,
                        Longitude = 5.73,
                        CourseOverGroundDegrees = 180,
                        SpeedOverGroundKnots = 12.5,
                        HeadingDegrees = 179,
                        ProfileDraftMetres = 8.0,
                        ReportedDraughtMetres = 9.0,
                        HasDraftDiscrepancy = true,
                        DraftDiscrepancyMetres = 1.0,
                    },
                ],
                Voyages =
                [
                    new HostFleetVoyageInfo
                    {
                        VesselKey = "imo:9074729",
                        VoyageId = "voy-1",
                        RouteId = "route-1",
                        RouteName = "North Passage",
                        Status = HostFleetVoyagePhase.Diverted,
                        NextWaypointIndex = 2,
                        CrossTrackMetres = 1500,
                        ActiveCrossTrackLimitMetres = 200,
                        DistanceToGoMetres = 50_000,
                        TotalRouteDistanceMetres = 100_000,
                        ProgressFraction = 0.5,
                        EstimatedArrival = now.AddHours(4),
                        PlannedArrival = now.AddHours(3),
                        ScheduleVariance = TimeSpan.FromHours(1),
                        IsScheduleDelayed = true,
                        RiskVerdict = HostFleetRiskLevel.MustReview,
                        NewRiskCount = 1,
                        TotalRiskCount = 2,
                        RiskSummary = "Shallow water ahead on leg 3",
                    },
                ],
                Alerts =
                [
                    new HostFleetAlertInfo
                    {
                        AlertId = "alert-div-1",
                        VesselKey = "imo:9074729",
                        VesselName = "MV Aurora",
                        FleetIds = ["fleet:alpha"],
                        Kind = HostFleetAlertCategory.VoyageDiverted,
                        Severity = HostFleetAlertUrgency.Critical,
                        State = HostFleetAlertLifecycle.New,
                        Title = "Voyage diverted",
                        Summary = "MV Aurora diverted from North Passage.",
                        Latitude = 58.97,
                        Longitude = 5.73,
                        RouteId = "route-1",
                        RouteName = "North Passage",
                        RaisedAt = now.AddMinutes(-2),
                        UpdatedAt = now,
                    },
                ],
            },
        };

        await using var endpoint = await StartAsync([AddinHostServiceDefinition.Fleet(source)], [AddinHostServices.FleetV1], ct);
        var client = new Protocol.Host.V1.Fleet.FleetClient(Channel(endpoint));

        var state = await client.GetAsync(new GetFleetRequest(), Token(endpoint), cancellationToken: ct);

        Assert.Equal(now.ToUnixTimeMilliseconds(), state.UpdatedUnixMs);
        var fleet = Assert.Single(state.Fleets);
        Assert.Equal("fleet:alpha", fleet.Id);
        Assert.Equal("Alpha Fleet", fleet.Name);
        Assert.Equal("ALP", fleet.ShortLabel);
        Assert.Equal("Teal", fleet.ColourKey);
        Assert.True(fleet.IsReadOnly);
        Assert.Equal(3, fleet.VesselCount);
        Assert.Equal(2, fleet.LiveCount);
        Assert.Equal(1, fleet.StaleCount);

        var member = Assert.Single(state.Members);
        Assert.Equal("imo:9074729", member.VesselKey);
        Assert.Equal(["fleet:alpha"], member.FleetIds);
        Assert.Equal(9074729, member.Imo);
        Assert.Equal(257123456u, member.Mmsi);
        Assert.Equal(FleetHostVesselPresence.Live, member.Presence);
        Assert.Equal(15_000, member.SilenceDurationMs);
        Assert.Equal(58.97, member.Latitude);
        Assert.Equal(5.73, member.Longitude);
        Assert.True(member.HasDraftDiscrepancy);
        Assert.Equal(1.0, member.DraftDiscrepancyMetres);

        var voyage = Assert.Single(state.Voyages);
        Assert.Equal("voy-1", voyage.VoyageId);
        Assert.Equal(FleetHostVoyageStatus.Diverted, voyage.Status);
        Assert.Equal(2, voyage.NextWaypointIndex);
        Assert.Equal(1500, voyage.CrossTrackMetres);
        Assert.Equal(FleetHostRiskVerdict.MustReview, voyage.RiskVerdict);
        Assert.Equal(1, voyage.NewRiskCount);
        Assert.Equal(2, voyage.TotalRiskCount);
        Assert.True(voyage.IsScheduleDelayed);

        var alert = Assert.Single(state.Alerts);
        Assert.Equal("alert-div-1", alert.AlertId);
        Assert.Equal(FleetHostAlertKind.VoyageDiverted, alert.Kind);
        Assert.Equal(FleetHostAlertSeverity.Critical, alert.Severity);
        Assert.Equal(FleetHostAlertState.New, alert.State);
        Assert.Equal("Voyage diverted", alert.Title);
    }

    [Fact]
    public async Task Watch_sends_initial_state_then_each_change()
    {
        var ct = TestContext.Current.CancellationToken;
        var source = new FakeFleetSource();
        await using var endpoint = await StartAsync([AddinHostServiceDefinition.Fleet(source)], [AddinHostServices.FleetV1], ct);

        using var call = new Protocol.Host.V1.Fleet.FleetClient(Channel(endpoint)).Watch(new WatchFleetRequest { MinIntervalMs = 1 }, Token(endpoint), cancellationToken: ct);

        Assert.True(await call.ResponseStream.MoveNext(ct));
        Assert.Empty(call.ResponseStream.Current.Fleets);

        source.Set(new HostFleetSnapshot
        {
            UpdatedAt = DateTimeOffset.FromUnixTimeMilliseconds(10_000),
            Fleets = [new HostFleetSummaryInfo { Id = "fleet:1", Name = "Fleet 1", VesselCount = 1, LiveCount = 1 }],
        });

        Assert.True(await call.ResponseStream.MoveNext(ct));
        Assert.Equal("fleet:1", Assert.Single(call.ResponseStream.Current.Fleets).Id);
    }

    [Theory]
    [InlineData(0u, 1000)]
    [InlineData(1u, 500)]
    [InlineData(2500u, 2500)]
    public void Fleet_watch_interval_is_raised_to_the_lower_limit(uint requested, double expectedMilliseconds) =>
        Assert.Equal(expectedMilliseconds, HostWatch.Interval(requested, FleetHostService.MinimumWatchInterval).TotalMilliseconds);

    [Fact]
    public async Task Fleet_service_requires_grant_and_reports_status_in_HostInfo()
    {
        var ct = TestContext.Current.CancellationToken;
        var source = new FakeFleetSource();
        await using var endpoint = await StartAsync(
            [AddinHostServiceDefinition.Fleet(source), AddinHostServiceDefinition.View(new DummyViewSource())],
            [AddinHostServices.ViewV1],
            ct);

        var info = await new HostInfo.HostInfoClient(Channel(endpoint))
            .GetServicesAsync(new GetServicesRequest(), Token(endpoint), cancellationToken: ct);
        Assert.Equal(
            HostServiceStatus.NotGranted,
            info.Services.Single(s => s.Id == AddinHostServices.FleetV1).Status);

        var error = await Assert.ThrowsAsync<RpcException>(async () =>
            await new Protocol.Host.V1.Fleet.FleetClient(Channel(endpoint)).GetAsync(new GetFleetRequest(), Token(endpoint), cancellationToken: ct));
        Assert.Equal(StatusCode.PermissionDenied, error.StatusCode);

        var unauth = await Assert.ThrowsAsync<RpcException>(async () =>
            await new Protocol.Host.V1.Fleet.FleetClient(Channel(endpoint)).GetAsync(
                new GetFleetRequest(),
                new Metadata { { AddinHostServices.TokenMetadataKey, "wrong" } },
                cancellationToken: ct));
        Assert.Equal(StatusCode.Unauthenticated, unauth.StatusCode);
    }

    private Task<AddinHostServicesEndpoint> StartAsync(IReadOnlyList<AddinHostServiceDefinition> services, IReadOnlyList<string> declared, CancellationToken ct) =>
        AddinHostServicesEndpoint.StartAsync(
            new AddinHostServiceCatalog("Test host", services),
            new AddinManifestFile
            {
                Id = "acme.fleetwatch",
                Version = "1.0.0",
                Executable = "dotnet",
                Capabilities = [AddinCapabilities.AlertsProviderV1],
                HostServices = declared,
                ManifestDirectory = _temp.FullName,
                ManifestPath = Path.Combine(_temp.FullName, "addin.json"),
            },
            _temp.FullName,
            NullLoggerFactory.Instance,
            ct);

    private static Grpc.Net.Client.GrpcChannel Channel(AddinHostServicesEndpoint endpoint) =>
        AddinChannelFactory.CreateUnixSocketChannel(endpoint.SocketPath);

    private static Metadata Token(AddinHostServicesEndpoint endpoint) =>
        new() { { AddinHostServices.TokenMetadataKey, endpoint.Token } };

    private sealed class FakeFleetSource : IHostFleetSource
    {
        public HostFleetSnapshot Value { get; set; } = HostFleetSnapshot.Empty;

        public event EventHandler? Changed;

        public HostFleetSnapshot Read() => Value;

        public void Set(HostFleetSnapshot value)
        {
            Value = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class DummyViewSource : IHostViewSource
    {
        public event EventHandler? Changed
        {
            add { }
            remove { }
        }

        public HostView Read() => HostView.None;
    }
}
