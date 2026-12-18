using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Watch;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>Vessels at anchor in words, for the Watch panel, the notification, the TRAFFIC cell and the map.</summary>
internal static class WatchAnchorText
{
    /// <summary>The vessel's name, or its MMSI.</summary>
    /// <param name="vessel">The vessel.</param>
    public static string Name(AnchoredVessel vessel)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        return VesselText.Name(vessel.Report.Vessel.Name, WatchVessels.MmsiOf(vessel.Id));
    }

    /// <summary>"Anchor dragging: HOLLIN BANK".</summary>
    /// <param name="alert">The alert.</param>
    public static string Title(AnchorAlert alert)
    {
        ArgumentNullException.ThrowIfNull(alert);
        return VesselText.Format(
            alert.IsSignalLost ? Strings.AnchorAlert_LostTitleFormat
            : alert.Kind == AnchorAlertKind.Dragging ? Strings.AnchorAlert_DraggingTitleFormat
            : Strings.AnchorAlert_FairwayTitleFormat,
            alert.Name);
    }

    /// <summary>"0.06 NM outside its swing circle for 2 min, in Kestrel Anchorage B."</summary>
    /// <param name="alert">The alert.</param>
    /// <param name="now">The time now.</param>
    public static string Detail(AnchorAlert alert, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(alert);
        var vessel = alert.Anchor.Vessel;
        if (alert.Kind == AnchorAlertKind.InFairway)
        {
            return VesselText.Format(
                Strings.AnchorAlert_FairwayDetailFormat, Duration(now - vessel.AnchoredAt), vessel.Fairway?.Name ?? alert.Anchor.Place);
        }

        var place = vessel.Fairway?.Name ?? vessel.Anchorage?.Name ?? alert.Anchor.Place;
        if (alert.IsSignalLost)
            return VesselText.Format(Strings.AnchorAlert_LostDetailFormat, Distance(vessel), place);
        return vessel.OutsideBy is null
            ? VesselText.Format(Strings.AnchorAlert_BackInsideDetailFormat, place)
            : VesselText.Format(Strings.AnchorAlert_DraggingDetailFormat, Distance(vessel), Duration(now - alert.Since), place);
    }

    /// <summary>"0.06 NM": how far outside its swing circle a vessel is.</summary>
    /// <param name="vessel">The vessel.</param>
    public static string Distance(AnchoredVessel vessel)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        return VesselText.Format(Strings.TrafficAlert_DistanceFormat, vessel.OutsideBy?.TotalNauticalMiles ?? 0);
    }

    /// <summary>"under 1 min", "41 min" or "3 h 12 min".</summary>
    /// <param name="time">The time.</param>
    public static string Duration(TimeSpan time) =>
        time < TimeSpan.FromMinutes(1) ? Strings.Watch_Anchor_UnderAMinute
        : time < TimeSpan.FromHours(1) ? VesselText.Format(Strings.Watch_MinutesFormat, Math.Floor(time.TotalMinutes))
        : VesselText.Format(Strings.Watch_Anchor_HoursMinutesFormat, Math.Floor(time.TotalHours), time.Minutes);

    /// <summary>"1 dragging · 1 in a fairway", or <see langword="null"/> when there are none.</summary>
    /// <param name="alerts">The alerts.</param>
    public static string? Counts(IEnumerable<AnchorAlert> alerts)
    {
        var counts = alerts.ToLookup(a => a.Kind);
        var dragging = counts[AnchorAlertKind.Dragging].Count();
        var inFairway = counts[AnchorAlertKind.InFairway].Count();
        return dragging + inFairway == 0 ? null : VesselText.Join(
            dragging == 0 ? null : VesselText.Format(Strings.Traffic_DraggingFormat, dragging),
            inFairway == 0 ? null : VesselText.Format(Strings.Traffic_InFairwayFormat, inFairway));
    }
}
