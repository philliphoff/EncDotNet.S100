using EncDotNet.S100.DataModel;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// What the Own ship panel reaches beyond the helm: the chart, the places
/// Move to offers, the vessel own ship started from, and Settings.
/// </summary>
internal sealed record OwnShipPanelServices
{
    /// <summary>"Pick on map".</summary>
    public required IOwnShipMapPicker Picker { get; init; }

    /// <summary>Centre and Follow, shared with the map's Own ship button.</summary>
    public required OwnShipMapEditor MapEditor { get; init; }

    /// <summary>The centre of the chart's view, or <see langword="null"/> before there is one.</summary>
    public required Func<GeoPosition?> ViewCentre { get; init; }

    /// <summary>The first waypoint of the active route, or <see langword="null"/> without one.</summary>
    public required Func<GeoPosition?> RouteStart { get; init; }

    /// <summary>The selected waypoint of the active route, or <see langword="null"/> without one.</summary>
    public required Func<GeoPosition?> SelectedWaypoint { get; init; }

    /// <summary>The selected AIS vessel's last position, or <see langword="null"/> without one.</summary>
    public required Func<GeoPosition?> SelectedVessel { get; init; }

    /// <summary>
    /// Own ship's link to an AIS vessel: the vessel it started from or
    /// shadows, and Start from, Shadow and Release (own-ship UX design P7).
    /// </summary>
    public required IOwnShipVesselLink VesselLink { get; init; }

    /// <summary>Steer by Track: follows the active route and asks how to join it.</summary>
    public required OwnShipRouteFollower RouteFollower { get; init; }

    /// <summary>Opens Settings › Vessels.</summary>
    public required Action OpenVesselSettings { get; init; }
}
