using EncDotNet.S100.Collections.Library;

namespace EncDotNet.S100.Viewer.Resources;

// Traffic ahead in the Routes panel, its marks on the map, and the labels of
// close approaches on the map.
internal static partial class Strings
{
    public static string RouteTraffic_Title => Get(nameof(RouteTraffic_Title));
    public static string RouteTraffic_Live => Get(nameof(RouteTraffic_Live));
    public static string RouteTraffic_Horizon => Get(nameof(RouteTraffic_Horizon));
    public static string RouteTraffic_NotUnderWay => Get(nameof(RouteTraffic_NotUnderWay));
    public static string RouteTraffic_NotAvailable => Get(nameof(RouteTraffic_NotAvailable));
    public static string RouteTraffic_OnLegFormat => Get(nameof(RouteTraffic_OnLegFormat));
    public static string RouteTraffic_FromPortFormat => Get(nameof(RouteTraffic_FromPortFormat));
    public static string RouteTraffic_FromStarboardFormat => Get(nameof(RouteTraffic_FromStarboardFormat));
    public static string RouteTraffic_FromAheadFormat => Get(nameof(RouteTraffic_FromAheadFormat));
    public static string RouteTraffic_FromAsternFormat => Get(nameof(RouteTraffic_FromAsternFormat));
    public static string RouteTraffic_StationaryFormat => Get(nameof(RouteTraffic_StationaryFormat));
    public static string RouteTraffic_MmsiFormat => Get(nameof(RouteTraffic_MmsiFormat));
    public static string RouteTraffic_DistanceFormat => Get(nameof(RouteTraffic_DistanceFormat));
    public static string RouteTraffic_Now => Get(nameof(RouteTraffic_Now));
    public static string RouteTraffic_AssumptionFormat => Get(nameof(RouteTraffic_AssumptionFormat));
    public static string RouteTraffic_Simulated => Get(nameof(RouteTraffic_Simulated));
    public static string RouteTraffic_NoneFormat => Get(nameof(RouteTraffic_NoneFormat));
    public static PluralText RouteTraffic_Checked => Plural(nameof(RouteTraffic_Checked));
    public static string RouteTraffic_NotUnderWayText => Get(nameof(RouteTraffic_NotUnderWayText));
    public static string RouteTraffic_DepartureFormat => Get(nameof(RouteTraffic_DepartureFormat));
    public static string RouteTraffic_OwnShipOff => Get(nameof(RouteTraffic_OwnShipOff));
    public static string RouteTraffic_OwnShipOffText => Get(nameof(RouteTraffic_OwnShipOffText));
    public static string RouteTraffic_NotOnRoute => Get(nameof(RouteTraffic_NotOnRoute));
    public static string RouteTraffic_NotReceiving => Get(nameof(RouteTraffic_NotReceiving));
    public static string RouteTraffic_LastReportFormat => Get(nameof(RouteTraffic_LastReportFormat));
    public static string RouteTraffic_ShowOwnShip => Get(nameof(RouteTraffic_ShowOwnShip));
    public static string RouteTraffic_ShowInputs => Get(nameof(RouteTraffic_ShowInputs));
    public static string Tooltip_RouteTrafficShowOwnShip => Get(nameof(Tooltip_RouteTrafficShowOwnShip));
    public static string Tooltip_RouteTrafficShowInputs => Get(nameof(Tooltip_RouteTrafficShowInputs));
    public static string Tooltip_RouteTrafficVessel => Get(nameof(Tooltip_RouteTrafficVessel));
    public static string Map_RouteTrafficFormat => Get(nameof(Map_RouteTrafficFormat));
    public static string Map_RouteTrafficNowFormat => Get(nameof(Map_RouteTrafficNowFormat));
    public static string Map_VesselApproachFormat => Get(nameof(Map_VesselApproachFormat));
    public static string Map_VesselApproachNowFormat => Get(nameof(Map_VesselApproachNowFormat));
    public static string Map_VesselLinkFormat => Get(nameof(Map_VesselLinkFormat));
    public static string Map_VesselAgeUnderMinute => Get(nameof(Map_VesselAgeUnderMinute));
    public static string Map_VesselAgeMinutesFormat => Get(nameof(Map_VesselAgeMinutesFormat));
    public static string Map_VesselAgeHoursFormat => Get(nameof(Map_VesselAgeHoursFormat));
    public static string Map_VesselAgeDaysFormat => Get(nameof(Map_VesselAgeDaysFormat));
}
