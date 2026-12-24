using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Ais.V1;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Addins.Sdk.Ais;
using EncDotNet.S100.Addins.Sdk.Testing;
using Grpc.Core;
using ProtocolAisProvider = EncDotNet.S100.Addins.Protocol.Ais.V1.AisProvider;

namespace EncDotNet.S100.Addins.Sdk.Tests;

/// <summary>The suites catch a hand-written add-in that breaks the rules, and the test host runs a real process.</summary>
public sealed class ConformanceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Streams one vessel whatever the host asks, without a status.</summary>
    private sealed class SloppyAisService : ProtocolAisProvider.AisProviderBase
    {
        public override Task<AisProviderCapabilities> GetCapabilities(GetAisCapabilitiesRequest request, ServerCallContext context) =>
            Task.FromResult(new AisProviderCapabilities());

        public override async Task Stream(IAsyncStreamReader<AisClientCommand> requestStream, IServerStreamWriter<AisServerBatch> responseStream, ServerCallContext context)
        {
            _ = Task.Run(async () =>
            {
                while (await requestStream.MoveNext(context.CancellationToken))
                {
                }
            });
            try
            {
                for (var tick = 0; ; tick++)
                {
                    var batch = new AisServerBatch();
                    batch.Positions.Add(new AisPositionReportProto { Mmsi = 1, Latitude = 10, Longitude = 10, TimestampUnixMs = tick });
                    batch.Positions.Add(new AisPositionReportProto { Mmsi = 2, Latitude = -10, Longitude = -10, TimestampUnixMs = tick });
                    await responseStream.WriteAsync(batch, context.CancellationToken);
                    await Task.Delay(20, context.CancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
                // The host ended the call.
            }
        }
    }

    /// <summary>
    /// Follows the rules, but like an add-in on a busy computer: the first reports take
    /// longer than the suite watches for, and so does applying a filter.
    /// </summary>
    private sealed class HeldUpAisService : ProtocolAisProvider.AisProviderBase
    {
        private static readonly TimeSpan Delay = AisProviderTests.Quick.SettleTime + AisProviderTests.Quick.ObserveFor + TimeSpan.FromMilliseconds(300);

        public override Task<AisProviderCapabilities> GetCapabilities(GetAisCapabilitiesRequest request, ServerCallContext context) =>
            Task.FromResult(new AisProviderCapabilities());

        public override async Task Stream(IAsyncStreamReader<AisClientCommand> requestStream, IServerStreamWriter<AisServerBatch> responseStream, ServerCallContext context)
        {
            var ct = context.CancellationToken;
            if (!await requestStream.MoveNext(ct) || requestStream.Current.Subscribe is not { } subscribe)
            {
                throw new RpcException(new Status(StatusCode.InvalidArgument, "Subscribe first."));
            }

            IReadOnlyList<GeoBoundingBox> areas = subscribe.Areas.Count > 0 ? subscribe.Areas : subscribe.Area is { } one ? [one] : [];
            IReadOnlyList<uint> mmsis = subscribe.Mmsis;
            try
            {
                await responseStream.WriteAsync(new AisServerBatch { Status = new AisStreamStatusProto() }, ct);
                await Task.Delay(Delay, ct);
                var commands = Task.Run(async () =>
                {
                    while (await requestStream.MoveNext(ct))
                    {
                        var command = requestStream.Current;
                        if (command.UpdateArea is { } area)
                        {
                            await Task.Delay(Delay, ct);
                            Volatile.Write(ref areas, area.Areas);
                        }
                        else if (command.UpdateMmsis is { } update)
                        {
                            await Task.Delay(Delay, ct);
                            Volatile.Write(ref mmsis, update.Mmsis);
                        }
                    }
                }, ct);
                while (!commands.IsFaulted)
                {
                    var batch = new AisServerBatch();
                    foreach (var (mmsi, latitude) in new[] { (1u, 10.0), (2u, -10.0) })
                    {
                        var wantedAreas = Volatile.Read(ref areas);
                        var wantedMmsis = Volatile.Read(ref mmsis);
                        if (subscribe.IncludePositions
                            && (wantedMmsis.Count == 0 || wantedMmsis.Contains(mmsi))
                            && (wantedAreas.Count == 0 || wantedAreas.Any(a => latitude >= a.SouthLatitude && latitude <= a.NorthLatitude)))
                        {
                            batch.Positions.Add(new AisPositionReportProto { Mmsi = mmsi, Latitude = latitude, Longitude = 10 });
                        }
                    }

                    await responseStream.WriteAsync(batch, ct);
                    await Task.Delay(20, ct);
                }
            }
            catch (OperationCanceledException)
            {
                // The host ended the call.
            }
        }
    }

    [Fact]
    public async Task The_AIS_suite_passes_an_addin_that_a_busy_computer_holds_up()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddCapability<HeldUpAisService>(AddinCapabilities.AisProviderV1), cancellationToken: Ct);

        var report = await AisProviderConformance.RunAsync(host.Channel, AisProviderTests.Quick with { ResponseTimeout = TimeSpan.FromSeconds(60) }, Ct);

        report.ThrowIfFailed();
        Assert.Equal(11, report.Checks.Count);
    }

    [Fact]
    public async Task The_AIS_suite_reports_each_rule_a_sloppy_addin_breaks()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddCapability<SloppyAisService>(AddinCapabilities.AisProviderV1), cancellationToken: Ct);

        var report = await AisProviderConformance.RunAsync(host.Channel, AisProviderTests.Quick with { ResponseTimeout = TimeSpan.FromSeconds(1) }, Ct);

        Assert.False(report.Passed);
        Assert.Equal(
            [
                "A first command other than Subscribe ends the call with InvalidArgument",
                "A status arrives before or with the first reports",
                "UpdateArea replaces the areas",
                "UpdateMmsis replaces the MMSIs",
                "Subscribe's areas are respected",
                "Subscribe's area alone is treated as one area",
                "Subscribe's MMSIs are respected",
                "No positions arrive when they aren't asked for",
            ],
            report.Failures.Select(f => f.Name));
        var error = Assert.Throws<AddinConformanceException>(report.ThrowIfFailed);
        Assert.Contains("ais.provider.v1: 3 of 11 checks passed.", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_process_add_in_starts_answers_and_exits_when_its_input_closes()
    {
        await using var host = await AddinTestHost.StartProcessAsync("dotnet", [FindSample()], cancellationToken: Ct);

        (await AddinLifecycleConformance.RunAsync(host.Channel, cancellationToken: Ct)).ThrowIfFailed();
        (await AisProviderConformance.RunAsync(host.Channel, AisProviderTests.Quick with { Config = new Dictionary<string, string> { ["IntervalMs"] = "20" } }, Ct)).ThrowIfFailed();

        Assert.Equal(0, await host.CloseInputAndWaitForExitAsync(TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public async Task A_process_add_in_exits_after_Shutdown()
    {
        await using var host = await AddinTestHost.StartProcessAsync("dotnet", [FindSample()], cancellationToken: Ct);

        try
        {
            await host.CreateHostClient().ShutdownAsync(new ShutdownRequest(), cancellationToken: Ct);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.Unavailable)
        {
            // The add-in can close the connection before the client has read the answer. Its
            // standard input is still open, so only Shutdown can make it exit below.
        }

        Assert.Equal(0, await host.WaitForExitAsync(TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public async Task A_program_that_exits_before_READY_is_reported()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => AddinTestHost.StartProcessAsync("dotnet", ["--version"], cancellationToken: Ct));

        Assert.Matches("exited with code [0-9]+ before printing READY", error.Message);
    }

    [Fact]
    public async Task An_in_process_add_in_has_no_standard_input()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddAisProvider<TwoVesselsProvider>(), cancellationToken: Ct);

        Assert.NotNull(host.Application);
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.CloseInputAndWaitForExitAsync(TimeSpan.FromSeconds(1)));
    }

    private static string FindSample() => FindSample("EncDotNet.S100.Addins.Ais.Sample");

    /// <summary>A sample's built program, from the same configuration as the tests when it's there.</summary>
    internal static string FindSample(string sample)
    {
        var ours = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ? "Release" : "Debug";
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (!File.Exists(Path.Combine(dir.FullName, "EncDotNet.S100.slnx")))
            {
                continue;
            }

            foreach (var config in new[] { ours, ours == "Release" ? "Debug" : "Release" })
            {
                var candidate = Path.Combine(dir.FullName, "tools", sample, "bin", config, "net10.0", sample + ".dll");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        throw new FileNotFoundException($"Build {sample} first.");
    }
}
