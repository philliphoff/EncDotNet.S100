using EncDotNet.S100.Addins.Ais;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.DynamicSources.Ais;

namespace EncDotNet.S100.Addins.Tests;

[Collection(SampleAddinCollection.Name)]
public sealed class AddinConnectionTests
{
    [Theory]
    [InlineData("https://boat-pi.example:50051", true)]
    [InlineData("http://localhost:50051", true)]
    [InlineData("http://127.0.0.1:50051", true)]
    [InlineData("http://[::1]:50051", true)]
    [InlineData("http://192.168.1.20:50051", false)]
    [InlineData("http://boat-pi.local:50051", false)]
    [InlineData("http://localhost.example.com:50051", false)]
    [InlineData("ftp://localhost", false)]
    public void Unencrypted_addresses_are_accepted_only_on_this_computer(string address, bool allowed)
    {
        var uri = new Uri(address);
        Assert.Equal(allowed, AddinChannelFactory.IsAllowedRemoteAddress(uri));
        if (allowed)
        {
            AddinChannelFactory.CreateRemoteChannel(uri).Dispose();
        }
        else
        {
            Assert.Throws<ArgumentException>(() => AddinChannelFactory.CreateRemoteChannel(uri));
        }
    }

    [Fact]
    public async Task An_unreachable_endpoint_reports_the_failure_and_the_next_try()
    {
        using var channel = AddinChannelFactory.CreateRemoteChannel(new Uri("http://127.0.0.1:1"));
        var source = new GrpcAisMessageSource(
            channel,
            new AisSourceMetadata { DisplayName = "Nothing there", Description = "Nothing there" },
            initialReconnectDelay: TimeSpan.FromMinutes(1),
            maxReconnectDelay: TimeSpan.FromMinutes(1));
        await using var subscription = source.Subscribe(new AisSubscriptionRequest());

        var failed = new TaskCompletionSource<AisConnectionStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check(object? sender, EventArgs e)
        {
            if (subscription.ConnectionStatus is { State: AisConnectionState.WaitingToRetry } status)
                failed.TrySetResult(status);
        }

        subscription.ConnectionStatusChanged += Check;
        subscription.Start();
        Check(null, EventArgs.Empty);
        var reported = await failed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.False(string.IsNullOrWhiteSpace(reported.Error));
        Assert.NotNull(reported.RetryAt);
        Assert.Equal(AisConnectionFailure.Unreachable, reported.Failure);
    }

    [Fact]
    public async Task An_add_in_that_cannot_start_is_faulted_with_the_reason()
    {
        await using var host = new OutOfProcAddinHost(new AddinManifestFile
        {
            Id = "missing",
            Version = "1.0.0",
            Executable = "no-such-add-in-executable",
            Capabilities = [AddinCapabilities.AisProviderV1],
        });

        await Assert.ThrowsAnyAsync<Exception>(() => host.StartAsync(TestContext.Current.CancellationToken));

        Assert.Equal(OutOfProcAddinState.Faulted, host.Status.State);
        Assert.False(string.IsNullOrWhiteSpace(host.Status.Error));
    }

    [Fact]
    public async Task Restarts_that_fail_are_counted_until_the_host_gives_up()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The add-in is a shell script.");
        var ct = TestContext.Current.CancellationToken;
        var directory = Directory.CreateTempSubdirectory("s100-addin-");
        try
        {
            // Runs the sample add-in once; every later start exits before READY.
            var script = Path.Combine(directory.FullName, "once.sh");
            File.WriteAllText(script, $$"""
                #!/bin/sh
                if [ -e "{{directory.FullName}}/ran" ]; then exit 3; fi
                touch "{{directory.FullName}}/ran"
                exec dotnet "{{OutOfProcGrpcAisAddinTests.FindSampleAddinDll()}}" "$@"
                """);
            await using var host = new OutOfProcAddinHost(
                new AddinManifestFile
                {
                    Id = "sample.ais.simulator",
                    Version = "1.0.0",
                    Executable = "/bin/sh",
                    Arguments = [script],
                    Capabilities = [AddinCapabilities.AisProviderV1],
                    Options = [new AddinManifestOption { Name = "ApiToken", Kind = SourceOptionKind.Secret }],
                },
                new OutOfProcAddinOptions
                {
                    MaxConsecutiveRestarts = 2,
                    InitialRestartBackoff = TimeSpan.FromMilliseconds(10),
                });
            var attempts = new List<int>();
            var faulted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            host.StatusChanged += (_, _) =>
            {
                if (host.Status.State == OutOfProcAddinState.Restarting)
                    attempts.Add(host.Status.RestartAttempt);
                if (host.Status.State == OutOfProcAddinState.Faulted)
                    faulted.TrySetResult();
            };
            await host.StartAsync(ct);

            // Ask the process itself to exit, which the host didn't request.
            var channel = host.Channel;
            Assert.NotNull(channel);
            await new Protocol.V1.AddinHost.AddinHostClient(channel)
                .ShutdownAsync(new Protocol.V1.ShutdownRequest(), cancellationToken: ct);

            await faulted.Task.WaitAsync(SampleAddinCollection.WaitTimeout, ct);
            Assert.Equal([1, 2], attempts);
            Assert.Equal(2, host.Status.RestartAttempt);
            Assert.Equal(2, host.Status.MaxRestartAttempts);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(600, 2)]
    public async Task Restarts_stop_counting_once_the_add_in_has_run_long_enough(int stableSeconds, int secondAttempt)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = new OutOfProcAddinHost(
            new AddinManifestFile
            {
                Id = "sample.ais.simulator",
                Version = "1.0.0",
                Executable = "dotnet",
                Arguments = [OutOfProcGrpcAisAddinTests.FindSampleAddinDll()],
                Capabilities = [AddinCapabilities.AisProviderV1],
                Options = [new AddinManifestOption { Name = "ApiToken", Kind = SourceOptionKind.Secret }],
            },
            new OutOfProcAddinOptions
            {
                InitialRestartBackoff = TimeSpan.FromMilliseconds(10),
                StableAfter = TimeSpan.FromSeconds(stableSeconds),
                // A start that times out counts as another restart, and one took over 15 seconds
                // on the Windows ARM CI runner. This test is about the count, not the limit.
                StartupTimeout = SampleAddinWarmup.FirstStartTimeout,
            });
        await host.StartAsync(ct);

        Assert.Equal(1, await ExitAndRestartAsync());
        Assert.Equal(secondAttempt, await ExitAndRestartAsync());

        async Task<int> ExitAndRestartAsync()
        {
            var restarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnRestarted(object? sender, Grpc.Net.Client.GrpcChannel channel) => restarted.TrySetResult();
            host.Restarted += OnRestarted;
            Assert.NotNull(host.Channel);
            await new Protocol.V1.AddinHost.AddinHostClient(host.Channel)
                .ShutdownAsync(new Protocol.V1.ShutdownRequest(), cancellationToken: ct);
            await restarted.Task.WaitAsync(SampleAddinWarmup.FirstStartTimeout + TimeSpan.FromSeconds(15), ct);
            host.Restarted -= OnRestarted;
            return host.ConsecutiveRestarts;
        }
    }
}
