using System.Globalization;
using System.Text.Json;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>
/// Trim-safe JSON parser for <c>gpsd</c> JSON protocol messages (<c>TPV</c>,
/// <c>SKY</c>, and <c>ATT</c>).
/// </summary>
public static class GpsdJsonParser
{
    /// <summary>Parsed <c>TPV</c> (time-position-velocity) report from <c>gpsd</c>.</summary>
    public sealed record TpvReport
    {
        /// <summary>NMEA/gpsd fix mode: 0 = unknown, 1 = no fix, 2 = 2D, 3 = 3D.</summary>
        public int Mode { get; init; }

        /// <summary>Whether <see cref="Mode"/> indicates a 2D or 3D fix with finite coordinates.</summary>
        public bool HasFix => Mode >= 2 && Latitude.HasValue && Longitude.HasValue;

        /// <summary>WGS-84 latitude in decimal degrees.</summary>
        public double? Latitude { get; init; }

        /// <summary>WGS-84 longitude in decimal degrees.</summary>
        public double? Longitude { get; init; }

        /// <summary>UTC fix timestamp reported by <c>gpsd</c>, or <see langword="null"/>.</summary>
        public DateTimeOffset? Timestamp { get; init; }

        /// <summary>Course over ground (degrees true).</summary>
        public Angle? CourseOverGround { get; init; }

        /// <summary>Speed over ground (converted from <c>gpsd</c> m/s).</summary>
        public Speed? SpeedOverGround { get; init; }

        /// <summary>Altitude in metres (<c>altMSL</c>, falling back to <c>altHAE</c> / <c>alt</c>).</summary>
        public Length? Altitude { get; init; }

        /// <summary>Estimated horizontal accuracy radius (<c>eph</c>, or <c>hypot(epx, epy)</c>).</summary>
        public Length? HorizontalAccuracy { get; init; }

        /// <summary>Estimated vertical accuracy (<c>epv</c>).</summary>
        public Length? VerticalAccuracy { get; init; }

        /// <summary>Magnetic variation in degrees (east positive).</summary>
        public Angle? MagneticVariation { get; init; }

        /// <summary>Derived fix quality from <c>mode</c> and <c>status</c>.</summary>
        public PositionFixQuality Quality { get; init; }
    }

    /// <summary>Parsed <c>SKY</c> (satellite &amp; DOP) report from <c>gpsd</c>.</summary>
    public sealed record SkyReport
    {
        /// <summary>Horizontal dilution of precision, or <see langword="null"/>.</summary>
        public double? Hdop { get; init; }

        /// <summary>Number of satellites used in the fix, or <see langword="null"/>.</summary>
        public int? SatellitesInUse { get; init; }
    }

    /// <summary>Parsed <c>ATT</c> (vehicle attitude / heading) report from <c>gpsd</c>.</summary>
    public sealed record AttReport
    {
        /// <summary>UTC timestamp, or <see langword="null"/>.</summary>
        public DateTimeOffset? Timestamp { get; init; }

        /// <summary>True heading (degrees true), or <see langword="null"/>.</summary>
        public Angle? Heading { get; init; }
    }

    /// <summary>
    /// Attempts to parse one newline-delimited <c>gpsd</c> JSON line into a
    /// <see cref="TpvReport"/>, <see cref="SkyReport"/>, or <see cref="AttReport"/>.
    /// </summary>
    /// <param name="line">One JSON line from <c>gpsd</c>.</param>
    /// <param name="tpv">Populated when the line is a <c>TPV</c> object.</param>
    /// <param name="sky">Populated when the line is a <c>SKY</c> object.</param>
    /// <param name="att">Populated when the line is an <c>ATT</c> object.</param>
    /// <returns><see langword="true"/> if the line was a recognized <c>TPV</c>, <c>SKY</c>, or <c>ATT</c> object.</returns>
    public static bool TryParseLine(
        string? line,
        out TpvReport? tpv,
        out SkyReport? sky,
        out AttReport? att)
    {
        tpv = null;
        sky = null;
        att = null;
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("class", out var classProp)
                || classProp.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            switch (classProp.GetString())
            {
                case "TPV":
                    tpv = ParseTpv(root);
                    return true;

                case "SKY":
                    sky = ParseSky(root);
                    return true;

                case "ATT":
                    att = ParseAtt(root);
                    return true;

                default:
                    return false;
            }
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static TpvReport ParseTpv(JsonElement root)
    {
        var mode = TryGetInt(root, "mode") ?? 0;
        var lat = TryGetDouble(root, "lat");
        var lon = TryGetDouble(root, "lon");
        if (lat is < -90 or > 90 || lon is < -180 or > 180)
        {
            lat = null;
            lon = null;
        }

        var status = TryGetInt(root, "status");
        var quality = MapQuality(mode, status);
        var track = TryGetDouble(root, "track");
        var speed = TryGetDouble(root, "speed");
        var alt = TryGetDouble(root, "altMSL") ?? TryGetDouble(root, "altHAE") ?? TryGetDouble(root, "alt");
        var eph = TryGetDouble(root, "eph");
        var epx = TryGetDouble(root, "epx");
        var epy = TryGetDouble(root, "epy");
        Length? horizontalAccuracy = eph is >= 0
            ? Length.FromMetres(eph.Value)
            : epx is >= 0 && epy is >= 0
                ? Length.FromMetres(double.Hypot(epx.Value, epy.Value))
                : null;
        var epv = TryGetDouble(root, "epv");
        var magvar = TryGetDouble(root, "magvar");

        return new TpvReport
        {
            Mode = mode,
            Latitude = mode >= 2 ? lat : null,
            Longitude = mode >= 2 ? lon : null,
            Timestamp = TryGetTimestamp(root, "time"),
            CourseOverGround = track is >= 0 and <= 360 ? Angle.FromDegrees(track.Value % 360.0) : null,
            SpeedOverGround = speed is >= 0 ? Speed.FromMetresPerSecond(speed.Value) : null,
            Altitude = alt.HasValue ? Length.FromMetres(alt.Value) : null,
            HorizontalAccuracy = horizontalAccuracy,
            VerticalAccuracy = epv is >= 0 ? Length.FromMetres(epv.Value) : null,
            MagneticVariation = magvar is >= -180 and <= 180 ? Angle.FromDegrees(magvar.Value) : null,
            Quality = quality,
        };
    }

    private static SkyReport ParseSky(JsonElement root)
    {
        var hdop = TryGetDouble(root, "hdop") is { } h and >= 0 ? h : (double?)null;
        var uSat = TryGetInt(root, "uSat");
        if (uSat is null && root.TryGetProperty("satellites", out var satsProp) && satsProp.ValueKind == JsonValueKind.Array)
        {
            var usedCount = 0;
            foreach (var sat in satsProp.EnumerateArray())
            {
                if (sat.ValueKind == JsonValueKind.Object
                    && sat.TryGetProperty("used", out var usedProp)
                    && usedProp.ValueKind == JsonValueKind.True)
                {
                    usedCount++;
                }
            }

            uSat = usedCount;
        }

        return new SkyReport
        {
            Hdop = hdop,
            SatellitesInUse = uSat is >= 0 ? uSat : null,
        };
    }

    private static AttReport ParseAtt(JsonElement root)
    {
        var heading = TryGetDouble(root, "heading");
        return new AttReport
        {
            Timestamp = TryGetTimestamp(root, "time"),
            Heading = heading is >= 0 and <= 360 ? Angle.FromDegrees(heading.Value % 360.0) : null,
        };
    }

    private static PositionFixQuality MapQuality(int mode, int? status)
    {
        if (mode < 2)
        {
            return PositionFixQuality.NoFix;
        }

        return status switch
        {
            0 => PositionFixQuality.NoFix,
            2 => PositionFixQuality.Differential,
            3 => PositionFixQuality.RtkFixed,
            4 => PositionFixQuality.RtkFloat,
            5 => PositionFixQuality.DeadReckoned,
            9 => PositionFixQuality.Simulated,
            _ => PositionFixQuality.Autonomous,
        };
    }

    private static double? TryGetDouble(JsonElement root, string name) =>
        root.TryGetProperty(name, out var prop)
        && prop.ValueKind == JsonValueKind.Number
        && prop.TryGetDouble(out var v)
        && double.IsFinite(v)
            ? v
            : null;

    private static int? TryGetInt(JsonElement root, string name) =>
        root.TryGetProperty(name, out var prop)
        && prop.ValueKind == JsonValueKind.Number
        && prop.TryGetInt32(out var v)
            ? v
            : null;

    private static DateTimeOffset? TryGetTimestamp(JsonElement root, string name) =>
        root.TryGetProperty(name, out var prop)
        && prop.ValueKind == JsonValueKind.String
        && DateTimeOffset.TryParse(prop.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt)
            ? dt
            : null;
}
