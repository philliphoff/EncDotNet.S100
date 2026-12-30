using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Host.V1;
using EncDotNet.S100.Addins.Sdk.Alerts;
using EncDotNet.S100.Addins.Sdk.Testing;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Addins.Sdk.Tests;

public sealed class HostContextTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(AddinTestHost Host, IHostContext Context)> StartAsync(
        FakeHostServices? services,
        Action<AddinHostServicesBuilder>? configure = null)
    {
        var host = await AddinTestHost.StartAsync(
            builder => builder
                .UseHostServices(configure ?? (s => s.OwnShip().Environment().View()))
                .AddAlertProvider<ScriptedAlertProvider>(),
            hostServices: services,
            cancellationToken: Ct);
        var application = host.Application ?? throw new InvalidOperationException("No application.");
        return (host, application.Services.GetRequiredService<IHostContext>());
    }

    [Fact]
    public async Task UseHostServices_declares_the_services_in_the_manifest()
    {
        var (host, _) = await StartAsync(null, s => s.OwnShip().Environment().OwnShip());
        await using var _ = host;

        Assert.Equal([AddinHostServices.OwnShipV1, AddinHostServices.EnvironmentV1], host.Application?.Manifest.HostServices);
    }

    [Fact]
    public async Task Without_a_host_every_service_says_so_and_a_call_throws()
    {
        var (host, context) = await StartAsync(null, s => s.OwnShip());
        await using var _ = host;

        Assert.False(context.IsConnected);
        Assert.Equal(HostServiceAvailability.NoHost, await context.OwnShip.GetStatusAsync(Ct));
        Assert.Equal(HostServiceAvailability.NotDeclared, await context.View.GetStatusAsync(Ct));
        Assert.Null(await context.GetHostNameAsync(Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.OwnShip.GetAsync(Ct));
    }

    [Fact]
    public async Task The_status_comes_from_the_host()
    {
        await using var services = await FakeHostServices.StartAsync(Ct);
        services.SetStatus(AddinHostServices.EnvironmentV1, HostServiceStatus.NotGranted);
        services.SetStatus(AddinHostServices.ViewV1, HostServiceStatus.NotInHost);
        var (host, context) = await StartAsync(services);
        await using var _ = host;

        Assert.True(context.IsConnected);
        Assert.Equal("Test host", await context.GetHostNameAsync(Ct));
        Assert.Equal(HostServiceAvailability.Available, await context.OwnShip.GetStatusAsync(Ct));
        Assert.Equal(HostServiceAvailability.NotGranted, await context.Environment.GetStatusAsync(Ct));
        Assert.Equal(HostServiceAvailability.NotInHost, await context.View.GetStatusAsync(Ct));
        var denied = await Assert.ThrowsAsync<RpcException>(() => context.Environment.SampleDepthAsync(50, -1, cancellationToken: Ct));
        Assert.Equal(StatusCode.PermissionDenied, denied.StatusCode);
        var missing = await Assert.ThrowsAsync<RpcException>(() => context.View.GetAsync(Ct));
        Assert.Equal(StatusCode.Unimplemented, missing.StatusCode);
    }

    [Fact]
    public async Task OwnShip_reads_and_watches_the_fix()
    {
        await using var services = await FakeHostServices.StartAsync(Ct);
        services.OwnShip.SetFix(50.8, -1.1, courseDegrees: 90, speedKnots: 6);
        var (host, context) = await StartAsync(services);
        await using var _ = host;

        var now = await context.OwnShip.GetAsync(Ct);
        Assert.Equal(50.8, now.Fix.Latitude);
        Assert.Equal(90, now.Fix.CourseOverGroundDeg);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        stop.CancelAfter(TimeSpan.FromSeconds(10));
        var seen = new List<OwnShipState>();
        await foreach (var state in context.OwnShip.WatchAsync(TimeSpan.FromMilliseconds(100), stop.Token))
        {
            seen.Add(state);
            if (seen.Count == 1)
            {
                services.OwnShip.SetFix(50.9, -1.2);
            }
            else
            {
                break;
            }
        }

        Assert.Equal([50.8, 50.9], seen.Select(s => s.Fix.Latitude));
        await AisProviderTests.WaitForAsync(() => services.OwnShip.Watchers == 0);
    }

    [Fact]
    public async Task Environment_samples_depths_at_each_point_with_the_time()
    {
        await using var services = await FakeHostServices.StartAsync(Ct);
        DateTimeOffset? asked = null;
        services.Environment.SetDepths((point, time) =>
        {
            asked = time;
            return FakeHostEnvironment.ChartedDepth(point, point.Latitude, waterLevelMetres: 1);
        });
        var (host, context) = await StartAsync(services);
        await using var _ = host;
        var at = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        var samples = (await context.Environment.SampleDepthAsync(
            [new GeoPoint { Latitude = 3, Longitude = 0 }, new GeoPoint { Latitude = 7, Longitude = 0 }], at, Ct)).Samples;

        Assert.Equal(at, asked);
        Assert.Equal([4.0, 8.0], samples.Select(s => HostDepths.Choose(s)?.DepthMetres ?? double.NaN));
        Assert.Equal(1, services.Environment.Calls);
        await Assert.ThrowsAsync<ArgumentException>(() => context.Environment.SampleDepthAsync([], cancellationToken: Ct));
    }

    [Fact]
    public async Task View_reads_the_maps()
    {
        await using var services = await FakeHostServices.StartAsync(Ct);
        var view = new ViewState { Palette = DisplayPalette.Night };
        view.Maps.Add(new MapView { MapId = "main", Active = true, Extent = new GeoBox { South = 50, West = -2, North = 51, East = -1 } });
        services.View.Set(view);
        var (host, context) = await StartAsync(services);
        await using var _ = host;

        var state = await context.View.GetAsync(Ct);

        Assert.Equal(DisplayPalette.Night, state.Palette);
        Assert.Equal("main", Assert.Single(state.Maps).MapId);
    }

    [Fact]
    public async Task A_wrong_token_is_refused()
    {
        await using var services = await FakeHostServices.StartAsync(Ct);
        var manifest = new Protocol.V1.AddinManifest();
        manifest.HostServices.Add(AddinHostServices.OwnShipV1);
        var context = new HostContext(
            Microsoft.Extensions.Options.Options.Create(new AddinHostContextOptions { SocketPath = services.SocketPath, Token = "wrong" }),
            manifest);
        using var dispose = context;

        var refused = await Assert.ThrowsAsync<RpcException>(() => context.OwnShip.GetAsync(Ct));
        Assert.Equal(StatusCode.Unauthenticated, refused.StatusCode);
    }

    [Fact]
    public void The_host_context_reads_the_socket_and_token_from_the_environment()
    {
        var environment = new Dictionary<string, string>
        {
            [AddinHostServices.UnixSocketEnvironmentVariable] = "/tmp/host.sock",
            [AddinHostServices.TokenEnvironmentVariable] = "abc",
        };
        var builder = new AddinApplicationBuilder(["--uds", "/tmp/addin.sock"], AddinTestHost.DefaultIdentity, environment.GetValueOrDefault);
        builder.UseHostServices(s => s.OwnShip());
        using var services = builder.Services.BuildServiceProvider();

        var options = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<AddinHostContextOptions>>().Value;

        Assert.Equal("/tmp/host.sock", options.SocketPath);
        Assert.Equal("abc", options.Token);
    }
}
