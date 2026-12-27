using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Position;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Position;

namespace EncDotNet.S100.Addins.Tests;

[Collection(SampleAddinCollection.Name)]
public sealed class OutOfProcGrpcPositionAddinTests
{
    [Fact]
    public async Task DualCapabilityAddin_SharesOneProcessAcrossAisAndPositionLeasesAndStreamsIntoAggregator()
    {
        var ct = TestContext.Current.CancellationToken;
        var sampleDll = OutOfProcGrpcAisAddinTests.FindSampleAddinDll();
        var tempDir = Path.Combine(Path.GetTempPath(), $"s100-pos-addin-{Guid.NewGuid():N}");
        var addinDir = Path.Combine(tempDir, "dual-sample");
        Directory.CreateDirectory(addinDir);

        try
        {
            WriteManifest(addinDir, sampleDll, [AddinCapabilities.AisProviderV1, AddinCapabilities.PositionProviderV1], "--enable-position");

            var trustStore = new JsonAddinTrustStore(Path.Combine(tempDir, "trust.json"));
            await using var manager = new AddinHostManager(
                () => [tempDir],
                trustStore,
                UnverifiedAddinVerifier.Instance,
                SampleAddinCollection.HostOptions);

            manager.Refresh();
            var discovered = Assert.Single(manager.GetByCapability(AddinCapabilities.PositionProviderV1));
            Assert.Equal("sample.ais.simulator", discovered.Id);
            manager.Allow(discovered.Id);

            await using var aisLease = await manager.AcquireAsync(discovered.Id, AddinCapabilities.AisProviderV1, ct);
            await using var posLease = await manager.AcquireAsync(discovered.Id, AddinCapabilities.PositionProviderV1, ct);

            // Both capabilities share the exact same supervised child process!
            Assert.Same(aisLease.Host, posLease.Host);
            Assert.True(PositionEndpointProbe.IsPositionProvider(posLease.RuntimeManifest));

            var source = new GrpcPositionSource(
                posLease.Host,
                new Dictionary<string, string> { ["IntervalMs"] = "40" });

            // One-shot unary query succeeds directly.
            var oneShot = await source.GetCurrentPositionAsync(cancellationToken: ct);
            Assert.NotNull(oneShot);
            Assert.Equal(47.6100, oneShot.Latitude, 4);
            Assert.Equal(PositionFixQuality.Differential, oneShot.Quality);
            Assert.Equal(1.8, oneShot.HorizontalAccuracy!.Value.TotalMetres, 4);
            Assert.Equal(12, oneShot.SatellitesInUse);

            // Streaming fixes flow cleanly into AggregatedPositionProvider.
            var gotFix = new TaskCompletionSource<PositionFix>(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var aggregate = new AggregatedPositionProvider(
                [new PositionProviderEntry { ProviderId = discovered.Id, Source = source, Priority = 50, StandbyMode = PositionStandbyMode.WakeOnFailover }]);
            aggregate.FixReceived += (_, fix) => gotFix.TrySetResult(fix);

            var streamed = await gotFix.Task.WaitAsync(SampleAddinCollection.WaitTimeout, ct);
            Assert.Equal(discovered.Id, streamed.ProviderId);

            // Its fixes are Differential; the add-in says that they're made up.
            Assert.Equal(DynamicSourceKind.Simulated, Assert.Single(aggregate.ProviderStatuses).Kind);
            Assert.Equal(90.0, streamed.CourseOverGround!.Value.TotalDegrees, 4);
            Assert.Equal(10.2, streamed.SpeedOverGround!.Value.TotalKnots, 4);
            Assert.Equal(91.5, streamed.Heading!.Value.TotalDegrees, 4);
            Assert.Equal(1.2, streamed.RateOfTurnDegPerMin!.Value, 4);
        }
        finally
        {
            try
            {
                TestFolders.Delete(tempDir);
            }
            catch (IOException)
            {
                // Best-effort cleanup.
            }
        }
    }

    [Fact]
    public async Task GetCurrentPositionAsync_FallsBackToStreamWhenUnaryRpcIsUnimplemented()
    {
        var ct = TestContext.Current.CancellationToken;
        var sampleDll = OutOfProcGrpcAisAddinTests.FindSampleAddinDll();
        var tempDir = Path.Combine(Path.GetTempPath(), $"s100-pos-fallback-{Guid.NewGuid():N}");
        var addinDir = Path.Combine(tempDir, "pos-only");
        Directory.CreateDirectory(addinDir);

        try
        {
            WriteManifest(addinDir, sampleDll, [AddinCapabilities.PositionProviderV1], "--position-only", "--no-unary-position");
            var manifestFile = Assert.Single(AddinDiscovery.Discover([tempDir], AddinCapabilities.PositionProviderV1));

            await using var host = new OutOfProcAddinHost(manifestFile, SampleAddinCollection.HostOptions);
            await host.StartAsync(ct);

            var source = new GrpcPositionSource(host, new Dictionary<string, string> { ["IntervalMs"] = "30" });
            var fix = await source.GetCurrentPositionAsync(cancellationToken: ct);
            Assert.NotNull(fix);
            Assert.Equal(PositionFixQuality.Differential, fix.Quality);
            Assert.Equal(91.5, fix.Heading!.Value.TotalDegrees, 4);
        }
        finally
        {
            try
            {
                TestFolders.Delete(tempDir);
            }
            catch (IOException)
            {
                // Best-effort cleanup.
            }
        }
    }

    [Fact]
    public void PositionEndpointProbe_IsPositionProvider_ChecksProtocolVersionAndCapability()
    {
        var valid = new AddinManifest
        {
            Id = "acme.pos",
            ProtocolVersion = AddinCapabilities.CurrentProtocolVersion,
        };
        valid.Capabilities.Add(AddinCapabilities.PositionProviderV1);
        Assert.True(PositionEndpointProbe.IsPositionProvider(valid));

        var aisOnly = new AddinManifest
        {
            Id = "acme.ais",
            ProtocolVersion = AddinCapabilities.CurrentProtocolVersion,
        };
        aisOnly.Capabilities.Add(AddinCapabilities.AisProviderV1);
        Assert.False(PositionEndpointProbe.IsPositionProvider(aisOnly));

        var wrongVersion = new AddinManifest
        {
            Id = "acme.pos",
            ProtocolVersion = AddinCapabilities.CurrentProtocolVersion + 1,
        };
        wrongVersion.Capabilities.Add(AddinCapabilities.PositionProviderV1);
        Assert.False(PositionEndpointProbe.IsPositionProvider(wrongVersion));
    }

    private static void WriteManifest(
        string addinDir,
        string sampleDll,
        IReadOnlyList<string> capabilities,
        params string[] extraFlags)
    {
        var argsList = new List<string> { sampleDll.Replace("\\", "\\\\") };
        argsList.AddRange(extraFlags);
        var argsJson = string.Join(", ", argsList.Select(a => $"\"{a}\""));
        var capsJson = string.Join(", ", capabilities.Select(c => $"\"{c}\""));

        var manifestJson = $$"""
            {
              "id": "sample.ais.simulator",
              "version": "1.0.0",
              "publisher": "SoundCharts Sample",
              "displayName": "Sample Out-of-Proc AIS Simulator",
              "executable": "dotnet",
              "arguments": [{{argsJson}}],
              "capabilities": [{{capsJson}}],
              "options": [
                { "name": "IntervalMs", "label": "Update interval (ms)", "kind": "integer", "defaultValue": "200" },
                { "name": "ApiToken", "label": "Optional token", "kind": "secret" }
              ]
            }
            """;
        File.WriteAllText(Path.Combine(addinDir, "addin.json"), manifestJson);
    }
}
