using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Host.HostServices;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Host.V1;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using Grpc.Core;
using Microsoft.Extensions.Logging.Abstractions;
using ProtoWaterLevelSourceKind = EncDotNet.S100.Addins.Protocol.Host.V1.WaterLevelSourceKind;
using ProtoWaterLevelStatus = EncDotNet.S100.Addins.Protocol.Host.V1.WaterLevelStatus;

namespace EncDotNet.S100.Addins.Tests;

/// <summary>
/// Covers <c>host.environment.v1</c> and <c>host.view.v1</c> (#2177) over
/// the per-launch endpoint.
/// </summary>
public sealed class HostEnvironmentAndViewTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("s100-hostenv-");

    public void Dispose() => TestFolders.Delete(_temp.FullName);

    [Fact]
    public async Task Sample_depth_returns_every_value_with_its_source_and_water_level()
    {
        var ct = TestContext.Current.CancellationToken;
        var level = new WaterLevelAtPoint(
            Navigation.WaterLevelStatus.Applied,
            new WaterLevelSourceInfo("TIDES", Navigation.WaterLevelSourceKind.Prediction, 12, "9447130") { StationName = "Seattle" },
            new AppliedWaterLevel(1.5, null, new WaterLevelSourceInfo("TIDES", Navigation.WaterLevelSourceKind.Prediction, 12), new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc)),
            DatumAgreement.Same);
        var environment = new FakeEnvironment((points, time) =>
        [
            .. points.Select(p => new HostDepthSample(p, WaterMaskClass.Water,
            [
                new HostDepthValue(new ChartedDepth(12.5, ChartedDepthKind.Bathymetry, 0.3, 12, "102A", "1,2"))
                {
                    Product = "S-102",
                    IsPreferred = true,
                    WaterLevel = time is null ? null : level,
                },
                new HostDepthValue(new ChartedDepth(10, ChartedDepthKind.DepthArea, null, 12, "US5", "DA1") { DepthRangeMaximumMeters = 20 })
                {
                    Product = "S-101",
                },
                new HostDepthValue(new ChartedDepth(11, ChartedDepthKind.LiveSonar, null, null, "sonar.sim"))
                {
                    IsBelowWaterline = true,
                    SonarMode = HostSonarMode.Simulated,
                    SourceName = "Simulator",
                    ObservedAt = DateTimeOffset.FromUnixTimeMilliseconds(1_000),
                },
            ])),
        ]);
        await using var endpoint = await StartAsync([AddinHostServiceDefinition.Environment(environment)], [AddinHostServices.EnvironmentV1], ct);
        var client = new HostEnvironment.HostEnvironmentClient(Channel(endpoint));

        var request = new SampleDepthRequest { TimeUnixMs = 1_800_000_000_000 };
        request.Points.Add(new GeoPoint { Latitude = 47.6, Longitude = -122.4 });
        var response = await client.SampleDepthAsync(request, Token(endpoint), cancellationToken: ct);

        Assert.Equal(["US5BAD"], response.DatasetsNotRead);

        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000), environment.LastTime);
        var sample = Assert.Single(response.Samples);
        Assert.Equal(WaterMask.Water, sample.WaterMask);
        Assert.Equal(47.6, sample.Point.Latitude);
        Assert.Equal([DepthKind.Bathymetry, DepthKind.DepthArea, DepthKind.LiveSonar], sample.Values.Select(v => v.Kind));

        var s102 = sample.Values[0];
        Assert.True(s102.Preferred);
        Assert.Equal("S-102", s102.Product);
        Assert.Equal("1,2", s102.Reference);
        Assert.Equal(0.3, s102.UncertaintyMetres);
        Assert.Equal(12, s102.VerticalDatum);
        Assert.Equal(DepthReference.VerticalDatum, s102.DepthReference);
        Assert.Equal(ProtoWaterLevelStatus.Applied, s102.WaterLevel.Status);
        Assert.Equal(ProtoWaterLevelSourceKind.Prediction, s102.WaterLevel.SourceKind);
        Assert.Equal("Seattle", s102.WaterLevel.StationName);
        Assert.Equal(1.5, s102.WaterLevel.HeightMetres);
        Assert.Equal(14, s102.DepthWithWaterLevelMetres);

        var area = sample.Values[1];
        Assert.False(area.Preferred);
        Assert.Equal(20, area.MaximumDepthMetres);
        Assert.Null(area.WaterLevel);
        Assert.False(area.HasDepthWithWaterLevelMetres);

        var sonar = sample.Values[2];
        Assert.Equal(DepthReference.Waterline, sonar.DepthReference);
        Assert.Equal(SonarMode.Simulated, sonar.SonarMode);
        Assert.Equal("Simulator", sonar.SourceName);
        Assert.Equal(1_000, sonar.ObservedUnixMs);
        Assert.Equal(string.Empty, sonar.Product);
    }

    [Fact]
    public async Task Sample_depth_without_a_time_reads_no_water_level()
    {
        var ct = TestContext.Current.CancellationToken;
        var environment = new FakeEnvironment((points, _) => [.. points.Select(p => new HostDepthSample(p, WaterMaskClass.Uncharted, []))]);
        await using var endpoint = await StartAsync([AddinHostServiceDefinition.Environment(environment)], [AddinHostServices.EnvironmentV1], ct);

        var request = new SampleDepthRequest();
        request.Points.Add(new GeoPoint { Latitude = 1, Longitude = 2 });
        request.Points.Add(new GeoPoint { Latitude = 3, Longitude = 4 });
        var response = await new HostEnvironment.HostEnvironmentClient(Channel(endpoint))
            .SampleDepthAsync(request, Token(endpoint), cancellationToken: ct);

        Assert.Null(environment.LastTime);
        Assert.Equal([1d, 3d], response.Samples.Select(s => s.Point.Latitude));
        Assert.All(response.Samples, s => Assert.Equal(WaterMask.Uncharted, s.WaterMask));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1001, 0)]
    [InlineData(1, 91)]
    public async Task Sample_depth_refuses_too_few_too_many_or_bad_points(int count, double latitude)
    {
        var ct = TestContext.Current.CancellationToken;
        var environment = new FakeEnvironment((points, _) => []);
        await using var endpoint = await StartAsync([AddinHostServiceDefinition.Environment(environment)], [AddinHostServices.EnvironmentV1], ct);

        var request = new SampleDepthRequest();
        for (var i = 0; i < count; i++)
        {
            request.Points.Add(new GeoPoint { Latitude = latitude, Longitude = 0 });
        }

        var error = await Assert.ThrowsAsync<RpcException>(async () =>
            await new HostEnvironment.HostEnvironmentClient(Channel(endpoint)).SampleDepthAsync(request, Token(endpoint), cancellationToken: ct));
        Assert.Equal(StatusCode.InvalidArgument, error.StatusCode);
        Assert.Equal(0, environment.Calls);
    }

    [Fact]
    public async Task View_reports_each_map_and_the_palette()
    {
        var ct = TestContext.Current.CancellationToken;
        var view = new FakeView
        {
            Value = new HostView(
            [
                new HostMapView("map-1")
                {
                    IsActive = true,
                    Extent = new BoundingBox(47, -123, 48, -122),
                    ScaleDenominator = 50_000,
                    FollowsClock = true,
                    ClockOffset = TimeSpan.FromHours(2),
                    Time = DateTimeOffset.UnixEpoch,
                },
                new HostMapView("map-2") { Time = DateTimeOffset.FromUnixTimeMilliseconds(5_000) },
            ], PaletteType.Night),
        };
        await using var endpoint = await StartAsync([AddinHostServiceDefinition.View(view)], [AddinHostServices.ViewV1], ct);

        var state = await new View.ViewClient(Channel(endpoint)).GetAsync(new GetViewRequest(), Token(endpoint), cancellationToken: ct);

        Assert.Equal(DisplayPalette.Night, state.Palette);
        Assert.Equal(2, state.Maps.Count);
        var first = state.Maps[0];
        Assert.Equal("map-1", first.MapId);
        Assert.True(first.Active);
        Assert.Equal(-123, first.Extent.West);
        Assert.Equal(48, first.Extent.North);
        Assert.Equal(50_000, first.ScaleDenominator);
        Assert.True(first.FollowsClock);
        Assert.Equal(7_200_000, first.ClockOffsetMs);
        Assert.False(first.HasTimeUnixMs);

        var second = state.Maps[1];
        Assert.False(second.Active);
        Assert.Null(second.Extent);
        Assert.False(second.HasScaleDenominator);
        Assert.Equal(5_000, second.TimeUnixMs);
    }

    [Fact]
    public async Task View_watch_sends_the_current_view_then_each_change()
    {
        var ct = TestContext.Current.CancellationToken;
        var view = new FakeView();
        await using var endpoint = await StartAsync([AddinHostServiceDefinition.View(view)], [AddinHostServices.ViewV1], ct);

        using var call = new View.ViewClient(Channel(endpoint)).Watch(new WatchViewRequest { MinIntervalMs = 1 }, Token(endpoint), cancellationToken: ct);

        Assert.True(await call.ResponseStream.MoveNext(ct));
        Assert.Empty(call.ResponseStream.Current.Maps);

        view.Set(new HostView([new HostMapView("map-1")], PaletteType.Dusk));

        Assert.True(await call.ResponseStream.MoveNext(ct));
        Assert.Equal("map-1", Assert.Single(call.ResponseStream.Current.Maps).MapId);
        Assert.Equal(DisplayPalette.Dusk, call.ResponseStream.Current.Palette);
    }

    [Theory]
    [InlineData(0u, 1000)]
    [InlineData(1u, 250)]
    [InlineData(5000u, 5000)]
    public void A_view_watch_interval_is_raised_to_the_lower_limit(uint requested, double expectedMilliseconds) =>
        Assert.Equal(expectedMilliseconds, HostWatch.Interval(requested, HostViewService.MinimumWatchInterval).TotalMilliseconds);

    [Fact]
    public async Task Environment_and_view_need_their_own_grants()
    {
        var ct = TestContext.Current.CancellationToken;
        var environment = new FakeEnvironment((points, _) => []);
        await using var endpoint = await StartAsync(
            [AddinHostServiceDefinition.Environment(environment), AddinHostServiceDefinition.View(new FakeView())],
            [AddinHostServices.ViewV1],
            ct);

        var request = new SampleDepthRequest();
        request.Points.Add(new GeoPoint());
        var error = await Assert.ThrowsAsync<RpcException>(async () =>
            await new HostEnvironment.HostEnvironmentClient(Channel(endpoint)).SampleDepthAsync(request, Token(endpoint), cancellationToken: ct));
        Assert.Equal(StatusCode.PermissionDenied, error.StatusCode);
        Assert.NotNull(await new View.ViewClient(Channel(endpoint)).GetAsync(new GetViewRequest(), Token(endpoint), cancellationToken: ct));
    }

    private Task<AddinHostServicesEndpoint> StartAsync(IReadOnlyList<AddinHostServiceDefinition> services, IReadOnlyList<string> declared, CancellationToken ct) =>
        AddinHostServicesEndpoint.StartAsync(
            new AddinHostServiceCatalog("Test host", services),
            new AddinManifestFile
            {
                Id = "acme.alarm",
                Version = "1.0.0",
                Executable = "dotnet",
                Capabilities = [AddinCapabilities.AisProviderV1],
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

    private sealed class FakeEnvironment(Func<IReadOnlyList<GeoPosition>, DateTimeOffset?, IReadOnlyList<HostDepthSample>> sample) : IHostEnvironmentSource
    {
        public DateTimeOffset? LastTime { get; private set; }

        public int Calls { get; private set; }

        public Task<HostDepthSamples> SampleDepthAsync(IReadOnlyList<GeoPosition> points, DateTimeOffset? time, CancellationToken cancellationToken)
        {
            Calls++;
            LastTime = time;
            return Task.FromResult(new HostDepthSamples(sample(points, time), ["US5BAD"]));
        }
    }

    private sealed class FakeView : IHostViewSource
    {
        public HostView Value { get; set; } = HostView.None;

        public event EventHandler? Changed;

        public HostView Read() => Value;

        public void Set(HostView value)
        {
            Value = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
