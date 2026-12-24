using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Ais.V1;
using EncDotNet.S100.Addins.Protocol.Position.V1;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Datasets.Pipelines;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace EncDotNet.S100.Addins.Sdk.Tests;

public sealed class AddinApplicationTests
{
    private static readonly AddinIdentity Identity = new("tests.app", "1.2.3")
    {
        DisplayName = "Test add-in",
        Description = "An add-in for tests.",
    };

    [Fact]
    public async Task GetManifest_reports_the_identity_capabilities_and_options()
    {
        await using var running = await StartAsync(builder => builder.AddOptions<TestOptions>());

        var manifest = await running.Client.GetManifestAsync(new GetManifestRequest(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("tests.app", manifest.Id);
        Assert.Equal("1.2.3", manifest.Version);
        Assert.Equal("Test add-in", manifest.DisplayName);
        Assert.Equal("An add-in for tests.", manifest.Description);
        Assert.Equal(AddinCapabilities.CurrentProtocolVersion, manifest.ProtocolVersion);
        Assert.Equal([AddinCapabilities.AisProviderV1], manifest.Capabilities);
        Assert.Equal(TestOptions.Descriptors.Select(d => d.Name), manifest.Options.Select(o => o.Name));
        var apiKey = manifest.Options[0];
        Assert.Equal(OptionKind.Secret, apiKey.Kind);
        Assert.True(apiKey.Required);
        Assert.Equal("TEST_API_KEY", apiKey.EnvironmentVariable);
        Assert.Equal(["Global", "NorthAtlantic"], manifest.Options.Single(o => o.Name == "Region").Choices);
        Assert.Equal(OptionKind.Duration, manifest.Options.Single(o => o.Name == "PollInterval").Kind);
        Assert.Equal("00:00:10", manifest.DefaultOptions["PollInterval"]);
        Assert.False(manifest.DefaultOptions.ContainsKey("ApiKey"));
    }

    [Fact]
    public async Task The_host_accepts_the_manifest_against_a_matching_addin_json()
    {
        await using var running = await StartAsync(builder => builder.AddOptions<TestOptions>());
        var manifest = await running.Client.GetManifestAsync(new GetManifestRequest(), cancellationToken: TestContext.Current.CancellationToken);

        OutOfProcAddinHost.ValidateRuntimeManifest(
            new AddinManifestFile
            {
                Id = "tests.app",
                Version = "1.2.3",
                Executable = "tests-app",
                Capabilities = [AddinCapabilities.AisProviderV1],
                Options = [new AddinManifestOption { Name = "ApiKey", Kind = SourceOptionKind.Secret }],
            },
            manifest);
        Assert.Equal(2, AddinOptionSchemaMapper.ToSourceOptionFields(manifest).Count(f => f.Name is "ApiKey" or "Region"));
    }

    [Fact]
    public async Task ValidateConfig_binds_and_runs_the_registered_validators()
    {
        await using var running = await StartAsync(builder =>
        {
            builder.AddOptions<TestOptions>();
            builder.Services.AddSingleton<IValidateOptions<TestOptions>, NoAwayStation>();
        });
        var ct = TestContext.Current.CancellationToken;

        var valid = await running.Client.ValidateConfigAsync(Request(("ApiKey", "k")), cancellationToken: ct);
        var invalid = await running.Client.ValidateConfigAsync(Request(("BatchSize", "0")), cancellationToken: ct);
        var rejected = await running.Client.ValidateConfigAsync(Request(("ApiKey", "k"), ("Station", "away")), cancellationToken: ct);

        Assert.True(valid.IsValid);
        Assert.False(invalid.IsValid);
        Assert.Equal(["ApiKey is required.", "BatchSize must be between 1 and 500."], invalid.Errors);
        Assert.False(rejected.IsValid);
        Assert.Equal(["Station can't be away."], rejected.Errors);
    }

    [Fact]
    public async Task ValidateConfig_accepts_anything_when_there_are_no_options()
    {
        await using var running = await StartAsync(_ => { });

        var response = await running.Client.ValidateConfigAsync(Request(("Anything", "x")), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(response.IsValid);
    }

    [Fact]
    public async Task CheckHealth_is_serving_without_checks_and_reports_the_worst_check()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var healthy = await StartAsync(_ => { }))
        {
            var status = await healthy.Client.CheckHealthAsync(new CheckHealthRequest(), cancellationToken: ct);
            Assert.Equal(ServingStatus.Serving, status.Status);
            Assert.Equal("OK", status.Message);
        }

        await using var degraded = await StartAsync(builder => builder.Services.AddHealthChecks()
            .AddCheck("upstream", () => HealthCheckResult.Degraded("Upstream is slow."))
            .AddCheck("cache", () => HealthCheckResult.Healthy()));
        var degradedStatus = await degraded.Client.CheckHealthAsync(new CheckHealthRequest(), cancellationToken: ct);
        Assert.Equal(ServingStatus.Degraded, degradedStatus.Status);
        Assert.Equal("Upstream is slow.", degradedStatus.Message);
    }

    [Fact]
    public async Task Shutdown_answers_then_stops_the_addin()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var running = await StartAsync(_ => { });
        var lifetime = running.App.Services.GetRequiredService<IHostApplicationLifetime>();
        var stopping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var answered = new ManualResetEventSlim();
        var answeredFirst = false;
        // Holds the stop up until the answer has arrived, which it can't if the add-in stops first.
        using var registration = lifetime.ApplicationStopping.Register(() =>
        {
            answeredFirst = answered.Wait(TimeSpan.FromSeconds(10));
            stopping.TrySetResult();
        });

        await running.Client.ShutdownAsync(new ShutdownRequest(), cancellationToken: ct);
        answered.Set();

        await stopping.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
        Assert.True(answeredFirst);
    }

    [Fact]
    public async Task Only_registered_capabilities_are_served()
    {
        await using var running = await StartAsync(_ => { });
        var ct = TestContext.Current.CancellationToken;

        var capabilities = await new AisProvider.AisProviderClient(running.Channel)
            .GetCapabilitiesAsync(new GetAisCapabilitiesRequest(), cancellationToken: ct);
        var error = await Assert.ThrowsAsync<RpcException>(async () =>
            await new PositionProvider.PositionProviderClient(running.Channel)
                .GetCapabilitiesAsync(new GetPositionCapabilitiesRequest(), cancellationToken: ct));

        Assert.True(capabilities.SupportsAreaFilter);
        Assert.Equal(StatusCode.Unimplemented, error.StatusCode);
    }

    [Fact]
    public async Task Port_zero_listens_on_a_free_loopback_port()
    {
        var builder = AddinApplication.CreateBuilder(["--port", "0"], Identity);
        builder.AddCapability<EmptyAisProvider>(AddinCapabilities.AisProviderV1);
        await using var app = builder.Build();

        await app.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal(AddinTransport.Tcp, app.Environment.Transport);
        Assert.NotNull(app.Address);
        Assert.StartsWith("http://127.0.0.1:", app.Address, StringComparison.Ordinal);
        using var channel = GrpcChannel.ForAddress(app.Address);
        var manifest = await new AddinHost.AddinHostClient(channel).GetManifestAsync(new GetManifestRequest(), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("tests.app", manifest.Id);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Starting_with_nowhere_to_listen_fails()
    {
        var builder = new AddinApplicationBuilder([], Identity, _ => null);
        builder.AddCapability<EmptyAisProvider>(AddinCapabilities.AisProviderV1);
        await using var app = builder.Build();

        await Assert.ThrowsAsync<InvalidOperationException>(() => app.StartAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, await app.RunAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Build_needs_a_capability_and_a_valid_identity()
    {
        Assert.Throws<InvalidOperationException>(() => AddinApplication.CreateBuilder([], Identity).Build());

        var badId = AddinApplication.CreateBuilder([], Identity with { Id = "../escape" });
        badId.AddCapability<EmptyAisProvider>(AddinCapabilities.AisProviderV1);
        Assert.Throws<InvalidOperationException>(badId.Build);
    }

    [Fact]
    public void A_builder_takes_one_options_type_and_each_capability_once()
    {
        var builder = AddinApplication.CreateBuilder([], Identity);
        builder.AddOptions<TestOptions>();
        builder.AddCapability<EmptyAisProvider>(AddinCapabilities.AisProviderV1);

        Assert.Throws<InvalidOperationException>(() => builder.AddOptions<OpenOptions>());
        Assert.Throws<InvalidOperationException>(() => builder.AddCapability<EmptyAisProvider>(AddinCapabilities.AisProviderV1));
    }

    [Fact]
    public void The_data_directory_is_the_hosts_or_one_under_the_temporary_folder()
    {
        var fromHost = Path.Combine(Path.GetTempPath(), "s100-sdk-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var hosted = new AddinEnvironment("tests.app", AddinTransport.UnixSocket, name =>
                name == AddinCapabilities.DataDirectoryEnvironmentVariable ? fromHost : null);
            var byHand = new AddinEnvironment("tests.app", AddinTransport.Tcp, _ => null);

            Assert.Equal(fromHost, hosted.DataDirectory);
            Assert.True(Directory.Exists(fromHost));
            Assert.Equal(Path.Combine(Path.GetTempPath(), "s100-addins", "tests.app"), byHand.DataDirectory);
            Assert.True(Directory.Exists(byHand.DataDirectory));
        }
        finally
        {
            Directory.Delete(fromHost, recursive: true);
        }
    }

    [Theory]
    [InlineData(new[] { "--uds", "/tmp/a.sock" }, null, AddinTransport.UnixSocket, "/tmp/a.sock", 0)]
    [InlineData(new string[0], "/tmp/env.sock", AddinTransport.UnixSocket, "/tmp/env.sock", 0)]
    [InlineData(new[] { "--uds", "/tmp/a.sock", "--port", "5005" }, null, AddinTransport.Tcp, null, 5005)]
    public void The_listener_comes_from_the_command_line_then_the_environment(
        string[] args, string? environment, AddinTransport transport, string? socketPath, int port)
    {
        var listen = AddinListenOptions.Parse(args, name =>
            name == AddinCapabilities.UnixSocketEnvironmentVariable ? environment : null);

        Assert.Equal(new AddinListenOptions(transport, socketPath, port), listen);
    }

    [Fact]
    public void A_bad_port_is_refused()
    {
        Assert.Throws<ArgumentException>(() => AddinListenOptions.Parse(["--port", "99999"], _ => null));
        Assert.Null(AddinListenOptions.Parse([], _ => null));
    }

    private static ValidateConfigRequest Request(params (string Name, string Value)[] values)
    {
        var request = new ValidateConfigRequest();
        foreach (var (name, value) in values)
        {
            request.Config[name] = value;
        }

        return request;
    }

    private static async Task<RunningAddin> StartAsync(Action<AddinApplicationBuilder> configure)
    {
        // Short, so it fits the 104-byte limit of a socket path on macOS.
        var socketPath = Path.Combine(Path.GetTempPath(), "sdk-" + Guid.NewGuid().ToString("N")[..12] + ".sock");
        var builder = AddinApplication.CreateBuilder(["--uds", socketPath], Identity);
        builder.AddCapability<EmptyAisProvider>(AddinCapabilities.AisProviderV1);
        configure(builder);
        var app = builder.Build();
        await app.StartAsync(TestContext.Current.CancellationToken);
        Assert.Equal(socketPath, app.Address);
        var channel = AddinChannelFactory.CreateUnixSocketChannel(socketPath);
        return new RunningAddin(app, channel, socketPath);
    }

    private sealed class RunningAddin(AddinApplication app, GrpcChannel channel, string socketPath) : IAsyncDisposable
    {
        public AddinApplication App { get; } = app;

        public GrpcChannel Channel { get; } = channel;

        public AddinHost.AddinHostClient Client { get; } = new(channel);

        public async ValueTask DisposeAsync()
        {
            Channel.Dispose();
            await App.StopAsync(CancellationToken.None);
            await App.DisposeAsync();
            File.Delete(socketPath);
        }
    }

    private sealed class EmptyAisProvider : AisProvider.AisProviderBase
    {
        public override Task<AisProviderCapabilities> GetCapabilities(GetAisCapabilitiesRequest request, ServerCallContext context) =>
            Task.FromResult(new AisProviderCapabilities { SupportsAreaFilter = true });
    }

    private sealed class NoAwayStation : IValidateOptions<TestOptions>
    {
        public ValidateOptionsResult Validate(string? name, TestOptions options) =>
            options.Station == "away" ? ValidateOptionsResult.Fail("Station can't be away.") : ValidateOptionsResult.Success;
    }
}
