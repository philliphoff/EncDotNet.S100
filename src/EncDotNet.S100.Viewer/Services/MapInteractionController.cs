using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Rendering.Engine;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Tools;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;
using Mapsui;
using Mapsui.Extensions;
using Mapsui.Manipulations;
using Mapsui.Projections;
using Mapsui.UI.Avalonia;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Owns the map's gesture, pointer, scale-bar, and mouse-readout
/// wiring. MainWindow constructs one of these and calls
/// <see cref="Attach"/>; afterwards the window has no direct
/// awareness of map gestures, viewport changes, or long-press
/// timing.
/// </summary>
internal sealed class MapInteractionController
{
    /// <summary>
    /// Threshold (milliseconds) for treating a press-and-hold as a long-press
    /// pick gesture. Mirrors typical touch UI conventions and ECDIS
    /// "press to identify" behavior.
    /// </summary>
    private const int LongPressMillis = 500;

    /// <summary>
    /// Maximum movement (in pixels) tolerated during a long-press before the
    /// gesture is cancelled (the user is panning, not picking).
    /// </summary>
    private const double LongPressMoveTolerance = 6.0;

    /// <summary>
    /// Raised for a plain single tap on the map — outside Pick Mode, with no
    /// map tool active and no pick modifier held — with where it landed and
    /// the view it landed in. Lets passive overlays (e.g. library coverage,
    /// issue #655) react to a click without competing with feature picking.
    /// </summary>
    /// <remarks>
    /// Stray clicks are not taps: the tap is held for the platform's
    /// double-tap time and dropped if it becomes a double-click (a zoom), and
    /// a press that moved more than the platform's tap size (a pan) or that
    /// became a long-press is never a tap.
    /// </remarks>
    public event EventHandler<MapTap>? PlainTapped;

    private readonly MainViewModel _viewModel;
    private readonly IPickService _pickService;
    private readonly IDatasetLoaderService _loader;
    private readonly IDynamicSourcePickService? _dynamicPickService;

    /// <summary>
    /// The depth basis indicator's service (#1191), told about each settled viewport
    /// change next to the overscale indication; null in hosts without one.
    /// </summary>
    public Depth.DepthBasisService? DepthBasis { get; init; }

    /// <summary>
    /// The map's debounced viewport notifier for non-HUD status updates
    /// (overscale evaluation and depth-basis invalidation) that should wait
    /// until pan/zoom motion settles rather than running on every frame.
    /// </summary>
    public ISettledMapViewportNotifier? SettledViewport { get; init; }

    /// <summary>
    /// The map's viewport, for the zoom buttons: animating through it reports
    /// the zoom's target to the demand planner (map rendering slice&#160;9), so
    /// the target's cells and tiles start before the zoom ends.
    /// </summary>
    public IMapViewportController? Viewport { get; init; }

    /// <summary>
    /// The map's context menu (symbol dictionary R9b, #1681): <b>Look up in
    /// reference</b> for the features under the pointer. Null in hosts
    /// without a chart reference, where right-click does nothing.
    /// </summary>
    public ChartReference.MapReferenceMenu? ReferenceMenu { get; init; }

    /// <summary>
    /// Told where the pointer is over this map, or <see langword="null"/> when
    /// it leaves it, for the cursor echo in the other panes of a split
    /// (#1733, D16). Null in hosts with one map.
    /// </summary>
    public Action<EncDotNet.S100.DataModel.GeoPosition?>? PointerPosition { get; init; }

    /// <summary>
    /// Whether the status bar describes this map (#1732): the map under the
    /// pointer, else the active map. Only that map writes the scale, overscale
    /// and depth basis. Null in hosts with one map, where it always does.
    /// </summary>
    public Func<bool>? IsStatusMap { get; init; }

    /// <summary>
    /// Told when the pointer moves onto this map (true) or off it (false), so
    /// the status bar can follow the map under the pointer (#1732).
    /// </summary>
    public Action<bool>? PointerOverMap { get; init; }

    /// <summary>
    /// The map this controller handles, which its picks name (split map
    /// design note D11, #1763), so Object Information reports at it.
    /// </summary>
    public required MapViewId Map { get; init; }


    /// <summary>
    /// Own ship's gestures on this map (own-ship UX design P3): select, drag
    /// the hull or the vector, and its context menu items. Null in hosts
    /// without own ship.
    /// </summary>
    public OwnShipMapGestures? OwnShip { get; set; }

    /// <summary>
    /// What else the map's context menu offers at a place, such as the shore
    /// watch's Draw watch area here; none in hosts without them.
    /// </summary>
    public IReadOnlyList<IMapMenuContributor> MenuContributors { get; init; } = [];

    private bool IsStatus => IsStatusMap?.Invoke() ?? true;

    /// <summary>The context menu shown last, while it may still be open.</summary>
    internal ContextMenu? OpenContextMenu { get; private set; }

    private MapControl? _mapControl;
    private MapsuiMapNavigator? _mapNavigator;

    private DispatcherTimer? _longPressTimer;
    private Point? _longPressOrigin;
    private bool _longPressFired;

    /// <summary>Where the most recent left-button press on the map landed, for the pan-is-not-a-tap test.</summary>
    private Point? _pressOrigin;

    /// <summary>True when the pointer moved beyond the tap size since <see cref="_pressOrigin"/>.</summary>
    private bool _pressMoved;

    private PointerType _pressPointerType = PointerType.Mouse;

    /// <summary>A plain tap held until the double-tap time has passed without a second click.</summary>
    private DispatcherTimer? _plainTapTimer;
    private MapTap? _pendingPlainTap;

    /// <summary>When the last double-tap arrived; the second click's own tap is dropped within the double-tap time.</summary>
    private long _lastDoubleTapTimestamp;

    /// <summary>
    /// Modifier state captured at the most recent pointer-press on the map,
    /// used by the tap handler to detect modifier-click since the Mapsui
    /// tap event doesn't carry keyboard modifiers itself.
    /// </summary>
    private KeyModifiers _lastPressedModifiers = KeyModifiers.None;

    private Point? _lastMouseScreenPos;
    private int _scaleBarPosted;
    private int _mouseLatLonPosted;
    private int _settledStatusPosted;
    private int _overscalePosted;
    private readonly OverscaleCurtainRegionCache _overscaleRegions = new();

    /// <summary>
    /// Active map-tool registry. Pointer / double-tap events are offered to
    /// the active tool first; if the tool marks the event handled the
    /// existing pick / pan logic is skipped for that gesture.
    /// </summary>
    private MapToolController? _toolController;

    /// <summary>This map's tool context: pointer events go to the tools with it (D12).</summary>
    private MapToolContext? _toolContext;

    /// <summary>
    /// Called by <see cref="MainWindow"/> after construction to inject the
    /// tool controller. Kept as a setter (rather than a constructor param)
    /// because the controller is owned by the view-model and the
    /// interaction-controller is built before the view-model is fully wired.
    /// </summary>
    /// <param name="controller">The window's tool controller, shared by every map.</param>
    /// <param name="context">This map's context, sent with each pointer event (#1733, D12).</param>
    public void SetToolController(MapToolController controller, MapToolContext context)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(context);
        _toolController = controller;
        _toolContext = context;
    }

    public MapInteractionController(
        MainViewModel viewModel,
        IPickService pickService,
        IDatasetLoaderService loader)
        : this(viewModel, pickService, loader, dynamicPickService: null)
    {
    }

    public MapInteractionController(
        MainViewModel viewModel,
        IPickService pickService,
        IDatasetLoaderService loader,
        IDynamicSourcePickService? dynamicPickService)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(pickService);
        ArgumentNullException.ThrowIfNull(loader);

        _viewModel = viewModel;
        _pickService = pickService;
        _loader = loader;
        _dynamicPickService = dynamicPickService;
    }

    /// <summary>
    /// Wires the map control, zoom buttons, scale-bar, and compass to this
    /// controller. Call once after the visual tree is built.
    /// </summary>
    public void Attach(
        MapControl mapControl,
        Button zoomInButton,
        Button zoomOutButton,
        Button zoomToExtentButton,
        ScaleBarView scaleBar,
        CompassRoseView compassRose)
    {
        ArgumentNullException.ThrowIfNull(mapControl);
        ArgumentNullException.ThrowIfNull(zoomInButton);
        ArgumentNullException.ThrowIfNull(zoomOutButton);
        ArgumentNullException.ThrowIfNull(zoomToExtentButton);
        ArgumentNullException.ThrowIfNull(scaleBar);
        ArgumentNullException.ThrowIfNull(compassRose);

        _mapControl = mapControl;
        _mapNavigator = mapControl.Map is { } map
            ? new MapsuiMapNavigator(map)
            : null;

        // Trackpad magnify / rotate gestures, double-tap zoom, single-tap pick.
        mapControl.AddHandler(InputElement.PointerTouchPadGestureMagnifyEvent, OnMapMagnify);
        mapControl.AddHandler(InputElement.PointerTouchPadGestureRotateEvent, OnMapRotateGesture);
        mapControl.DoubleTapped += OnMapDoubleTapped;
        mapControl.MapTapped += OnMapTapped;

        // Long-press (~500ms hold without moving) is always a one-shot pick
        // regardless of Pick Mode. Tunneling lets us see the press before
        // MapControl handles it.
        mapControl.AddHandler(InputElement.PointerPressedEvent, OnMapPointerPressed, RoutingStrategies.Tunnel);
        mapControl.AddHandler(InputElement.PointerMovedEvent, OnMapPointerMoved, RoutingStrategies.Tunnel);
        mapControl.AddHandler(InputElement.PointerReleasedEvent, OnMapPointerReleased, RoutingStrategies.Tunnel);
        mapControl.AddHandler(InputElement.PointerCaptureLostEvent, OnMapPointerCaptureLost, RoutingStrategies.Tunnel);
        mapControl.PointerExited += OnMapPointerExited;

        // The context menu (R9b, #1681): a right click, the keyboard
        // (Shift+F10, the Menu key) and UI automation raise ContextRequested.
        mapControl.AddHandler(Control.ContextRequestedEvent, OnMapContextRequested, RoutingStrategies.Bubble, handledEventsToo: true);

        // Trackpad scroll/swipe to pan (tunnel phase to intercept before MapControl).
        mapControl.AddHandler(InputElement.PointerWheelChangedEvent, OnMapPointerWheelChanged, RoutingStrategies.Tunnel);

        // Zoom in/out overlay buttons.
        zoomInButton.Click += OnZoomInClick;
        zoomOutButton.Click += OnZoomOutClick;
        zoomToExtentButton.Click += OnZoomToExtentClick;

        // Compass-rose drag drives map rotation.
        compassRose.RotationRequested += OnCompassRotationRequested;
        compassRose.RotationResetRequested += OnCompassRotationReset;

        // Keep the live HUD readouts (scale-bar, compass, scale text, mouse lat/lon)
        // synced with the viewport, while deferring heavier status work (overscale
        // evaluation and depth-basis refresh) until pan/zoom settles.
        if (mapControl.Map?.Navigator is { } nav)
        {
            nav.ViewportChanged += (_, _) => HandleViewportChangedForHud(scaleBar, compassRose);
            UpdateLiveHud(scaleBar, compassRose, nav.Viewport);
            UpdateSettledStatus(nav.Viewport);
        }

        if (SettledViewport is { } settled)
        {
            settled.ViewportChanged += (_, _) => HandleSettledViewportChanged();
        }
    }

    private void OnZoomInClick(object? sender, RoutedEventArgs e)
    {
        ZoomBy(0.5);
    }

    private void OnZoomOutClick(object? sender, RoutedEventArgs e)
    {
        ZoomBy(2.0);
    }

    private void ZoomBy(double factor)
    {
        if (_mapControl?.Map?.Navigator is not { } navigator)
            return;
        var viewport = navigator.Viewport;
        if (Viewport is { } host)
            host.AnimateToCenterAndResolution(new MPoint(viewport.CenterX, viewport.CenterY), viewport.Resolution * factor, 250);
        else
            navigator.ZoomTo(viewport.Resolution * factor, 250);
    }

    /// <summary>
    /// Zooms out to the combined extent of all loaded layers (the union
    /// reported by <see cref="Mapsui.Map.Extent"/>) so the user can see
    /// every loaded dataset at once without repeatedly clicking
    /// Zoom Out.
    /// </summary>
    private void OnZoomToExtentClick(object? sender, RoutedEventArgs e)
    {
        if (_mapControl?.Map is not { } map || _mapNavigator is not { } navigation)
            return;

        var extent = map.Extent;
        if (extent is null || extent.Width <= 0 || extent.Height <= 0)
            return;

        navigation.ZoomToExtent(extent, durationMilliseconds: 250);
    }

    private void HandleViewportChangedForHud(ScaleBarView scaleBar, CompassRoseView compassRose)
    {
        if (_mapControl?.Map?.Navigator is not { } nav)
            return;

        if (Dispatcher.UIThread.CheckAccess())
        {
            var viewport = nav.Viewport;
            UpdateLiveHud(scaleBar, compassRose, viewport);
            if (SettledViewport is null)
                UpdateSettledStatus(viewport);
        }
        else if (Interlocked.Exchange(ref _scaleBarPosted, 1) == 0)
        {
            Dispatcher.UIThread.Post(() =>
            {
                Volatile.Write(ref _scaleBarPosted, 0);
                if (_mapControl?.Map?.Navigator is not { } currentNav)
                    return;
                var viewport = currentNav.Viewport;
                UpdateLiveHud(scaleBar, compassRose, viewport);
                if (SettledViewport is null)
                    UpdateSettledStatus(viewport);
            });
        }

        HandleViewportChangedForMouseLatLon();
    }

    private void UpdateLiveHud(ScaleBarView scaleBar, CompassRoseView compassRose, Viewport viewport)
    {
        scaleBar.UpdateForViewport(viewport.Resolution, viewport.CenterY);
        compassRose.UpdateForViewport(viewport.Rotation);
        if (IsStatus)
            UpdateStatusReadouts(viewport);
    }

    /// <summary>
    /// Writes this map's scale, overscale and depth basis to the status bar,
    /// as when the status bar starts describing it (#1732).
    /// </summary>
    public void RefreshStatusReadouts()
    {
        if (_mapControl?.Map?.Navigator is { } nav)
            UpdateStatusReadouts(nav.Viewport);
    }

    private void UpdateStatusReadouts(Viewport viewport)
    {
        _viewModel.StatusBar.MapScaleText = MapScaleFormatter.Format(viewport.Resolution, viewport.CenterY);
    }

    /// <summary>
    /// Re-evaluates the status-bar overscale indication after the cells
    /// changed rather than the viewport: a load, removal or hide, or a cell
    /// whose own compilation scale (S-57 CSCL) became known when it rendered
    /// (issue #694). Coalesced onto the UI thread; a map the status bar doesn't
    /// describe leaves it alone.
    /// </summary>
    public void RefreshOverscale()
    {
        if (Interlocked.Exchange(ref _overscalePosted, 1) != 0)
            return;

        UiThread.Post(() =>
        {
            Volatile.Write(ref _overscalePosted, 0);
            if (IsStatus && _mapControl?.Map?.Navigator is { } nav)
                UpdateOverscale(nav.Viewport);
        });
    }

    private void HandleSettledViewportChanged()
    {
        if (Interlocked.Exchange(ref _settledStatusPosted, 1) != 0)
            return;

        UiThread.RunOrPost(() =>
        {
            Volatile.Write(ref _settledStatusPosted, 0);
            if (_mapControl?.Map?.Navigator is { } nav)
                UpdateSettledStatus(nav.Viewport);
        });
    }

    private void UpdateSettledStatus(Viewport viewport)
    {
        UpdateOverscale(viewport);
        DepthBasis?.Invalidate();
    }

    /// <summary>
    /// Recomputes the status-bar overscale indication (issue #441) for the
    /// current <paramref name="viewport"/>: gathers the loaded, drawing,
    /// scale-bearing cells from the loader and evaluates each cell's overscale
    /// factor against the live resolution, pushing the worst offender + per-cell
    /// list to the view-model.
    /// </summary>
    private void UpdateOverscale(Viewport viewport)
    {
        var cells = _loader.GetOverscaleCells();
        if (cells.Count == 0)
        {
            _viewModel.StatusBar.UpdateOverscale(OverscaleReport.None);
            return;
        }

        var extent = viewport.ToExtent();
        var envelope = new NetTopologySuite.Geometries.Envelope(
            extent.MinX, extent.MaxX, extent.MinY, extent.MaxY);
        var report = _overscaleRegions.Evaluate(cells, envelope, viewport.Resolution);
        _viewModel.StatusBar.UpdateOverscale(report);
    }

    private void OnMapMagnify(object? sender, PointerDeltaEventArgs e)
    {
        if (_mapControl?.Map?.Navigator is not { } navigator)
            return;

        var resolution = navigator.Viewport.Resolution;
        var newResolution = resolution / (1 + e.Delta.Y);
        var position = e.GetPosition(_mapControl);
        var center = new ScreenPosition(position.X, position.Y);
        navigator.ZoomTo(newResolution, center);
        e.Handled = true;
    }

    private void OnMapRotateGesture(object? sender, PointerDeltaEventArgs e)
    {
        if (_mapControl?.Map?.Navigator is not { } navigator)
            return;

        // macOS reports the rotation delta in degrees (counter-clockwise positive).
        // Mapsui's viewport rotation is clockwise positive, so negate.
        var deltaDegrees = -e.Delta.X;
        if (deltaDegrees == 0)
            return;

        var newRotation = navigator.Viewport.Rotation + deltaDegrees;
        // Normalize to [0, 360).
        newRotation = ((newRotation % 360.0) + 360.0) % 360.0;
        navigator.RotateTo(newRotation);
        e.Handled = true;
    }

    private void OnCompassRotationRequested(double rotationDegrees)
    {
        if (_mapControl?.Map?.Navigator is not { } navigator)
            return;
        navigator.RotateTo(rotationDegrees);
    }

    private void OnCompassRotationReset()
    {
        if (_mapControl?.Map?.Navigator is not { } navigator)
            return;
        // Pick the equivalent rotation closest to 0 to avoid spinning the long way.
        var current = navigator.Viewport.Rotation;
        var target = current > 180.0 ? 360.0 : 0.0;
        navigator.RotateTo(target, 250);
    }

    private void OnMapPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_mapControl?.Map?.Navigator is not { } navigator)
            return;

        var viewport = navigator.Viewport;

        // Pan vector in the unrotated (screen-aligned) world frame: dragging
        // the content right/up (Delta.X/Y > 0) moves the viewport center
        // left/up by the same amount.
        var dxScreen = -e.Delta.X * viewport.Resolution * 50;
        var dyScreen = e.Delta.Y * viewport.Resolution * 50;

        // Rotate the screen-space delta into world space by the viewport
        // rotation so swipes always agree with the on-screen orientation.
        var rad = viewport.Rotation * Math.PI / 180.0;
        var sin = Math.Sin(rad);
        var cos = Math.Cos(rad);
        var dxWorld = dxScreen * cos - dyScreen * sin;
        var dyWorld = dxScreen * sin + dyScreen * cos;

        navigator.CenterOn(viewport.CenterX + dxWorld, viewport.CenterY + dyWorld);
        e.Handled = true;
    }

    private void OnMapDoubleTapped(object? sender, TappedEventArgs e)
    {
        // A double-click is never a Library tap: drop the held first click,
        // and the second click's tap if it arrives after this.
        CancelPendingPlainTap();
        _lastDoubleTapTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();

        // Active tool gets first refusal (e.g. measure-mode finalises on double-tap).
        if (_toolController?.OnDoubleTapped(_toolContext!, e) == true)
        {
            e.Handled = true;
            return;
        }

        // In Pick Mode the double-tap zoom is suppressed so that successive
        // taps on adjacent features each register as picks rather than zooms.
        if (_viewModel.MapTools.IsPickModeActive)
        {
            e.Handled = true;
            return;
        }

        if (_mapControl?.Map?.Navigator is not { } navigator)
            return;

        var resolution = navigator.Viewport.Resolution;
        var newResolution = resolution / 2;
        var position = e.GetPosition(_mapControl);
        var center = new ScreenPosition(position.X, position.Y);
        navigator.ZoomTo(newResolution, center, 250);
        e.Handled = true;
    }

    private void OnMapTapped(object? sender, BaseEventArgs e)
    {
        if (e.GestureType != GestureType.SingleTap)
            return;

        // A long-press already produced a pick at PointerPressed → release time;
        // suppress the synthesized SingleTap that follows so we don't pick twice
        // (or, worse, show then immediately clear the panel).
        if (_longPressFired)
        {
            _longPressFired = false;
            return;
        }

        // Modifier-click is always a one-shot pick regardless of Pick Mode:
        // Cmd-click on macOS, Ctrl-click on Windows / Linux.
        if (IsPickModifierActive())
        {
            PerformPickAt(e);
            return;
        }

        // Outside Pick Mode, a plain single-tap clears the current pick (and
        // its map highlight) when there is one — the "click empty space to
        // deselect" convention. With no pick to clear it stays a no-op so it
        // doesn't fight with double-tap-to-zoom (the first tap of a double-tap
        // also fires here; clearing on it is harmless). A tap while a map tool
        // (e.g. Measure) is active is left for the tool and never clears.
        if (!_viewModel.MapTools.IsPickModeActive)
        {
            if (ShouldClearPickOnTap(
                    pickModeActive: false,
                    toolActive: _toolController?.ActiveTool is not null,
                    pickModifierActive: false,
                    hasPick: _viewModel.PickReport.HasPick))
            {
                _viewModel.PickReport.Clear();
            }

            if (_toolController?.ActiveTool is null
                && PlainTapped is not null
                && !_pressMoved
                && !IsWithinDoubleTapTime(_lastDoubleTapTimestamp)
                && e.WorldPosition is { } world
                && _mapControl?.Map?.Navigator is { } navigator)
            {
                var (lon, lat) = Mapsui.Projections.SphericalMercator.ToLonLat(world.X, world.Y);
                var tapSize = PlatformSettings()?.GetTapSize(_pressPointerType) ?? new Size(4, 4);
                HoldPlainTap(new MapTap(
                    new EncDotNet.S100.DataModel.GeoPosition(lat, lon),
                    e.ScreenPosition.X,
                    e.ScreenPosition.Y,
                    world.X,
                    world.Y,
                    navigator.Viewport.Resolution,
                    Math.Max(tapSize.Width, tapSize.Height)));
            }

            return;
        }

        PerformPickAt(e);
    }

    private static Avalonia.Platform.IPlatformSettings? PlatformSettings() => Application.Current?.PlatformSettings;

    private TimeSpan DoubleTapTime() =>
        PlatformSettings()?.GetDoubleTapTime(_pressPointerType) ?? TimeSpan.FromMilliseconds(500);

    private bool IsWithinDoubleTapTime(long timestamp) =>
        timestamp != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(timestamp) < DoubleTapTime();

    /// <summary>
    /// Holds a plain tap for the platform's double-tap time; it is raised
    /// through <see cref="PlainTapped"/> only if no double-tap arrives first.
    /// </summary>
    private void HoldPlainTap(MapTap tap)
    {
        CancelPendingPlainTap();
        _pendingPlainTap = tap;
        _plainTapTimer = new DispatcherTimer { Interval = DoubleTapTime() };
        _plainTapTimer.Tick += OnPlainTapTimerElapsed;
        _plainTapTimer.Start();
    }

    private void OnPlainTapTimerElapsed(object? sender, EventArgs e)
    {
        var tap = _pendingPlainTap;
        CancelPendingPlainTap();
        if (tap is not null)
            PlainTapped?.Invoke(this, tap);
    }

    private void CancelPendingPlainTap()
    {
        if (_plainTapTimer is { } timer)
        {
            timer.Stop();
            timer.Tick -= OnPlainTapTimerElapsed;
        }

        _plainTapTimer = null;
        _pendingPlainTap = null;
    }

    /// <summary>
    /// True when a press that started at <paramref name="origin"/> and is now
    /// at <paramref name="current"/> has moved beyond the platform's tap size:
    /// it is a pan (or a drag), never a tap.
    /// </summary>
    internal static bool MovedBeyondTap(Point origin, Point current, Size tapSize) =>
        Math.Abs(current.X - origin.X) > tapSize.Width || Math.Abs(current.Y - origin.Y) > tapSize.Height;

    /// <summary>
    /// Decides whether a plain (unmodified) single-tap on the map should clear
    /// the current pick. Extracted as a pure function so the rule can be unit
    /// tested without an Avalonia <see cref="MapControl"/>.
    /// </summary>
    /// <param name="pickModeActive">Whether Pick Mode is active.</param>
    /// <param name="toolActive">Whether a map tool (e.g. Measure) is active.</param>
    /// <param name="pickModifierActive">
    /// Whether the platform pick modifier (Cmd/Ctrl) was held — a modifier-click
    /// is a one-shot pick, never a clear.
    /// </param>
    /// <param name="hasPick">Whether there is a current pick to clear.</param>
    /// <returns>
    /// <c>true</c> only when not in Pick Mode, no tool is active, no pick
    /// modifier is held, and a pick is present.
    /// </returns>
    internal static bool ShouldClearPickOnTap(
        bool pickModeActive,
        bool toolActive,
        bool pickModifierActive,
        bool hasPick)
        => !pickModeActive && !toolActive && !pickModifierActive && hasPick;

    /// <summary>
    /// Returns true when the modifier state captured at the most recent
    /// pointer-press matches the platform's pick modifier: <c>Cmd</c> (Meta)
    /// on macOS, <c>Ctrl</c> on Windows and Linux.
    /// </summary>
    private bool IsPickModifierActive()
    {
        if (OperatingSystem.IsMacOS())
            return (_lastPressedModifiers & KeyModifiers.Meta) != 0;
        return (_lastPressedModifiers & KeyModifiers.Control) != 0;
    }

    private void OnMapPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_mapControl is null)
            return;

        // Offer the gesture to the active tool first (e.g. measure-mode
        // begins drag-vs-click tracking here). If the tool handles it,
        // skip the long-press / pick wiring entirely.
        if (_toolController?.OnPointerPressed(_toolContext!, e) == true)
        {
            e.Handled = true;
            return;
        }

        var props = e.GetCurrentPoint(_mapControl).Properties;
        if (!props.IsLeftButtonPressed)
            return;

        // Capture modifier state for OnMapTapped's modifier-click test (the
        // Mapsui tap event doesn't carry keyboard modifiers).
        _lastPressedModifiers = e.KeyModifiers;

        // Own ship (P3): a click on it selects it, and once selected its hull
        // and vector handle drag. Only with no map tool on, and never for a
        // modifier-click, which picks.
        if (OwnShip is { } ownShip
            && _toolController?.ActiveTool is null
            && !IsPickModifierActive()
            && ownShip.Pressed(e.GetPosition(_mapControl)))
        {
            e.Pointer.Capture(_mapControl);
            _pressOrigin = null;
            CancelLongPress();
            e.Handled = true;
            return;
        }

        // Remember where the press started: a press that then moves beyond
        // the tap size is a pan, never a tap.
        _pressOrigin = e.GetPosition(_mapControl);
        _pressMoved = false;
        _pressPointerType = e.Pointer.Type;

        // Modifier-click is handled in OnMapTapped (where we have a MapInfo
        // resolver); skip the long-press timer for that case.
        if (IsPickModifierActive())
            return;

        _longPressOrigin = e.GetPosition(_mapControl);
        _longPressFired = false;

        _longPressTimer?.Stop();
        _longPressTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(LongPressMillis),
        };
        _longPressTimer.Tick += OnLongPressElapsed;
        _longPressTimer.Start();
    }

    private void OnMapPointerMoved(object? sender, PointerEventArgs e)
    {
        UpdateMouseLatLon(e);

        // Forward to active tool (e.g. measure-mode rubber-band update).
        // Move events are advisory: tools may set Handled but we still want
        // the lat/lon readout updated above. In a split the tools follow the
        // pointer into any map, so the rubber band follows it there (D12).
        if (_toolController?.OnPointerMoved(_toolContext!, e) == true)
        {
            e.Handled = true;
        }
        else if (OwnShip is { } ownShip && _mapControl is not null
            && ownShip.Moved(e.GetPosition(_mapControl), (e.KeyModifiers & KeyModifiers.Shift) != 0))
        {
            e.Handled = true;
        }

        TrackPressMovement(e);

        if (_longPressTimer is null || _longPressOrigin is not { } origin || _mapControl is null)
            return;

        var current = e.GetPosition(_mapControl);
        var dx = current.X - origin.X;
        var dy = current.Y - origin.Y;
        if ((dx * dx + dy * dy) > LongPressMoveTolerance * LongPressMoveTolerance)
            CancelLongPress();
    }

    private void OnMapPointerExited(object? sender, PointerEventArgs e)
    {
        _lastMouseScreenPos = null;
        _viewModel.StatusBar.MouseLatText = LatLonFormatter.Placeholder;
        _viewModel.StatusBar.MouseLonText = LatLonFormatter.Placeholder;
        PointerOverMap?.Invoke(false);
        PointerPosition?.Invoke(null);
    }

    private void HandleViewportChangedForMouseLatLon()
    {
        // Pan/zoom can move the world under a stationary cursor (common with
        // trackpad gestures), so refresh the readout whenever the viewport
        // changes — but only if the cursor is currently over the map. Coalesce
        // rapid ticks so we never queue redundant posts within one UI frame.
        if (_lastMouseScreenPos is null)
            return;

        if (Interlocked.Exchange(ref _mouseLatLonPosted, 1) != 0)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            Volatile.Write(ref _mouseLatLonPosted, 0);
            if (_lastMouseScreenPos is { } pos)
                UpdateMouseLatLonFromScreen(pos);
        });
    }

    private void UpdateMouseLatLon(PointerEventArgs e)
    {
        if (_mapControl is null)
            return;

        var position = e.GetPosition(_mapControl);
        var bounds = _mapControl.Bounds;
        if (position.X < 0 || position.Y < 0 ||
            position.X > bounds.Width || position.Y > bounds.Height)
        {
            _lastMouseScreenPos = null;
            _viewModel.StatusBar.MouseLatText = LatLonFormatter.Placeholder;
            _viewModel.StatusBar.MouseLonText = LatLonFormatter.Placeholder;
            PointerOverMap?.Invoke(false);
            PointerPosition?.Invoke(null);
            return;
        }

        if (_lastMouseScreenPos is null)
            PointerOverMap?.Invoke(true);
        _lastMouseScreenPos = position;
        UpdateMouseLatLonFromScreen(position);
    }

    private void UpdateMouseLatLonFromScreen(Point position)
    {
        if (_mapControl?.Map?.Navigator is not { } navigator)
        {
            _viewModel.StatusBar.MouseLatText = LatLonFormatter.Placeholder;
            _viewModel.StatusBar.MouseLonText = LatLonFormatter.Placeholder;
            PointerPosition?.Invoke(null);
            return;
        }

        var world = navigator.Viewport.ScreenToWorld(position.X, position.Y);
        var (lon, lat) = SphericalMercator.ToLonLat(world.X, world.Y);
        if (double.IsNaN(lat) || double.IsNaN(lon) ||
            double.IsInfinity(lat) || double.IsInfinity(lon) ||
            lat < -90.0 || lat > 90.0)
        {
            _viewModel.StatusBar.MouseLatText = LatLonFormatter.Placeholder;
            _viewModel.StatusBar.MouseLonText = LatLonFormatter.Placeholder;
            PointerPosition?.Invoke(null);
            return;
        }

        // Normalize longitude into the canonical [-180, 180] range so that
        // panning past the antimeridian still produces sensible readings.
        lon = ((lon + 540.0) % 360.0) - 180.0;
        _viewModel.StatusBar.MouseLatText = LatLonFormatter.FormatLatitude(lat);
        _viewModel.StatusBar.MouseLonText = LatLonFormatter.FormatLongitude(lon);
        PointerPosition?.Invoke(new EncDotNet.S100.DataModel.GeoPosition(lat, lon));
    }

    private void OnMapPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_toolController?.OnPointerReleased(_toolContext!, e) == true)
        {
            e.Handled = true;
        }
        else if (OwnShip is { } ownShip && _mapControl is not null
            && ownShip.Released(e.GetPosition(_mapControl), (e.KeyModifiers & KeyModifiers.Shift) != 0))
        {
            e.Pointer.Capture(null);
            e.Handled = true;
        }

        TrackPressMovement(e);
        CancelLongPress();
    }

    private void TrackPressMovement(PointerEventArgs e)
    {
        if (_pressOrigin is not { } origin || _pressMoved || _mapControl is null)
            return;

        var tapSize = PlatformSettings()?.GetTapSize(_pressPointerType) ?? new Size(4, 4);
        if (MovedBeyondTap(origin, e.GetPosition(_mapControl), tapSize))
            _pressMoved = true;
    }

    private void OnMapPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        OwnShip?.Cancel();
        CancelLongPress();
    }

    private void CancelLongPress()
    {
        _longPressTimer?.Stop();
        _longPressTimer = null;
        _longPressOrigin = null;
    }

    private void OnLongPressElapsed(object? sender, EventArgs e)
    {
        if (_longPressOrigin is not { } origin || _mapControl is null)
        {
            CancelLongPress();
            return;
        }

        _longPressTimer?.Stop();
        _longPressTimer = null;

        // Pick at the press position. Setting _longPressFired suppresses the
        // SingleTap that will be synthesized when the user lifts their finger.
        var world = _mapControl.Map?.Navigator?.Viewport.ScreenToWorld(origin.X, origin.Y);
        _longPressOrigin = null;
        _longPressFired = true;
        PickAt(world);
    }

    private void PerformPickAt(BaseEventArgs e) => PickAt(e.WorldPosition);

    private void OnMapContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if ((ReferenceMenu is null && OwnShip is null && MenuContributors.Count == 0) || _mapControl is null)
            return;
        e.Handled = true;
        // A tool that uses the right button (Measure ends a path with it)
        // keeps it; Pick mode doesn't.
        if (_toolController?.ActiveTool is { } tool && tool is not PickTool)
            return;
        // A right click opens it at the pointer; the keyboard and UI
        // automation where the pointer last was over the map, else at the
        // map's centre.
        var bounds = _mapControl.Bounds;
        var at = e.TryGetPosition(_mapControl, out var pointer)
            ? pointer
            : _lastMouseScreenPos ?? new Point(bounds.Width / 2, bounds.Height / 2);
        _ = ShowContextMenuAsync(at);
    }

    /// <summary>
    /// Opens the map's context menu at <paramref name="screen"/>: own ship's
    /// items (P3), then <b>Look up in reference</b> for the features drawn
    /// there; nothing opens when there is neither.
    /// </summary>
    /// <param name="screen">The point on the map, in its own coordinates.</param>
    /// <returns>A task that completes once the menu is open, or isn't.</returns>
    internal async Task ShowContextMenuAsync(Point screen)
    {
        if (_mapControl?.Map?.Navigator is not { } navigator)
            return;
        var viewport = navigator.Viewport;
        var world = viewport.ScreenToWorld(screen.X, screen.Y);

        // Own ship's items come first, built before the query so they
        // describe own ship where it was when the menu was asked for.
        IReadOnlyList<MenuItem> ownShipItems = [];
        if (OwnShip is { } ownShip && ownShip.ToGeo(screen) is { } at)
        {
            ownShipItems = Services.DynamicSources.OwnShip.OwnShipMapMenu.Build(
                ownShip.Editor, at, ownShip.HitTest(screen) != Services.DynamicSources.OwnShip.OwnShipHandle.None);
        }

        // Then the contributors' items (the shore watch's), for the same place.
        var (lon, lat) = SphericalMercator.ToLonLat(world.X, world.Y);
        var contributed = double.IsFinite(lat) && double.IsFinite(lon) && Math.Abs(lat) <= 90
            ? MenuContributors.SelectMany(c => c.ItemsAt(new EncDotNet.S100.DataModel.GeoPosition(lat, lon))).ToList()
            : [];
        ownShipItems = [.. ownShipItems, .. contributed];

        ContextMenu? menu = null;
        if (ReferenceMenu is { } builder)
        {
            try
            {
                var hits = await _pickService.QueryAsync(Map, world, viewport.Resolution).ConfigureAwait(true);
                menu = await builder.BuildAsync(hits).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A dataset that can't be read leaves the click without a lookup.
            }
        }

        if (ownShipItems.Count > 0)
        {
            menu ??= ChartReference.MapReferenceMenu.CreateMenu();
            var index = 0;
            foreach (var item in ownShipItems)
                menu.Items.Insert(index++, item);
            if (menu.Items.Count > index)
                menu.Items.Insert(index, new Separator());
        }

        if (menu is null || _mapControl is not { } map)
            return;
        OpenContextMenu?.Close();
        menu.Placement = Avalonia.Controls.PlacementMode.AnchorAndGravity;
        menu.PlacementAnchor = Avalonia.Controls.Primitives.PopupPositioning.PopupAnchor.TopLeft;
        menu.PlacementGravity = Avalonia.Controls.Primitives.PopupPositioning.PopupGravity.BottomRight;
        menu.PlacementRect = new Rect(screen, new Size(1, 1));
        menu.Open(map);
        OpenContextMenu = menu;
    }

    /// <summary>
    /// Picks at <paramref name="world"/> through the map session's engine
    /// pick (map rendering slice 8), with the dynamic sources' hits.
    /// </summary>
    private void PickAt(MPoint? world)
    {
        var resolution = _mapControl?.Map?.Navigator?.Viewport.Resolution ?? double.NaN;
        _ = _pickService.HandlePickAsync(Map, world, resolution, CollectDynamicHits(world, resolution));
    }

    /// <summary>
    /// Asks the dynamic-source pick service to hit-test
    /// <paramref name="world"/>. Returns an empty list when the service is
    /// unavailable (legacy ctor / test stubs) or there is no position.
    /// </summary>
    private IReadOnlyList<PickHit> CollectDynamicHits(MPoint? world, double resolution)
    {
        if (_dynamicPickService is null || world is null)
        {
            return [];
        }

        return _dynamicPickService.Pick(world, resolution);
    }
}
