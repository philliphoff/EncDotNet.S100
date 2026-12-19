using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Nmea;

/// <summary>
/// A decoded NMEA 0183 sentence. <see cref="NmeaDecoder.TryDecode(NmeaSentence, out NmeaMessage?)"/> returns
/// one of the derived records for the formatters it knows, whatever the talker.
/// </summary>
/// <remarks>
/// Every value is nullable: NMEA fields may be null (empty), and a value the
/// sentence marks invalid is dropped rather than passed on.
/// </remarks>
public abstract record NmeaMessage
{
    /// <summary>The talker that sent the sentence, e.g. <c>WI</c> (weather instrument) or <c>II</c> (integrated instrumentation).</summary>
    public required string Talker { get; init; }
}

/// <summary>Which wind <see cref="MwvSentence"/> reports.</summary>
public enum WindReference
{
    /// <summary><c>R</c>: relative (apparent) wind, as felt on board.</summary>
    Relative,

    /// <summary><c>T</c>: true (theoretical) wind, computed by the instruments from apparent wind and the vessel's speed, usually through the water.</summary>
    True,
}

/// <summary>
/// <c>MWV</c>, wind speed and angle: the wind angle relative to the bow,
/// clockwise 0° to 360°, and its speed.
/// </summary>
/// <param name="Angle">The angle the wind comes from, clockwise from the bow; <see langword="null"/> when null.</param>
/// <param name="Reference">Relative (apparent) or true.</param>
/// <param name="Speed">The wind speed, converted from the sentence's unit (<c>N</c> knots, <c>M</c> m/s, <c>K</c> km/h, <c>S</c> statute mph); <see langword="null"/> when null or the unit is unknown.</param>
/// <param name="IsValid">The status field: <see langword="false"/> when it is <c>V</c> (data invalid).</param>
public sealed record MwvSentence(Angle? Angle, WindReference Reference, Speed? Speed, bool IsValid) : NmeaMessage;

/// <summary>
/// <c>MWD</c>, wind direction and speed: the true direction the wind blows
/// from, referenced to true and magnetic north, and its speed. Instruments
/// usually compute it over the ground, from apparent wind, heading and GNSS
/// motion.
/// </summary>
/// <param name="TrueDirection">The direction the wind comes from, degrees true.</param>
/// <param name="MagneticDirection">The direction the wind comes from, degrees magnetic.</param>
/// <param name="Speed">The wind speed: the knots field, or the m/s field when knots is null.</param>
public sealed record MwdSentence(Angle? TrueDirection, Angle? MagneticDirection, Speed? Speed) : NmeaMessage;

/// <summary><c>MTW</c>, mean temperature of water.</summary>
/// <param name="Celsius">The water temperature in degrees Celsius; <see langword="null"/> when null or not in <c>C</c>.</param>
public sealed record MtwSentence(double? Celsius) : NmeaMessage;

/// <summary>One measurement of an <see cref="XdrSentence"/>.</summary>
/// <param name="Type">The transducer type, e.g. <c>C</c> temperature, <c>P</c> pressure, <c>H</c> humidity, <c>A</c> angle.</param>
/// <param name="Value">The value; <see langword="null"/> when null.</param>
/// <param name="Units">The units, e.g. <c>C</c> Celsius, <c>B</c> bars, <c>P</c> pascals.</param>
/// <param name="Name">The transducer's name, which the standard leaves to the maker, e.g. <c>AIRTEMP</c>, <c>Barometer</c> or <c>ENV_OUTAIR_T</c>.</param>
public sealed record XdrMeasurement(char Type, double? Value, string Units, string Name);

/// <summary>
/// <c>XDR</c>, transducer measurements: any number of type, value, units and
/// name groups. <see cref="AirTemperatureCelsius"/> and
/// <see cref="PressureHectopascals"/> pick out the weather ones.
/// </summary>
/// <param name="Measurements">The measurements, in the sentence's order.</param>
public sealed record XdrSentence(IReadOnlyList<XdrMeasurement> Measurements) : NmeaMessage
{
    // Names that mark a temperature or pressure as something other than the
    // outside air: engines, tanks, cabins.
    private static readonly string[] NotWeather =
        ["ENGINE", "OIL", "FUEL", "COOLANT", "EXHAUST", "TANK", "HYD", "CABIN", "INSIDE", "ROOM", "FRIDGE", "FREEZER", "BATT", "WATER", "SEA"];

    /// <summary>
    /// The outside air temperature in degrees Celsius: the first <c>C</c>
    /// measurement in <c>C</c> whose name doesn't mark it as something else
    /// (an engine, a tank, a cabin, the sea), between -60 °C and 60 °C.
    /// </summary>
    /// <remarks>
    /// Makers name the transducer as they like (<c>AIRTEMP</c>, <c>TempAir</c>,
    /// <c>ENV_OUTAIR_T</c>, <c>TEMP</c> or nothing), so the name is only used
    /// to rule a reading out, and the range to rule out nonsense.
    /// </remarks>
    public double? AirTemperatureCelsius =>
        Measurements.FirstOrDefault(m =>
            m.Type == 'C'
            && string.Equals(m.Units, "C", StringComparison.OrdinalIgnoreCase)
            && m.Value is >= -60 and <= 60
            && IsWeatherName(m.Name))?.Value;

    /// <summary>
    /// The barometric pressure in hectopascals: the first <c>P</c> measurement
    /// in bars (<c>B</c>) or pascals (<c>P</c>) whose name doesn't mark it as
    /// something else (oil, fuel, a tank), between 850 hPa and 1,100 hPa.
    /// </summary>
    /// <remarks>
    /// The range keeps engine and tank pressures out even when their names
    /// don't. Some senders mislabel hectopascals as pascals; a value in the
    /// range as given is taken as hectopascals.
    /// </remarks>
    public double? PressureHectopascals
    {
        get
        {
            foreach (var m in Measurements)
            {
                if (m.Type != 'P' || m.Value is not { } v || !IsWeatherName(m.Name))
                    continue;

                double? hpa = m.Units.ToUpperInvariant() switch
                {
                    "B" => v * 1000,
                    "P" => v is >= 850 and <= 1100 ? v : v / 100,
                    _ => null,
                };
                if (hpa is >= 850 and <= 1100)
                    return hpa;
            }
            return null;
        }
    }

    private static bool IsWeatherName(string name)
    {
        if (string.IsNullOrEmpty(name))
            return true;
        var upper = name.ToUpperInvariant();
        if (upper.Contains("AIR", StringComparison.Ordinal) || upper.Contains("BARO", StringComparison.Ordinal) || upper.Contains("ATMOS", StringComparison.Ordinal))
            return true;
        foreach (var word in NotWeather)
        {
            if (upper.Contains(word, StringComparison.Ordinal))
                return false;
        }
        return true;
    }
}

/// <summary><c>HDT</c>, heading true.</summary>
/// <param name="Heading">The heading, degrees true.</param>
public sealed record HdtSentence(Angle? Heading) : NmeaMessage;

/// <summary><c>HDG</c>, heading, deviation and variation.</summary>
/// <param name="MagneticSensorHeading">The magnetic sensor heading, degrees.</param>
/// <param name="Deviation">The compass deviation, east positive.</param>
/// <param name="Variation">The magnetic variation, east positive.</param>
public sealed record HdgSentence(Angle? MagneticSensorHeading, Angle? Deviation, Angle? Variation) : NmeaMessage
{
    /// <summary>
    /// The true heading: sensor heading plus deviation plus variation, when
    /// the sensor heading and the variation are known (a null deviation counts
    /// as zero, as the compass may already be corrected).
    /// </summary>
    public Angle? TrueHeading => MagneticSensorHeading is { } h && Variation is { } v
        ? NmeaAngles.Normalise(h + (Deviation ?? Angle.Zero) + v)
        : null;
}

/// <summary><c>VHW</c>, water speed and heading.</summary>
/// <param name="TrueHeading">The heading, degrees true.</param>
/// <param name="MagneticHeading">The heading, degrees magnetic.</param>
/// <param name="SpeedThroughWater">The speed through the water: the knots field, or the km/h field when knots is null.</param>
public sealed record VhwSentence(Angle? TrueHeading, Angle? MagneticHeading, Speed? SpeedThroughWater) : NmeaMessage;

/// <summary><c>RMC</c>, recommended minimum specific GNSS data.</summary>
/// <param name="Time">The fix time (UTC) from the time and date fields, or <see langword="null"/> when either is null.</param>
/// <param name="Position">The position, or <see langword="null"/> when null or the fix is invalid.</param>
/// <param name="SpeedOverGround">The speed over ground, or <see langword="null"/> when null or the fix is invalid.</param>
/// <param name="CourseOverGround">The course over ground, degrees true, or <see langword="null"/> when null or the fix is invalid.</param>
/// <param name="MagneticVariation">The magnetic variation, east positive.</param>
/// <param name="IsValid">Whether the status is <c>A</c> and the mode indicator (when present) isn't <c>N</c>.</param>
public sealed record RmcSentence(
    DateTimeOffset? Time,
    GeoPosition? Position,
    Speed? SpeedOverGround,
    Angle? CourseOverGround,
    Angle? MagneticVariation,
    bool IsValid) : NmeaMessage;

/// <summary><c>VTG</c>, course over ground and ground speed.</summary>
/// <param name="CourseOverGround">The course over ground, degrees true.</param>
/// <param name="SpeedOverGround">The speed over ground: the knots field, or the km/h field when knots is null.</param>
/// <param name="IsValid">Whether the mode indicator (when present) isn't <c>N</c>.</param>
public sealed record VtgSentence(Angle? CourseOverGround, Speed? SpeedOverGround, bool IsValid) : NmeaMessage;

/// <summary>The GNSS fix quality indicator reported in <see cref="GgaSentence"/> (NMEA 0183 v4.11 §8.3).</summary>
public enum GgaFixQuality
{
    /// <summary><c>0</c>: fix not available or invalid.</summary>
    Invalid = 0,

    /// <summary><c>1</c>: GPS / SPS autonomous fix.</summary>
    Gps = 1,

    /// <summary><c>2</c>: differential GPS / SBAS fix.</summary>
    DifferentialGps = 2,

    /// <summary><c>3</c>: GPS PPS mode fix.</summary>
    Pps = 3,

    /// <summary><c>4</c>: Real Time Kinematic (RTK) fixed integers.</summary>
    RealTimeKinematic = 4,

    /// <summary><c>5</c>: Float RTK.</summary>
    FloatRtk = 5,

    /// <summary><c>6</c>: estimated (dead reckoning) mode.</summary>
    Estimated = 6,

    /// <summary><c>7</c>: manual input mode.</summary>
    Manual = 7,

    /// <summary><c>8</c>: simulation mode.</summary>
    Simulation = 8,
}

/// <summary><c>GGA</c>, Global Positioning System fix data.</summary>
/// <param name="TimeOfDay">UTC time of day of the fix, or <see langword="null"/> when empty or malformed.</param>
/// <param name="Position">The position, or <see langword="null"/> when null or <see cref="Quality"/> is <see cref="GgaFixQuality.Invalid"/>.</param>
/// <param name="Quality">The fix quality indicator.</param>
/// <param name="SatellitesInUse">The number of satellites in use (0–99), or <see langword="null"/> when absent.</param>
/// <param name="Hdop">Horizontal dilution of precision, or <see langword="null"/> when absent.</param>
/// <param name="Altitude">Antenna altitude above mean sea level (geoid) when reported in metres.</param>
/// <param name="GeoidSeparation">Geoidal separation when reported in metres.</param>
public sealed record GgaSentence(
    TimeSpan? TimeOfDay,
    GeoPosition? Position,
    GgaFixQuality Quality,
    int? SatellitesInUse,
    double? Hdop,
    Length? Altitude,
    Length? GeoidSeparation) : NmeaMessage
{
    /// <summary>Whether <see cref="Quality"/> indicates an available fix (not <see cref="GgaFixQuality.Invalid"/>).</summary>
    public bool IsValid => Quality != GgaFixQuality.Invalid;
}

/// <summary><c>GLL</c>, geographic position — latitude and longitude.</summary>
/// <param name="Position">The position, or <see langword="null"/> when null or invalid.</param>
/// <param name="TimeOfDay">UTC time of day of the fix, or <see langword="null"/> when absent.</param>
/// <param name="IsValid">Whether the status is <c>A</c> and the mode indicator (when present) isn't <c>N</c>.</param>
public sealed record GllSentence(GeoPosition? Position, TimeSpan? TimeOfDay, bool IsValid) : NmeaMessage;

/// <summary><c>GST</c>, GNSS pseudorange error statistics.</summary>
/// <param name="TimeOfDay">UTC time of day of the associated fix, or <see langword="null"/> when absent.</param>
/// <param name="RmsMetres">RMS value of the standard deviation of the range inputs, in metres.</param>
/// <param name="SemiMajorError">Standard deviation of semi-major axis of error ellipse.</param>
/// <param name="SemiMinorError">Standard deviation of semi-minor axis of error ellipse.</param>
/// <param name="SemiMajorOrientation">Orientation of semi-major axis of error ellipse, degrees true.</param>
/// <param name="LatitudeSigma">Standard deviation of latitude error.</param>
/// <param name="LongitudeSigma">Standard deviation of longitude error.</param>
/// <param name="AltitudeSigma">Standard deviation of altitude error.</param>
public sealed record GstSentence(
    TimeSpan? TimeOfDay,
    double? RmsMetres,
    Length? SemiMajorError,
    Length? SemiMinorError,
    Angle? SemiMajorOrientation,
    Length? LatitudeSigma,
    Length? LongitudeSigma,
    Length? AltitudeSigma) : NmeaMessage
{
    /// <summary>
    /// Horizontal 1-sigma DRMS accuracy derived from <see cref="LatitudeSigma"/> and
    /// <see cref="LongitudeSigma"/>, falling back to <see cref="SemiMajorError"/>.
    /// </summary>
    public Length? HorizontalAccuracy =>
        LatitudeSigma is { } lat && LongitudeSigma is { } lon
            ? Length.FromMetres(double.Hypot(lat.TotalMetres, lon.TotalMetres))
            : SemiMajorError;
}

/// <summary><c>ROT</c>, rate of turn (degrees per minute; positive starboard, negative port).</summary>
/// <param name="RateOfTurnDegPerMin">Rate of turn in degrees per minute, or <see langword="null"/> when null or invalid.</param>
/// <param name="IsValid">Whether the status field is <c>A</c>.</param>
public sealed record RotSentence(double? RateOfTurnDegPerMin, bool IsValid) : NmeaMessage;

/// <summary>The GNSS fix dimensionality reported in <see cref="GsaSentence"/>.</summary>
public enum GsaFixMode
{
    /// <summary>Unknown or missing mode.</summary>
    Unknown = 0,

    /// <summary><c>1</c>: fix not available.</summary>
    NoFix = 1,

    /// <summary><c>2</c>: 2D fix.</summary>
    Fix2D = 2,

    /// <summary><c>3</c>: 3D fix.</summary>
    Fix3D = 3,
}

/// <summary><c>GSA</c>, GNSS DOP and active satellites.</summary>
/// <param name="FixMode">Fix dimensionality (none, 2D, 3D).</param>
/// <param name="Pdop">Position dilution of precision.</param>
/// <param name="Hdop">Horizontal dilution of precision.</param>
/// <param name="Vdop">Vertical dilution of precision.</param>
public sealed record GsaSentence(
    GsaFixMode FixMode,
    double? Pdop,
    double? Hdop,
    double? Vdop) : NmeaMessage;

/// <summary><c>ZDA</c>, time and date.</summary>
/// <param name="Time">UTC instant built from time, day, month, and year fields, or <see langword="null"/> when incomplete.</param>
public sealed record ZdaSentence(DateTimeOffset? Time) : NmeaMessage;

/// <summary><c>DBT</c>, depth below transducer, from an echo sounder.</summary>
/// <param name="BelowTransducer">
/// The depth of water below the transducer, from the metres field, or the feet
/// or fathoms one when that's all there is; <see langword="null"/> when null.
/// </param>
public sealed record DbtSentence(Depth? BelowTransducer) : NmeaMessage;

/// <summary><c>DPT</c>, depth below the transducer with its offset.</summary>
/// <param name="BelowTransducer">The depth of water below the transducer; <see langword="null"/> when null.</param>
/// <param name="Offset">
/// Positive: the distance from the transducer up to the waterline. Negative:
/// from the transducer down to the keel. <see langword="null"/> when null.
/// </param>
/// <param name="MaximumRange">The sounder's range scale in use; <see langword="null"/> when null or before NMEA 0183 v3.0.</param>
public sealed record DptSentence(Depth? BelowTransducer, Length? Offset, Depth? MaximumRange) : NmeaMessage
{
    /// <summary>The depth below the waterline, when the offset gives the transducer's depth.</summary>
    public Depth? BelowSurface => BelowTransducer is { } d && Offset is { TotalMetres: > 0 } o ? Depth.FromLength(d.AsLength() + o) : null;

    /// <summary>The depth below the keel, when the offset gives the keel's depth below the transducer.</summary>
    public Depth? BelowKeel => BelowTransducer is { } d && Offset is { TotalMetres: < 0 } o ? Depth.FromLength(d.AsLength() + o) : null;
}
