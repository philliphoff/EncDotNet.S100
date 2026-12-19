using System.Buffers.Binary;
using System.Numerics;

namespace EncDotNet.S100.DynamicSources.Sonar.Transport;

/// <summary>
/// This library's own open message for a swath ping, for bridges that translate
/// a vendor's protocol and for recordings. The layout is in
/// <c>docs/design/sonar-transports.md</c>.
/// </summary>
/// <remarks>
/// All values are little-endian. The header is 24 bytes: the magic
/// <c>S1FS</c>, version (<c>u8</c>, 1), flags (<c>u8</c>, 0), return count
/// (<c>u16</c>), time in microseconds since 1970-01-01 UTC (<c>i64</c>), range
/// in metres (<c>f32</c>) and sector width in degrees (<c>f32</c>). Each return
/// is 24 bytes: forward, starboard, depth below the transducer and uncertainty
/// in metres, confidence from 0 to 1 (all <c>f32</c>), and flags (<c>u32</c>,
/// bit 0 for an in-water target). A CRC-32C of everything before it
/// (<c>u32</c>) ends the message.
/// </remarks>
public sealed class SonarPingFrame : ISonarPacketDecoder, ISonarStreamFramer
{
    private const int HeaderLength = 24;
    private const int ReturnLength = 24;
    private const int ChecksumLength = 4;
    private const byte Version = 1;
    private const uint InWaterTarget = 1;

    private static ReadOnlySpan<byte> Magic => "S1FS"u8;

    /// <summary>
    /// The most returns that fit in one UDP datagram over IPv4 (65,507 bytes).
    /// Send a larger ping over TCP, or as several messages with the same time.
    /// </summary>
    public const int MaxReturnsPerDatagram = (65_507 - HeaderLength - ChecksumLength) / ReturnLength;

    internal static bool IsFrame(ReadOnlySpan<byte> payload) => payload.StartsWith(Magic);

    /// <summary>Encodes a ping as one message.</summary>
    /// <param name="ping">The ping, with at most 65,535 returns.</param>
    /// <returns>The message.</returns>
    public static byte[] Encode(DecodedSonarPing ping)
    {
        ArgumentNullException.ThrowIfNull(ping);
        if (ping.Returns.Count > ushort.MaxValue)
        {
            throw new ArgumentException($"A message holds at most {ushort.MaxValue} returns, not {ping.Returns.Count}.", nameof(ping));
        }

        var buffer = new byte[FrameLength(ping.Returns.Count)];
        var span = buffer.AsSpan();
        Magic.CopyTo(span);
        span[4] = Version;
        BinaryPrimitives.WriteUInt16LittleEndian(span[6..], (ushort)ping.Returns.Count);
        BinaryPrimitives.WriteInt64LittleEndian(span[8..], (ping.TimestampUtc - DateTimeOffset.UnixEpoch).Ticks / TimeSpan.TicksPerMicrosecond);
        BinaryPrimitives.WriteSingleLittleEndian(span[16..], (float)ping.MaxRangeMetres);
        BinaryPrimitives.WriteSingleLittleEndian(span[20..], (float)ping.HorizontalFieldOfViewDegrees);
        var at = span[HeaderLength..];
        foreach (var r in ping.Returns)
        {
            BinaryPrimitives.WriteSingleLittleEndian(at, (float)r.ForwardMetres);
            BinaryPrimitives.WriteSingleLittleEndian(at[4..], (float)r.StarboardMetres);
            BinaryPrimitives.WriteSingleLittleEndian(at[8..], r.DepthBelowTransducerMetres);
            BinaryPrimitives.WriteSingleLittleEndian(at[12..], r.UncertaintyMetres);
            BinaryPrimitives.WriteSingleLittleEndian(at[16..], r.Confidence);
            BinaryPrimitives.WriteUInt32LittleEndian(at[20..], r.IsInWaterTarget ? InWaterTarget : 0);
            at = at[ReturnLength..];
        }

        BinaryPrimitives.WriteUInt32LittleEndian(at, Checksum(span[..^ChecksumLength]));
        return buffer;
    }

    /// <inheritdoc />
    /// <remarks>Returns whose position, depth or confidence isn't a number are left out of the ping.</remarks>
    public bool TryDecode(SonarPacket packet, ICollection<DecodedSonarPing> pings)
    {
        ArgumentNullException.ThrowIfNull(pings);
        var span = packet.Payload.Span;
        if (span.Length < HeaderLength + ChecksumLength || !span.StartsWith(Magic) || span[4] != Version)
        {
            return false;
        }

        var count = BinaryPrimitives.ReadUInt16LittleEndian(span[6..]);
        if (span.Length != FrameLength(count)
            || BinaryPrimitives.ReadUInt32LittleEndian(span[^ChecksumLength..]) != Checksum(span[..^ChecksumLength]))
        {
            return false;
        }

        var microseconds = BinaryPrimitives.ReadInt64LittleEndian(span[8..]);
        var range = BinaryPrimitives.ReadSingleLittleEndian(span[16..]);
        var sector = BinaryPrimitives.ReadSingleLittleEndian(span[20..]);
        if (microseconds < 0
            || microseconds > (DateTimeOffset.MaxValue - DateTimeOffset.UnixEpoch).Ticks / TimeSpan.TicksPerMicrosecond
            || !float.IsFinite(range) || range <= 0
            || !(sector is > 0 and <= 360))
        {
            return false;
        }

        var returns = new List<SonarBeamReturn>(count);
        for (var at = span[HeaderLength..^ChecksumLength]; at.Length > 0; at = at[ReturnLength..])
        {
            var forward = BinaryPrimitives.ReadSingleLittleEndian(at);
            var starboard = BinaryPrimitives.ReadSingleLittleEndian(at[4..]);
            var depth = BinaryPrimitives.ReadSingleLittleEndian(at[8..]);
            var confidence = BinaryPrimitives.ReadSingleLittleEndian(at[16..]);
            if (float.IsFinite(forward) && float.IsFinite(starboard) && float.IsFinite(depth) && float.IsFinite(confidence))
            {
                returns.Add(new SonarBeamReturn(
                    forward,
                    starboard,
                    depth,
                    BinaryPrimitives.ReadSingleLittleEndian(at[12..]),
                    confidence,
                    (BinaryPrimitives.ReadUInt32LittleEndian(at[20..]) & InWaterTarget) != 0));
            }
        }

        pings.Add(new DecodedSonarPing(
            DateTimeOffset.UnixEpoch.AddTicks(microseconds * TimeSpan.TicksPerMicrosecond),
            range,
            sector,
            returns));
        return true;
    }

    /// <inheritdoc />
    public SonarFrameScan Scan(ReadOnlySpan<byte> buffer)
    {
        var start = 0;
        while (true)
        {
            var next = buffer[start..].IndexOf(Magic);
            if (next < 0)
            {
                // The end may hold the first bytes of a magic.
                return new SonarFrameScan(Math.Max(start, buffer.Length - (Magic.Length - 1)));
            }

            start += next;
            var rest = buffer[start..];
            if (rest.Length < HeaderLength)
            {
                return new SonarFrameScan(start);
            }

            if (rest[4] != Version)
            {
                start += Magic.Length;
                continue;
            }

            var length = FrameLength(BinaryPrimitives.ReadUInt16LittleEndian(rest[6..]));
            if (rest.Length < length)
            {
                return new SonarFrameScan(start);
            }

            // A chance match, or a damaged message: look for the next magic.
            if (BinaryPrimitives.ReadUInt32LittleEndian(rest[(length - ChecksumLength)..]) == Checksum(rest[..(length - ChecksumLength)]))
            {
                return new SonarFrameScan(start + length, start, length);
            }

            start += Magic.Length;
        }
    }

    private static int FrameLength(int returns) => HeaderLength + (returns * ReturnLength) + ChecksumLength;

    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        var crc = uint.MaxValue;
        while (data.Length >= sizeof(ulong))
        {
            crc = BitOperations.Crc32C(crc, BinaryPrimitives.ReadUInt64LittleEndian(data));
            data = data[sizeof(ulong)..];
        }

        foreach (var b in data)
        {
            crc = BitOperations.Crc32C(crc, b);
        }

        return ~crc;
    }
}
