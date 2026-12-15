using System.Globalization;
using Avalonia.Input;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Geodesy;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>Which of own ship's handles a point on the map is over.</summary>
internal enum OwnShipHandle
{
    /// <summary>Neither.</summary>
    None,

    /// <summary>The hull: drag it to move own ship.</summary>
    Hull,

    /// <summary>The tip of the course vector: drag it to set course and speed.</summary>
    VectorTip,
}

/// <summary>
/// Places and steers own ship on the map (own-ship UX design P1, P3,
/// decision Q4): the selection, dragging the hull or the tip of the course
/// vector, the keys while selected, undo of map edits, the context menu's
/// commands, and Centre and Follow.
/// </summary>
/// <remarks>
/// <para>
/// Own ship is selected first, then edited, so a stray click can't move it.
/// Every change goes through <see cref="IOwnShipHelm"/>; this class only
/// adds the selection, the drag in progress and the undo list. One editor
/// serves every map of a split: each map's gestures
/// (<see cref="Tools.OwnShipMapGestures"/>) and overlay read it.
/// </para>
/// <para>
/// Members are called on the UI thread. The provider's
/// <see cref="IOwnShipPositionProvider.Updated"/> may fire on any thread;
/// Follow marshals through the <c>marshal</c> delegate.
/// </para>
/// <para>
/// While own ship steers by Track the map's steering is locked like the
/// panel's lever (decision Q8): ←/→, ↑/↓ and Space do nothing, the vector
/// handle is hidden and "Steer own ship toward here" isn't offered. Moving
/// the hull keeps Track: own ship steers back to the route from where it is
/// put. "Steer by heading" in own ship's menu, or in the panel, takes
/// control.
/// </para>
/// <para>
/// While own ship shadows an AIS vessel (own-ship UX design P7), waiting for
/// it or dead-reckoning after losing it, the map can't move or steer it
/// either, like the panel's greyed helm: the vessel's next report would put
/// it straight back. The vector handle is hidden, the hull can be selected
/// but not dragged, ←/→, ↑/↓, Space and undo do nothing, and the context
/// menu offers only Centre, Follow, Release and Open own ship. Release first
/// to take control.
/// </para>
/// </remarks>
internal sealed class OwnShipMapEditor : IDisposable
{
    /// <summary>The vector time used for the vector handle when the course vectors are off.</summary>
    internal static readonly TimeSpan DefaultVectorTime = TimeSpan.FromMinutes(6);

    /// <summary>Distance from own ship's position, in pixels, that counts as on the hull.</summary>
    internal const double HullHitRadiusPx = 14.0;

    /// <summary>Distance from the vector handle, in pixels, that counts as on it.</summary>
    internal const double VectorHitRadiusPx = 10.0;

    /// <summary>The vector handle is never closer to the hull than this, in pixels, so it can be grabbed at low speed.</summary>
    internal const double MinVectorHandlePx = 28.0;

    /// <summary>Course step for ← and →, in degrees.</summary>
    internal const double CourseStepDeg = 1.0;

    /// <summary>Course step for Shift+← and Shift+→, in degrees.</summary>
    internal const double CourseBigStepDeg = 10.0;

    /// <summary>Shift+↑ and Shift+↓ trim the ordered speed by this many knots.</summary>
    internal const double TrimStepKn = 0.5;

    /// <summary>Shift snaps a dragged course to this many degrees.</summary>
    internal const double CourseSnapDeg = 5.0;

    /// <summary>Shift snaps a dragged speed to this many knots.</summary>
    internal const double SpeedSnapKn = 0.5;

    private const int MaxUndo = 50;

    private readonly IOwnShipPositionProvider _provider;
    private readonly IOwnShipHelm _helm;
    private readonly IOwnShipHelmState _state;
    private readonly Func<bool> _isShown;
    private readonly Action<bool> _show;
    private readonly Func<TimeSpan> _vectorTime;
    private readonly Func<MapViewportSnapshot?> _view;
    private readonly Func<IMapViewportController?> _viewport;
    private readonly Action _openOwnShip;
    private readonly Func<bool> _canFollowRoute;
    private readonly Action _followRoute;
    private readonly Action<Action> _marshal;
    private readonly Stack<Snapshot> _undo = new();

    private OwnShipHandle _drag;
    private double _dragOffsetLat;
    private double _dragOffsetLon;
    private bool _isSelected;
    private bool _isFollowing;
    private int _followPosted;
    private bool _disposed;
    private IOwnShipVesselLink? _vesselLink;
    private int _linkPosted;
    private IOwnShipSourceController? _sourceController;
    private int _sourcePosted;
    private int _locating;

    /// <summary>Creates the editor.</summary>
    /// <param name="provider">Own ship's live fix.</param>
    /// <param name="helm">Where edits go.</param>
    /// <param name="state">The ordered values the keys, the vector handle and undo read.</param>
    /// <param name="isShown">Whether own ship is on (the one Settings gate).</param>
    /// <param name="show">Turns own ship on or off.</param>
    /// <param name="vectorTime">The course vectors' time; zero when they're off.</param>
    /// <param name="view">The active map's view, or <see langword="null"/> before there is one.</param>
    /// <param name="viewport">Moves the active map, or <see langword="null"/> before there is one.</param>
    /// <param name="openOwnShip">Opens own ship's panel.</param>
    /// <param name="canFollowRoute">Whether there is an active route to follow.</param>
    /// <param name="followRoute">Starts following the active route (<see cref="OwnShipRouteFollower.FollowActiveRoute"/>).</param>
    /// <param name="marshal">Runs work on the UI thread.</param>
    public OwnShipMapEditor(
        IOwnShipPositionProvider provider,
        IOwnShipHelm helm,
        IOwnShipHelmState state,
        Func<bool> isShown,
        Action<bool> show,
        Func<TimeSpan> vectorTime,
        Func<MapViewportSnapshot?> view,
        Func<IMapViewportController?> viewport,
        Action openOwnShip,
        Func<bool> canFollowRoute,
        Action followRoute,
        Action<Action> marshal)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(helm);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(isShown);
        ArgumentNullException.ThrowIfNull(show);
        ArgumentNullException.ThrowIfNull(vectorTime);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(viewport);
        ArgumentNullException.ThrowIfNull(openOwnShip);
        ArgumentNullException.ThrowIfNull(canFollowRoute);
        ArgumentNullException.ThrowIfNull(followRoute);
        ArgumentNullException.ThrowIfNull(marshal);
        _provider = provider;
        _helm = helm;
        _state = state;
        _isShown = isShown;
        _show = show;
        _vectorTime = vectorTime;
        _view = view;
        _viewport = viewport;
        _openOwnShip = openOwnShip;
        _canFollowRoute = canFollowRoute;
        _followRoute = followRoute;
        _marshal = marshal;
        _provider.Updated += OnUpdated;
    }

    /// <summary>Raised when the selection, the drag, Follow or the undo list changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether own ship is on.</summary>
    public bool IsShown => _isShown();

    /// <summary>
    /// Own ship's link to an AIS vessel, so the context menu on own ship
    /// can offer Release (own-ship UX design P7), or <see langword="null"/>
    /// when there is no AIS support.
    /// </summary>
    public IOwnShipVesselLink? VesselLink
    {
        get => _vesselLink;
        set
        {
            if (ReferenceEquals(_vesselLink, value))
                return;
            if (_vesselLink is not null)
                _vesselLink.Changed -= OnVesselLinkChanged;
            _vesselLink = value;
            if (_vesselLink is not null)
                _vesselLink.Changed += OnVesselLinkChanged;
            OnVesselLinkSettled();
        }
    }

    /// <summary>
    /// Live position source controller, so the map locks drag/steering in live
    /// Position input mode and offers one-shot "Centre on my location".
    /// </summary>
    public IOwnShipSourceController? SourceController
    {
        get => _sourceController;
        set
        {
            if (ReferenceEquals(_sourceController, value))
                return;
            if (_sourceController is not null)
                _sourceController.SourceChanged -= OnSourceControllerChanged;
            _sourceController = value;
            if (_sourceController is not null)
                _sourceController.SourceChanged += OnSourceControllerChanged;
            OnSourceControllerSettled();
        }
    }

    /// <summary>Optional warning notification callback (title, message) for one-shot location failures.</summary>
    public Action<string, string>? NotifyWarning { get; set; }

    /// <summary>Timeout for one-shot <see cref="CentreOnMyLocationAsync"/> queries.</summary>
    public TimeSpan OneShotLocationTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Whether own ship shadows an AIS vessel (waiting for it, taking its
    /// reports or dead-reckoning after losing it), so the map can't move or
    /// steer it: each report would put it back (own-ship UX design P7).
    /// </summary>
    public bool IsShadowing => !IsPositionInput && _vesselLink?.Status is { IsShadowing: true };

    /// <summary>Whether own ship is driven by live configured position inputs.</summary>
    public bool IsPositionInput => _sourceController?.IsPositionInput == true;

    /// <summary>Whether at least one enabled position input can answer a one-shot "My location" request.</summary>
    public bool CanCentreOnMyLocation => _sourceController is { HasConfiguredProviders: true };

    /// <summary>Whether own ship's steering on the map is locked: it follows a route by Track, shadows a vessel, or uses live position input.</summary>
    public bool IsSteeringLocked => IsTracking || IsShadowing || IsPositionInput;

    /// <summary>Whether own ship is selected on the map: its handles show and the keys steer it.</summary>
    public bool IsSelected => _isSelected;

    /// <summary>Whether the map keeps own ship in its middle third.</summary>
    public bool IsFollowing
    {
        get => _isFollowing;
        set
        {
            if (_isFollowing == value)
                return;
            _isFollowing = value;
            if (value)
                Centre();
            OnChanged();
        }
    }

    /// <summary>Whether own ship is held (stopped, with a speed to resume).</summary>
    public bool IsHeld => _state.IsHeld;

    /// <summary>Whether own ship follows a route by Track, so its steering on the map is locked.</summary>
    public bool IsTracking => _state.SteerBy == OwnShipSteerBy.Track;

    /// <summary>Whether there is an active route own ship can follow.</summary>
    public bool CanFollowRoute => _canFollowRoute();

    /// <summary>The handle being dragged, or <see cref="OwnShipHandle.None"/>.</summary>
    public OwnShipHandle Dragging => _drag;

    /// <summary>The label that follows the pointer while the vector is dragged ("057° · 9.0 kn"), else <see langword="null"/>.</summary>
    public string? DragLabel { get; private set; }

    /// <summary>Where <see cref="DragLabel"/> is drawn: the pointer.</summary>
    public GeoPosition? DragLabelAt { get; private set; }

    /// <summary>Whether there is a map edit to undo.</summary>
    public bool CanUndo => _undo.Count > 0 && !IsShadowing && !IsPositionInput;

    /// <summary>Own ship's position, or <see langword="null"/> while it's off or has no fix.</summary>
    public GeoPosition? Position =>
        IsShown && _provider.Current is { } fix ? new GeoPosition(fix.Latitude, fix.Longitude) : null;

    /// <summary>The vector time the vector handle uses: the course vectors', or six minutes when they're off.</summary>
    public TimeSpan VectorTime => _vectorTime() is { } t && t > TimeSpan.Zero ? t : DefaultVectorTime;

    /// <summary>
    /// The ordered course and speed the vector handle shows. While held, the
    /// speed Resume restores, so the handle stays where it will go.
    /// </summary>
    public (double CourseDeg, double SpeedMs) OrderedVector =>
        (_state.OrderedCourseDeg, _state.IsHeld ? _state.ResumeSpeedMs : _state.OrderedSpeedMs);

    /// <summary>
    /// The vector handle's position: own ship's position moved along the
    /// ordered course by speed × vector time, but at least
    /// <see cref="MinVectorHandlePx"/> at <paramref name="metresPerPixel"/>.
    /// </summary>
    /// <param name="metresPerPixel">Ground metres per screen pixel at own ship.</param>
    /// <returns>The handle's position, or <see langword="null"/> while own ship is off or its steering is locked (Track, or shadowing).</returns>
    public GeoPosition? VectorTip(double metresPerPixel)
    {
        if (Position is not { } position || IsSteeringLocked)
            return null;
        var (course, speed) = OrderedVector;
        var metres = Math.Max(speed * VectorTime.TotalSeconds, MinVectorHandlePx * metresPerPixel);
        return MarineGeodesy.Destination(LegGeometry.GreatCircle, position, course, metres);
    }

    /// <summary>
    /// Which handle <paramref name="screen"/> is over. The vector handle
    /// counts only while own ship is selected.
    /// </summary>
    /// <param name="screen">The point, in the map's own coordinates.</param>
    /// <param name="toScreen">Projects a position into the map's coordinates.</param>
    /// <param name="metresPerPixel">Ground metres per screen pixel at own ship.</param>
    public OwnShipHandle HitTest(Avalonia.Point screen, Func<GeoPosition, Avalonia.Point?> toScreen, double metresPerPixel)
    {
        ArgumentNullException.ThrowIfNull(toScreen);
        if (Position is not { } position || toScreen(position) is not { } hull)
            return OwnShipHandle.None;
        if (_isSelected && VectorTip(metresPerPixel) is { } tipAt && toScreen(tipAt) is { } tip
            && Distance(screen, tip) <= VectorHitRadiusPx)
            return OwnShipHandle.VectorTip;
        return Distance(screen, hull) <= HullHitRadiusPx ? OwnShipHandle.Hull : OwnShipHandle.None;
    }

    /// <summary>Selects own ship, if it's on.</summary>
    public void Select()
    {
        if (_isSelected || !IsShown)
            return;
        _isSelected = true;
        OnChanged();
    }

    /// <summary>Clears the selection and ends any drag.</summary>
    public void Deselect()
    {
        if (!_isSelected && _drag == OwnShipHandle.None)
            return;
        _isSelected = false;
        ClearDrag();
        OnChanged();
    }

    /// <summary>
    /// Starts dragging a handle of the selected own ship from
    /// <paramref name="pointer"/>. The edit is one undo step.
    /// </summary>
    /// <param name="handle">The handle grabbed.</param>
    /// <param name="pointer">Where the pointer is.</param>
    /// <returns>Whether a drag started: not while shadowing a vessel, nor the vector handle in Track.</returns>
    public bool BeginDrag(OwnShipHandle handle, GeoPosition pointer)
    {
        if (!_isSelected || handle == OwnShipHandle.None || Position is not { } position || IsShadowing || IsPositionInput)
            return false;
        if (handle == OwnShipHandle.VectorTip && IsTracking)
            return false;
        PushUndo();
        _drag = handle;
        _dragOffsetLat = position.Latitude - pointer.Latitude;
        _dragOffsetLon = position.Longitude - pointer.Longitude;
        OnChanged();
        return true;
    }

    /// <summary>
    /// Moves the drag to <paramref name="pointer"/>: the hull follows it,
    /// keeping course and speed; the vector tip orders the course toward it
    /// and the speed that covers the distance in the vector time.
    /// </summary>
    /// <param name="pointer">Where the pointer is.</param>
    /// <param name="snap">Shift: snaps the course to 5° and the speed to 0.5 kn.</param>
    public void DragTo(GeoPosition pointer, bool snap)
    {
        switch (_drag)
        {
            case OwnShipHandle.Hull:
                _helm.SetState(
                    Math.Clamp(pointer.Latitude + _dragOffsetLat, -89.9, 89.9),
                    SteerableOwnShipPositionProvider.Normalize360(pointer.Longitude + _dragOffsetLon + 180.0) - 180.0);
                break;
            case OwnShipHandle.VectorTip when Position is { } position:
                var (course, knots) = VectorFor(position, pointer, VectorTime, snap);
                _helm.SetCourse(course);
                _helm.SetSpeed(Speed.FromKnots(knots).TotalMetresPerSecond);
                DragLabel = CourseSpeed(course, knots);
                DragLabelAt = pointer;
                OnChanged();
                break;
        }
    }

    /// <summary>Ends the drag.</summary>
    public void EndDrag()
    {
        if (_drag == OwnShipHandle.None)
            return;
        ClearDrag();
        OnChanged();
    }

    /// <summary>
    /// The course and speed a vector from <paramref name="from"/> to
    /// <paramref name="to"/> stands for: the bearing, and the speed that
    /// covers the distance in <paramref name="vectorTime"/>.
    /// </summary>
    /// <param name="from">Own ship's position.</param>
    /// <param name="to">The vector's tip.</param>
    /// <param name="vectorTime">The vector time.</param>
    /// <param name="snap">Snaps the course to 5° and the speed to 0.5 kn.</param>
    /// <returns>The course in degrees true and the speed in knots.</returns>
    internal static (double CourseDeg, double SpeedKn) VectorFor(GeoPosition from, GeoPosition to, TimeSpan vectorTime, bool snap)
    {
        var course = MarineGeodesy.InitialBearingDegrees(LegGeometry.GreatCircle, from, to);
        var metres = MarineGeodesy.DistanceMetres(LegGeometry.GreatCircle, from, to);
        var knots = Speed.FromMetresPerSecond(metres / vectorTime.TotalSeconds).TotalKnots;
        if (snap)
        {
            course = Math.Round(course / CourseSnapDeg) * CourseSnapDeg;
            knots = Math.Round(knots / SpeedSnapKn) * SpeedSnapKn;
        }
        return (SteerableOwnShipPositionProvider.Normalize360(course), Math.Round(knots, 1));
    }

    /// <summary>"057° · 9.0 kn".</summary>
    internal static string CourseSpeed(double courseDeg, double knots) =>
        string.Format(CultureInfo.InvariantCulture, Strings.OwnShipMap_CourseSpeedFormat,
            Math.Round(SteerableOwnShipPositionProvider.Normalize360(courseDeg)) % 360.0, knots);

    /// <summary>
    /// Handles a key while own ship is selected: ←/→ course ±1° (Shift
    /// ±10°), ↑/↓ the engine order up or down a detent (Shift: trim ±0.5 kn,
    /// own-ship UX design P5a), Space hold or resume, Esc
    /// deselects, Ctrl+Z (⌘Z) undoes the last map edit. In Track and while
    /// shadowing a vessel the steering keys are taken and do nothing (the
    /// lever is locked), and undo isn't offered while shadowing.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="modifiers">The modifiers held.</param>
    /// <returns>Whether the key was handled.</returns>
    public bool HandleKey(Key key, KeyModifiers modifiers)
    {
        if (!_isSelected)
            return false;
        if (!IsShown)
        {
            Deselect();
            return false;
        }

        var command = (modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        var shift = (modifiers & KeyModifiers.Shift) != 0;
        if ((modifiers & KeyModifiers.Alt) != 0)
            return false;

        if (command)
        {
            if (key != Key.Z || shift || !CanUndo)
                return false;
            Undo();
            return true;
        }

        if (IsSteeringLocked && key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Space)
            return true;

        switch (key)
        {
            case Key.Left or Key.Right:
                PushUndo();
                _helm.NudgeCourse((key == Key.Left ? -1 : 1) * (shift ? CourseBigStepDeg : CourseStepDeg));
                return true;
            case Key.Up or Key.Down:
                PushUndo();
                var step = key == Key.Down ? -1 : 1;
                if (shift)
                    _helm.TrimSpeed(step * TrimStepKn);
                else
                    _helm.StepEngineOrder(step);
                return true;
            case Key.Space when !shift:
                PushUndo();
                ToggleHold();
                return true;
            case Key.Escape when !shift:
                Deselect();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Holds own ship, or resumes it when held.</summary>
    public void ToggleHold()
    {
        if (IsShadowing || IsPositionInput)
            return;
        if (_state.IsHeld)
            _helm.Resume();
        else
            _helm.Hold();
        OnChanged();
    }

    /// <summary>Undoes the last map edit: own ship goes back to where it was, with its orders.</summary>
    public void Undo()
    {
        if (!CanUndo)
            return;
        var before = _undo.Pop();
        _helm.SetState(before.Latitude, before.Longitude, before.CourseDeg, before.SpeedMs);
        _helm.SetCourse(before.OrderedCourseDeg);
        if (before.IsHeld)
            _helm.Hold();
        OnChanged();
    }

    /// <summary>"Put own ship here": moves it to <paramref name="at"/>, keeping course and speed.</summary>
    public void PutHere(GeoPosition at)
    {
        if (IsShadowing || IsPositionInput)
            return;
        PushUndo();
        _helm.SetState(at.Latitude, at.Longitude);
        OnChanged();
    }

    /// <summary>"Follow route…": own ship follows the active route by Track.</summary>
    public void FollowRoute()
    {
        _followRoute();
        OnChanged();
    }

    /// <summary>"Steer by heading": takes control at the current heading and speed.</summary>
    public void SteerByHeading()
    {
        _helm.SteerByHeading();
        OnChanged();
    }

    /// <summary>"Steer own ship toward here": orders the course toward <paramref name="at"/>.</summary>
    public void SteerToward(GeoPosition at)
    {
        if (IsSteeringLocked)
            return;
        PushUndo();
        _helm.SteerToward(at.Latitude, at.Longitude);
        OnChanged();
    }

    /// <summary>"Show own ship here": turns own ship on at <paramref name="at"/>, held.</summary>
    public void ShowHere(GeoPosition at)
    {
        // Placed before it's turned on, so turning on finds it in view and
        // doesn't move it to the centre (OwnShipPlacement).
        _helm.SetState(at.Latitude, at.Longitude);
        _helm.Hold();
        _show(true);
        Select();
        OnChanged();
    }

    /// <summary>Turns own ship on or off.</summary>
    public void SetShown(bool shown) => _show(shown);

    /// <summary>Centres the active map on own ship, at the same scale.</summary>
    public void Centre()
    {
        if (Position is { } position)
            _viewport()?.CenterOn(position.Latitude, position.Longitude);
    }

    /// <summary>
    /// Performs a one-shot position lookup against the highest-priority enabled
    /// position input and centres the active map on the result without forcing
    /// continuous <see cref="OwnShipPositionSource.PositionInput"/> mode.
    /// </summary>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns><see langword="true"/> when a fix was obtained and the map was centred; otherwise <see langword="false"/>.</returns>
    public async Task<bool> CentreOnMyLocationAsync(CancellationToken cancellationToken = default)
    {
        var controller = _sourceController;
        if (controller is null || !controller.HasConfiguredProviders)
        {
            NotifyWarning?.Invoke(Strings.OwnShip_LocationUnavailableTitle, Strings.OwnShip_LocationUnavailableMessage);
            return false;
        }

        if (Interlocked.Exchange(ref _locating, 1) != 0)
            return false;

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(OneShotLocationTimeout);
            var fix = await controller.GetCurrentPositionAsync(timeoutCts.Token).ConfigureAwait(false);
            if (fix is not null)
            {
                _marshal(() =>
                {
                    if (!_disposed)
                        _viewport()?.CenterOn(fix.Latitude, fix.Longitude);
                });
                return true;
            }

            NotifyWarning?.Invoke(Strings.OwnShip_LocationUnavailableTitle, Strings.OwnShip_LocationUnavailableMessage);
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            NotifyWarning?.Invoke(Strings.OwnShip_LocationUnavailableTitle, Strings.OwnShip_LocationUnavailableMessage);
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            NotifyWarning?.Invoke(Strings.OwnShip_LocationUnavailableTitle, Strings.OwnShip_LocationUnavailableMessage);
            return false;
        }
        finally
        {
            Volatile.Write(ref _locating, 0);
        }
    }

    /// <summary>Opens own ship's panel.</summary>
    public void OpenOwnShip() => _openOwnShip();

    /// <summary>The user panned the map: Follow stops, so the map stays where they put it.</summary>
    public void NotifyUserPanned() => IsFollowing = false;

    /// <summary>Own ship was turned on or off: turned off, it is deselected and no longer followed.</summary>
    public void NotifyShownChanged(bool shown)
    {
        if (shown)
        {
            OnChanged();
            return;
        }
        _isFollowing = false;
        _isSelected = false;
        ClearDrag();
        OnChanged();
    }

    /// <summary>
    /// Whether <paramref name="latitude"/>, <paramref name="longitude"/> is
    /// in the middle third of <paramref name="view"/> (each way), where
    /// Follow leaves the map alone.
    /// </summary>
    internal static bool InMiddleThird(MapViewportSnapshot view, double latitude, double longitude)
    {
        var latThird = view.LatitudeSpanDegrees / 3.0;
        if (latitude < view.MinLatitude + latThird || latitude > view.MaxLatitude - latThird)
            return false;
        if (view.LongitudeSpanDegrees >= 360.0)
            return true;
        var lonThird = view.LongitudeSpanDegrees / 3.0;
        var shifted = view.MinLongitude + SteerableOwnShipPositionProvider.Normalize360(longitude - view.MinLongitude);
        return shifted >= view.MinLongitude + lonThird && shifted <= view.MaxLongitude - lonThird;
    }

    /// <summary>Re-centres the map when following and own ship has left the middle third.</summary>
    internal void KeepInView()
    {
        if (!_isFollowing || Position is not { } position || _view() is not { } view)
            return;
        if (!InMiddleThird(view, position.Latitude, position.Longitude))
            _viewport()?.CenterOn(position.Latitude, position.Longitude);
    }

    private void OnUpdated(object? sender, OwnShipPosition e)
    {
        if (!_isFollowing || Interlocked.Exchange(ref _followPosted, 1) != 0)
            return;
        _marshal(() =>
        {
            Volatile.Write(ref _followPosted, 0);
            if (!_disposed)
                KeepInView();
        });
    }

    // The link may report on any thread.
    private void OnVesselLinkChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _linkPosted, 1) != 0)
            return;
        _marshal(() =>
        {
            Volatile.Write(ref _linkPosted, 0);
            if (!_disposed)
                OnVesselLinkSettled();
        });
    }

    // Shadowing ends any drag in progress; either way the handles redraw.
    private void OnVesselLinkSettled()
    {
        if (IsShadowing)
            ClearDrag();
        OnChanged();
    }

    private void OnSourceControllerChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _sourcePosted, 1) != 0)
            return;
        _marshal(() =>
        {
            Volatile.Write(ref _sourcePosted, 0);
            if (!_disposed)
                OnSourceControllerSettled();
        });
    }

    private void OnSourceControllerSettled()
    {
        if (IsPositionInput)
            ClearDrag();
        OnChanged();
    }

    private void PushUndo()
    {
        if (_provider.Current is not { } fix)
            return;
        if (_undo.Count >= MaxUndo)
        {
            var kept = _undo.Take(MaxUndo - 1).Reverse().ToArray();
            _undo.Clear();
            foreach (var s in kept)
                _undo.Push(s);
        }
        var held = _state.IsHeld;
        _undo.Push(new Snapshot(
            fix.Latitude,
            fix.Longitude,
            fix.CourseOverGround?.TotalDegrees ?? _state.OrderedCourseDeg,
            _state.OrderedCourseDeg,
            held ? _state.ResumeSpeedMs : _state.OrderedSpeedMs,
            held));
    }

    private void ClearDrag()
    {
        _drag = OwnShipHandle.None;
        DragLabel = null;
        DragLabelAt = null;
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private static double Distance(Avalonia.Point a, Avalonia.Point b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Stops following the provider.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _provider.Updated -= OnUpdated;
        if (_vesselLink is not null)
            _vesselLink.Changed -= OnVesselLinkChanged;
        if (_sourceController is not null)
            _sourceController.SourceChanged -= OnSourceControllerChanged;
    }

    private readonly record struct Snapshot(
        double Latitude,
        double Longitude,
        double CourseDeg,
        double OrderedCourseDeg,
        double SpeedMs,
        bool IsHeld);
}
