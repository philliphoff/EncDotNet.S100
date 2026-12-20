using EncDotNet.S100.Addins.Protocol.Ais.V1;

namespace EncDotNet.S100.Addins.Sdk.Ais;

/// <summary>Maps the SDK's AIS records to and from the <c>ais.provider.v1</c> messages.</summary>
internal static class AisMapping
{
    public const uint MaxMmsi = 999_999_999;

    // A host that predates areas sends only area; neither is everywhere.
    public static IReadOnlyList<AisArea> AreasOf(IReadOnlyCollection<GeoBoundingBox> areas, GeoBoundingBox? area) =>
        areas.Count > 0 ? [.. areas.Select(FromProto)] : area is null ? [] : [FromProto(area)];

    public static AisArea FromProto(GeoBoundingBox box) =>
        new(box.SouthLatitude, box.WestLongitude, box.NorthLatitude, box.EastLongitude);

    public static GeoBoundingBox ToProto(AisArea area) => new()
    {
        SouthLatitude = area.South,
        WestLongitude = area.West,
        NorthLatitude = area.North,
        EastLongitude = area.East,
    };

    public static void Validate(AisReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (report.Mmsi is 0 or > MaxMmsi)
        {
            throw new ArgumentOutOfRangeException(nameof(report), report.Mmsi, "An MMSI is from 1 to 999,999,999.");
        }

        switch (report)
        {
            case AisPositionReport position:
                InRange(position.Latitude, -90, 90, nameof(AisPositionReport.Latitude));
                InRange(position.Longitude, -180, 180, nameof(AisPositionReport.Longitude));
                InRange(position.CourseOverGroundDegrees, 0, 360, nameof(AisPositionReport.CourseOverGroundDegrees));
                InRange(position.HeadingDegrees, 0, 360, nameof(AisPositionReport.HeadingDegrees));
                InRange(position.SpeedOverGroundKnots, 0, double.MaxValue, nameof(AisPositionReport.SpeedOverGroundKnots));
                InRange(position.NavigationStatus, 0, 15, nameof(AisPositionReport.NavigationStatus));
                Finite(position.RateOfTurnDegreesPerMinute, nameof(AisPositionReport.RateOfTurnDegreesPerMinute));
                break;
            case AisStaticData data:
                InRange(data.ShipType, 0, 99, nameof(AisStaticData.ShipType));
                InRange(data.DraughtMetres, 0, double.MaxValue, nameof(AisStaticData.DraughtMetres));
                if (data.Dimensions is { } d)
                {
                    InRange(d.LengthMetres, 0, double.MaxValue, nameof(AisDimensions.LengthMetres));
                    InRange(d.BeamMetres, 0, double.MaxValue, nameof(AisDimensions.BeamMetres));
                    InRange(d.BowOffsetMetres, 0, double.MaxValue, nameof(AisDimensions.BowOffsetMetres));
                    InRange(d.PortOffsetMetres, 0, double.MaxValue, nameof(AisDimensions.PortOffsetMetres));
                }

                break;
        }
    }

    public static AisServerBatch ToBatch(IReadOnlyList<AisReport> reports, AisStreamStatusProto? status)
    {
        var batch = new AisServerBatch { Status = status };
        foreach (var report in reports)
        {
            switch (report)
            {
                case AisPositionReport position:
                    batch.Positions.Add(ToProto(position));
                    break;
                case AisStaticData data:
                    batch.StaticData.Add(ToProto(data));
                    break;
                case AisTargetLost lost:
                    batch.LostTargets.Add(new AisTargetLostProto { Mmsi = lost.Mmsi, TimestampUnixMs = lost.Timestamp.ToUnixTimeMilliseconds() });
                    break;
            }
        }

        return batch;
    }

    public static AisPositionReportProto ToProto(AisPositionReport report)
    {
        var proto = new AisPositionReportProto
        {
            Mmsi = report.Mmsi,
            TimestampUnixMs = report.Timestamp.ToUnixTimeMilliseconds(),
            Latitude = report.Latitude,
            Longitude = report.Longitude,
        };
        if (report.CourseOverGroundDegrees is { } cog)
        {
            proto.CourseOverGroundDeg = cog;
        }

        if (report.HeadingDegrees is { } heading)
        {
            proto.HeadingDeg = heading;
        }

        if (report.SpeedOverGroundKnots is { } sog)
        {
            proto.SpeedOverGroundKnots = sog;
        }

        if (report.NavigationStatus is { } status)
        {
            proto.NavigationStatus = status;
        }

        if (report.RateOfTurnDegreesPerMinute is { } rot)
        {
            proto.RateOfTurnDegPerMin = rot;
        }

        return proto;
    }

    public static AisStaticVoyageDataProto ToProto(AisStaticData data)
    {
        var proto = new AisStaticVoyageDataProto
        {
            Mmsi = data.Mmsi,
            TimestampUnixMs = data.Timestamp.ToUnixTimeMilliseconds(),
            ShipType = data.ShipType,
        };
        if (data.ImoNumber is { } imo)
        {
            proto.ImoNumber = imo;
        }

        if (data.CallSign is { } callSign)
        {
            proto.CallSign = callSign;
        }

        if (data.VesselName is { } name)
        {
            proto.VesselName = name;
        }

        if (data.Dimensions is { } d)
        {
            proto.Dimensions = new AisDimensionsProto
            {
                LengthMetres = d.LengthMetres,
                BeamMetres = d.BeamMetres,
                BowOffsetMetres = d.BowOffsetMetres,
                PortOffsetMetres = d.PortOffsetMetres,
            };
        }

        if (data.DraughtMetres is { } draught)
        {
            proto.DraughtMetres = draught;
        }

        if (data.Destination is { } destination)
        {
            proto.Destination = destination;
        }

        if (data.EstimatedArrival is { } eta)
        {
            proto.EtaUnixMs = eta.ToUnixTimeMilliseconds();
        }

        return proto;
    }

    public static AisStreamStatusProto ToProto(AisProviderState state, string? message) => new()
    {
        State = state switch
        {
            AisProviderState.Connecting => AisStreamState.Connecting,
            AisProviderState.Streaming => AisStreamState.Streaming,
            AisProviderState.Reconnecting => AisStreamState.Reconnecting,
            AisProviderState.AuthenticationFailed => AisStreamState.AuthFailed,
            AisProviderState.RateLimited => AisStreamState.RateLimited,
            AisProviderState.Error => AisStreamState.Error,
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

    private static void InRange(int? value, int min, int max, string name)
    {
        if (value is { } v && (v < min || v > max))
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
