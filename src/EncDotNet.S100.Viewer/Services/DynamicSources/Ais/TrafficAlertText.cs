using System.Globalization;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>How a close approach alert is worded. Geometry only, never who gives way (design note D5).</summary>
internal static class TrafficAlertText
{
    /// <summary>"Possible close approach: NORTHERN PETREL".</summary>
    /// <param name="alert">The alert.</param>
    /// <param name="isSpoken">Whether a screen reader reads it, so a pair is "A and B" rather than "A ↔ B".</param>
    public static string Title(TrafficAlert alert, bool isSpoken = false) => Format(
        alert.IsSignalLost ? Strings.TrafficAlert_LostTitleFormat
        : alert.IsCloserThanAcknowledged ? Strings.TrafficAlert_CloserTitleFormat
        : Strings.TrafficAlert_TitleFormat,
        isSpoken ? SpokenName(alert) : alert.Name);

    /// <summary>"Predicted 0.20 NM in 8 min, crossing from starboard."</summary>
    /// <param name="alert">The alert.</param>
    /// <param name="now">The time now.</param>
    public static string Detail(TrafficAlert alert, DateTimeOffset now)
    {
        var distance = Distance(alert);
        var time = Time(alert, now);
        if (alert.IsSignalLost)
            return Format(Strings.TrafficAlert_LastPredictedFormat, distance, time);
        if (alert.IsCloserThanAcknowledged)
            return Format(Strings.TrafficAlert_NowPredictedFormat, distance, time);
        var geometry = alert.Watch is { } watch
            ? string.Join(", ", new[] { PairGeometry(alert.Assessment.ColregsKind), Place(watch) }.OfType<string>())
            : Geometry(alert.Assessment.ColregsKind);
        return geometry is { Length: > 0 }
            ? Format(Strings.TrafficAlert_PredictedGeometryFormat, distance, time, geometry)
            : Format(Strings.TrafficAlert_PredictedFormat, distance, time);
    }

    /// <summary>The name for a screen reader: "SEA SPRITE and NORDIC STAR" for a pair.</summary>
    /// <param name="alert">The alert.</param>
    public static string SpokenName(TrafficAlert alert) => alert.Watch is { } watch
        ? Format(Strings.Watch_PairSpokenFormat, watch.First.Name, watch.Second.Name)
        : alert.Name;

    /// <summary>Where a pair comes closest: the sector or, outside every sector, the area.</summary>
    /// <param name="watch">The watch's part of the alert.</param>
    public static string Place(WatchAlert watch) => watch.Encounter.Sector?.Name ?? watch.Encounter.Area.Name;

    /// <summary>"crossing": how two vessels meet, the same seen from either, and never who gives way.</summary>
    /// <param name="kind">The kind.</param>
    private static string? PairGeometry(ColregsEncounterKind kind) => kind switch
    {
        ColregsEncounterKind.HeadOn => Strings.TrafficAlert_HeadOn,
        ColregsEncounterKind.CrossingGiveWay or ColregsEncounterKind.CrossingStandOn => Strings.TrafficAlert_Crossing,
        ColregsEncounterKind.Overtaking or ColregsEncounterKind.BeingOvertaken => Strings.TrafficAlert_Overtaking,
        _ => null,
    };

    /// <summary>"0.20 NM".</summary>
    /// <param name="alert">The alert.</param>
    public static string Distance(TrafficAlert alert) =>
        Format(Strings.TrafficAlert_DistanceFormat, alert.Assessment.Cpa.TotalNauticalMiles);

    /// <summary>"in 8 min", or "2 min ago" for a vessel that went silent.</summary>
    /// <param name="alert">The alert.</param>
    /// <param name="now">The time now.</param>
    public static string Time(TrafficAlert alert, DateTimeOffset now)
    {
        if (!alert.IsSignalLost)
        {
            return alert.Assessment.Tcpa <= TimeSpan.Zero ? Strings.TrafficAlert_Now : In(alert.Assessment.Tcpa);
        }

        var left = alert.Assessment.EvaluatedAt + alert.Assessment.Tcpa - now;
        if (left > TimeSpan.Zero)
            return In(left);
        return left > -TimeSpan.FromMinutes(1)
            ? Strings.TrafficAlert_UnderAMinuteAgo
            : Format(Strings.TrafficAlert_MinutesAgoFormat, (int)-left.TotalMinutes);
    }

    private static string In(TimeSpan time) => time < TimeSpan.FromMinutes(1)
        ? Strings.TrafficAlert_InUnderAMinute
        : Format(Strings.TrafficAlert_InMinutesFormat, (int)time.TotalMinutes);

    private static string? Geometry(ColregsEncounterKind kind) => kind switch
    {
        ColregsEncounterKind.HeadOn => Strings.TrafficAlert_HeadOn,
        ColregsEncounterKind.CrossingGiveWay => Strings.TrafficAlert_FromStarboard,
        ColregsEncounterKind.CrossingStandOn => Strings.TrafficAlert_FromPort,
        ColregsEncounterKind.Overtaking => Strings.TrafficAlert_OwnShipOvertaking,
        ColregsEncounterKind.BeingOvertaken => Strings.TrafficAlert_OvertakingOwnShip,
        _ => null,
    };

    /// <summary>Fills in a localized format with the current culture.</summary>
    /// <param name="format">The format.</param>
    /// <param name="args">Its values.</param>
    internal static string Format(string format, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, format, args);
}
