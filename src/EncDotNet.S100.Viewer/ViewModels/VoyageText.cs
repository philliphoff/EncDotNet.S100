using System.Globalization;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Voyage;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Routing;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>How a voyage's status pill is coloured.</summary>
internal enum VoyageTone
{
    /// <summary>Nothing to report: not started, or arrived.</summary>
    Neutral,

    /// <summary>On track and on time.</summary>
    Good,

    /// <summary>Delayed, or no longer heard.</summary>
    Caution,

    /// <summary>Off track or diverted.</summary>
    Warning,
}

/// <summary>The text of a fleet vessel's voyage (#2151), in the rows, the Voyage card and on the map.</summary>
internal static class VoyageText
{
    /// <summary>The status: "On track · ETA +15 min", "Off track 0.4 NM stbd", "Delayed 1 h 20 min", "Arrived".</summary>
    /// <param name="assessment">The voyage's latest assessment.</param>
    public static string Status(VoyageAssessment assessment)
    {
        ArgumentNullException.ThrowIfNull(assessment);
        return assessment.Status switch
        {
            VoyageStatus.BeforeStart => Strings.Voyage_Status_NotStarted,
            VoyageStatus.Arrived => Strings.Voyage_Status_Arrived,
            VoyageStatus.SignalLost => Strings.Voyage_Status_SignalLost,
            VoyageStatus.OffTrack => Format(Strings.Voyage_Status_OffTrackFormat, Off(assessment)),
            VoyageStatus.Diverted => Format(Strings.Voyage_Status_DivertedFormat, Off(assessment)),
            _ when assessment is { IsScheduleDelayed: true, ScheduleVariance: { } late } && late > TimeSpan.Zero =>
                Format(Strings.Voyage_Status_DelayedFormat, PassageFormatting.FormatDuration(late)),
            _ when assessment.ScheduleVariance is { } variance && Math.Abs(variance.TotalMinutes) >= 1 =>
                Format(Strings.Voyage_Status_OnTrackEtaFormat, Variance(variance)),
            _ => Strings.Voyage_Status_OnTrack,
        };
    }

    /// <summary>The colour of the status.</summary>
    /// <param name="assessment">The voyage's latest assessment.</param>
    public static VoyageTone Tone(VoyageAssessment assessment)
    {
        ArgumentNullException.ThrowIfNull(assessment);
        return assessment.Status switch
        {
            VoyageStatus.OffTrack or VoyageStatus.Diverted => VoyageTone.Warning,
            VoyageStatus.SignalLost => VoyageTone.Caution,
            VoyageStatus.OnTrack when assessment.IsScheduleDelayed => VoyageTone.Caution,
            VoyageStatus.OnTrack => VoyageTone.Good,
            _ => VoyageTone.Neutral,
        };
    }

    /// <summary>The distance off the route and the side: "0.4 NM stbd".</summary>
    /// <param name="assessment">The voyage's latest assessment.</param>
    public static string Off(VoyageAssessment assessment)
    {
        ArgumentNullException.ThrowIfNull(assessment);
        return Off(assessment.CrossTrack);
    }

    /// <summary>A distance off the route and its side: "0.4 NM stbd".</summary>
    /// <param name="crossTrack">The cross-track distance, positive to starboard.</param>
    public static string Off(Length crossTrack) => Format(
        Strings.Voyage_OffFormat,
        Math.Abs(crossTrack.TotalNauticalMiles),
        crossTrack.TotalNauticalMiles >= 0 ? Strings.Voyage_Side_Starboard : Strings.Voyage_Side_Port);

    /// <summary>Where the vessel is on the route: "WP 4 of 11 · 142 NM to go".</summary>
    /// <param name="assessment">The voyage's latest assessment.</param>
    /// <param name="legCount">How many legs the route has.</param>
    public static string Progress(VoyageAssessment assessment, int legCount)
    {
        ArgumentNullException.ThrowIfNull(assessment);
        var waypoints = legCount + 1;
        var next = Math.Clamp(assessment.NextWaypointIndex + 1, 1, waypoints);
        return Format(Strings.Voyage_ProgressFormat, next, waypoints, assessment.DistanceToGo.TotalNauticalMiles);
    }

    /// <summary>The arrival: "ETA 14:20 · planned 14:05", or <see langword="null"/> when there's no estimate.</summary>
    /// <param name="assessment">The voyage's latest assessment.</param>
    /// <param name="timeFormat">The user's time format.</param>
    public static string? Eta(VoyageAssessment assessment, TimeFormat timeFormat)
    {
        ArgumentNullException.ThrowIfNull(assessment);
        var now = assessment.EvaluatedAt;
        return (assessment.EstimatedArrival, assessment.PlannedArrival) switch
        {
            ({ } eta, { } planned) => Format(
                Strings.Voyage_EtaPlannedFormat,
                PassageFormatting.FormatEta(eta, now, timeFormat),
                PassageFormatting.FormatEta(planned, now, timeFormat)),
            ({ } eta, null) => Format(Strings.Voyage_EtaFormat, PassageFormatting.FormatEta(eta, now, timeFormat)),
            (null, { } planned) => Format(Strings.Voyage_PlannedFormat, PassageFormatting.FormatEta(planned, now, timeFormat)),
            _ => null,
        };
    }

    /// <summary>A schedule variance with its sign: "+15 min", "−5 min".</summary>
    /// <param name="variance">Late is positive.</param>
    public static string Variance(TimeSpan variance) =>
        (variance < TimeSpan.Zero ? "\u2212" : "+") + PassageFormatting.FormatDuration(variance.Duration());

    private static string Format(string format, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, format, args);
}
