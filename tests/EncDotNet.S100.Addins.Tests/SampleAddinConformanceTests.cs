using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Sdk.Testing;
using EncDotNet.S100.Datasets.Pipelines;

namespace EncDotNet.S100.Addins.Tests;

/// <summary>
/// Runs the SDK's conformance suites against the sample add-ins, started by the host's own
/// <see cref="OutOfProcAddinHost"/>, so the host and the SDK check the same rules.
/// </summary>
[Collection(SampleAddinCollection.Name)]
public sealed class SampleAddinConformanceTests
{
    // Reports often, so each check sees enough in a short time.
    private static readonly AddinConformanceOptions Quick = new()
    {
        Config = new Dictionary<string, string> { ["IntervalMs"] = "20" },
        ObserveFor = TimeSpan.FromSeconds(1),
        SettleTime = TimeSpan.FromMilliseconds(500),
        ResponseTimeout = SampleAddinCollection.WaitTimeout,
    };

    [Fact]
    public async Task The_AIS_sample_conforms()
    {
        await using var host = await StartAsync("sample.ais.simulator", "EncDotNet.S100.Addins.Ais.Sample", [AddinCapabilities.AisProviderV1]);
        var channel = Channel(host);

        (await AddinLifecycleConformance.RunAsync(channel, cancellationToken: TestContext.Current.CancellationToken)).ThrowIfFailed();
        (await AisProviderConformance.RunAsync(channel, Quick, TestContext.Current.CancellationToken)).ThrowIfFailed();
    }

    [Fact]
    public async Task The_position_sample_conforms()
    {
        await using var host = await StartAsync(
            "sample.ais.simulator",
            "EncDotNet.S100.Addins.Ais.Sample",
            [AddinCapabilities.PositionProviderV1],
            "--position-only");

        (await PositionProviderConformance.RunAsync(Channel(host), Quick, TestContext.Current.CancellationToken)).ThrowIfFailed();
    }

    [Fact]
    public async Task The_position_sample_conforms_when_it_refuses_one_shot_queries()
    {
        await using var host = await StartAsync(
            "sample.ais.simulator",
            "EncDotNet.S100.Addins.Ais.Sample",
            [AddinCapabilities.PositionProviderV1],
            "--position-only",
            "--no-unary-position");

        (await PositionProviderConformance.RunAsync(Channel(host), Quick, TestContext.Current.CancellationToken)).ThrowIfFailed();
    }

    [Fact]
    public async Task The_sonar_sample_conforms()
    {
        await using var host = await StartAsync("sample.sonar.seabed", "EncDotNet.S100.Addins.Sonar.Sample", [AddinCapabilities.SonarProviderV1]);
        var channel = Channel(host);

        (await AddinLifecycleConformance.RunAsync(channel, cancellationToken: TestContext.Current.CancellationToken)).ThrowIfFailed();
        (await SonarProviderConformance.RunAsync(channel, Quick, TestContext.Current.CancellationToken)).ThrowIfFailed();
    }

    [Fact]
    public async Task The_sonar_sample_conforms_when_its_sonar_is_off()
    {
        await using var host = await StartAsync("sample.sonar.seabed", "EncDotNet.S100.Addins.Sonar.Sample", [AddinCapabilities.SonarProviderV1], "--fail");

        var report = await SonarProviderConformance.RunAsync(Channel(host), Quick, TestContext.Current.CancellationToken);

        report.ThrowIfFailed();
    }

    [Fact]
    public async Task The_fleet_sample_conforms()
    {
        await using var host = await StartAsync("sample.fleet.managed", "EncDotNet.S100.Addins.Fleet.Sample", [AddinCapabilities.FleetProviderV1]);
        var channel = Channel(host);

        (await AddinLifecycleConformance.RunAsync(channel, cancellationToken: TestContext.Current.CancellationToken)).ThrowIfFailed();
        (await FleetProviderConformance.RunAsync(channel, Quick, TestContext.Current.CancellationToken)).ThrowIfFailed();
    }

    [Fact]
    public async Task The_fleet_sample_conforms_when_upstream_is_offline()
    {
        await using var host = await StartAsync("sample.fleet.managed", "EncDotNet.S100.Addins.Fleet.Sample", [AddinCapabilities.FleetProviderV1], "--fail");

        var report = await FleetProviderConformance.RunAsync(Channel(host), Quick, TestContext.Current.CancellationToken);

        report.ThrowIfFailed();
    }

    [Fact]
    public async Task The_routes_sample_conforms()
    {
        await using var host = await StartAsync("sample.routes.catalog", "EncDotNet.S100.Addins.Routes.Sample", [AddinCapabilities.RouteProviderV1]);
        var channel = Channel(host);

        (await AddinLifecycleConformance.RunAsync(channel, cancellationToken: TestContext.Current.CancellationToken)).ThrowIfFailed();
        (await RouteProviderConformance.RunAsync(channel, Quick, TestContext.Current.CancellationToken)).ThrowIfFailed();
    }

    [Fact]
    public async Task The_routes_sample_conforms_when_upstream_is_offline()
    {
        await using var host = await StartAsync("sample.routes.catalog", "EncDotNet.S100.Addins.Routes.Sample", [AddinCapabilities.RouteProviderV1], "--fail");

        var report = await RouteProviderConformance.RunAsync(Channel(host), Quick, TestContext.Current.CancellationToken);

        report.ThrowIfFailed();
    }

    private static async Task<OutOfProcAddinHost> StartAsync(string id, string sample, IReadOnlyList<string> capabilities, params string[] arguments)
    {
        var host = new OutOfProcAddinHost(new AddinManifestFile
        {
            Id = id,
            Version = "1.0.0",
            Executable = "dotnet",
            Arguments = [OutOfProcGrpcAisAddinTests.FindSampleAddinDll(sample), .. arguments],
            Capabilities = [.. capabilities],
            Options = [new AddinManifestOption { Name = "ApiToken", Kind = SourceOptionKind.Secret }],
        }, SampleAddinCollection.HostOptions);
        try
        {
            await host.StartAsync(TestContext.Current.CancellationToken);
        }
        catch
        {
            await host.DisposeAsync();
            throw;
        }

        return host;
    }

    private static Grpc.Net.Client.GrpcChannel Channel(OutOfProcAddinHost host) =>
        host.Channel ?? throw new InvalidOperationException("The add-in isn't running.");
}
