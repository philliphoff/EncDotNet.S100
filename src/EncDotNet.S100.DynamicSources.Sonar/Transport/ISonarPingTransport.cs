using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.DynamicSources.Sonar.Transport;

/// <summary>One message from a sonar, undecoded: a datagram, or a frame cut from a byte stream.</summary>
/// <param name="Payload">The message's bytes.</param>
/// <param name="ReceivedUtc">When it arrived, for protocols that carry no time of their own.</param>
public readonly record struct SonarPacket(ReadOnlyMemory<byte> Payload, DateTimeOffset ReceivedUtc);

/// <summary>
/// Where a sonar's messages come from: a UDP port, a TCP server, a capture
/// file. It moves bytes and knows nothing of their meaning, which is the
/// <see cref="ISonarPacketDecoder"/>'s job.
/// </summary>
/// <remarks>
/// Each enumeration opens the input, and closes it when the enumeration ends or
/// is disposed. An exception means the input failed and can be opened again;
/// <see cref="PacketSonarSource"/> does that for a live input.
/// </remarks>
public interface ISonarPingTransport
{
    /// <summary>A short description for logs and status, e.g. <c>udp://0.0.0.0:10110</c>.</summary>
    string Description { get; }

    /// <summary>
    /// Whether messages arrive on their own schedule. A live input is
    /// reconnected when it drops, and old messages are dropped when the consumer
    /// falls behind. Otherwise, as for a file, the input is read once and every
    /// message waits its turn.
    /// </summary>
    bool IsLive { get; }

    /// <summary>Opens the input and reads its messages.</summary>
    /// <param name="opened">Called once the input is open, before the first message.</param>
    /// <param name="cancellationToken">Stops the reading and closes the input.</param>
    /// <returns>The messages.</returns>
    IAsyncEnumerable<SonarPacket> ReadPacketsAsync(Action? opened = null, CancellationToken cancellationToken = default);
}

/// <summary>Turns a sonar's messages into pings. Called from one thread at a time.</summary>
public interface ISonarPacketDecoder
{
    /// <summary>Decodes one message.</summary>
    /// <param name="packet">The message.</param>
    /// <param name="pings">Receives the pings in it: none for a message that carries no soundings.</param>
    /// <returns><see langword="false"/> when the message is corrupt or isn't this decoder's protocol.</returns>
    bool TryDecode(SonarPacket packet, ICollection<DecodedSonarPing> pings);
}

/// <summary>
/// A ping as the sonar reported it: returns in the transducer's frame and the
/// time they were measured, without the vessel's pose.
/// </summary>
public sealed class DecodedSonarPing
{
    /// <summary>Creates a decoded ping.</summary>
    /// <param name="timestampUtc">When the ping was measured.</param>
    /// <param name="maxRangeMetres">The sonar's range in metres.</param>
    /// <param name="horizontalFieldOfViewDegrees">The width of the sector in degrees.</param>
    /// <param name="returns">The returns.</param>
    public DecodedSonarPing(
        DateTimeOffset timestampUtc,
        double maxRangeMetres,
        double horizontalFieldOfViewDegrees,
        IReadOnlyList<SonarBeamReturn> returns)
    {
        ArgumentNullException.ThrowIfNull(returns);
        TimestampUtc = timestampUtc;
        MaxRangeMetres = maxRangeMetres;
        HorizontalFieldOfViewDegrees = horizontalFieldOfViewDegrees;
        Returns = returns;
    }

    /// <summary>When the ping was measured.</summary>
    public DateTimeOffset TimestampUtc { get; }

    /// <summary>The sonar's range in metres.</summary>
    public double MaxRangeMetres { get; }

    /// <summary>The width of the sector in degrees.</summary>
    public double HorizontalFieldOfViewDegrees { get; }

    /// <summary>The returns, in the transducer's frame.</summary>
    public IReadOnlyList<SonarBeamReturn> Returns { get; }

    /// <summary>
    /// The motion at the time of the ping when the sonar knows it, used for this
    /// ping in place of own ship's.
    /// </summary>
    public SonarPingMotion? Motion { get; init; }
}

/// <summary>
/// A sonar's own roll, pitch and heave for one ping. What's <c>null</c> comes
/// from own ship's motion sensor, if there is one.
/// </summary>
/// <param name="Pitch">The pitch, positive bow up. Zero when the returns are already corrected for it.</param>
/// <param name="Roll">The roll, positive starboard down. Zero when the returns are already corrected for it.</param>
/// <param name="HeaveMetres">The heave in metres, positive up.</param>
public sealed record SonarPingMotion(Angle? Pitch = null, Angle? Roll = null, double? HeaveMetres = null);
