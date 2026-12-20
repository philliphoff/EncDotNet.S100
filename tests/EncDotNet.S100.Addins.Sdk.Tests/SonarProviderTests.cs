using EncDotNet.S100.Addins.Protocol.Sonar.V1;
using EncDotNet.S100.Addins.Sdk.Sonar;
using EncDotNet.S100.Addins.Sdk.Testing;

namespace EncDotNet.S100.Addins.Sdk.Tests;

public sealed class SonarProviderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_provider_conforms()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddSonarProvider<FlatSeabedProvider>(), cancellationToken: Ct);

        (await SonarProviderConformance.RunAsync(host.Channel, AisProviderTests.Quick, Ct)).ThrowIfFailed();
    }

    [Fact]
    public async Task The_host_hears_a_status_first_and_streaming_with_the_first_ping()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddSonarProvider<FlatSeabedProvider>(), cancellationToken: Ct);
        var client = host.CreateSonarClient();
        var capabilities = await client.GetCapabilitiesAsync(Ct);
        await using var stream = client.Subscribe(new SonarSubscribeRequest());

        var events = await AisProviderTests.ReadUntilAsync(stream, read => read.Any(e => e.Pings.Count > 0));
        events.AddRange(await stream.ReadForAsync(TimeSpan.FromMilliseconds(200), Ct));

        Assert.Equal("Flat seabed", capabilities.Model);
        Assert.True(capabilities.IsSimulated);
        // Connecting goes first, unless the first ping is already in the first message.
        Assert.NotNull(events[0].Status);
        Assert.Equal(events[0].Pings.Count == 0 ? SonarStreamState.Connecting : SonarStreamState.Streaming, events[0].Status?.State);
        var firstPing = events.First(e => e.Pings.Count > 0);
        Assert.Equal(SonarStreamState.Streaming, firstPing.Status?.State);
        Assert.All(events.SkipWhile(e => e != firstPing).Skip(1), e => Assert.Null(e.Status));
    }

    [Fact]
    public void A_ping_maps_to_the_message_with_optional_arrays_only_when_used()
    {
        var proto = SonarMapping.ToProto(new SonarPing
        {
            Timestamp = DateTimeOffset.UnixEpoch.AddTicks(25),
            MaxRangeMetres = 50,
            SectorWidthDegrees = 60,
            Returns = [new SonarReturn(1, 2, 3) { UncertaintyMetres = 0.5f }, new SonarReturn(4, 5, 6)],
            Motion = new SonarMotion { RollDegrees = -3 },
        });

        Assert.Equal(2, proto.TimestampUnixUs);
        Assert.Equal([1f, 4f], proto.ForwardMetres);
        Assert.Equal(2, proto.UncertaintyMetres.Count);
        Assert.True(float.IsNaN(proto.UncertaintyMetres[1]));
        Assert.Empty(proto.Confidence);
        Assert.Empty(proto.IsInWaterTarget);
        Assert.Equal(-3, proto.Motion.RollDeg);
        Assert.False(proto.Motion.HasPitchDeg);
    }

    [Fact]
    public void Pings_out_of_range_are_refused()
    {
        static SonarPing Ping(float range, float sector, params SonarReturn[] returns) =>
            new() { Timestamp = DateTimeOffset.UtcNow, MaxRangeMetres = range, SectorWidthDegrees = sector, Returns = returns };

        Assert.Throws<ArgumentOutOfRangeException>(() => SonarMapping.Validate(Ping(0, 60)));
        Assert.Throws<ArgumentOutOfRangeException>(() => SonarMapping.Validate(Ping(50, 361)));
        Assert.Throws<ArgumentException>(() => SonarMapping.Validate(Ping(50, 60, new SonarReturn(float.NaN, 0, 1))));
        Assert.Throws<ArgumentException>(() => SonarMapping.Validate(Ping(50, 60, new SonarReturn(1, 0, 1) { Confidence = 0.5f }, new SonarReturn(1, 0, 1))));
        SonarMapping.Validate(Ping(50, 360, new SonarReturn(1, 0, 1) { Confidence = 1 }));
    }
}
