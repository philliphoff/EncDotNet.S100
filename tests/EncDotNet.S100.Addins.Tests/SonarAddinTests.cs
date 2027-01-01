using System.Diagnostics;
using System.Text.Json;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Sonar.V1;
using EncDotNet.S100.Addins.Sonar;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.DynamicSources.Sonar.Transport;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Addins.Tests;

/// <summary>The sample sonar add-in, read from its own process, and the rules for what it sends.</summary>
[Collection(SampleAddinCollection.Name)]
public sealed class SonarAddinTests : IAsyncLifetime
{
    private const string Id = "sample.sonar.seabed";

    private static readonly SonarReconnectOptions Quick = new()
    {
        ReconnectDelay = TimeSpan.FromMilliseconds(50),
        MaximumReconnectDelay = TimeSpan.FromMilliseconds(200),
    };

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"s100-sonar-addin-{Guid.NewGuid():N}");
    private readonly CancellationTokenSource _stop = new(SampleAddinCollection.WaitTimeout);
    private AddinHostManager? _addins;

    public ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(_folder);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_addins is not null)
            await _addins.DisposeAsync();
        _stop.Dispose();
        TestFolders.Delete(_folder);
    }

    [Fact]
    public async Task Addin_SendsPingsThatThePipelinePlaces()
    {
        var addins = Install();
        addins.Allow(Id);
        SonarProviderCapabilities? capabilities = null;
        var source = Source(addins, DynamicSourceKind.Simulated, c => capabilities = c);
        var poses = new SonarPoseHistory(new SonarPoseHistoryOptions { Retention = null });
        var start = DateTimeOffset.UtcNow;
        for (var second = -2; second < SampleAddinCollection.WaitTimeout.TotalSeconds; second++)
        {
            poses.AddPosition(start.AddSeconds(second), new GeoPosition(47.6, -122.4));
            poses.AddHeading(start.AddSeconds(second), Angle.FromDegrees(90));
        }

        var placed = new TaskCompletionSource<SonarPing>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        var pipeline = new SonarIngestPipeline(source, poses, new SonarTransducerOffsets(), p => placed.TrySetResult(p), TimeProvider.System);
        var run = pipeline.RunAsync(stop.Token);
        var ping = await placed.Task.WaitAsync(_stop.Token);

        Assert.Equal("Sample sonar", capabilities?.Model);
        Assert.Equal(Id, ping.SourceId);
        Assert.Equal(90, ping.Pose.Heading.TotalDegrees, 6);
        Assert.InRange(ping.Pose.TimestampUtc, start, start + SampleAddinCollection.WaitTimeout);
        Assert.Contains(ping.Returns, r => r is { DepthBelowTransducerMetres: 8, UncertaintyMetres: float.NaN, Confidence: 1 });
        Assert.Contains(ping.Returns, r => r.DepthBelowTransducerMetres == 4 && Math.Abs(r.ForwardMetres - 80) <= 12);
        Assert.Equal(SonarConnectionState.Connected, pipeline.Status.Source.State);
        Assert.Equal(1, addins.Get(Id)?.ActiveLeases);

        await stop.CancelAsync();
        await run;
        Assert.Equal(0, addins.Get(Id)?.ActiveLeases);
    }

    [Fact]
    public async Task Addin_IsNotStartedUntilItIsAllowed()
    {
        var addins = Install();
        var subscription = Source(addins, DynamicSourceKind.Simulated).Subscribe();
        var read = FirstPing(subscription);
        await Until(() => subscription.Status.State == SonarConnectionState.Waiting);
        Assert.Equal(AddinErrors.NeedsReview, subscription.Status.Error?.Code);
        Assert.False(addins.Get(Id)?.IsRunning);

        addins.Allow(Id);
        Assert.NotNull(await read);
    }

    [Theory]
    [InlineData(true, DynamicSourceKind.Live, "made up")]
    [InlineData(false, DynamicSourceKind.Simulated, "real")]
    public async Task MadeUpAndRealPings_AreNeverTakenForEachOther(bool isSimulated, DynamicSourceKind usedAs, string error)
    {
        var addins = Install(isSimulated ? [] : ["--as-live"]);
        addins.Allow(Id);
        bool? reported = null;
        var subscription = Source(addins, usedAs, c => reported = c.IsSimulated).Subscribe();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        var read = FirstPing(subscription, stop.Token);
        await Until(() => subscription.Status.State == SonarConnectionState.Waiting);

        Assert.Contains(error, subscription.Status.Error?.ToString(), StringComparison.Ordinal);
        Assert.Equal(isSimulated, reported);
        Assert.Equal(0, subscription.Status.MessagesReceived);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
    }

    [Fact]
    public async Task Addin_SaysWhyItsSonarFails()
    {
        var addins = Install(["--fail"]);
        addins.Allow(Id);
        var subscription = Source(addins, DynamicSourceKind.Simulated).Subscribe();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        var read = FirstPing(subscription, stop.Token);
        await Until(() => subscription.Status.State == SonarConnectionState.Waiting);

        Assert.Equal(ConnectionErrors.ReportedBySource, subscription.Status.Error?.Code);
        Assert.Equal("The sonar is switched off.", subscription.Status.Error?.Detail);
        Assert.True(addins.Get(Id)?.IsRunning);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
    }

    [Fact]
    public async Task Addin_ThatStops_IsStartedAgain()
    {
        var addins = Install(["--motion"]);
        addins.Allow(Id);
        var pings = Source(addins, DynamicSourceKind.Simulated).Subscribe().ReadPingsAsync(_stop.Token).GetAsyncEnumerator(_stop.Token);
        await using (pings)
        {
            Assert.True(await pings.MoveNextAsync());
            Assert.Equal(new SonarPingMotion(Angle.FromDegrees(2), Angle.FromDegrees(-3), 0.4), pings.Current.Motion);

            // Blocking it stops its process.
            await addins.DenyAsync(Id, _stop.Token);
            addins.Allow(Id);
            var again = DateTimeOffset.UtcNow;
            do
            {
                Assert.True(await pings.MoveNextAsync());
            }
            while (pings.Current.TimestampUtc < again);
        }
    }

    [Fact]
    public async Task Endpoint_IsProbedAndRead()
    {
        using var endpoint = await Endpoint.StartAsync(_stop.Token);
        var probe = await SonarEndpointProbe.TryAsync(endpoint.Address, SampleAddinCollection.WaitTimeout, _stop.Token);
        Assert.Null(probe.Error);
        Assert.Equal(Id, probe.Manifest?.Id);
        Assert.True(probe.Capabilities?.IsSimulated);
        Assert.True(probe.Capabilities?.IsMotionCompensated);

        var source = GrpcSonarSource.ForEndpoint(
            endpoint.Address,
            new SonarSourceMetadata { Id = "remote", DisplayName = "Remote", Kind = DynamicSourceKind.Simulated },
            new Dictionary<string, string> { ["IntervalMs"] = "20" },
            TimeProvider.System,
            options: Quick);
        var ping = await FirstPing(source.Subscribe());

        // The returns are level already.
        Assert.Equal(new SonarPingMotion(Angle.Zero, Angle.Zero, 0.4), ping?.Motion);
    }

    [Fact]
    public async Task Endpoint_ThatIsNotThere_IsReported()
    {
        // Port 1 is never a sonar.
        var probe = await SonarEndpointProbe.TryAsync(new Uri("http://localhost:1"), SampleAddinCollection.WaitTimeout, _stop.Token);
        Assert.Null(probe.Manifest);
        Assert.Equal(ConnectionErrors.Unreachable, probe.Error?.Code);
        Assert.DoesNotContain("StatusCode", probe.Error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Endpoint_OnAnotherComputer_NeedsHttps() =>
        Assert.Throws<ArgumentException>(() => GrpcSonarSource.ForEndpoint(
            new Uri("http://example.com"),
            new SonarSourceMetadata { Id = "remote", DisplayName = "Remote", Kind = DynamicSourceKind.Live },
            new Dictionary<string, string>(),
            TimeProvider.System));

    [Fact]
    public void Decode_KeepsWhatTheSonarSent()
    {
        var ping = Ping();
        ping.UncertaintyMetres.AddRange([0.1f, 0.2f]);
        ping.Confidence.AddRange([0.5f, 1]);
        ping.IsInWaterTarget.AddRange([false, true]);

        var decoded = GrpcSonarSource.Decode(ping, isMotionCompensated: false);

        Assert.NotNull(decoded);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddMicroseconds(1_234_567), decoded.TimestampUtc);
        Assert.Equal((100, 90), (decoded.MaxRangeMetres, decoded.HorizontalFieldOfViewDegrees));
        Assert.Equal([new SonarBeamReturn(10, -1, 5, 0.1f, 0.5f), new SonarBeamReturn(20, 2, 6, 0.2f, 1, true)], decoded.Returns);
        Assert.Null(decoded.Motion);
    }

    [Fact]
    public void Decode_LeavesOutReturnsThatAreNotNumbers()
    {
        var ping = Ping();
        ping.DepthMetres[0] = float.NaN;
        Assert.Equal(20, Assert.Single(GrpcSonarSource.Decode(ping, isMotionCompensated: false)?.Returns ?? []).ForwardMetres);
    }

    [Fact]
    public void Decode_RejectsAPingThatMakesNoSense()
    {
        Assert.Null(Changed(static p => p.DepthMetres.Add(1)));
        Assert.Null(Changed(static p => p.Confidence.Add(1)));
        Assert.Null(Changed(static p => p.MaxRangeMetres = 0));
        Assert.Null(Changed(static p => p.SectorWidthDeg = 361));
        Assert.Null(Changed(static p => p.TimestampUnixUs = 0));
        Assert.Null(Changed(static p => p.TimestampUnixUs = long.MaxValue));
        Assert.Null(Changed(static p => p.Motion = new SonarMotionProto { HeaveMetres = double.NaN }));

        static DecodedSonarPing? Changed(Action<SonarPingProto> change)
        {
            var ping = Ping();
            change(ping);
            return GrpcSonarSource.Decode(ping, isMotionCompensated: false);
        }
    }

    private static SonarPingProto Ping() => new()
    {
        TimestampUnixUs = 1_234_567,
        MaxRangeMetres = 100,
        SectorWidthDeg = 90,
        ForwardMetres = { 10, 20 },
        StarboardMetres = { -1, 2 },
        DepthMetres = { 5, 6 },
    };

    private static GrpcSonarSource Source(AddinHostManager addins, DynamicSourceKind kind, Action<SonarProviderCapabilities>? onCapabilities = null) =>
        GrpcSonarSource.ForAddin(
            addins,
            Id,
            new SonarSourceMetadata { Id = Id, DisplayName = "Sample", Kind = kind },
            static _ => new Dictionary<string, string> { ["DepthMetres"] = "8", ["IntervalMs"] = "20" },
            TimeProvider.System,
            onCapabilities,
            Quick);

    private static string SampleDll() => OutOfProcGrpcAisAddinTests.FindSampleAddinDll("EncDotNet.S100.Addins.Sonar.Sample");

    private AddinHostManager Install(string[]? flags = null)
    {
        var folder = Path.Combine(_folder, "addins", "sonar");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, AddinDiscovery.ManifestFileName), JsonSerializer.Serialize(new
        {
            id = Id,
            version = "1.0.0",
            displayName = "Sample sonar",
            executable = "dotnet",
            arguments = (string[])[SampleDll(), .. flags ?? []],
            capabilities = (string[])[AddinCapabilities.SonarProviderV1],
        }));
        _addins = new AddinHostManager(
            () => [Path.Combine(_folder, "addins")],
            new JsonAddinTrustStore(Path.Combine(_folder, "trust.json")),
            UnverifiedAddinVerifier.Instance,
            SampleAddinCollection.HostOptions);
        _addins.Refresh();
        return _addins;
    }

    private async Task<DecodedSonarPing?> FirstPing(ISonarSubscription subscription, CancellationToken? cancellationToken = null)
    {
        await foreach (var ping in subscription.ReadPingsAsync(cancellationToken ?? _stop.Token))
            return ping;
        return null;
    }

    private async Task Until(Func<bool> done)
    {
        while (!done())
            await Task.Delay(10, _stop.Token);
    }

    /// <summary>The sample, listening on a port of this computer.</summary>
    private sealed class Endpoint(Process process, Uri address) : IDisposable
    {
        public Uri Address { get; } = address;

        public static async Task<Endpoint> StartAsync(CancellationToken cancellationToken)
        {
            var process = Process.Start(new ProcessStartInfo("dotnet", [SampleDll(), "--port", "0", "--motion-compensated", "--motion"])
            {
                RedirectStandardOutput = true,
            }) ?? throw new InvalidOperationException("The sample didn't start.");
            var ready = await process.StandardOutput.ReadLineAsync(cancellationToken);
            Assert.NotNull(ready);
            Assert.StartsWith(AddinCapabilities.ReadyPrefix, ready, StringComparison.Ordinal);
            return new Endpoint(process, new Uri(ready[(AddinCapabilities.ReadyPrefix.Length + 1)..]));
        }

        public void Dispose()
        {
            process.Kill(entireProcessTree: true);
            process.Dispose();
        }
    }
}
