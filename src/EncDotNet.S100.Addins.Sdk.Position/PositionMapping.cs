using EncDotNet.S100.Addins.Protocol.Position.V1;

namespace EncDotNet.S100.Addins.Sdk.Position;

/// <summary>Maps the SDK's position records to and from the <c>position.provider.v1</c> messages.</summary>
internal static class PositionMapping
{
    public static PositionRequest FromProto(PositionAccuracyPreference accuracy, uint? minUpdateIntervalMs, double? minDistanceMetres) => new()
    {
        DesiredAccuracy = FromProto(accuracy),
        MinUpdateInterval = minUpdateIntervalMs is { } ms ? TimeSpan.FromMilliseconds(ms) : null,
        MinDistanceMetres = minDistanceMetres,
    };

    public static PositionAccuracy FromProto(PositionAccuracyPreference accuracy) => accuracy switch
    {
        PositionAccuracyPreference.PositionAccuracyHigh => PositionAccuracy.High,
        PositionAccuracyPreference.PositionAccuracyBalanced => PositionAccuracy.Balanced,
        PositionAccuracyPreference.PositionAccuracyCoarse => PositionAccuracy.Coarse,
        _ => PositionAccuracy.Unspecified,
    };

    public static void Validate(PositionFix fix)
    {
        ArgumentNullException.ThrowIfNull(fix);
        InRange(fix.Latitude, -90, 90, nameof(PositionFix.Latitude));
        InRange(fix.Longitude, -180, 180, nameof(PositionFix.Longitude));
        Finite(fix.AltitudeMetres, nameof(PositionFix.AltitudeMetres));
        InRange(fix.CourseOverGroundDegrees, 0, 360, nameof(PositionFix.CourseOverGroundDegrees));
        InRange(fix.SpeedOverGroundKnots, 0, double.MaxValue, nameof(PositionFix.SpeedOverGroundKnots));
        InRange(fix.HeadingDegrees, 0, 360, nameof(PositionFix.HeadingDegrees));
        Finite(fix.RateOfTurnDegreesPerMinute, nameof(PositionFix.RateOfTurnDegreesPerMinute));
        InRange(fix.MagneticVariationDegrees, -180, 180, nameof(PositionFix.MagneticVariationDegrees));
        InRange(fix.HorizontalAccuracyMetres, 0, double.MaxValue, nameof(PositionFix.HorizontalAccuracyMetres));
        InRange(fix.VerticalAccuracyMetres, 0, double.MaxValue, nameof(PositionFix.VerticalAccuracyMetres));
        InRange(fix.Hdop, 0, double.MaxValue, nameof(PositionFix.Hdop));
        if (fix.SatellitesInUse is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(PositionFix.SatellitesInUse), fix.SatellitesInUse, "SatellitesInUse must not be negative.");
        }

        if (!Enum.IsDefined(fix.Quality))
        {
            throw new ArgumentOutOfRangeException(nameof(PositionFix.Quality), fix.Quality, null);
        }
    }

    public static void Validate(HeadingReading heading)
    {
        ArgumentNullException.ThrowIfNull(heading);
        InRange(heading.HeadingDegrees, 0, 360, nameof(HeadingReading.HeadingDegrees));
        Finite(heading.RateOfTurnDegreesPerMinute, nameof(HeadingReading.RateOfTurnDegreesPerMinute));
        InRange(heading.MagneticVariationDegrees, -180, 180, nameof(HeadingReading.MagneticVariationDegrees));
    }

    /// <summary>
    /// Turns a batch into events. An event carries one heading, so a batch with
    /// several becomes several events; the status goes with the first.
    /// </summary>
    public static IReadOnlyList<PositionServerEvent> ToEvents(IReadOnlyList<PositionItem> items, PositionStreamStatusProto? status)
    {
        var events = new List<PositionServerEvent>();
        var current = new PositionServerEvent { Status = status };
        foreach (var item in items)
        {
            if (item.Fix is { } fix)
            {
                current.Fixes.Add(ToProto(fix));
            }
            else if (item.Heading is { } heading)
            {
                if (current.Heading is not null)
                {
                    events.Add(current);
                    current = new PositionServerEvent();
                }

                current.Heading = ToProto(heading);
            }
        }

        events.Add(current);
        return events;
    }

    public static PositionFixProto ToProto(PositionFix fix)
    {
        var proto = new PositionFixProto
        {
            TimestampUnixMs = fix.Timestamp.ToUnixTimeMilliseconds(),
            Latitude = fix.Latitude,
            Longitude = fix.Longitude,
            Quality = ToProto(fix.Quality),
        };
        if (fix.AltitudeMetres is { } altitude)
        {
            proto.AltitudeMetres = altitude;
        }

        if (fix.CourseOverGroundDegrees is { } cog)
        {
            proto.CourseOverGroundDeg = cog;
        }

        if (fix.SpeedOverGroundKnots is { } sog)
        {
            proto.SpeedOverGroundKnots = sog;
        }

        if (fix.HeadingDegrees is { } heading)
        {
            proto.HeadingDeg = heading;
        }

        if (fix.RateOfTurnDegreesPerMinute is { } rot)
        {
            proto.RateOfTurnDegPerMin = rot;
        }

        if (fix.MagneticVariationDegrees is { } variation)
        {
            proto.MagneticVariationDeg = variation;
        }

        if (fix.HorizontalAccuracyMetres is { } horizontal)
        {
            proto.HorizontalAccuracyMetres = horizontal;
        }

        if (fix.VerticalAccuracyMetres is { } vertical)
        {
            proto.VerticalAccuracyMetres = vertical;
        }

        if (fix.Hdop is { } hdop)
        {
            proto.Hdop = hdop;
        }

        if (fix.SatellitesInUse is { } satellites)
        {
            proto.SatellitesInUse = satellites;
        }

        return proto;
    }

    public static HeadingReadingProto ToProto(HeadingReading heading)
    {
        var proto = new HeadingReadingProto { TimestampUnixMs = heading.Timestamp.ToUnixTimeMilliseconds() };
        if (heading.HeadingDegrees is { } value)
        {
            proto.HeadingDeg = value;
        }

        if (heading.RateOfTurnDegreesPerMinute is { } rot)
        {
            proto.RateOfTurnDegPerMin = rot;
        }

        if (heading.MagneticVariationDegrees is { } variation)
        {
            proto.MagneticVariationDeg = variation;
        }

        return proto;
    }

    public static PositionFixQualityProto ToProto(PositionFixQuality quality) => quality switch
    {
        PositionFixQuality.NoFix => PositionFixQualityProto.PositionFixQualityNoFix,
        PositionFixQuality.Network => PositionFixQualityProto.PositionFixQualityNetwork,
        PositionFixQuality.Autonomous => PositionFixQualityProto.PositionFixQualityAutonomous,
        PositionFixQuality.Differential => PositionFixQualityProto.PositionFixQualityDifferential,
        PositionFixQuality.RtkFloat => PositionFixQualityProto.PositionFixQualityRtkFloat,
        PositionFixQuality.RtkFixed => PositionFixQualityProto.PositionFixQualityRtkFixed,
        PositionFixQuality.DeadReckoned => PositionFixQualityProto.PositionFixQualityDeadReckoned,
        PositionFixQuality.Simulated => PositionFixQualityProto.PositionFixQualitySimulated,
        _ => PositionFixQualityProto.PositionFixQualityUnknown,
    };

    public static PositionStreamStatusProto ToProto(PositionProviderState state, string? message) => new()
    {
        State = state switch
        {
            PositionProviderState.Connecting => PositionStreamState.Connecting,
            PositionProviderState.AcquiringFix => PositionStreamState.AcquiringFix,
            PositionProviderState.Streaming => PositionStreamState.Streaming,
            PositionProviderState.NoFix => PositionStreamState.NoFix,
            PositionProviderState.PermissionDenied => PositionStreamState.PermissionDenied,
            PositionProviderState.Unavailable => PositionStreamState.Unavailable,
            PositionProviderState.Reconnecting => PositionStreamState.Reconnecting,
            PositionProviderState.AuthenticationFailed => PositionStreamState.AuthFailed,
            PositionProviderState.Error => PositionStreamState.Error,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
        },
        Message = message ?? string.Empty,
    };

    private static void InRange(double? value, double min, double max, string name)
    {
        if (value is { } v && (double.IsNaN(v) || v < min || v > max))
        {
            throw new ArgumentOutOfRangeException(name, v, $"{name} must be from {min} to {max}.");
        }
    }

    private static void Finite(double? value, string name)
    {
        if (value is { } v && !double.IsFinite(v))
        {
            throw new ArgumentOutOfRangeException(name, v, $"{name} must be a finite number.");
        }
    }
}
