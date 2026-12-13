using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Own ship's items in the map's context menu (own-ship UX design P3). On
/// the chart with own ship on: <b>Put own ship here</b> and <b>Steer own
/// ship toward here</b>. With own ship off: <b>Show own ship here</b>. On own
/// ship: <b>Hold</b> or <b>Resume</b>, <b>Centre</b>, <b>Follow</b>,
/// <b>Follow route…</b> (not yet available), <b>Release NAME</b> while own
/// ship started from or shadows an AIS vessel (P7) and <b>Open own ship</b>.
/// </summary>
internal static class OwnShipMapMenu
{
    /// <summary>Automation id of <b>Put own ship here</b>.</summary>
    public const string PutHereId = "Map.ContextMenu.OwnShip.PutHere";

    /// <summary>Automation id of <b>Steer own ship toward here</b>.</summary>
    public const string SteerTowardId = "Map.ContextMenu.OwnShip.SteerToward";

    /// <summary>Automation id of <b>Show own ship here</b>.</summary>
    public const string ShowHereId = "Map.ContextMenu.OwnShip.ShowHere";

    /// <summary>Automation id of <b>Hold</b> / <b>Resume</b>.</summary>
    public const string HoldResumeId = "Map.ContextMenu.OwnShip.HoldResume";

    /// <summary>Automation id of <b>Centre</b>.</summary>
    public const string CentreId = "Map.ContextMenu.OwnShip.Centre";

    /// <summary>Automation id of <b>Follow</b>.</summary>
    public const string FollowId = "Map.ContextMenu.OwnShip.Follow";

    /// <summary>Automation id of <b>Follow route…</b>.</summary>
    public const string FollowRouteId = "Map.ContextMenu.OwnShip.FollowRoute";

    /// <summary>Automation id of <b>Release NAME</b>.</summary>
    public const string ReleaseId = "Map.ContextMenu.OwnShip.Release";

    /// <summary>Automation id of <b>Open own ship</b>.</summary>
    public const string OpenId = "Map.ContextMenu.OwnShip.Open";

    /// <summary>The items for a right-click at <paramref name="at"/>.</summary>
    /// <param name="editor">The own-ship editor the items act through.</param>
    /// <param name="at">Where the menu was asked for.</param>
    /// <param name="onOwnShip">Whether that is on own ship.</param>
    /// <returns>The items, in order.</returns>
    public static IReadOnlyList<MenuItem> Build(OwnShipMapEditor editor, GeoPosition at, bool onOwnShip)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (!editor.IsShown)
            return [Item(ShowHereId, Strings.Map_OwnShip_ShowHere, () => editor.ShowHere(at))];

        if (!onOwnShip)
        {
            return
            [
                Item(PutHereId, Strings.Map_OwnShip_PutHere, () => editor.PutHere(at)),
                Item(SteerTowardId, Strings.Map_OwnShip_SteerToward, () => editor.SteerToward(at)),
            ];
        }

        var follow = Item(FollowId, Strings.OwnShipMap_Follow, () => editor.IsFollowing = !editor.IsFollowing);
        follow.ToggleType = MenuItemToggleType.CheckBox;
        follow.IsChecked = editor.IsFollowing;
        var followRoute = Item(FollowRouteId, Strings.Map_OwnShip_FollowRoute, static () => { });
        followRoute.IsEnabled = false;
        ToolTip.SetTip(followRoute, Strings.Tooltip_Map_OwnShip_FollowRoute);
        ToolTip.SetShowOnDisabled(followRoute, true);
        var items = new List<MenuItem>
        {
            Item(HoldResumeId, editor.IsHeld ? Strings.Map_OwnShip_Resume : Strings.Map_OwnShip_Hold, editor.ToggleHold),
            Item(CentreId, Strings.OwnShipMap_Centre, editor.Centre),
            follow,
            followRoute,
        };
        if (editor.VesselLink is { Status: { } vessel } link)
        {
            items.Add(Item(
                ReleaseId,
                string.Format(CultureInfo.CurrentCulture, Strings.Map_OwnShip_ReleaseFormat, VesselText.Name(vessel.Name, vessel.Mmsi)),
                link.Release));
        }
        items.Add(Item(OpenId, Strings.OwnShipMap_Open, editor.OpenOwnShip));
        return items;
    }

    private static MenuItem Item(string id, string header, Action click)
    {
        var item = new MenuItem { Header = header };
        AutomationProperties.SetAutomationId(item, id);
        AutomationProperties.SetName(item, header);
        item.Click += (_, _) => click();
        return item;
    }
}
