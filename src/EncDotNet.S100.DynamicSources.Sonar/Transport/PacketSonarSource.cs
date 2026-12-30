using System.Net;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.DynamicSources.Sonar.Transport;

/// <summary>A sonar source made of a transport and a decoder for its messages.</summary>
public sealed class PacketSonarSource : ISonarSource
{
    private readonly ISonarPingTransport _transport;
    private readonly Func<ISonarPacketDecoder> _createDecoder;
    private readonly TimeProvider _time;
    private readonly SonarReconnectOptions _options;
    private readonly ILogger _logger;

    /// <summary>Creates a source.</summary>
    /// <param name="metadata">What the source is. It's <see cref="DynamicSourceKind.Replayed"/> exactly when the transport isn't live.</param>
    /// <param name="transport">Where the messages come from.</param>
    /// <param name="createDecoder">Creates the decoder for one reading, since a decoder can keep state.</param>
    /// <param name="timeProvider">The clock the waits run on.</param>
    /// <param name="options">The waits between reconnections; <c>null</c> for the defaults.</param>
    /// <param name="logger">Receives connection failures and the first rejected message.</param>
    public PacketSonarSource(
        SonarSourceMetadata metadata,
        ISonarPingTransport transport,
        Func<ISonarPacketDecoder> createDecoder,
        TimeProvider timeProvider,
        SonarReconnectOptions? options = null,
        ILogger<PacketSonarSource>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(createDecoder);
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (transport.IsLive == (metadata.Kind == DynamicSourceKind.Replayed))
        {
            throw new ArgumentException($"A transport whose IsLive is {transport.IsLive} can't be a {metadata.Kind} source.", nameof(metadata));
        }

        Metadata = metadata;
        _transport = transport;
        _createDecoder = createDecoder;
        _time = timeProvider;
        _options = options ?? new SonarReconnectOptions();
        _options.Validate(nameof(options));
        _logger = logger ?? NullLogger<PacketSonarSource>.Instance;
    }

    /// <inheritdoc />
    public SonarSourceMetadata Metadata { get; }

    /// <summary>A live sonar that sends <see cref="SonarPingFrame"/> messages to an address.</summary>
    /// <param name="id">The source's id.</param>
    /// <param name="displayName">The name to show.</param>
    /// <param name="address">
    /// <c>udp:PORT</c> or <c>udp://ADDRESS:PORT</c> to listen, or
    /// <c>tcp://HOST:PORT</c> to connect to a server.
    /// </param>
    /// <param name="timeProvider">The clock arrivals and waits run on.</param>
    /// <param name="options">The waits between reconnections; <c>null</c> for the defaults.</param>
    /// <param name="logger">Receives connection failures and the first rejected message.</param>
    /// <returns>The source, or <c>null</c> when the address isn't understood.</returns>
    public static PacketSonarSource? ForPingFrames(
        string id,
        string displayName,
        string? address,
        TimeProvider timeProvider,
        SonarReconnectOptions? options = null,
        ILogger<PacketSonarSource>? logger = null)
    {
        var transport = ParseAddress(address?.Trim(), timeProvider);
        return transport is null
            ? null
            : new PacketSonarSource(
                new SonarSourceMetadata { Id = id, DisplayName = displayName, Kind = DynamicSourceKind.Live },
                transport,
                static () => new SonarPingFrame(),
                timeProvider,
                options,
                logger);
    }

    /// <inheritdoc />
    public ISonarSubscription Subscribe() => new Subscription(this);

    private static ISonarPingTransport? ParseAddress(string? address, TimeProvider time)
    {
        const string udp = "udp:";
        if (address is null)
        {
            return null;
        }

        if (address.StartsWith(udp, StringComparison.OrdinalIgnoreCase) && int.TryParse(address.AsSpan(udp.Length), out var port))
        {
            return port is > 0 and <= IPEndPoint.MaxPort ? new UdpSonarTransport(port, time) : null;
        }

        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Port <= 0 || uri.DnsSafeHost.Length == 0)
        {
            return null;
        }

        return uri.Scheme switch
        {
            "udp" when IPAddress.TryParse(uri.DnsSafeHost, out var local) => new UdpSonarTransport(uri.Port, time, local),
            "tcp" => StreamSonarTransport.ForTcp(uri.DnsSafeHost, uri.Port, new SonarPingFrame(), time),
            _ => null,
        };
    }

    private sealed class Subscription(PacketSonarSource source)
        : ReconnectingSonarSubscription(source._transport.Description, source._transport.IsLive, source._options, source._time, source._logger)
    {
        private readonly ISonarPacketDecoder _decoder = source._createDecoder();

        protected override async IAsyncEnumerable<IReadOnlyList<DecodedSonarPing>> ReadMessagesAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var packets = source._transport.ReadPacketsAsync(() => SetState(SonarConnectionState.Connected, null), cancellationToken);
            await foreach (var packet in packets.ConfigureAwait(false))
            {
                var pings = new List<DecodedSonarPing>();
                var understood = _decoder.TryDecode(packet, pings);
                CountMessage(understood);
                yield return understood ? pings : [];
            }
        }
    }
}
