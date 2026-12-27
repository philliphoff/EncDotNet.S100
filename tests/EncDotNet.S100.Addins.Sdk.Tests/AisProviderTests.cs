using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Ais.V1;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Addins.Sdk.Ais;
using EncDotNet.S100.Addins.Sdk.Testing;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Addins.Sdk.Tests;

public sealed class AisProviderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static AisSubscribeCommand Everything(params (string Key, string Value)[] config)
    {
        var subscribe = new AisSubscribeCommand { IncludePositions = true, IncludeStatic = true };
        foreach (var (key, value) in config)
        {
            subscribe.Config[key] = value;
        }

        return subscribe;
    }

    [Fact]
    public async Task A_provider_conforms()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddAisProvider<TwoVesselsProvider>(), cancellationToken: Ct);

        var report = await AisProviderConformance.RunAsync(host.Channel, Quick, Ct);

        report.ThrowIfFailed();
        Assert.Equal(11, report.Checks.Count);
    }

    [Fact]
    public async Task Registering_a_provider_registers_its_capability_and_options()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddAisProvider<TwoVesselsProvider>(), cancellationToken: Ct);

        var manifest = await host.CreateHostClient().GetManifestAsync(new GetManifestRequest(), cancellationToken: Ct);

        Assert.Equal([AddinCapabilities.AisProviderV1], manifest.Capabilities);
        Assert.Equal(["IntervalMs", "Fail"], manifest.Options.Select(o => o.Name));
        (await AddinLifecycleConformance.RunAsync(host.Channel, cancellationToken: Ct)).ThrowIfFailed();
    }

    [Fact]
    public async Task GetCapabilities_reports_the_filter_and_the_provider_s_features()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddAisProvider<TwoVesselsProvider>(), cancellationToken: Ct);

        var capabilities = await host.CreateAisClient().GetCapabilitiesAsync(Ct);

        Assert.True(capabilities.SupportsAreaFilter && capabilities.SupportsLiveAreaUpdate);
        Assert.True(capabilities.SupportsMmsiFilter && capabilities.SupportsLiveMmsiUpdate);
        Assert.True(capabilities.SupportsTargetLost);
        Assert.Equal(5, capabilities.MaxViewportSpanDegrees);
        Assert.Equal(AisSourceKind.Replayed, capabilities.SourceKind);
    }

    [Fact]
    public async Task The_first_reports_carry_a_streaming_status_when_the_provider_set_none()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddAisProvider<TwoVesselsProvider>(), cancellationToken: Ct);
        await using var stream = await host.CreateAisClient().SubscribeAsync(Everything(), Ct);

        var batches = await ReadUntilAsync(stream, read =>
            read.SelectMany(b => b.Positions).Any() && read.SelectMany(b => b.StaticData).Any(data => data.VesselName == "NORTH"));

        Assert.Equal(AisStreamState.Streaming, batches[0].Status?.State);
        Assert.All(batches.Skip(1), batch => Assert.Null(batch.Status));
        Assert.NotEmpty(batches.SelectMany(b => b.Positions));
        Assert.Contains(batches.SelectMany(b => b.StaticData), data => data.VesselName == "NORTH");
    }

    [Fact]
    public async Task Static_data_isn_t_sent_unless_it_s_asked_for()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddAisProvider<TwoVesselsProvider>(), cancellationToken: Ct);
        var subscribe = Everything();
        subscribe.IncludeStatic = false;
        await using var stream = await host.CreateAisClient().SubscribeAsync(subscribe, Ct);

        // Static data would come with the first positions; read a little more to be sure.
        var batches = await ReadUntilAsync(stream, read => read.SelectMany(b => b.Positions).Any());
        batches.AddRange(await stream.ReadForAsync(TimeSpan.FromMilliseconds(200), Ct));

        Assert.Empty(batches.SelectMany(b => b.StaticData));
    }

    [Fact]
    public async Task Options_that_aren_t_valid_end_the_call_with_InvalidArgument()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddAisProvider<TwoVesselsProvider>(), cancellationToken: Ct);
        await using var stream = await host.CreateAisClient().SubscribeAsync(Everything(("IntervalMs", "0")), Ct);

        var error = await Assert.ThrowsAsync<RpcException>(() => stream.NextAsync(TimeSpan.FromSeconds(10), Ct));

        Assert.Equal(StatusCode.InvalidArgument, error.StatusCode);
        Assert.Contains("IntervalMs must be between 1 and 10000.", error.Status.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_provider_that_fails_sends_an_error_status_and_ends_the_call()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddAisProvider<TwoVesselsProvider>(), cancellationToken: Ct);
        await using var stream = await host.CreateAisClient().SubscribeAsync(Everything(("Fail", "true")), Ct);

        var batches = new List<AisServerBatch>();
        var error = await Assert.ThrowsAsync<RpcException>(async () =>
        {
            while (await stream.NextAsync(TimeSpan.FromSeconds(10), Ct) is { } batch)
            {
                batches.Add(batch);
            }
        });

        Assert.Equal(StatusCode.Internal, error.StatusCode);
        Assert.Equal("The feed broke.", error.Status.Detail);
        var last = batches[^1].Status;
        Assert.Equal(AisStreamState.Error, last?.State);
        Assert.Equal("The feed broke.", last?.Message);
    }

    [Fact]
    public async Task A_report_out_of_range_fails_the_provider()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddAisProvider<BadPositionProvider>(), cancellationToken: Ct);
        await using var stream = await host.CreateAisClient().SubscribeAsync(Everything(), Ct);

        var error = await Assert.ThrowsAsync<RpcException>(async () =>
        {
            while (await stream.NextAsync(TimeSpan.FromSeconds(10), Ct) is not null)
            {
            }
        });

        Assert.Equal(StatusCode.Internal, error.StatusCode);
        Assert.Contains("Latitude", error.Status.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_provider_sees_each_filter_the_host_sends()
    {
        var log = new FilterLog();
        await using var host = await AddinTestHost.StartAsync(
            builder =>
            {
                builder.Services.AddSingleton(log);
                builder.AddAisProvider<FilterWatchingProvider>();
            },
            cancellationToken: Ct);
        var subscribe = Everything();
        subscribe.Area = AisTestClient.Box(1, 2, 3, 4);
        await using var stream = await host.CreateAisClient().SubscribeAsync(subscribe, Ct);

        await WaitForAsync(() => log.Filters.Count == 1);
        await stream.SendAsync(new AisClientCommand { UpdateArea = new AisUpdateAreaCommand { Areas = { AisTestClient.Box(10, 170, 20, 180), AisTestClient.Box(10, -180, 20, -170) } } }, Ct);
        await WaitForAsync(() => log.Filters.Count == 2);
        await stream.SendAsync(new AisClientCommand { UpdateMmsis = new AisUpdateMmsisCommand { Mmsis = { 7, 5 } } }, Ct);
        await WaitForAsync(() => log.Filters.Count == 3);

        var filters = log.Filters.ToArray();
        Assert.Equal([new AisArea(1, 2, 3, 4)], filters[0].Areas);
        Assert.Equal(2, filters[1].Areas.Count);
        Assert.Empty(filters[1].Mmsis);
        Assert.Equal([5u, 7u], filters[2].Mmsis);
        Assert.Equal(filters[1].Areas, filters[2].Areas);
    }

    [Fact]
    public void An_area_across_the_antimeridian_contains_both_sides()
    {
        var area = new AisArea(South: -10, West: 170, North: 10, East: -170);

        Assert.True(area.Contains(0, 175));
        Assert.True(area.Contains(0, -175));
        Assert.False(area.Contains(0, 0));
        Assert.False(area.Contains(20, 175));
    }

    [Fact]
    public void A_filter_without_areas_or_MMSIs_accepts_everything()
    {
        Assert.True(AisFilter.Everything.Accepts(123, -80, 179));

        var filter = new AisFilter([new AisArea(0, 0, 1, 1)], [42]);
        Assert.True(filter.Accepts(new AisPositionReport { Mmsi = 42, Timestamp = default, Latitude = 0.5, Longitude = 0.5 }));
        Assert.False(filter.Accepts(new AisPositionReport { Mmsi = 42, Timestamp = default, Latitude = 5, Longitude = 0.5 }));
        Assert.True(filter.Accepts(new AisStaticData { Mmsi = 42, Timestamp = default }));
        Assert.False(filter.Accepts(new AisTargetLost { Mmsi = 43, Timestamp = default }));
    }

    [Theory]
    [InlineData(0u, 0, 0)]
    [InlineData(1_000_000_000u, 0, 0)]
    [InlineData(1u, 90.5, 0)]
    [InlineData(1u, 0, -181)]
    public void Reports_out_of_range_are_refused(uint mmsi, double latitude, double longitude)
    {
        var report = new AisPositionReport { Mmsi = mmsi, Timestamp = DateTimeOffset.UtcNow, Latitude = latitude, Longitude = longitude };

        Assert.Throws<ArgumentOutOfRangeException>(() => AisMapping.Validate(report));
    }

    [Fact]
    public void Records_map_to_the_messages()
    {
        var at = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000);
        var batch = AisMapping.ToBatch(
            [
                new AisPositionReport { Mmsi = 1, Timestamp = at, Latitude = 1, Longitude = 2, SpeedOverGroundKnots = 3, NavigationStatus = 5 },
                new AisStaticData { Mmsi = 1, Timestamp = at, ShipType = 70, Dimensions = new AisDimensions(100, 20, 60, 10), EstimatedArrival = at },
                new AisTargetLost { Mmsi = 2, Timestamp = at },
            ],
            status: null);

        var position = Assert.Single(batch.Positions);
        Assert.Equal(1_700_000_000_000, position.TimestampUnixMs);
        Assert.Equal(3, position.SpeedOverGroundKnots);
        Assert.False(position.HasHeadingDeg);
        var data = Assert.Single(batch.StaticData);
        Assert.Equal(70, data.ShipType);
        Assert.Equal(60, data.Dimensions.BowOffsetMetres);
        Assert.Equal(1_700_000_000_000, data.EtaUnixMs);
        Assert.False(data.HasVesselName);
        Assert.Equal(2u, Assert.Single(batch.LostTargets).Mmsi);
    }

    [Fact]
    public void The_provider_s_options_type_can_be_added_again_but_not_another()
    {
        var builder = AddinApplication.CreateBuilder(["--uds", "/tmp/unused.sock"], AddinTestHost.DefaultIdentity);
        builder.AddAisProvider<TwoVesselsProvider>();
        builder.AddOptions<ProviderTestOptions>();

        var error = Assert.Throws<InvalidOperationException>(() => builder.AddOptions<TestOptions>());
        Assert.Contains("ProviderTestOptions", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_capability_can_be_registered_once()
    {
        var builder = AddinApplication.CreateBuilder(["--uds", "/tmp/unused.sock"], AddinTestHost.DefaultIdentity);
        builder.AddAisProvider<BadPositionProvider>();

        Assert.Throws<InvalidOperationException>(() => builder.AddAisProvider<BadPositionProvider>());
    }

    internal static readonly AddinConformanceOptions Quick = new()
    {
        ObserveFor = TimeSpan.FromMilliseconds(700),
        SettleTime = TimeSpan.FromMilliseconds(500),
    };

    /// <summary>
    /// Reads a call's events until <paramref name="done"/> says enough have arrived. A slow
    /// computer, such as a CI runner, gets 10 seconds; a fixed read window would miss events there.
    /// </summary>
    internal static async Task<List<TEvent>> ReadUntilAsync<TEvent>(AddinTestStream<TEvent> stream, Func<List<TEvent>, bool> done)
        where TEvent : class
    {
        var events = new List<TEvent>();
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!done(events))
        {
            var left = until - DateTime.UtcNow;
            Assert.True(left > TimeSpan.Zero, $"Timed out after {events.Count} events.");
            var next = await stream.NextAsync(left, Ct);
            Assert.True(next is not null, $"The call ended or timed out after {events.Count} events.");
            events.Add(next);
        }

        return events;
    }

    internal static async Task WaitForAsync(Func<bool> condition)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "Timed out.");
            await Task.Delay(10, Ct);
        }
    }
}
