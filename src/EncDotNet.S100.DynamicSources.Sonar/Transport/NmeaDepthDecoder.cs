using System.Text;
using EncDotNet.S100.Nmea;

namespace EncDotNet.S100.DynamicSources.Sonar.Transport;

/// <summary>
/// Decodes an ordinary echo sounder's NMEA 0183 <c>DPT</c> and <c>DBT</c>
/// sentences as pings with one return straight below the transducer.
/// </summary>
/// <remarks>
/// <para>
/// It's a fallback for vessels without a swath sonar: it records the depth
/// under the vessel and sees nothing ahead.
/// </para>
/// <para>
/// The sentences carry no time, so a ping takes the time its message arrived;
/// <see cref="SonarIngestOptions.TimeOffset"/> corrects a known delay. The
/// transducer's depth comes from
/// <see cref="SonarPing.TransducerOffsets"/>, and the offset in
/// <c>DPT</c> isn't added as well. Many sounders send both sentences for one
/// sounding; once a <c>DPT</c> has been seen, <c>DBT</c> is ignored so a
/// sounding isn't counted twice. A depth of 0, which sounders send when they've
/// lost the bottom, is ignored.
/// </para>
/// </remarks>
public sealed class NmeaDepthDecoder : ISonarPacketDecoder
{
    // A single beam has no sector; a token one keeps the drawn fan out of sight.
    private const double TokenRangeMetres = 1;
    private const double TokenSectorDegrees = 1;

    private bool _hasDpt;

    /// <inheritdoc />
    public bool TryDecode(SonarPacket packet, ICollection<DecodedSonarPing> pings)
    {
        ArgumentNullException.ThrowIfNull(pings);
        var understood = false;
        foreach (var line in NmeaLineReader.SplitLines(Encoding.Latin1.GetString(packet.Payload.Span)))
        {
            understood |= TryDecodeLine(line, packet.ReceivedUtc, pings);
        }

        return understood;
    }

    internal bool TryDecodeLine(string line, DateTimeOffset receivedUtc, ICollection<DecodedSonarPing> pings)
    {
        if (!NmeaSentence.TryParse(line, out var sentence, out _))
        {
            return false;
        }

        if (!NmeaDecoder.TryDecode(sentence, out var message))
        {
            return true;
        }

        _hasDpt |= message is DptSentence { BelowTransducer: not null };
        var depth = message switch
        {
            DptSentence dpt => dpt.BelowTransducer,
            DbtSentence dbt when !_hasDpt => dbt.BelowTransducer,
            _ => null,
        };
        if (depth is { TotalMetres: > 0 } d)
        {
            pings.Add(new DecodedSonarPing(
                receivedUtc,
                TokenRangeMetres,
                TokenSectorDegrees,
                [new SonarBeamReturn(0, 0, (float)d.TotalMetres)]));
        }

        return true;
    }
}
