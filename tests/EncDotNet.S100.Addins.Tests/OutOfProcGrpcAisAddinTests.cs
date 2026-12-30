using EncDotNet.S100.Addins.Ais;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Addins.Tests;

[Collection(SampleAddinCollection.Name)]
public sealed class OutOfProcGrpcAisAddinTests
{
    internal static string FindSampleAddinDll(string sample = "EncDotNet.S100.Addins.Ais.Sample")
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "EncDotNet.S100.slnx")))
            {
                // The sample built with this test's configuration first, so a stale build of
                // the other one isn't picked up.
                var own = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    ? "Release"
                    : "Debug";
                foreach (var config in new[] { own, own == "Release" ? "Debug" : "Release" })
                {
                    var candidate = Path.Combine(
                        dir.FullName,
                        "tools",
                        sample,
                        "bin",
                        config,
                        "net10.0",
                        sample + ".dll");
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

            await using var host = new OutOfProcAddinHost(manifestFile, SampleAddinCollection.HostOptions);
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

            // Each check waits for batches rather than for a time, which a slow computer can't meet.
            await WaitUntilAsync(
                aggregate,
                () => aggregate.CurrentFeatures.Any(f => f.Id == "ais:366900001" && f.Attributes.ContainsKey("vesselName"))
                    && aggregate.CurrentFeatures.Any(f => f.Id == "ais:366900002"),
                ct);

            var puget = aggregate.CurrentFeatures.Single(f => f.Id == "ais:366900001");
            Assert.Equal("PUGET SOUND SAMPLE", puget.Attributes["vesselName"]);
            Assert.Equal("sample.ais.simulator", puget.Attributes["lastSource"]);

            // Narrow spatial filter to Puget Sound only; SF Bay vessel 366900002 stops updating.
            // Batches sent before the add-in reads the new area still carry it, so
            // wait until the Puget Sound vessel has updated several times in a row
            // while the SF Bay vessel hasn't.
            aggregate.UpdateArea(new BoundingBox(47.0, -123.0, 48.0, -122.0));
            const int updatesWithoutSf = 5;
            var sfLast = LastUpdated(aggregate, "ais:366900002");
            var pugetLast = LastUpdated(aggregate, "ais:366900001");
            var pugetOnly = 0;
            await WaitUntilAsync(
                aggregate,
                () =>
                {
                    var sf = LastUpdated(aggregate, "ais:366900002");
                    var pugetNow = LastUpdated(aggregate, "ais:366900001");
                    if (sf != sfLast)
                    {
                        pugetOnly = 0;
                    }
                    else if (pugetNow != pugetLast)
                    {
                        pugetOnly++;
                    }

                    (sfLast, pugetLast) = (sf, pugetNow);
                    return pugetOnly >= updatesWithoutSf;
                },
                ct);
            var sfAfter = LastUpdated(aggregate, "ais:366900002");

            // Two separate areas: both vessels update again.
            aggregate.UpdateAreas([new BoundingBox(47.0, -123.0, 48.0, -122.0), new BoundingBox(37.0, -123.0, 38.5, -122.0)]);
            await WaitUntilAsync(aggregate, () => LastUpdated(aggregate, "ais:366900002") > sfAfter, ct);

            // Live MMSI filter update sends AisUpdateMmsisCommand over the gRPC stream.
            var channel = host.Channel;
            Assert.NotNull(channel);
            var capabilities = await new EncDotNet.S100.Addins.Protocol.Ais.V1.AisProvider.AisProviderClient(channel)
                .GetCapabilitiesAsync(new EncDotNet.S100.Addins.Protocol.Ais.V1.GetAisCapabilitiesRequest(), cancellationToken: ct);
            Assert.True(capabilities.SupportsLiveMmsiUpdate);

            await using var mmsiSub = entry.MessageSource.Subscribe(new AisSubscriptionRequest { Mmsis = [366900001u] });
            var sawFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var sawSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            mmsiSub.PositionReportReceived += (_, report) =>
            {
                if (report.Mmsi == 366900001u)
                {
                    sawFirst.TrySetResult();
                }
                else if (report.Mmsi == 366900002u)
                {
                    sawSecond.TrySetResult();
                }
            };
            mmsiSub.Start();

            await sawFirst.Task.WaitAsync(SampleAddinCollection.WaitTimeout, ct);
            Assert.False(sawSecond.Task.IsCompleted);

            Assert.True(mmsiSub.TryUpdateMmsis([366900002u]));
            Assert.Equal([366900002u], mmsiSub.ActiveRequest.Mmsis);
            await sawSecond.Task.WaitAsync(SampleAddinCollection.WaitTimeout, ct);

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
                TestFolders.Delete(tempDir);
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
            SampleAddinCollection.HostOptions with
            {
                InitialRestartBackoff = TimeSpan.FromMilliseconds(100),
                MaxConsecutiveRestarts = 3,
            });

        await host.StartAsync(ct);

        var source = new GrpcAisMessageSource(
            host,
            new Dictionary<string, string> { ["IntervalMs"] = "50" },
            initialReconnectDelay: TimeSpan.FromMilliseconds(100));
        Assert.Equal(DynamicSourceKind.Live, source.Metadata.Kind);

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

        subscription.Start();
        await firstBatch.Task.WaitAsync(SampleAddinCollection.WaitTimeout, ct);
        Assert.Equal(DynamicSourceKind.Simulated, source.Metadata.Kind);

        // Simulate an abrupt add-in crash by sending Shutdown directly without telling the host supervisor.
        Assert.NotNull(host.Channel);
        await SampleAddinCollection.ExitAsync(host.Channel, ct);

        await restarted.Task.WaitAsync(SampleAddinCollection.WaitTimeout, ct);
        Assert.True(host.ConsecutiveRestarts >= 1);

        // GrpcAisMessageSource transparently reconnects to the restarted UDS channel and resumes streaming!
        await postRestartBatch.Task.WaitAsync(SampleAddinCollection.WaitTimeout, ct);
    }

    private static DateTimeOffset LastUpdated(AggregatedAisFeatureSource aggregate, string id) =>
        aggregate.CurrentFeatures.Single(f => f.Id == id).LastUpdated;

    /// <summary>Waits until <paramref name="condition"/> holds, checking it after each change.</summary>
    private static async Task WaitUntilAsync(AggregatedAisFeatureSource aggregate, Func<bool> condition, CancellationToken ct)
    {
        var gate = new Lock();
        var met = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check()
        {
            lock (gate)
            {
                if (!met.Task.IsCompleted && condition())
                {
                    met.TrySetResult();
                }
            }
        }

        void OnChanged(object? sender, DynamicFeaturesChanged e) => Check();
        aggregate.Changed += OnChanged;
        try
        {
            Check();
            await met.Task.WaitAsync(SampleAddinCollection.WaitTimeout, ct);
        }
        finally
        {
            aggregate.Changed -= OnChanged;
        }
    }
}
