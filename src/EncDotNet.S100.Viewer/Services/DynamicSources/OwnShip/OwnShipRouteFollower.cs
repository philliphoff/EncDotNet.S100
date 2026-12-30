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
/// <para>
/// On launch <see cref="RestoreTrack"/> puts back the Track saved with own
/// ship's state (#2032): held, on the route, until Resume. A route that isn't
/// loaded yet (an S-421 dataset route arrives with the Library) is waited
/// for while own ship stays held by Heading; any other order ends the wait.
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
    private string? _restoring;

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

    /// <summary>
    /// The route a saved Track waits for (<see cref="RestoreTrack"/>), or
    /// <see langword="null"/>: none waits, or own ship has since been given
    /// another order (it isn't held by Heading any more).
    /// </summary>
    public string? RestoringRouteId =>
        _restoring is not null && _state.IsHeld && _state.SteerBy == OwnShipSteerBy.Heading ? _restoring : null;

    /// <summary>Whether there is an active route with a leg to follow.</summary>
    public bool CanFollowActiveRoute => _routes.Routes.ActiveRoute is { Legs.Count: > 0 };

    /// <summary>The route own ship is currently following by Track, or <see langword="null"/>.</summary>
    public Route? FollowedRoute => _state.SteerBy == OwnShipSteerBy.Track && _state.Track is { } status
        ? _routes.Routes.FindById(status.RouteId)
        : null;

    /// <summary>
    /// Puts back the Track saved with own ship's state on launch (own-ship UX
    /// design P2, #2032): own ship, held, steers by Track along
    /// <paramref name="routeId"/> from the nearest point ahead, with the lever
    /// locked and the cross-track readout showing, and Resume sets off along
    /// it (<see cref="Resume"/>). The route isn't made active. When the route
    /// isn't loaded, own ship keeps steering by Heading and the route is
    /// waited for (<see cref="RestoringRouteId"/>); one that never comes, or
    /// has no leg, leaves it on Heading without a message.
    /// </summary>
    /// <param name="routeId">The id of the route own ship followed.</param>
    /// <returns>Whether Track was restored now.</returns>
    public bool RestoreTrack(string routeId)
    {
        ArgumentException.ThrowIfNullOrEmpty(routeId);
        _restoring = routeId;
        return TryRestore();
    }

    /// <summary>
    /// Resume, from the Own ship panel: held in Track, sets off along the
    /// route from the nearest point ahead when own ship is within the
    /// cross-track limit, and otherwise asks how to join (<see cref="Pending"/>)
    /// as <see cref="Follow(Route)"/> does; otherwise resumes the remembered
    /// order.
    /// </summary>
    public void Resume()
    {
        if (_state.IsHeld && _state.SteerBy == OwnShipSteerBy.Track
            && _followed is { } track && JoinPromptFor(track) is { } prompt)
        {
            Pending = prompt;
            Changed?.Invoke(this, EventArgs.Empty);
            _openPanel();
            return;
        }

        _restoring = null;
        _helm.Resume();
    }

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
        _restoring = null;
        _helm.SteerByHeading();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Start(OwnShipTrack track, OwnShipTrackJoin join)
    {
        _restoring = null;
        _followed = track;
        _helm.FollowTrack(track, join);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private bool TryRestore()
    {
        if (RestoringRouteId is not { } routeId)
        {
            _restoring = null;
            return false;
        }
        // A route still being filled in (no leg yet) is waited for too.
        if (_routes.Routes.FindById(routeId) is not { } route || OwnShipTrack.From(route) is not { } track)
            return false;

        _restoring = null;
        _followed = track;
        _helm.FollowTrackHeld(track);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void OnRoutesChanged(object? sender, EventArgs e)
    {
        if (_restoring is not null && TryRestore())
            return;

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
