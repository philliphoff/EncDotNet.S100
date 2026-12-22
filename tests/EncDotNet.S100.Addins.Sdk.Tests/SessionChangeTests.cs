using EncDotNet.S100.Addins.Protocol.Ais.V1;
using EncDotNet.S100.Addins.Protocol.Position.V1;
using EncDotNet.S100.Addins.Sdk.Ais;
using EncDotNet.S100.Addins.Sdk.Position;
using EncDotNet.S100.Addins.Sdk.Streaming;
using EncDotNet.S100.Addins.Sdk.Testing;

namespace EncDotNet.S100.Addins.Sdk.Tests;

/// <summary>A change the host sends while the provider isn't waiting is returned by its next wait.</summary>
public sealed class SessionChangeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static AisClientCommand UpdateArea(double south) =>
        new() { UpdateArea = new AisUpdateAreaCommand { Areas = { AisTestClient.Box(south, 0, south + 1, 1) } } };

    [Fact]
    public async Task An_AIS_filter_change_before_the_wait_is_returned_at_once()
    {
        var session = new AisSession<AddinNoOptions>(AddinNoOptions.Instance, new AisSubscribeCommand(), new AddinStreamOptions());
        _ = session.Filter;

        session.Apply(UpdateArea(10));
        var first = await session.WaitForFilterChangeAsync(Ct).WaitAsync(TimeSpan.FromSeconds(5), Ct);
        session.Apply(UpdateArea(20));
        session.Apply(UpdateArea(30));
        var latest = await session.WaitForFilterChangeAsync(Ct).WaitAsync(TimeSpan.FromSeconds(5), Ct);

        Assert.Equal(10, Assert.Single(first.Areas).South);
        Assert.Equal(30, Assert.Single(latest.Areas).South);
    }

    [Fact]
    public async Task An_AIS_wait_without_a_change_waits()
    {
        var session = new AisSession<AddinNoOptions>(AddinNoOptions.Instance, new AisSubscribeCommand(), new AddinStreamOptions());

        var wait = session.WaitForFilterChangeAsync(Ct);
        await Task.Delay(50, Ct);
        Assert.False(wait.IsCompleted);

        session.Apply(UpdateArea(10));
        Assert.Equal(10, Assert.Single((await wait.WaitAsync(TimeSpan.FromSeconds(5), Ct)).Areas).South);
    }

    [Fact]
    public async Task A_position_request_change_before_the_wait_is_returned_at_once()
    {
        var session = new PositionSession<AddinNoOptions>(AddinNoOptions.Instance, new PositionSubscribeCommand(), new AddinStreamOptions(), new PositionLatestFix());
        _ = session.Request;

        session.Apply(new PositionClientCommand { UpdateRequest = new PositionUpdateRequestCommand { MinDistanceMetres = 25 } });
        var changed = await session.WaitForRequestChangeAsync(Ct).WaitAsync(TimeSpan.FromSeconds(5), Ct);

        Assert.Equal(25, changed.MinDistanceMetres);
    }
}
