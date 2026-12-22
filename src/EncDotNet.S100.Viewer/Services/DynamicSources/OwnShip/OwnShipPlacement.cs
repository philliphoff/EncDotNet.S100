using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Notifications;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Keeps own ship from appearing off-screen when it is turned on (own-ship
/// UX design P1): when its position isn't in the current view it is placed
/// at the centre of the view, held, on course 000°, and a notification says
/// so, with Open own ship and Undo.
/// </summary>
internal sealed class OwnShipPlacement
{
    /// <summary>How long the notification stays.</summary>
    internal static readonly TimeSpan NotificationDuration = TimeSpan.FromSeconds(12);

    private readonly IOwnShipPositionProvider _provider;
    private readonly IOwnShipHelm _helm;
    private readonly IOwnShipHelmState _state;
    private readonly Func<MapViewportSnapshot?> _view;
    private readonly INotificationService _notifications;
    private readonly Action _openOwnShip;

    /// <summary>Creates the placement.</summary>
    /// <param name="provider">Own ship's live fix.</param>
    /// <param name="helm">Moves own ship.</param>
    /// <param name="state">The ordered values Undo puts back.</param>
    /// <param name="view">The map's current view, or <see langword="null"/> before there is one.</param>
    /// <param name="notifications">Shows the notification.</param>
    /// <param name="openOwnShip">Opens the own-ship (Helm) panel.</param>
    public OwnShipPlacement(
        IOwnShipPositionProvider provider,
        IOwnShipHelm helm,
        IOwnShipHelmState state,
        Func<MapViewportSnapshot?> view,
        INotificationService notifications,
        Action openOwnShip)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(helm);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(notifications);
        ArgumentNullException.ThrowIfNull(openOwnShip);
        _provider = provider;
        _helm = helm;
        _state = state;
        _view = view;
        _notifications = notifications;
        _openOwnShip = openOwnShip;
    }

    /// <summary>
    /// Places own ship at the centre of the view, held on course 000°, if
    /// its position isn't in the view. Does nothing while there's no view.
    /// </summary>
    /// <returns>Whether own ship was moved.</returns>
    public bool PlaceInView()
    {
        if (_view() is not { } view)
            return false;
        var fix = _provider.Current;
        if (fix is not null && Contains(view, fix.Latitude, fix.Longitude))
            return false;

        var undo = fix is null ? null : UndoFor(fix);
        var (lat, lon) = Centre(view);
        _helm.SetState(lat, lon, courseOverGroundDeg: 0.0);
        _helm.Hold();

        var builder = _notifications.Create(Strings.OwnShip_PlacedTitle)
            .WithContent(Strings.OwnShip_PlacedMessage)
            .AutoDismiss(NotificationDuration)
            .WithAction(Strings.OwnShip_PlacedOpen, _openOwnShip, isPrimary: true);
        if (undo is not null)
            builder = builder.WithAction(Strings.OwnShip_PlacedUndo, undo);
        builder.Show();
        return true;
    }

    private Action UndoFor(OwnShipPosition fix)
    {
        var lat = fix.Latitude;
        var lon = fix.Longitude;
        var course = fix.CourseOverGround?.TotalDegrees ?? 0.0;
        var ordered = _state.OrderedCourseDeg;
        var held = _state.IsHeld;
        var speed = held ? _state.ResumeSpeedMs : _state.OrderedSpeedMs;
        return () =>
        {
            _helm.SetState(lat, lon, course, speed);
            _helm.SetCourse(ordered);
            if (held)
                _helm.Hold();
        };
    }

    /// <summary>Whether a position is inside the view, allowing for longitudes past ±180°.</summary>
    internal static bool Contains(MapViewportSnapshot view, double latitude, double longitude)
    {
        if (latitude < view.MinLatitude || latitude > view.MaxLatitude)
            return false;
        if (view.LongitudeSpanDegrees >= 360.0)
            return true;
        var shifted = view.MinLongitude + Normalize360(longitude - view.MinLongitude);
        return shifted <= view.MaxLongitude;
    }

    /// <summary>The centre of the view, with its longitude in [-180, 180).</summary>
    internal static (double Latitude, double Longitude) Centre(MapViewportSnapshot view)
    {
        var lat = (view.MinLatitude + view.MaxLatitude) / 2.0;
        var lon = (view.MinLongitude + view.MaxLongitude) / 2.0;
        return (lat, Normalize360(lon + 180.0) - 180.0);
    }

    private static double Normalize360(double degrees)
        => SteerableOwnShipPositionProvider.Normalize360(degrees);
}
