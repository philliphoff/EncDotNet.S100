using EncDotNet.S100.DataModel;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.DynamicSources.Position;
using EncDotNet.S100.Viewer.Services.Notifications;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// What the Own ship panel reaches beyond the helm: the chart, the places
/// Move to offers, the vessel own ship started from, live position inputs, and Settings.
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

    /// <summary>Controls switching between Simulated and live Position input modes, and one-shot queries.</summary>
    public IOwnShipSourceController? SourceController { get; init; }

    /// <summary>Configured position inputs, to observe enable/disable changes in Settings › Vessels.</summary>
    public PositionInputService? PositionInputs { get; init; }

    /// <summary>Surfaces user-facing notifications (such as when one-shot "My location" cannot obtain a fix).</summary>
    public INotificationService? Notifications { get; init; }

    /// <summary>Clock for live fix age formatting; defaults to <see cref="TimeProvider.System"/>.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Timeout for one-shot "My location" queries.</summary>
    public TimeSpan OneShotLocationTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Own-ship live UKC and chart look-ahead monitor (#2317).</summary>
    public IOwnShipLookAhead? LookAhead { get; init; }

    /// <summary>Mariner depth unit settings for formatting live UKC values.</summary>
    public Services.IMarinerSettingsProvider? Mariner { get; init; }

    /// <summary>Centres the active map on a look-ahead finding position.</summary>
    public Action<GeoPosition>? CentreOn { get; init; }
}
