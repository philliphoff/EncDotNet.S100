using System.Globalization;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>What a vessel's text depends on besides the vessel.</summary>
internal sealed record VesselTextContext
{
    /// <summary>The time now.</summary>
    public required DateTimeOffset Now { get; init; }

    /// <summary>How far ahead approaches are predicted.</summary>
    public required TimeSpan Horizon { get; init; }

    /// <summary>Whether times of day show as local time or UTC.</summary>
    public TimeFormat TimeFormat { get; init; }

    /// <summary>Whether own ship's position is simulated.</summary>
    public bool IsOwnShipSimulated { get; init; }

    /// <summary>The AIS inputs, for their names.</summary>
    public IReadOnlyList<AisProviderStatus> Inputs { get; init; } = [];
}

/// <summary>A vessel's values in words, for the Vessels panel and the pick report.</summary>
internal static class VesselText
{
    /// <summary>Joins the parts that have a value: "Cargo · 2.9 NM · 084°".</summary>
    /// <param name="parts">The parts.</param>
    public static string Join(params IEnumerable<string?> parts) =>
        string.Join(Strings.Vessels_Separator, parts.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>The name, else the MMSI, which is how unnamed vessels are told apart.</summary>
    /// <param name="name">The name it sends.</param>
    /// <param name="mmsi">The MMSI.</param>
    public static string Name(string? name, uint? mmsi) =>
        name ?? (mmsi is { } m ? Format(Strings.Vessels_MmsiNameFormat, Mmsi(m)) : Strings.Vessels_Unnamed);

    /// <summary>"200 418 306".</summary>
    /// <param name="mmsi">The MMSI.</param>
    public static string Mmsi(uint mmsi) => mmsi.ToString("000 000 000", CultureInfo.InvariantCulture);

    /// <summary>"47.61°N 122.34°W".</summary>
    /// <param name="latitude">Latitude in decimal degrees.</param>
    /// <param name="longitude">Longitude in decimal degrees.</param>
    public static string Position(double latitude, double longitude) => Format(
        Strings.Vessels_PositionFormat,
        Math.Abs(latitude),
        latitude >= 0 ? "N" : "S",
        Math.Abs(longitude),
        longitude >= 0 ? "E" : "W");

    /// <summary>A range: "2.9 NM".</summary>
    /// <param name="metres">The range.</param>
    public static string Range(double metres) =>
        Format(Strings.Vessels_DistanceFormat, metres / VesselGeoMath.MetresPerNauticalMile);

    /// <summary>A distance at the closest approach: "0.34 NM", or "2.7 NM" from a mile up.</summary>
    /// <param name="metres">The distance.</param>
    public static string Closest(double metres)
    {
        var miles = metres / VesselGeoMath.MetresPerNauticalMile;
        return Format(Math.Round(miles, 2) < 1 ? Strings.Vessels_CloseDistanceFormat : Strings.Vessels_DistanceFormat, miles);
    }

    /// <summary>The time to the closest approach: "in 6 min".</summary>
    /// <param name="time">The time.</param>
    public static string In(TimeSpan time) => time < TimeSpan.FromMinutes(1)
        ? Strings.Vessels_InUnderAMinute
        : Format(Strings.Vessels_InMinutesFormat, Math.Round(time.TotalMinutes));

    /// <summary>How long ago: "4 s ago".</summary>
    /// <param name="then">The time.</param>
    /// <param name="now">The time now.</param>
    public static string Ago(DateTimeOffset then, DateTimeOffset now)
    {
        var age = now > then ? now - then : TimeSpan.Zero;
        if (age.TotalMinutes < 1)
            return Format(Strings.Vessels_SecondsAgoFormat, Math.Floor(age.TotalSeconds));
        return age.TotalHours < 1
            ? Format(Strings.Vessels_MinutesAgoFormat, Math.Floor(age.TotalMinutes))
            : Format(Strings.Vessels_HoursAgoFormat, Math.Floor(age.TotalHours));
    }

    /// <summary>"last heard 1 min ago".</summary>
    /// <param name="then">When it was heard.</param>
    /// <param name="now">The time now.</param>
    public static string LastHeard(DateTimeOffset then, DateTimeOffset now) =>
        Format(Strings.Vessels_LastHeardFormat, Ago(then, now));

    /// <summary>Whole degrees, never 360: "084°".</summary>
    /// <param name="degrees">The direction.</param>
    public static string Degrees(double degrees) => Format(Strings.Vessels_BearingFormat, WholeDegrees(degrees));

    /// <summary>"290° · 13.8 kn", or the part that's known.</summary>
    /// <param name="courseDegrees">The course over ground.</param>
    /// <param name="speedKnots">The speed over ground.</param>
    public static string CourseAndSpeed(double? courseDegrees, double? speedKnots) => Join(
        courseDegrees is { } course ? Degrees(course) : null,
        speedKnots is { } speed ? Format(Strings.Vessels_SpeedFormat, speed) : null);

    /// <summary>"2.9 NM @ 084°T".</summary>
    /// <param name="metres">The range.</param>
    /// <param name="degrees">The true bearing.</param>
    public static string RangeAndBearing(double metres, double degrees) =>
        Format(Strings.Vessels_RangeBearingTrueFormat, Range(metres), WholeDegrees(degrees));

    /// <summary>"0.31 NM astern".</summary>
    /// <param name="bowCrossingMetres">The bow crossing range, negative astern.</param>
    public static string Passes(double bowCrossingMetres) => Format(
        bowCrossingMetres < 0 ? Strings.Vessels_PassesAsternFormat : Strings.Vessels_PassesAheadFormat,
        Closest(Math.Abs(bowCrossingMetres)));

    /// <summary>
    /// The geometry in words, or <see langword="null"/> when it has none.
    /// Never who gives way: AIS doesn't carry enough to say.
    /// </summary>
    /// <param name="kind">The geometry.</param>
    public static string? Geometry(ColregsEncounterKind kind) => kind switch
    {
        ColregsEncounterKind.HeadOn => Strings.Vessels_Geometry_HeadOn,
        ColregsEncounterKind.CrossingGiveWay => Strings.Vessels_Geometry_FromStarboard,
        ColregsEncounterKind.CrossingStandOn => Strings.Vessels_Geometry_FromPort,
        ColregsEncounterKind.Overtaking => Strings.Vessels_Geometry_Overtaking,
        ColregsEncounterKind.BeingOvertaken => Strings.Vessels_Geometry_BeingOvertaken,
        _ => null,
    };

    /// <summary>What a vessel that isn't moving is doing: "At anchor".</summary>
    /// <param name="status">The status it sends.</param>
    public static string Stationary(AisNavigationStatus? status) => status switch
    {
        AisNavigationStatus.AtAnchor => Strings.Vessels_State_AtAnchor,
        AisNavigationStatus.Moored => Strings.Vessels_State_Moored,
        AisNavigationStatus.Aground => Strings.Vessels_State_Aground,
        _ => Strings.Vessels_State_Stopped,
    };

    /// <summary>What a vessel is doing: its status, else whether it moves.</summary>
    /// <param name="vessel">The vessel.</param>
    public static string Activity(VesselSnapshot vessel)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        return vessel.Status switch
        {
            AisNavigationStatus.UnderWayUsingEngine => Strings.Vessels_State_UnderWayUsingEngine,
            AisNavigationStatus.AtAnchor => Strings.Vessels_State_AtAnchor,
            AisNavigationStatus.NotUnderCommand => Strings.Vessels_State_NotUnderCommand,
            AisNavigationStatus.RestrictedManoeuvrability => Strings.Vessels_State_RestrictedManoeuvrability,
            AisNavigationStatus.ConstrainedByDraught => Strings.Vessels_State_ConstrainedByDraught,
            AisNavigationStatus.Moored => Strings.Vessels_State_Moored,
            AisNavigationStatus.Aground => Strings.Vessels_State_Aground,
            AisNavigationStatus.EngagedInFishing => Strings.Vessels_State_EngagedInFishing,
            AisNavigationStatus.UnderWaySailing => Strings.Vessels_State_UnderWaySailing,
            AisNavigationStatus.AisSart => Strings.Vessels_State_AisSart,
            _ when vessel.IsStationary => Strings.Vessels_State_Stopped,
            _ when vessel.SpeedKnots is not null => Strings.Vessels_State_Moving,
            _ => Strings.Vessels_State_Unknown,
        };
    }

    /// <summary>The kind of ship: "Cargo".</summary>
    /// <param name="type">The kind.</param>
    public static string ShipType(AisShipTypeClass type) => type switch
    {
        AisShipTypeClass.Cargo => Strings.Vessels_ShipType_Cargo,
        AisShipTypeClass.Tanker => Strings.Vessels_ShipType_Tanker,
        AisShipTypeClass.Passenger => Strings.Vessels_ShipType_Passenger,
        AisShipTypeClass.HighSpeedCraft => Strings.Vessels_ShipType_HighSpeedCraft,
        AisShipTypeClass.Pleasure => Strings.Vessels_ShipType_Pleasure,
        AisShipTypeClass.Fishing => Strings.Vessels_ShipType_Fishing,
        AisShipTypeClass.Tug => Strings.Vessels_ShipType_Tug,
        AisShipTypeClass.SearchAndRescue => Strings.Vessels_ShipType_SearchAndRescue,
        AisShipTypeClass.LawEnforcement => Strings.Vessels_ShipType_LawEnforcement,
        AisShipTypeClass.Military => Strings.Vessels_ShipType_Military,
        AisShipTypeClass.Sailing => Strings.Vessels_ShipType_Sailing,
        AisShipTypeClass.PilotVessel => Strings.Vessels_ShipType_PilotVessel,
        AisShipTypeClass.Other => Strings.Vessels_ShipType_Other,
        _ => Strings.Vessels_ShipType_Unknown,
    };

    /// <summary>A preset's name: "Standard".</summary>
    /// <param name="preset">The preset.</param>
    public static string Preset(CloseApproachPreset preset) => preset switch
    {
        CloseApproachPreset.Harbour => Strings.Vessels_Preset_Harbour,
        CloseApproachPreset.Coastal => Strings.Vessels_Preset_Coastal,
        CloseApproachPreset.Custom => Strings.Vessels_Preset_Custom,
        _ => Strings.Vessels_Preset_Standard,
    };

    /// <summary>Formats for the user's culture.</summary>
    /// <param name="format">The format.</param>
    /// <param name="args">Its values.</param>
    public static string Format(string format, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, format, args);

    private static long WholeDegrees(double degrees) => (((long)Math.Round(degrees) % 360) + 360) % 360;
}
