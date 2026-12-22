namespace EncDotNet.S100.Addins.Sdk.Position;

/// <summary>
/// An own-ship position fix. The SDK checks values when the fix is reported;
/// the ranges are given on each property.
/// </summary>
public sealed record PositionFix
{
    /// <summary>When the receiver measured it.</summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>The latitude, in WGS-84 degrees, from −90 to 90.</summary>
    public required double Latitude { get; init; }

    /// <summary>The longitude, in WGS-84 degrees, from −180 to 180.</summary>
    public required double Longitude { get; init; }

    /// <summary>How the fix was obtained. <see cref="PositionFixQuality.NoFix"/> tells the host there's no position.</summary>
    public PositionFixQuality Quality { get; init; }

    /// <summary>The height above the WGS-84 ellipsoid, in metres.</summary>
    public double? AltitudeMetres { get; init; }

    /// <summary>The course over ground, in degrees true, from 0 to 360.</summary>
    public double? CourseOverGroundDegrees { get; init; }

    /// <summary>The speed over ground, in knots; not negative.</summary>
    public double? SpeedOverGroundKnots { get; init; }

    /// <summary>The true heading, in degrees, from 0 to 360.</summary>
    public double? HeadingDegrees { get; init; }

    /// <summary>The rate of turn, in degrees a minute; positive to starboard.</summary>
    public double? RateOfTurnDegreesPerMinute { get; init; }

    /// <summary>The magnetic variation, in degrees from −180 to 180; positive east.</summary>
    public double? MagneticVariationDegrees { get; init; }

    /// <summary>The horizontal accuracy, in metres; not negative.</summary>
    public double? HorizontalAccuracyMetres { get; init; }

    /// <summary>The vertical accuracy, in metres; not negative.</summary>
    public double? VerticalAccuracyMetres { get; init; }

    /// <summary>The horizontal dilution of precision; not negative.</summary>
    public double? Hdop { get; init; }

    /// <summary>The number of satellites used; not negative.</summary>
    public int? SatellitesInUse { get; init; }
}

/// <summary>A heading from a compass or other sensor, apart from a fix.</summary>
public sealed record HeadingReading
{
    /// <summary>When the sensor measured it.</summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>The true heading, in degrees, from 0 to 360.</summary>
    public double? HeadingDegrees { get; init; }

    /// <summary>The rate of turn, in degrees a minute; positive to starboard.</summary>
    public double? RateOfTurnDegreesPerMinute { get; init; }

    /// <summary>The magnetic variation, in degrees from −180 to 180; positive east.</summary>
    public double? MagneticVariationDegrees { get; init; }
}

/// <summary>How a position fix was obtained.</summary>
public enum PositionFixQuality
{
    /// <summary>Not known.</summary>
    Unknown,

    /// <summary>There's no position.</summary>
    NoFix,

    /// <summary>From the network, such as Wi-Fi or cell towers.</summary>
    Network,

    /// <summary>A satellite fix without corrections.</summary>
    Autonomous,

    /// <summary>A satellite fix with differential corrections, such as SBAS.</summary>
    Differential,

    /// <summary>A real-time kinematic fix with float ambiguities.</summary>
    RtkFloat,

    /// <summary>A real-time kinematic fix with fixed ambiguities.</summary>
    RtkFixed,

    /// <summary>Dead reckoned from the last fix.</summary>
    DeadReckoned,

    /// <summary>Made up, for a demonstration or a test.</summary>
    Simulated,
}

/// <summary>The accuracy the host would like.</summary>
public enum PositionAccuracy
{
    /// <summary>The host didn't say.</summary>
    Unspecified,

    /// <summary>As accurate as the receiver can be.</summary>
    High,

    /// <summary>A balance of accuracy and power.</summary>
    Balanced,

    /// <summary>Coarse is enough.</summary>
    Coarse,
}

/// <summary>What a position provider is doing, as the host shows it.</summary>
public enum PositionProviderState
{
    /// <summary>Connecting to the receiver.</summary>
    Connecting,

    /// <summary>Connected, and waiting for a fix.</summary>
    AcquiringFix,

    /// <summary>Sending fixes.</summary>
    Streaming,

    /// <summary>Connected, but the receiver has no fix.</summary>
    NoFix,

    /// <summary>The system refused access to the receiver.</summary>
    PermissionDenied,

    /// <summary>The receiver isn't there.</summary>
    Unavailable,

    /// <summary>Lost the receiver and trying again.</summary>
    Reconnecting,

    /// <summary>The receiver's service refused the credentials.</summary>
    AuthenticationFailed,

    /// <summary>Something else is wrong; the message says what.</summary>
    Error,
}

/// <summary>How often and how accurately the host wants fixes. The provider uses it as a hint.</summary>
public sealed record PositionRequest
{
    /// <summary>The accuracy the host would like.</summary>
    public PositionAccuracy DesiredAccuracy { get; init; }

    /// <summary>The shortest time the host wants between fixes; <c>null</c> when it didn't say.</summary>
    public TimeSpan? MinUpdateInterval { get; init; }

    /// <summary>The shortest distance, in metres, the host wants between fixes; <c>null</c> when it didn't say.</summary>
    public double? MinDistanceMetres { get; init; }
}
