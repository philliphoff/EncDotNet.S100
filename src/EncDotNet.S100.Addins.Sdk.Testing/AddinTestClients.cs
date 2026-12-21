using EncDotNet.S100.Addins.Protocol.Ais.V1;
using EncDotNet.S100.Addins.Protocol.Position.V1;
using EncDotNet.S100.Addins.Protocol.Sonar.V1;
using Grpc.Core;
using ProtocolAisProvider = EncDotNet.S100.Addins.Protocol.Ais.V1.AisProvider;
using ProtocolPositionProvider = EncDotNet.S100.Addins.Protocol.Position.V1.PositionProvider;
using ProtocolSonarProvider = EncDotNet.S100.Addins.Protocol.Sonar.V1.SonarProvider;

namespace EncDotNet.S100.Addins.Sdk.Testing;

/// <summary>Talks to an add-in's <c>ais.provider.v1</c> service as the host does.</summary>
/// <param name="channel">The channel to the add-in.</param>
public sealed class AisTestClient(ChannelBase channel)
{
    private readonly ProtocolAisProvider.AisProviderClient _client = new(channel ?? throw new ArgumentNullException(nameof(channel)));

    /// <summary>Asks the add-in what it supports.</summary>
    /// <param name="cancellationToken">Ends the call.</param>
    /// <returns>The add-in's answer.</returns>
    public async Task<AisProviderCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default) =>
        await _client.GetCapabilitiesAsync(new GetAisCapabilitiesRequest(), cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>Opens a <c>Stream</c> call without sending anything.</summary>
    /// <returns>The call.</returns>
    public AddinTestDuplexStream<AisClientCommand, AisServerBatch> Open() => new(_client.Stream());

    /// <summary>Opens a <c>Stream</c> call and subscribes.</summary>
    /// <param name="subscribe">The subscribe command.</param>
    /// <param name="cancellationToken">Stops sending.</param>
    /// <returns>The call.</returns>
    public async Task<AddinTestDuplexStream<AisClientCommand, AisServerBatch>> SubscribeAsync(
        AisSubscribeCommand subscribe,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subscribe);
        var stream = Open();
        await stream.SendAsync(new AisClientCommand { Subscribe = subscribe }, cancellationToken).ConfigureAwait(false);
        return stream;
    }

    /// <summary>Creates a box, in WGS-84 degrees.</summary>
    /// <param name="south">The southern edge.</param>
    /// <param name="west">The western edge.</param>
    /// <param name="north">The northern edge.</param>
    /// <param name="east">The eastern edge.</param>
    /// <returns>The box.</returns>
    public static GeoBoundingBox Box(double south, double west, double north, double east) => new()
    {
        SouthLatitude = south,
        WestLongitude = west,
        NorthLatitude = north,
        EastLongitude = east,
    };
}

/// <summary>Talks to an add-in's <c>position.provider.v1</c> service as the host does.</summary>
/// <param name="channel">The channel to the add-in.</param>
public sealed class PositionTestClient(ChannelBase channel)
{
    private readonly ProtocolPositionProvider.PositionProviderClient _client = new(channel ?? throw new ArgumentNullException(nameof(channel)));

    /// <summary>Asks the add-in what it supports.</summary>
    /// <param name="cancellationToken">Ends the call.</param>
    /// <returns>The add-in's answer.</returns>
    public async Task<PositionProviderCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default) =>
        await _client.GetCapabilitiesAsync(new GetPositionCapabilitiesRequest(), cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>Asks the add-in where own ship is.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Ends the call.</param>
    /// <returns>The add-in's answer.</returns>
    /// <exception cref="RpcException">The add-in can't answer; <see cref="StatusCode.Unimplemented"/> asks the host to subscribe instead.</exception>
    public async Task<GetCurrentPositionResponse> GetCurrentPositionAsync(GetCurrentPositionRequest request, CancellationToken cancellationToken = default) =>
        await _client.GetCurrentPositionAsync(request, cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>Opens a <c>Stream</c> call without sending anything.</summary>
    /// <returns>The call.</returns>
    public AddinTestDuplexStream<PositionClientCommand, PositionServerEvent> Open() => new(_client.Stream());

    /// <summary>Opens a <c>Stream</c> call and subscribes.</summary>
    /// <param name="subscribe">The subscribe command.</param>
    /// <param name="cancellationToken">Stops sending.</param>
    /// <returns>The call.</returns>
    public async Task<AddinTestDuplexStream<PositionClientCommand, PositionServerEvent>> SubscribeAsync(
        PositionSubscribeCommand subscribe,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subscribe);
        var stream = Open();
        await stream.SendAsync(new PositionClientCommand { Subscribe = subscribe }, cancellationToken).ConfigureAwait(false);
        return stream;
    }
}

/// <summary>Talks to an add-in's <c>sonar.provider.v1</c> service as the host does.</summary>
/// <param name="channel">The channel to the add-in.</param>
public sealed class SonarTestClient(ChannelBase channel)
{
    private readonly ProtocolSonarProvider.SonarProviderClient _client = new(channel ?? throw new ArgumentNullException(nameof(channel)));

    /// <summary>Asks the add-in what its sonar is.</summary>
    /// <param name="cancellationToken">Ends the call.</param>
    /// <returns>The add-in's answer.</returns>
    public async Task<SonarProviderCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default) =>
        await _client.GetCapabilitiesAsync(new GetSonarCapabilitiesRequest(), cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>Subscribes to pings.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The call.</returns>
    public AddinTestStream<SonarServerEvent> Subscribe(SonarSubscribeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var call = _client.Stream(request);
        return new AddinTestStream<SonarServerEvent>(call.ResponseStream, call);
    }
}
