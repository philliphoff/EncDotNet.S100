using System.Text;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>
/// Decodes NMEA 0183 encapsulated AIS sentences (<c>!AIVDM</c> / <c>!AIVDO</c>,
/// ITU-R M.1371-5) into typed <see cref="AisMessage"/> records, reassembling
/// multi-fragment payloads across sentences.
/// </summary>
/// <remarks>
/// Supports Class A position reports (types 1, 2, 3), Class A static and voyage
/// data (type 5), Class B standard position reports (type 18), and Class B
/// static data reports (type 24 parts A and B). Wire sentinels (511 heading,
/// 360° COG, 102.3 kt SOG, -128 ROT, 91° lat, 181° lon) are mapped to
/// <see langword="null"/> or rejected cleanly.
/// </remarks>
public sealed class NmeaAisDecoder
{
    private readonly Dictionary<string, FragmentBuffer> _fragments = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, PartABuffer> _type24PartA = [];

    /// <summary>
    /// Feeds one raw NMEA 0183 line into the decoder.
    /// </summary>
    /// <param name="line">Raw NMEA sentence line (for example <c>!AIVDM,1,1,,A,...*hh</c>).</param>
    /// <param name="receivedAt">UTC receive timestamp stamped onto decoded records.</param>
    /// <param name="message">The decoded <see cref="AisMessage"/> when a complete known message was assembled.</param>
    /// <returns><see langword="true"/> when a complete supported AIS message was decoded.</returns>
    public bool TryFeedLine(string? line, DateTimeOffset receivedAt, out AisMessage? message)
    {
        message = null;
        if (!NmeaSentence.TryParse(line, out var sentence, out _))
        {
            return false;
        }

        return TryFeedSentence(sentence, receivedAt, out message);
    }

    /// <summary>
    /// Feeds a parsed <see cref="NmeaSentence"/> into the decoder.
    /// </summary>
    public bool TryFeedSentence(NmeaSentence sentence, DateTimeOffset receivedAt, out AisMessage? message)
    {
        ArgumentNullException.ThrowIfNull(sentence);
        message = null;

        if (sentence.StartCharacter != '!'
            || (!string.Equals(sentence.Formatter, "VDM", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(sentence.Formatter, "VDO", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (sentence.Fields.Count < 6)
        {
            return false;
        }

        if (!int.TryParse(sentence.Field(0), out var fragmentCount) || fragmentCount < 1 || fragmentCount > 9)
        {
            return false;
        }

        if (!int.TryParse(sentence.Field(1), out var fragmentNumber) || fragmentNumber < 1 || fragmentNumber > fragmentCount)
        {
            return false;
        }

        var seqId = sentence.Field(2);
        var channel = sentence.Field(3);
        var payload = sentence.Field(4);
        if (string.IsNullOrEmpty(payload))
        {
            return false;
        }

        if (!int.TryParse(sentence.Field(5), out var fillBits) || fillBits < 0 || fillBits > 5)
        {
            fillBits = 0;
        }

        string completePayload;
        if (fragmentCount == 1)
        {
            completePayload = payload;
        }
        else
        {
            var key = $"{seqId}:{channel}";
            if (fragmentNumber == 1)
            {
                _fragments[key] = new FragmentBuffer(fragmentCount, payload);
                return false;
            }

            if (!_fragments.TryGetValue(key, out var buffer) || buffer.ExpectedNext != fragmentNumber)
            {
                _fragments.Remove(key);
                return false;
            }

            buffer.Append(payload);
            if (fragmentNumber < fragmentCount)
            {
                return false;
            }

            completePayload = buffer.ToPayload();
            _fragments.Remove(key);
        }

        if (!TryDecodePayload(completePayload, fillBits, receivedAt, out message) || message is null)
        {
            return false;
        }

        if (string.Equals(sentence.Formatter, "VDO", StringComparison.OrdinalIgnoreCase))
        {
            message = message with { IsOwnVessel = true };
        }

        return true;
    }

    /// <summary>Decodes an assembled 6-bit armored AIS payload string.</summary>
    public bool TryDecodePayload(string payload, int fillBits, DateTimeOffset receivedAt, out AisMessage? message)
    {
        message = null;
        if (string.IsNullOrEmpty(payload) || !TryUnpackSixBit(payload, fillBits, out var bits, out var bitCount) || bitCount < 38)
        {
            return false;
        }

        var msgType = ReadUInt(bits, 0, 6);
        message = msgType switch
        {
            1 or 2 or 3 => DecodeClassAPosition(bits, bitCount, receivedAt),
            5 => DecodeClassAStatic(bits, bitCount, receivedAt),
            18 => DecodeClassBPosition(bits, bitCount, receivedAt),
            24 => DecodeClassBStatic(bits, bitCount, receivedAt),
            _ => null,
        };

        return message is not null;
    }

    private static AisPositionReport? DecodeClassAPosition(byte[] bits, int bitCount, DateTimeOffset receivedAt)
    {
        if (bitCount < 149)
        {
            return null;
        }

        var mmsi = ReadUInt(bits, 8, 30);
        var navStatusRaw = (int)ReadUInt(bits, 38, 4);
        var rotRaw = ReadInt(bits, 42, 8);
        var sogRaw = ReadUInt(bits, 50, 10);
        var lonRaw = ReadInt(bits, 61, 28);
        var latRaw = ReadInt(bits, 89, 27);
        var cogRaw = ReadUInt(bits, 116, 12);
        var headingRaw = ReadUInt(bits, 128, 9);

        var lat = latRaw / 600_000.0;
        var lon = lonRaw / 600_000.0;
        if (lat < -90.0 || lat > 90.0 || lon < -180.0 || lon > 180.0)
        {
            return null;
        }

        // ITU-R M.1371-5 §3.3.7.2.2: ROT_AIS = 4.733 * sqrt(|ROT_sensor|).
        double? rotDegPerMin = null;
        if (rotRaw is > -128 and < 128 and not 127 and not -127)
        {
            var scaled = rotRaw / 4.733;
            rotDegPerMin = Math.CopySign(scaled * scaled, rotRaw);
        }

        return new AisPositionReport
        {
            Mmsi = mmsi,
            Timestamp = receivedAt,
            Latitude = lat,
            Longitude = lon,
            SpeedOverGround = sogRaw >= 1023 ? null : Speed.FromKnots(sogRaw / 10.0),
            CourseOverGround = cogRaw >= 3600 ? null : Angle.FromDegrees(cogRaw / 10.0),
            Heading = headingRaw >= 511 ? null : Angle.FromDegrees(headingRaw),
            NavigationStatus = Enum.IsDefined(typeof(AisNavigationStatus), navStatusRaw)
                ? (AisNavigationStatus)navStatusRaw
                : AisNavigationStatus.NotDefined,
            RateOfTurnDegPerMin = rotDegPerMin,
        };
    }

    private static AisPositionReport? DecodeClassBPosition(byte[] bits, int bitCount, DateTimeOffset receivedAt)
    {
        if (bitCount < 133)
        {
            return null;
        }

        var mmsi = ReadUInt(bits, 8, 30);
        var sogRaw = ReadUInt(bits, 46, 10);
        var lonRaw = ReadInt(bits, 57, 28);
        var latRaw = ReadInt(bits, 85, 27);
        var cogRaw = ReadUInt(bits, 112, 12);
        var headingRaw = ReadUInt(bits, 124, 9);

        var lat = latRaw / 600_000.0;
        var lon = lonRaw / 600_000.0;
        if (lat < -90.0 || lat > 90.0 || lon < -180.0 || lon > 180.0)
        {
            return null;
        }

        return new AisPositionReport
        {
            Mmsi = mmsi,
            Timestamp = receivedAt,
            Latitude = lat,
            Longitude = lon,
            SpeedOverGround = sogRaw >= 1023 ? null : Speed.FromKnots(sogRaw / 10.0),
            CourseOverGround = cogRaw >= 3600 ? null : Angle.FromDegrees(cogRaw / 10.0),
            Heading = headingRaw >= 511 ? null : Angle.FromDegrees(headingRaw),
            NavigationStatus = null,
            RateOfTurnDegPerMin = null,
        };
    }

    private static AisStaticVoyageData? DecodeClassAStatic(byte[] bits, int bitCount, DateTimeOffset receivedAt)
    {
        if (bitCount < 424)
        {
            return null;
        }

        var mmsi = ReadUInt(bits, 8, 30);
        var imo = ReadUInt(bits, 40, 30);
        var callSign = ReadSixBitString(bits, 70, 42);
        var name = ReadSixBitString(bits, 112, 120);
        var shipTypeRaw = (int)ReadUInt(bits, 232, 8);
        var toBow = (int)ReadUInt(bits, 240, 9);
        var toStern = (int)ReadUInt(bits, 249, 9);
        var toPort = (int)ReadUInt(bits, 258, 6);
        var toStarboard = (int)ReadUInt(bits, 264, 6);
        var draughtRaw = ReadUInt(bits, 294, 8);
        var destination = ReadSixBitString(bits, 302, 120);

        var shipType = (AisShipType)shipTypeRaw;
        AisDimensions? dims = (toBow + toStern) > 0 && (toPort + toStarboard) > 0
            ? new AisDimensions
            {
                LengthMetres = toBow + toStern,
                BeamMetres = toPort + toStarboard,
                BowOffsetMetres = toBow,
                PortOffsetMetres = toPort,
            }
            : null;

        return new AisStaticVoyageData
        {
            Mmsi = mmsi,
            Timestamp = receivedAt,
            ImoNumber = imo > 0 ? imo : null,
            CallSign = callSign,
            VesselName = name,
            ShipType = shipType,
            ShipTypeClass = shipType.ToClass(),
            Dimensions = dims,
            DraughtMetres = draughtRaw > 0 ? draughtRaw / 10.0 : null,
            Destination = destination,
            Eta = null,
        };
    }

    private AisStaticVoyageData? DecodeClassBStatic(byte[] bits, int bitCount, DateTimeOffset receivedAt)
    {
        if (bitCount < 160)
        {
            return null;
        }

        var mmsi = ReadUInt(bits, 8, 30);
        var partNumber = ReadUInt(bits, 38, 2);

        if (partNumber == 0)
        {
            var name = ReadSixBitString(bits, 40, 120);
            _type24PartA[mmsi] = new PartABuffer(name);
            return new AisStaticVoyageData
            {
                Mmsi = mmsi,
                Timestamp = receivedAt,
                VesselName = name,
                ShipType = AisShipType.NotAvailable,
                ShipTypeClass = AisShipTypeClass.Unknown,
            };
        }

        if (partNumber == 1 && bitCount >= 162)
        {
            var shipTypeRaw = (int)ReadUInt(bits, 40, 8);
            var callSign = ReadSixBitString(bits, 90, 42);
            var toBow = (int)ReadUInt(bits, 132, 9);
            var toStern = (int)ReadUInt(bits, 141, 9);
            var toPort = (int)ReadUInt(bits, 150, 6);
            var toStarboard = (int)ReadUInt(bits, 156, 6);

            _type24PartA.TryGetValue(mmsi, out var partA);
            var shipType = (AisShipType)shipTypeRaw;
            AisDimensions? dims = (toBow + toStern) > 0 && (toPort + toStarboard) > 0
                ? new AisDimensions
                {
                    LengthMetres = toBow + toStern,
                    BeamMetres = toPort + toStarboard,
                    BowOffsetMetres = toBow,
                    PortOffsetMetres = toPort,
                }
                : null;

            return new AisStaticVoyageData
            {
                Mmsi = mmsi,
                Timestamp = receivedAt,
                VesselName = partA?.VesselName,
                CallSign = callSign,
                ShipType = shipType,
                ShipTypeClass = shipType.ToClass(),
                Dimensions = dims,
            };
        }

        return null;
    }

    private static bool TryUnpackSixBit(string payload, int fillBits, out byte[] bits, out int bitCount)
    {
        var totalBits = payload.Length * 6 - fillBits;
        if (totalBits <= 0)
        {
            bits = [];
            bitCount = 0;
            return false;
        }

        bits = new byte[(totalBits + 7) / 8];
        var bitPos = 0;
        foreach (var ch in payload)
        {
            var val = ch - 48;
            if (val > 40)
            {
                val -= 8;
            }

            if (val is < 0 or > 63)
            {
                bitCount = 0;
                return false;
            }

            for (var shift = 5; shift >= 0 && bitPos < totalBits; shift--)
            {
                if (((val >> shift) & 1) != 0)
                {
                    bits[bitPos >> 3] |= (byte)(1 << (7 - (bitPos & 7)));
                }

                bitPos++;
            }
        }

        bitCount = totalBits;
        return true;
    }

    private static uint ReadUInt(byte[] bits, int startBit, int length)
    {
        uint value = 0;
        for (var i = 0; i < length; i++)
        {
            var pos = startBit + i;
            var bit = (bits[pos >> 3] >> (7 - (pos & 7))) & 1;
            value = (value << 1) | (uint)bit;
        }

        return value;
    }

    private static int ReadInt(byte[] bits, int startBit, int length)
    {
        var raw = ReadUInt(bits, startBit, length);
        var signBit = 1u << (length - 1);
        if ((raw & signBit) != 0)
        {
            var mask = ~((1u << length) - 1u);
            return (int)(raw | mask);
        }

        return (int)raw;
    }

    private static string? ReadSixBitString(byte[] bits, int startBit, int bitLength)
    {
        var chars = bitLength / 6;
        var sb = new StringBuilder(chars);
        for (var i = 0; i < chars; i++)
        {
            var code = (int)ReadUInt(bits, startBit + i * 6, 6);
            if (code == 0)
            {
                // '@' terminates AIS six-bit strings.
                break;
            }

            sb.Append((char)(code < 32 ? code + 64 : code));
        }

        var trimmed = sb.ToString().Trim();
        return trimmed.Length > 0 ? trimmed : null;
    }

    private sealed class FragmentBuffer(int total, string firstPayload)
    {
        private readonly StringBuilder _builder = new(firstPayload);
        public int ExpectedNext { get; private set; } = 2;
        public int Total { get; } = total;

        public void Append(string payload)
        {
            _builder.Append(payload);
            ExpectedNext++;
        }

        public string ToPayload() => _builder.ToString();
    }

    private sealed record PartABuffer(string? VesselName);
}
