using EncDotNet.S100.Addins.Protocol.Position.V1;
using EncDotNet.S100.Addins.Sdk.Position;
using EncDotNet.S100.Addins.Sdk.Testing;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Addins.Sdk.Tests;

public sealed class PositionProviderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<AddinTestHost> StartAsync(RequestLog? log = null) =>
        AddinTestHost.StartAsync(
            builder =>
            {
                builder.Services.AddSingleton(log ?? new RequestLog());
                builder.AddPositionProvider<FixesProvider>();
            },
            cancellationToken: Ct);

    [Fact]
    public async Task A_provider_conforms()
    {
        await using var host = await StartAsync();

        (await PositionProviderConformance.RunAsync(host.Channel, AisProviderTests.Quick, Ct)).ThrowIfFailed();
    }

    [Fact]
    public async Task GetCurrentPosition_returns_the_latest_fix_while_a_subscription_runs()
    {
        await using var host = await StartAsync();
        var client = host.CreatePositionClient();

        var before = await Assert.ThrowsAsync<RpcException>(() => client.GetCurrentPositionAsync(new GetCurrentPositionRequest(), Ct));
        Assert.Equal(StatusCode.Unimplemented, before.StatusCode);

        await using (var stream = await client.SubscribeAsync(new PositionSubscribeCommand(), Ct))
        {
            Assert.NotNull(await stream.NextAsync(TimeSpan.FromSeconds(10), Ct));
            var response = await client.GetCurrentPositionAsync(new GetCurrentPositionRequest(), Ct);
            Assert.Equal(-1, response.Fix.Longitude);
            Assert.Equal(PositionFixQualityProto.PositionFixQualityAutonomous, response.Fix.Quality);
        }

        await AisProviderTests.WaitForAsync(() =>
        {
            try
            {
                client.GetCurrentPositionAsync(new GetCurrentPositionRequest(), Ct).GetAwaiter().GetResult();
                return false;
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Unimplemented)
            {
                return true;
            }
        });
    }

    [Fact]
    public async Task Each_heading_goes_in_its_own_event_and_the_first_carries_the_status()
    {
        await using var host = await StartAsync();
        await using var stream = await host.CreatePositionClient().SubscribeAsync(new PositionSubscribeCommand(), Ct);

        var events = await AisProviderTests.ReadUntilAsync(stream, read =>
            read.Any(e => e.Heading?.HeadingDeg == 10) && read.Any(e => e.Heading?.HeadingDeg == 11) && read.SelectMany(e => e.Fixes).Any());

        Assert.Equal(PositionStreamState.Streaming, events[0].Status?.State);
        Assert.Equal(events.Count(e => e.Heading is not null), events.Sum(e => e.Heading is null ? 0 : 1));
        Assert.Contains(events, e => e.Heading?.HeadingDeg == 10);
        Assert.Contains(events, e => e.Heading?.HeadingDeg == 11);
        Assert.NotEmpty(events.SelectMany(e => e.Fixes));
    }

    [Fact]
    public async Task The_provider_sees_each_request_the_host_sends()
    {
        var log = new RequestLog();
        await using var host = await StartAsync(log);
        await using var stream = await host.CreatePositionClient().SubscribeAsync(
            new PositionSubscribeCommand { DesiredAccuracy = PositionAccuracyPreference.PositionAccuracyHigh, MinUpdateIntervalMs = 500 },
            Ct);
        await AisProviderTests.WaitForAsync(() => !log.Requests.IsEmpty);

        await stream.SendAsync(
            new PositionClientCommand { UpdateRequest = new PositionUpdateRequestCommand { DesiredAccuracy = PositionAccuracyPreference.PositionAccuracyCoarse, MinDistanceMetres = 25 } },
            Ct);
        await AisProviderTests.WaitForAsync(() => log.Requests.Count == 2);

        var requests = log.Requests.ToArray();
        Assert.Equal(new PositionRequest { DesiredAccuracy = PositionAccuracy.High, MinUpdateInterval = TimeSpan.FromMilliseconds(500) }, requests[0]);
        Assert.Equal(new PositionRequest { DesiredAccuracy = PositionAccuracy.Coarse, MinDistanceMetres = 25 }, requests[1]);
    }

    [Fact]
    public async Task GetCapabilities_reports_the_provider_s_features()
    {
        await using var host = await StartAsync();

        var capabilities = await host.CreatePositionClient().GetCapabilitiesAsync(Ct);

        Assert.True(capabilities.ProvidesPosition);
        Assert.True(capabilities.ProvidesHeading);
        Assert.True(capabilities.ProvidesAccuracy);
        Assert.False(capabilities.ProvidesSatellites);
        Assert.True(capabilities.SupportsOneShotQuery);

        // It doesn't say.
        Assert.Equal(PositionSourceKind.Live, capabilities.SourceKind);
    }

    [Theory]
    [InlineData(91, 0, null)]
    [InlineData(0, 181, null)]
    [InlineData(0, 0, -1.0)]
    public void Fixes_out_of_range_are_refused(double latitude, double longitude, double? hdop)
    {
        var fix = new PositionFix { Timestamp = DateTimeOffset.UtcNow, Latitude = latitude, Longitude = longitude, Hdop = hdop };

        Assert.Throws<ArgumentOutOfRangeException>(() => PositionMapping.Validate(fix));
    }

    [Fact]
    public void A_fix_maps_to_the_message()
    {
        var proto = PositionMapping.ToProto(new PositionFix
        {
            Timestamp = DateTimeOffset.FromUnixTimeMilliseconds(5),
            Latitude = 1,
            Longitude = 2,
            SatellitesInUse = 9,
            Quality = PositionFixQuality.RtkFixed,
        });

        Assert.Equal(5, proto.TimestampUnixMs);
        Assert.Equal(9, proto.SatellitesInUse);
        Assert.False(proto.HasHdop);
        Assert.Equal(PositionFixQualityProto.PositionFixQualityRtkFixed, proto.Quality);
    }
}
