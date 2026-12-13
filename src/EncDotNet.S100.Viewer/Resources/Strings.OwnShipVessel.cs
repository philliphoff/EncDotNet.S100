namespace EncDotNet.S100.Viewer.Resources;

/// <summary>Strings for own ship starting from, shadowing and releasing an AIS vessel (own-ship UX design P7).</summary>
internal static partial class Strings
{
    /// <summary>"Shadow this vessel"</summary>
    public static string PickReport_Shadow => Get(nameof(PickReport_Shadow));

    /// <summary>"Shadow this vessel"</summary>
    public static string Vessels_Shadow => Get(nameof(Vessels_Shadow));

    /// <summary>"Own ship sits on this vessel and moves with each of its reports until you release it. The vessel and its alerts are hidden while it is shadowed."</summary>
    public static string Tooltip_VesselShadow => Get(nameof(Tooltip_VesselShadow));

    /// <summary>"Shadowing {0}"</summary>
    public static string OwnShipPanel_ShadowingFormat => Get(nameof(OwnShipPanel_ShadowingFormat));

    /// <summary>"Waiting for its first report"</summary>
    public static string OwnShipPanel_VesselWaiting => Get(nameof(OwnShipPanel_VesselWaiting));

    /// <summary>"Lost {0} min ago, dead-reckoning"</summary>
    public static string OwnShipPanel_VesselLostFormat => Get(nameof(OwnShipPanel_VesselLostFormat));

    /// <summary>"Shadow it"</summary>
    public static string OwnShipPanel_ShadowIt => Get(nameof(OwnShipPanel_ShadowIt));

    /// <summary>"Own ship moves with each of the vessel&#x27;s reports instead of sailing on its own."</summary>
    public static string Tooltip_OwnShipPanel_ShadowIt => Get(nameof(Tooltip_OwnShipPanel_ShadowIt));

    /// <summary>"Start from it"</summary>
    public static string OwnShipPanel_StartFromIt => Get(nameof(OwnShipPanel_StartFromIt));

    /// <summary>"Stop shadowing and steer own ship yourself, starting from the vessel&#x27;s latest report. The vessel stays hidden until you release it."</summary>
    public static string Tooltip_OwnShipPanel_StartFromIt => Get(nameof(Tooltip_OwnShipPanel_StartFromIt));

    /// <summary>"Own ship · shadowing {0}"</summary>
    public static string OwnShipStatus_TooltipShadowingFormat => Get(nameof(OwnShipStatus_TooltipShadowingFormat));

    /// <summary>"{0} · {1}"</summary>
    public static string OwnShipStatus_TooltipVesselStateFormat => Get(nameof(OwnShipStatus_TooltipVesselStateFormat));

    /// <summary>"Release {0}"</summary>
    public static string Map_OwnShip_ReleaseFormat => Get(nameof(Map_OwnShip_ReleaseFormat));
}
