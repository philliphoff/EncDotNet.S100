namespace EncDotNet.S100.Addins.Sdk.Ais;

/// <summary>
/// Something an AIS provider reports about one target: a position, static and
/// voyage data, or that the target is lost.
/// </summary>
/// <remarks>
/// The SDK checks values when the report is made: an MMSI must be 1 to
/// 999,999,999, and the other ranges are given on each property.
/// </remarks>
public abstract record AisReport
{
    private protected AisReport()
    {
    }

    /// <summary>The target's MMSI (ITU-R M.585).</summary>
    public required uint Mmsi { get; init; }

    /// <summary>When the report was made: when the target sent it, not when it arrived.</summary>
    public required DateTimeOffset Timestamp { get; init; }
}

/// <summary>A target's position, from an AIS position report (ITU-R M.1371-5 messages 1–3, 18, 19 and 27).</summary>
public sealed record AisPositionReport : AisReport
{
    /// <summary>The latitude, in WGS-84 degrees, from −90 to 90.</summary>
    public required double Latitude { get; init; }

    /// <summary>The longitude, in WGS-84 degrees, from −180 to 180.</summary>
    public required double Longitude { get; init; }

    /// <summary>The course over ground, in degrees true, from 0 to 360.</summary>
    public double? CourseOverGroundDegrees { get; init; }

    /// <summary>The true heading, in degrees, from 0 to 360.</summary>
    public double? HeadingDegrees { get; init; }

    /// <summary>The speed over ground, in knots; not negative.</summary>
    public double? SpeedOverGroundKnots { get; init; }

    /// <summary>The navigational status code, from 0 to 15 (ITU-R M.1371-5 Table 45).</summary>
    public int? NavigationStatus { get; init; }

    /// <summary>The rate of turn, in degrees a minute; positive to starboard.</summary>
    public double? RateOfTurnDegreesPerMinute { get; init; }
}

/// <summary>A target's static and voyage data (ITU-R M.1371-5 messages 5, 19 and 24).</summary>
public sealed record AisStaticData : AisReport
{
    /// <summary>The IMO number.</summary>
    public uint? ImoNumber { get; init; }

    /// <summary>The call sign.</summary>
    public string? CallSign { get; init; }

    /// <summary>The vessel's name.</summary>
    public string? VesselName { get; init; }

    /// <summary>The type of ship and cargo, from 0 to 99 (ITU-R M.1371-5 Table 53); 0 when not known.</summary>
    public int ShipType { get; init; }

    /// <summary>The vessel's size and where its position reference point is.</summary>
    public AisDimensions? Dimensions { get; init; }

    /// <summary>The draught, in metres; not negative.</summary>
    public double? DraughtMetres { get; init; }

    /// <summary>The destination.</summary>
    public string? Destination { get; init; }

    /// <summary>The estimated time of arrival.</summary>
    public DateTimeOffset? EstimatedArrival { get; init; }
}

/// <summary>
/// A target the provider no longer hears. Report it only when the provider
/// knows; the host also drops a target that falls silent.
/// </summary>
public sealed record AisTargetLost : AisReport;

/// <summary>A vessel's size and where its position reference point is, in metres; none negative.</summary>
/// <param name="LengthMetres">The overall length.</param>
/// <param name="BeamMetres">The beam.</param>
/// <param name="BowOffsetMetres">From the reference point to the bow.</param>
/// <param name="PortOffsetMetres">From the reference point to the port side.</param>
public sealed record AisDimensions(double LengthMetres, double BeamMetres, double BowOffsetMetres, double PortOffsetMetres);
