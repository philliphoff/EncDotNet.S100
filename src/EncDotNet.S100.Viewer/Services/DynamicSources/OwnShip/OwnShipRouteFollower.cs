using EncDotNet.S100.DataModel;
using EncDotNet.S100.Viewer.Routing;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Starts and keeps own ship following a route by Track (own-ship UX design
/// P6). The Own ship panel's Steer by Track, own ship's "Follow route…" on
/// the map and a route's "Own ship follows this route" all come here.
/// </summary>
/// <remarks>
/// <para>
/// Following a route makes it the active route, so Traffic ahead reports.
/// Own ship joins at the nearest point ahead when it's within that leg's
/// cross-track limit; otherwise <see cref="Pending"/> holds a join prompt
/// (Join at nearest point, Start at WP 1, Cancel) that the Own ship panel
/// shows, and the panel is opened.
/// </para>
/// <para>
/// While own ship follows a route, an edit to it is followed too, and
/// removing it, or leaving it with no leg, hands own ship back to Heading.
/// Use it on the UI thread.
/// </para>
/// </remarks>
internal sealed class OwnShipRouteFollower : IDisposable
{
    private readonly RoutesService _routes;
    private readonly IOwnShipPositionProvider _provider;
    private readonly IOwnShipHelm _helm;
    private readonly IOwnShipHelmState _state;
    private readonly Func<bool> _isShown;
    private readonly Action<bool> _show;
    private readonly Action _openPanel;
    private OwnShipTrack? _followed;

    /// <summary>Creates the follower.</summary>
    /// <param name="routes">The routes.</param>
    /// <param name="provider">Own ship's live fix.</param>
    /// <param name="helm">Steers own ship.</param>
    /// <param name="state">Whether own ship steers by Track, and along which route.</param>
    /// <param name="isShown">Whether own ship is on.</param>
    /// <param name="show">Turns own ship on.</param>
    /// <param name="openPanel">Opens the Own ship panel.</param>
    public OwnShipRouteFollower(
        RoutesService routes,
        IOwnShipPositionProvider provider,
        IOwnShipHelm helm,
        IOwnShipHelmState state,
        Func<bool> isShown,
        Action<bool> show,
        Action openPanel)
    {
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(helm);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(isShown);
        ArgumentNullException.ThrowIfNull(show);
        ArgumentNullException.ThrowIfNull(openPanel);
        _routes = routes;
        _provider = provider;
        _helm = helm;
        _state = state;
        _isShown = isShown;
        _show = show;
        _openPanel = openPanel;
        _routes.Routes.Changed += OnRoutesChanged;
    }

    /// <summary>The join prompt waiting for an answer, or <see langword="null"/>.</summary>
    public OwnShipJoinPrompt? Pending { get; private set; }

    /// <summary>Raised when <see cref="Pending"/> or <see cref="CanFollowActiveRoute"/> may have changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether there is an active route with a leg to follow.</summary>
    public bool CanFollowActiveRoute => _routes.Routes.ActiveRoute is { Legs.Count: > 0 };

    /// <summary>Follows the active route, if there is one with a leg.</summary>
    public void FollowActiveRoute()
    {
        if (_routes.Routes.ActiveRoute is { } route)
            Follow(route);
    }

    /// <summary>
    /// Follows <paramref name="route"/>: makes it active, turns own ship on if
    /// it's off, and joins at the nearest point ahead, or asks how to join
    /// when own ship is outside the cross-track limit.
    /// </summary>
    /// <param name="route">A route in the collection.</param>
    public void Follow(Route route)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (OwnShipTrack.From(route) is not { } track)
            return;
        _routes.Routes.SetActiveRoute(route);
        if (!_isShown())
            _show(true);

        if (JoinPromptFor(track) is not { } prompt)
        {
            Pending = null;
            Start(track, OwnShipTrackJoin.NearestPoint);
            return;
        }

        Pending = prompt;
        Changed?.Invoke(this, EventArgs.Empty);
        _openPanel();
    }

    /// <summary>
    /// Follows <paramref name="route"/> joining as <paramref name="join"/>
    /// says, with no prompt: makes it active, turns own ship on if it's off
    /// and starts. The MCP <c>set_own_ship</c> tool comes here.
    /// </summary>
    /// <param name="route">A route in the collection, with at least one leg.</param>
    /// <param name="join">Where to join it.</param>
    /// <returns>Whether the route has a leg to follow.</returns>
    public bool Follow(Route route, OwnShipTrackJoin join)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (OwnShipTrack.From(route) is not { } track)
            return false;
        _routes.Routes.SetActiveRoute(route);
        if (!_isShown())
            _show(true);
        Pending = null;
        Start(track, join);
        return true;
    }

    /// <summary>
    /// The join prompt <see cref="Follow(Route)"/> would raise for
    /// <paramref name="track"/>: <see langword="null"/> when own ship is
    /// within the cross-track limit of the nearest leg (or has no fix).
    /// </summary>
    /// <param name="track">The route to follow.</param>
    /// <returns>The prompt, or <see langword="null"/> when own ship can join at the nearest point.</returns>
    public OwnShipJoinPrompt? JoinPromptFor(OwnShipTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        var at = _provider.Current is { } fix ? new GeoPosition(fix.Latitude, fix.Longitude) : track.Legs[0].Start;
        var nearest = track.Nearest(at);
        return nearest.OffTrackMetres <= track.Legs[nearest.LegIndex].LimitMetres(nearest.CrossTrackMetres)
            ? null
            : new OwnShipJoinPrompt(track, nearest.OffTrackMetres);
    }

    /// <summary>Answers the join prompt: joins as asked.</summary>
    /// <param name="join">Where to join.</param>
    public void Join(OwnShipTrackJoin join)
    {
        if (Pending is not { } pending)
            return;
        Pending = null;
        Start(pending.Track, join);
    }

    /// <summary>Answers the join prompt with Cancel: own ship keeps steering by Heading.</summary>
    public void Cancel()
    {
        if (Pending is null)
            return;
        Pending = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Steers by Heading again, taking control at the current heading and speed.</summary>
    public void SteerByHeading()
    {
        Pending = null;
        _helm.SteerByHeading();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Start(OwnShipTrack track, OwnShipTrackJoin join)
    {
        _followed = track;
        _helm.FollowTrack(track, join);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnRoutesChanged(object? sender, EventArgs e)
    {
        if (Pending is { } pending && _routes.Routes.FindById(pending.Track.RouteId) is null)
            Pending = null;

        if (_state.SteerBy == OwnShipSteerBy.Track && _state.Track is { } status)
        {
            var track = _routes.Routes.FindById(status.RouteId) is { } route ? OwnShipTrack.From(route) : null;
            if (track is null)
                _helm.SteerByHeading();
            else if (_followed is null || !SameTrack(_followed, track))
                _helm.UpdateTrack(track);
            _followed = track;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static bool SameTrack(OwnShipTrack a, OwnShipTrack b) =>
        a.RouteId == b.RouteId
        && a.RouteName == b.RouteName
        && a.Legs.SequenceEqual(b.Legs)
        && a.WaypointLabels.SequenceEqual(b.WaypointLabels);

    /// <inheritdoc />
    public void Dispose() => _routes.Routes.Changed -= OnRoutesChanged;
}

/// <summary>
/// The question asked when own ship starts to follow a route from outside its
/// cross-track limit (own-ship UX design P6): Join at nearest point, Start at
/// WP 1, or Cancel.
/// </summary>
/// <param name="Track">The route to follow.</param>
/// <param name="OffTrackMetres">How far own ship is from the nearest point of the route, in metres.</param>
internal sealed record OwnShipJoinPrompt(OwnShipTrack Track, double OffTrackMetres);
