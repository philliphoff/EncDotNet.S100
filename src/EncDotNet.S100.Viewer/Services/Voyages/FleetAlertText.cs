using System.Globalization;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.Voyages;

/// <summary>
/// A fleet alert's sentence in the app's language, from the alert's facts.
/// <see cref="FleetAlert.Summary"/> is English, for tools and add-ins.
/// </summary>
internal static class FleetAlertText
{
    /// <summary>The vessel's name, else its key.</summary>
    /// <param name="alert">The alert.</param>
    public static string VesselLabel(FleetAlert alert) =>
        !string.IsNullOrWhiteSpace(alert.VesselName) ? alert.VesselName.Trim() : alert.VesselKey.Value;

    /// <summary>What happened: "NORTHERN PETREL silent for 25 min".</summary>
    /// <param name="alert">The alert.</param>
    public static string Summary(FleetAlert alert)
    {
        var vessel = VesselLabel(alert);
        return alert.Kind switch
        {
            FleetAlertKind.VesselSilent => alert.SilenceDuration is { } silence && silence > TimeSpan.Zero
                ? Format(Strings.FleetAlert_SilentFormat, vessel, PassageFormatting.FormatDuration(silence))
                : Format(Strings.FleetAlert_StoppedReportingFormat, vessel),
            FleetAlertKind.DraftDiscrepancy => alert.DraftDiscrepancy is { } difference
                ? Format(Strings.FleetAlert_DraftDiffersByFormat, vessel, difference.TotalMetres)
                : Format(Strings.FleetAlert_DraftDiffersFormat, vessel),
            FleetAlertKind.MmsiRebound when alert.NewMmsi is { } mmsi => alert.PreviousMmsi is { } previous
                ? Format(Strings.FleetAlert_MmsiChangedFormat, vessel, VesselText.Mmsi(previous), VesselText.Mmsi(mmsi))
                : Format(Strings.FleetAlert_MmsiNowFormat, vessel, VesselText.Mmsi(mmsi)),
            FleetAlertKind.VoyageDiverted when alert.CrossTrackError is { } off =>
                Format(Strings.FleetAlert_DivertedFormat, vessel, RouteLabel(alert), VoyageText.Off(off)),
            FleetAlertKind.VoyageOffTrack when alert.CrossTrackError is { } off =>
                Format(Strings.FleetAlert_OffTrackFormat, vessel, RouteLabel(alert), VoyageText.Off(off)),
            FleetAlertKind.VoyageSignalLost => alert.SilenceDuration is { } lost && lost > TimeSpan.Zero
                ? Format(Strings.FleetAlert_SignalLostForFormat, vessel, RouteLabel(alert), PassageFormatting.FormatDuration(lost))
                : Format(Strings.FleetAlert_SignalLostFormat, vessel, RouteLabel(alert)),
            FleetAlertKind.VoyageArrived => Format(Strings.FleetAlert_ArrivedFormat, vessel, RouteLabel(alert)),
            FleetAlertKind.VoyageDelayed => alert.ScheduleVariance is { } late && late > TimeSpan.Zero
                ? Format(Strings.FleetAlert_DelayedByFormat, vessel, RouteLabel(alert), PassageFormatting.FormatDuration(late))
                : Format(Strings.FleetAlert_DelayedFormat, vessel, RouteLabel(alert)),
            FleetAlertKind.UkcBreach => FormatUkcBreach(vessel, alert),
            FleetAlertKind.GroundingAhead => FormatGroundingAhead(vessel, alert),
            // The voyage risks' summary is the viewer's own text (VoyageRiskSummary).
            _ => alert.Summary,
        };
    }

    private static string FormatUkcBreach(string vessel, FleetAlert alert)
    {
        string core;
        if (alert.ObservedUkc is { } observed && alert.RequiredUkc is { } required)
        {
            core = alert.TimeToReach is { } ttr && ttr > TimeSpan.Zero
                ? Format(Strings.FleetAlert_UkcBreachInFormat, vessel, observed.TotalMetres, required.TotalMetres, WatchComplianceText.FormatEta(ttr))
                : Format(Strings.FleetAlert_UkcBreachFormat, vessel, observed.TotalMetres, required.TotalMetres);
        }
        else
        {
            core = Format(Strings.FleetAlert_UkcBreachSimpleFormat, vessel);
        }

        return VesselText.Join(core, WatchComplianceText.CautionBasisLabel(alert.DepthBasis));
    }

    private static string FormatGroundingAhead(string vessel, FleetAlert alert)
    {
        var core = alert.TimeToReach is { } ttr && ttr > TimeSpan.Zero
            ? Format(Strings.FleetAlert_GroundingAheadInFormat, vessel, WatchComplianceText.FormatEta(ttr))
            : Format(Strings.FleetAlert_GroundingAheadFormat, vessel);
        return VesselText.Join(core, WatchComplianceText.CautionBasisLabel(alert.DepthBasis));
    }

    private static string RouteLabel(FleetAlert alert) =>
        !string.IsNullOrWhiteSpace(alert.RouteName) ? alert.RouteName.Trim()
        : !string.IsNullOrWhiteSpace(alert.RouteId) ? alert.RouteId.Trim()
        : Strings.FleetAlert_AssignedRoute;

    private static string Format(string format, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, format, args);
}
