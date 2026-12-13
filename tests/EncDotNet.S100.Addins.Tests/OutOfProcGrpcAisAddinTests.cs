using EncDotNet.S100.Addins.Ais;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Addins.Tests;

[Collection(SampleAddinCollection.Name)]
public sealed class OutOfProcGrpcAisAddinTests
{
    internal static string FindSampleAddinDll()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "EncDotNet.S100.slnx")))
            {
                foreach (var config in new[] { "Debug", "Release" })
                {
                    var candidate = Path.Combine(
                        dir.FullName,
                        "tools",
                        "EncDotNet.S100.Addins.Ais.Sample",
                        "bin",
                        config,
                        "net10.0",
                        "EncDotNet.S100.Addins.Ais.Sample.dll");
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
        }

        throw new FileNotFoundException("Could not locate built EncDotNet.S100.Addins.Ais.Sample.dll.");
    }

    [Fact]
    public async Task OutOfProcAddinHost_launches_sample_over_uds_streams_into_AggregatedAisFeatureSource_and_filters_area()
    {
        var ct = TestContext.Current.CancellationToken;
        var sampleDll = FindSampleAddinDll();
        var tempDir = Path.Combine(Path.GetTempPath(), $"s100-addin-e2e-{Guid.NewGuid():N}");
        var addinDir = Path.Combine(tempDir, "sample-ais");
        Directory.CreateDirectory(addinDir);

        try
        {
            var manifestJson = $$"""
                {
                  "id": "sample.ais.simulator",
                  "version": "1.0.0",
                  "publisher": "SoundCharts Sample",
                  "displayName": "Sample Out-of-Proc AIS Simulator",
                  "executable": "dotnet",
                  "arguments": ["{{sampleDll.Replace("\\", "\\\\")}}"],
                  "capabilities": ["{{AddinCapabilities.AisProviderV1}}"],
                  "options": [
                    { "name": "IntervalMs", "label": "Update interval (ms)", "kind": "integer", "defaultValue": "200" },
                    { "name": "ApiToken", "label": "Optional token", "kind": "secret" }
                  ]
                }
                """;
            File.WriteAllText(Path.Combine(addinDir, "addin.json"), manifestJson);

            var manifestFile = Assert.Single(AddinDiscovery.Discover([tempDir], AddinCapabilities.AisProviderV1));
            Assert.Equal("sample.ais.simulator", manifestFile.Id);
            Assert.Equal("1.0.0", manifestFile.Version);

            await using var host = new OutOfProcAddinHost(manifestFile);
            Assert.True(AisEndpointProbe.IsAisProvider(await host.StartAsync(ct)));
            var entry = new AisProviderEntry
            {
                ProviderId = manifestFile.Id,
                MessageSource = new GrpcAisMessageSource(host, new Dictionary<string, string> { ["IntervalMs"] = "50" }),
                Priority = 80,
            };
            Assert.True(host.IsRunning);
            Assert.NotNull(host.RuntimeManifest);
            Assert.Equal("Sample Out-of-Proc AIS Simulator", host.RuntimeManifest!.DisplayName);

            var health = await host.CheckHealthAsync(ct);
            Assert.Equal(ServingStatus.Serving, health.Status);

            var validConfig = await host.ValidateConfigAsync(new Dictionary<string, string> { ["IntervalMs"] = "50" }, ct);
            Assert.True(validConfig.IsValid);
            var invalidConfig = await host.ValidateConfigAsync(new Dictionary<string, string> { ["IntervalMs"] = "2" }, ct);
            Assert.False(invalidConfig.IsValid);

            // Feed the out-of-proc gRPC add-in directly into AggregatedAisFeatureSource!
            await using var aggregate = new AggregatedAisFeatureSource(
                "ais",
                providers: [entry],
                request: new AisSubscriptionRequest());

            var gotBothVessels = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            aggregate.Changed += (_, _) =>
            {
                var features = aggregate.CurrentFeatures;
                if (features.Any(f => f.Id == "ais:366900001" && f.Attributes.ContainsKey("vesselName"))
                    && features.Any(f => f.Id == "ais:366900002"))
                {
                    gotBothVessels.TrySetResult();
                }
            };

            await gotBothVessels.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

            var puget = aggregate.CurrentFeatures.Single(f => f.Id == "ais:366900001");
            Assert.Equal("PUGET SOUND SAMPLE", puget.Attributes["vesselName"]);
            Assert.Equal("sample.ais.simulator", puget.Attributes["lastSource"]);

            // Narrow spatial filter to Puget Sound only; SF Bay vessel 366900002 stops updating.
            aggregate.UpdateArea(new BoundingBox(47.0, -123.0, 48.0, -122.0));
            await Task.Delay(250, ct);
            var sfBefore = aggregate.CurrentFeatures.Single(f => f.Id == "ais:366900002").LastUpdated;
            var pugetBefore = aggregate.CurrentFeatures.Single(f => f.Id == "ais:366900001").LastUpdated;

            await Task.Delay(350, ct);
            var sfAfter = aggregate.CurrentFeatures.Single(f => f.Id == "ais:366900002").LastUpdated;
            var pugetAfter = aggregate.CurrentFeatures.Single(f => f.Id == "ais:366900001").LastUpdated;

            Assert.True(pugetAfter > pugetBefore, "Puget Sound vessel should keep receiving updates.");
            Assert.Equal(sfBefore, sfAfter);

            // Two separate areas: both vessels update again.
            aggregate.UpdateAreas([new BoundingBox(47.0, -123.0, 48.0, -122.0), new BoundingBox(37.0, -123.0, 38.5, -122.0)]);
            await Task.Delay(350, ct);
            Assert.True(aggregate.CurrentFeatures.Single(f => f.Id == "ais:366900002").LastUpdated > sfAfter);

            var socketPath = host.SocketPath;
            await host.DisposeAsync();
            Assert.False(host.IsRunning);
            if (socketPath is not null)
            {
                Assert.False(File.Exists(socketPath));
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task OutOfProcAddinHost_restarts_crashed_addin_and_GrpcAisMessageSource_resumes_streaming()
    {
        var ct = TestContext.Current.CancellationToken;
        var sampleDll = FindSampleAddinDll();
        var manifest = new AddinManifestFile
        {
            Id = "sample.ais.simulator",
            Version = "1.0.0",
            DisplayName = "Crash Test AIS Add-in",
            Executable = "dotnet",
            Arguments = [sampleDll],
            Capabilities = [AddinCapabilities.AisProviderV1],
            Options = [new AddinManifestOption { Name = "ApiToken", Kind = SourceOptionKind.Secret }],
        };

        await using var host = new OutOfProcAddinHost(
            manifest,
            new OutOfProcAddinOptions
            {
                InitialRestartBackoff = TimeSpan.FromMilliseconds(100),
                MaxConsecutiveRestarts = 3,
            });

        await host.StartAsync(ct);

        var source = new GrpcAisMessageSource(
            host,
            new Dictionary<string, string> { ["IntervalMs"] = "50" },
            initialReconnectDelay: TimeSpan.FromMilliseconds(100));

        await using var subscription = source.Subscribe(new AisSubscriptionRequest());

        var firstBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var postRestartBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var restarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var restartedFlag = 0;
        host.Restarted += (_, _) =>
        {
            Volatile.Write(ref restartedFlag, 1);
            restarted.TrySetResult();
        };

        subscription.PositionReportReceived += (_, _) =>
        {
            firstBatch.TrySetResult();
            if (Volatile.Read(ref restartedFlag) == 1)
            {
                postRestartBatch.TrySetResult();
            }
        };

        await firstBatch.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

        // Simulate an abrupt add-in crash by sending Shutdown directly without telling the host supervisor.
        var hostClient = new AddinHost.AddinHostClient(host.Channel!);
        await hostClient.ShutdownAsync(new ShutdownRequest(), cancellationToken: ct);

        await restarted.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
        Assert.True(host.ConsecutiveRestarts >= 1);

        // GrpcAisMessageSource transparently reconnects to the restarted UDS channel and resumes streaming!
        await postRestartBatch.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
    }
}
