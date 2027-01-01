using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Diagnostics;
using EncDotNet.S100.Viewer.Services.Aml;
using EncDotNet.S100.Viewer.Services.Depth;
using EncDotNet.S100.Viewer.Services.Legends;
using EncDotNet.S100.Viewer.Services.PassageCheck;
using EncDotNet.S100.Viewer.Tools;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;
using Mapsui;
using Mapsui.Extensions;
using Mapsui.Projections;
using Microsoft.Extensions.DependencyInjection;
using DynamicSourceHost = EncDotNet.S100.Renderers.Mapsui.DynamicSources.S100DynamicSourceHost;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// The services side of one map (#1729, dual-map design note §2.1): the
/// <see cref="MapsuiMapHost"/> over a <see cref="MapPane"/>'s control, the
/// overlays drawn on that map, the pointer interaction and map tools, the
/// route-check hit testing, and the render-activity and settle probes.
/// Disposing the view tears all of it down.
/// </summary>
/// <remarks>
/// Built in two steps so the window can publish the host as the map
/// capabilities and initialise the dataset loader with it before the
/// overlays are attached, in the order the window always used: construct
/// (host only), then <see cref="Attach"/>.
/// </remarks>
internal sealed class MapView : IMapViewCapabilities, ILinkableMapView, IMapViewDiagnostics, IDisposable
{
    /// <summary>Within this many pixels of the checked route, the pointer moves the profile cursor.</summary>
    private const double CheckHoverRadiusPx = 12;

    private readonly IServiceProvider _services;
    private readonly MapViewportNotifier _viewport = new();
    private readonly DebouncedMapViewportNotifier _settledViewport;
    private readonly List<IDisposable> _dynamicSourceRegistrations = new();

    private MainViewModel? _viewModel;
    private ViewerSettingsService? _viewerSettingsService;
    private ValidationOverlayService? _validationOverlay;
    private RenderActivityMonitor? _renderActivityMonitor;
    private Map? _renderActivityMap;
    private EventHandler? _renderActivityRefreshHandler;
    private DynamicSourceHost? _dynamicSourceOverlayHost;
    private PickHighlightController? _pickHighlightController;
    private LegendFindOverlayController? _legendFindController;
    private DatasetExtentIndicatorController? _extentIndicatorController;
    private AmlCoverageOutlineController? _amlOutlineController;
    private LibraryCoverageOverlayController? _libraryCoverageController;
    private AdjustedAreaBoundaryController? _adjustedAreaBoundary;
    private OverscaleCurtainController? _overscaleCurtainController;
    private Mapsui.Layers.MemoryLayer? _routeOverlayLayer;
    private IMeasureOverlayAppearanceProvider? _routeAppearance;
    private RoutesService? _routeStore;
    private PassageCheckService? _passageCheck;
    private RouteFindingsService? _routeFindings;
    private RouteTraffic.RouteTrafficService? _routeTraffic;
    private DynamicSources.Ais.VesselTrafficState? _vesselTraffic;
    private Voyages.VoyageBindingService? _voyages;
    private DynamicSources.Ais.SelectedVessel? _selectedVessel;
    private DynamicSources.OwnShip.OwnShipRouteFollower? _ownShipFollower;
    private bool _drawsVoyages;
    private IMarinerSettingsProvider? _routeMariner;
    private ITimeFormatProvider? _routeTimeFormat;
    private float _routeCheckLegendReserve;
    private MapInteractionController? _interaction;
    private IDatasetLoaderService? _layerStackLoader;
    private MapToolContext? _toolContext;
    private ToolOverlayController? _toolOverlay;
    private CrossSections.CrossSectionOverlayController? _crossSectionOverlay;
    private Watch.WatchAreaOverlayController? _watchOverlay;
    private DynamicSources.OwnShip.OwnShipLookAheadOverlayController? _ownShipLookAheadOverlay;
    private Sonar.SonarOverlayController? _sonarOverlay;
    private OwnShipSelectionOverlayController? _ownShipOverlay;
    private SplitMapOverlayController? _splitOverlay;
    private Navigator? _linkNavigator;
    private Navigator.ViewportChangedEventHandler? _linkViewportChanged;
    private MapAnimationWatchdog? _animationWatchdog;
    private bool _disposed;

    /// <summary>
    /// Creates the view's map host over <paramref name="pane"/>'s control.
    /// Call <see cref="Attach"/> to wire the overlays and interaction.
    /// </summary>
    /// <param name="id">The view's stable id.</param>
    /// <param name="pane">The pane holding the map control.</param>
    /// <param name="services">The application services.</param>
    /// <param name="planner">The map's own demand planner (one per map, #1728).</param>
    public MapView(
        MapViewId id,
        MapPane pane,
        IServiceProvider services,
        EncDotNet.S100.Rendering.Engine.Prediction.DemandPlanner planner)
    {
        ArgumentNullException.ThrowIfNull(pane);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(planner);

        Id = id;
        Pane = pane;
        _services = services;
        Planner = planner;

        // The host sets up S-100 through the public mapControl.AddS100 entry
        // point (the same one the MapHost sample uses), sharing the DI
        // processor owner and dataset renderer as borrowed collaborators so
        // other Viewer services keep acquiring leases / rendering on the same
        // instances.
        Host = new MapsuiMapHost(
            pane.MapControl,
            services.GetRequiredService<DatasetProcessorOwner>(),
            services.GetRequiredService<EncDotNet.S100.Renderers.Mapsui.MapsuiDatasetRenderer>(),
            services.GetRequiredService<
                EncDotNet.S100.Datasets.Pipelines.Interoperability.IInteroperabilityAuthorityProvider>(),
            Planner);
        DatasetSession = new MapsuiMapDatasetSession(Host.DatasetSession);

        // Bind this map's own viewport now, so a view registered with
        // MapViews before Attach already reports where it is: the AIS
        // overlay's zoom-gated decorator (resolved in Attach via
        // GetServices<IDynamicFeatureSource>) reads the viewport
        // synchronously in its constructor. See
        // docs/design/ais-zoom-gated-subscription.md.
        if (pane.MapControl.Map?.Navigator is { } navigator)
        {
            _viewport.Bind(navigator);
            // The viewport link (#1734) follows this map's view frame by frame.
            _linkNavigator = navigator;
            _linkViewportChanged = (_, _) => ViewChanged?.Invoke(this, EventArgs.Empty);
            navigator.ViewportChanged += _linkViewportChanged;
            _animationWatchdog = new MapAnimationWatchdog(navigator, TimeProvider.System, UiThread.Post);
        }
        _settledViewport = new DebouncedMapViewportNotifier(
            _viewport,
            services.GetService<TimeProvider>() ?? TimeProvider.System);
    }

    /// <summary>The view's stable id.</summary>
    public MapViewId Id { get; }

    /// <summary>The pane holding this view's map control.</summary>
    public MapPane Pane { get; }

    /// <summary>The map host over the pane's control.</summary>
    public MapsuiMapHost Host { get; }

    /// <inheritdoc />
    public IMapViewportController ViewportController => Host;

    /// <inheritdoc />
    public IMapCoordinateConverter CoordinateConverter => Host;

    /// <inheritdoc />
    public EncDotNet.S100.Maps.IImageRenderer ImageRenderer => Host;

    /// <inheritdoc />
    public IMapViewportNotifier Viewport => _viewport;

    /// <inheritdoc />
    public EncDotNet.S100.Rendering.Engine.Prediction.DemandPlanner Planner { get; }

    /// <inheritdoc />
    public IMapDatasetSession DatasetSession { get; }

    /// <inheritdoc />
    public EncDotNet.S100.Rendering.Engine.ViewState? CurrentView =>
        _linkNavigator?.Viewport is { Width: > 0, Height: > 0, Resolution: > 0 } viewport
            ? EncDotNet.S100.Renderers.Mapsui.MapsuiChartLayers.ToViewState(viewport)
            : null;

    /// <inheritdoc />
    public event EventHandler? ViewChanged;

    /// <inheritdoc />
    public void ShowView(double centerX, double centerY, double resolution) =>
        Host.SetViewportToCenterAndResolution(new MPoint(centerX, centerY), resolution);

    /// <summary>
    /// This map's own render-activity monitor (split map, #1735): its paints,
    /// refresh requests and busy layers only. <see langword="null"/> before
    /// <see cref="Attach"/> or when the control has no map.
    /// </summary>
    public IRenderActivityMonitor? RenderActivity => _renderActivityMonitor;

    /// <summary>
    /// The Library coverage outlines' Legend section source (legends D8), or
    /// <see langword="null"/> before <see cref="Attach"/>. The window adds the
    /// active map's to the Legend, so a split shows one entry (D27).
    /// </summary>
    public ILegendSectionSource? LibraryCoverageLegend => _libraryCoverageController;

    /// <summary>Whether any of the map's layers is still fetching.</summary>
    /// <returns>True while a layer is busy.</returns>
    public bool IsBusy()
    {
        // Snapshot the layer collection defensively: it may be mutated on
        // the UI thread while this runs on a threadpool thread driving an MCP
        // request.
        if (_renderActivityMap is not { } map)
            return false;
        foreach (var layer in map.Layers.ToArray())
        {
            if (layer.Busy) return true;
        }
        return false;
    }

    /// <summary>Whether an animated move of the map hasn't finished yet.</summary>
    /// <returns>True while the map is moving to a view.</returns>
    public bool IsMoving() => _animationWatchdog?.IsMoving ?? false;

    /// <summary>
    /// The tile half of the settled signal behind the MCP <c>await_settled</c>
    /// tool (map rendering slice 1), from a snapshot of the map's layers.
    /// </summary>
    /// <returns>The map's tile settle state.</returns>
    public EncDotNet.S100.Rendering.Engine.TileSettleState EvaluateSettle() =>
        EncDotNet.S100.Renderers.Mapsui.MapsuiChartLayers.EvaluateSettle(
            _renderActivityMap?.Layers.ToArray() ?? []);

    /// <summary>Asks the map to repaint.</summary>
    public void RefreshGraphics() => _renderActivityMap?.RefreshGraphics();

    /// <summary>
    /// Hands the map tools this map's context, so keyboard input reaches
    /// them through it: the window calls it for the active map (#1732). A
    /// pointer event over any map hands them that map's (#1733, D12).
    /// </summary>
    public void BindTools()
    {
        if (_viewModel is not null && _toolContext is not null && !_disposed)
            _viewModel.MapTools.Tools.Initialize(_toolContext);
    }

    /// <summary>
    /// Writes this map's scale, overscale and depth basis to the status bar,
    /// as when it becomes the active map (#1732, D6).
    /// </summary>
    public void RefreshStatusReadouts() => _interaction?.RefreshStatusReadouts();

    /// <summary>
    /// Wires the overlays, probes, interaction and map tools to the map.
    /// </summary>
    /// <param name="viewModel">The window's view-model.</param>
    /// <param name="loader">The dataset loader.</param>
    /// <param name="pickService">The pick service.</param>
    /// <param name="split">The other maps of a split: the status bar's map, the cursor echo, extent boxes and pick presence (#1732, #1733).</param>
    public void Attach(
        MainViewModel viewModel,
        IDatasetLoaderService loader,
        IPickService pickService,
        MapSplitServices split)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(pickService);
        ArgumentNullException.ThrowIfNull(split);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_viewModel is not null)
            throw new InvalidOperationException("The map view is already attached.");

        _viewModel = viewModel;
        var services = _services;
        var mapControl = Pane.MapControl;

        // Build the validation findings overlay layer that draws above
        // all dataset layers for the currently-selected dataset. The
        // service subscribes to the datasets view-model and lives for
        // the lifetime of the view.
        _validationOverlay = new ValidationOverlayService(
            Host, viewModel.Datasets, services.GetService<ViewModels.Validation.ValidationViewModel>());

        // Apply persisted scale-bar distance unit and react to changes.
        _viewerSettingsService = services.GetRequiredService<ViewerSettingsService>();
        Pane.ScaleBar.Unit = _viewerSettingsService.DistanceUnit;
        _viewerSettingsService.DistanceUnitChanged += OnDistanceUnitChanged;

        // Basemap (issue #295). Default Offline (bundled Natural Earth
        // land — zero network); the user can switch to None or Online in
        // Settings (or via --basemap). Keep a reference so swapping mode
        // can replace it live. Always sits at index 0, beneath datasets.
        Host.SetBasemapLayer(
            BasemapLayerFactory.TryCreate(_viewerSettingsService.SelectedBasemapMode));
        _viewerSettingsService.BasemapModeChanged += OnBasemapModeChanged;

        // ENC water colour (S-52 / S-101 DEPDW) — used as the map control
        // background so the unrendered area outside the tile layer's
        // extent visually blends with the chart's water.
        if (mapControl.Map is { } mapForBackColor)
        {
            mapForBackColor.BackColor = new Mapsui.Styles.Color(170, 211, 223);
        }

        // The render-activity monitors that back the MCP 'await_render_idle' /
        // 'get_render_stats' tools: this map's own (the tools' map argument,
        // #1735) and the window's, which hears every map. The control feeds
        // paint stats to both, and Mapsui's graphics-refresh signal counts as
        // activity for both. This map's busy probe is its own layers; the
        // window's busy and settle probes are MapViewProbes'.
        if (mapControl.Map is { } activityMap)
        {
            var window = services.GetRequiredService<RenderActivityMonitor>();
            var own = new RenderActivityMonitor { BusyProbe = IsBusy, MotionProbe = IsMoving };
            _renderActivityMonitor = own;
            _renderActivityMap = activityMap;
            var sink = new FanOutRenderActivitySink(own, window);
            mapControl.ActivitySink = sink;
            _renderActivityRefreshHandler = (_, _) => sink.NotifyActivity();
            activityMap.RefreshGraphicsRequest += _renderActivityRefreshHandler;
        }

        // The background vector-snapshot / scene / tile renderers repaint through
        // a per-session redraw sink the session stamps onto each dataset layer
        // (wired via MapsuiMapHost from the Avalonia adapter's UI-thread
        // RefreshGraphics), so the view doesn't set process-global hooks.

        // Clamp zoom in/out so the user cannot zoom to an unbounded,
        // meaningless scale (e.g. many world copies off the edge of a
        // cross-antimeridian dataset, or arbitrarily deep past chart
        // resolution).
        if (mapControl.Map?.Navigator is { } notifierNav)
            MapZoomLimits.Apply(notifierNav);

        AttachDynamicSources();
        AttachOverlays(viewModel, loader, split);

        // Disable Mapsui's built-in LoggingWidget — it can throw "minX > maxX" on
        // narrow viewports during resize, and the exception is raised on the
        // render thread where we cannot intercept it.
        Mapsui.Widgets.InfoWidgets.LoggingWidget.ShowLoggingInMap = Mapsui.Widgets.ActiveMode.No;
        if (mapControl.Map is { } mapForWidgets)
        {
            var remaining = mapForWidgets.Widgets
                .Where(w => w is not Mapsui.Widgets.InfoWidgets.LoggingWidget)
                .ToArray();
            mapForWidgets.Widgets.Clear();
            foreach (var w in remaining)
            {
                mapForWidgets.Widgets.Enqueue(w);
            }
        }

        // Enable trackpad pan/pinch/rotate gestures, single/double-tap pick,
        // long-press pick, mouse lat/lon readout, scale-bar/compass viewport
        // sync, and the zoom in/out overlay buttons.
        var interactionController = _interaction = new MapInteractionController(
            viewModel,
            pickService,
            loader,
            services.GetService<DynamicSources.IDynamicSourcePickService>())
        {
            Map = Id,
            DepthBasis = services.GetService<DepthBasisService>(),
            SettledViewport = _settledViewport,
            Viewport = Host,
            IsStatusMap = () => split.StatusFocus.IsCurrent(this),
            PointerOverMap = over =>
            {
                if (over)
                    split.StatusFocus.PointerEntered(this);
                else
                    split.StatusFocus.PointerLeft(this);
            },
            PointerPosition = position => split.CursorEcho.Report(Id, position),
            ReferenceMenu = services.GetService<ChartReference.ReferenceTerms>() is { } terms
                ? new ChartReference.MapReferenceMenu(terms)
                : null,
            MenuContributors = services.GetServices<IMapMenuContributor>().ToArray(),
        };
        interactionController.Attach(
            mapControl,
            Pane.ZoomInButton,
            Pane.ZoomOutButton,
            Pane.ZoomToExtentButton,
            Pane.ScaleBar,
            Pane.CompassRose);
        // A click on a validation marker selects its finding (validation-findings-ux
        // D20); anything else is the Library coverage's.
        interactionController.PlainTapped += (_, tap) =>
        {
            if (_validationOverlay?.HandleTap(tap) != true)
                _libraryCoverageController?.HandleTap(tap);
        };

        // A load, removal or hide changes which cells are overscaled, and an
        // S-57 cell's compilation scale is known only once it renders (#694).
        _layerStackLoader = loader;
        loader.LayerStackChanged += OnLayerStackChanged;

        // Wire the map-tool controller to the map: tools are registered with
        // the view-model's controller and pointer events are forwarded by
        // the interaction controller.
        InitializeMapTools(interactionController);

        // Apply the cursor that matches the current mode and keep it in sync
        // with the active tool.
        ApplyToolCursor();
        viewModel.MapTools.Tools.ActiveToolChanged += OnActiveToolChanged;
    }

    private void AttachDynamicSources()
    {
        var services = _services;

        // PR-D2: dynamic-source host. Own ship draws in the dynamic-feature
        // band, above the overlays and routes and below the tools.
        var host = new DynamicSourceHost(
            Host,
            rendererKey => rendererKey is null
                ? null
                : services.GetKeyedService<EncDotNet.S100.Renderers.Mapsui.DynamicSources.IDynamicFeatureRenderer>(rendererKey),
            marshal: action =>
            {
                if (Dispatcher.UIThread.CheckAccess()) action();
                else Dispatcher.UIThread.Post(action);
            },
            logger: services.GetService<Microsoft.Extensions.Logging.ILogger<DynamicSourceHost>>());
        _dynamicSourceOverlayHost = host;

        // PR-D2.1: seed per-source visibility from persisted settings
        // *before* the Register loop so each source's MemoryLayer.Enabled
        // starts in the user's last-known state, then wire write-back so
        // the Layer Stack panel's visibility toggle persists.
        var viewerSettings = services.GetRequiredService<ViewerSettings>();
        foreach (var kv in viewerSettings.DynamicSourceVisibility)
        {
            host.SetVisible(kv.Key, kv.Value);
        }
        host.SourcesChanged += () =>
        {
            foreach (var info in host.Sources)
            {
                viewerSettings.DynamicSourceVisibility[info.Id] = host.GetVisible(info.Id);
            }
            try { viewerSettings.Save(); } catch { /* best-effort */ }
        };

        // Attach the registry to the accessor so view-models resolved
        // before window construction (e.g. LayerStackViewModel as a
        // singleton) start seeing dynamic sources.
        services.GetRequiredService<DynamicSources.DynamicFeatureSourceRegistryAccessor>().Attach(host);

        foreach (var source in services.GetServices<EncDotNet.S100.DynamicSources.IDynamicFeatureSource>())
        {
            _dynamicSourceRegistrations.Add(host.Register(source));
        }
    }

    /// <summary>
    /// Adds the overlay controllers in the order they stack on the overlay tier.
    /// </summary>
    private void AttachOverlays(MainViewModel viewModel, IDatasetLoaderService loader, MapSplitServices split)
    {
        var services = _services;
        var appearance = services.GetRequiredService<IMeasureOverlayAppearanceProvider>();
        var viewerSettingsService = services.GetRequiredService<ViewerSettingsService>();

        // Pick highlight: keep a cursor-echo marker + selected-feature outline
        // on the overlay tier in sync with the current pick report, so the
        // pick stays visible as the user (or an MCP agent) pans the map.
        _pickHighlightController = new PickHighlightController(
            Host,
            services.GetRequiredService<PickReportViewModel>(),
            services.GetRequiredService<ViewerDatasetCatalog>(),
            appearance,
            viewerSettingsService,
            UiThread.RunOrPost,
            warningDrawing: services.GetService<NavigationalWarningDrawingService>(),
            // D10: a map that doesn't draw the picked feature shows a ghost.
            presence: split.Picks,
            view: this);

        // Hover to find (#1412, legends D19): ring a hovered Legend row's features.
        _legendFindController = new LegendFindOverlayController(
            Host,
            services.GetRequiredService<LegendFindService>(),
            appearance,
            viewerSettingsService,
            UiThread.RunOrPost);

        // Out-of-scale extent indicators: outline the extents of loaded
        // datasets that have zoomed out past their display-scale minimum, so a
        // wide-spread exchange set still shows where its members are (#446).
        _extentIndicatorController = new DatasetExtentIndicatorController(
            Host,
            Id,
            viewModel.Datasets,
            appearance,
            viewerSettingsService,
            UiThread.RunOrPost,
            UiThread.Post);

        // AML coverage outlines (#1371): where AML cells that aren't drawn
        // (or are hidden) lie, as an ink frame with inward ticks.
        _amlOutlineController = new AmlCoverageOutlineController(
            Host,
            Id,
            viewModel.Datasets,
            appearance,
            UiThread.RunOrPost,
            UiThread.Post);

        // Timeline lanes (#710): the hovered lane's footprint.
        services.GetRequiredService<TimelineMapScope>().Attach(Host);

        // Library coverage (issue #655): outline the datasets listed in the
        // Library panel — without loading them — while that panel is showing.
        _libraryCoverageController = new LibraryCoverageOverlayController(
            Host,
            services.GetRequiredService<LibraryPanelViewModel>(),
            viewModel.Layout,
            _settledViewport,
            appearance,
            () => services.GetRequiredService<MapCapabilityAccessor<IMapViewportController>>().Current,
            UiThread.RunOrPost);
        // Legends D8: its outline styles show as the Legend tab's Library
        // coverage section; the window adds the active map's (D27: one entry).

        // The other panes of a split (#1733): the extent boxes of much smaller
        // panes (D15) and the cursor echo (D16).
        _splitOverlay = new SplitMapOverlayController(
            Host,
            Id,
            split.Views,
            split.CursorEcho,
            split.Split,
            appearance,
            UiThread.RunOrPost,
            Host.RequestRedraw);

        // Watch areas and the one being drawn (#2043): every map draws them.
        if (services.GetService<Watch.WatchAreaState>() is { } watchState
            && services.GetService<Watch.WatchAreaEditor>() is { } watchEditor)
        {
            _watchOverlay = new Watch.WatchAreaOverlayController(
                Host,
                watchState,
                watchEditor,
                services.GetRequiredService<Watch.IWatchReports>(),
                services.GetRequiredService<Watch.WatchAnchorDrawing>(),
                services.GetOperationalTime(),
                services.GetRequiredService<IMeasureOverlayAppearanceProvider>(),
                UiThread.RunOrPost,
                Host.RequestRedraw,
                services.GetService<Watch.WatchComplianceDrawing>());
        }

        // Own-ship live UKC and chart look-ahead (#2317): corridor and worst finding,
        // placed under live sonar so active sonar swaths draw cleanly above.
        if (services.GetService<DynamicSources.OwnShip.IOwnShipLookAhead>() is { } ownShipLookAhead)
        {
            _ownShipLookAheadOverlay = new DynamicSources.OwnShip.OwnShipLookAheadOverlayController(
                Host,
                ownShipLookAhead,
                appearance,
                services.GetRequiredService<IMarinerSettingsProvider>(),
                UiThread.RunOrPost,
                Host.RequestRedraw,
                services.GetService<Sonar.SonarService>());
        }

        // The live sonar (#2139): every map draws its swath and what it found ahead.
        if (services.GetService<Sonar.SonarService>() is { } sonar)
        {
            _sonarOverlay = new Sonar.SonarOverlayController(
                Host.DatasetSession,
                Host,
                sonar,
                appearance,
                services.GetRequiredService<IMarinerSettingsProvider>(),
                services.GetOperationalTime(),
                UiThread.RunOrPost,
                Host.RequestRedraw);
        }

        // On-chart overscale curtain: paint a subtle vertical-line pattern over
        // the region of each cell displayed beyond its compilation scale (#441).
        // Each pane's from its own session: the cells it draws (step 2 §2.6).
        _overscaleCurtainController = new OverscaleCurtainController(
            Host,
            DatasetSession,
            _settledViewport,
            viewerSettingsService,
            UiThread.RunOrPost,
            UiThread.Post);

        // Chart-wide water level adjustment (#1132): the edge of the adjusted
        // area. Last, so no other overlay hides it.
        _adjustedAreaBoundary = new AdjustedAreaBoundaryController(
            Host,
            services.GetRequiredService<IWaterLevelAdjustmentState>(),
            Id,
            UiThread.RunOrPost,
            // D23: clipped to the loaded charts' water.
            () => services.GetRequiredService<ViewerWaterLevelCatalog>().WaterMask);
    }

    /// <summary>
    /// Sets how far the route check's map legend reaches up from the map's
    /// bottom edge, so the finding chip the overlay draws sits above it.
    /// </summary>
    /// <param name="reserve">The height in pixels, or 0 while the legend is hidden.</param>
    public void SetRouteCheckLegendReserve(float reserve)
    {
        if (Math.Abs(reserve - _routeCheckLegendReserve) > 0.5f)
        {
            _routeCheckLegendReserve = reserve;
            RebuildRouteOverlay();
        }
    }

    private void OnDistanceUnitChanged(DistanceUnit unit) => Pane.ScaleBar.Unit = unit;

    /// <summary>
    /// Swaps the basemap layer in response to the Settings basemap-mode
    /// selector (issue #295). The basemap always sits at the bottom of
    /// the layer stack (index 0) beneath every dataset and overlay; a new
    /// mode removes the old layer and inserts a fresh one (or none for
    /// <see cref="BasemapMode.None"/>).
    /// </summary>
    private void OnBasemapModeChanged(BasemapMode mode)
    {
        Host.SetBasemapLayer(BasemapLayerFactory.TryCreate(mode));
        Host.RequestRedraw();
    }

    private void OnActiveToolChanged(IMapTool? tool) => Dispatcher.UIThread.Post(ApplyToolCursor);

    /// <summary>
    /// Updates the map's cursor to reflect the active map tool (Pick Mode
    /// cross-hair, Measure Mode cross-hair, etc.). Called once at startup
    /// and again whenever the active tool changes.
    /// </summary>
    private void ApplyToolCursor()
    {
        if (_viewModel is null || _disposed)
            return;
        Pane.MapControl.Cursor = _viewModel.MapTools.Tools.ActiveTool?.Cursor ?? Cursor.Default;
    }

    /// <summary>
    /// Initialises the view-model's <see cref="MapToolController"/> (whose
    /// tools the view-model registered) with a context that knows how to add
    /// overlay layers, refresh graphics, and project pointer positions to
    /// lat/lon.
    /// </summary>
    private void InitializeMapTools(MapInteractionController interactionController)
    {
        var viewModel = _viewModel!;
        var tools = viewModel.MapTools.Tools;

        var context = _toolContext = new MapToolContext(
            mapControl: Pane.MapControl,
            setStatusSummary: text => Dispatcher.UIThread.Post(() => viewModel.MapTools.MeasureSummary = text),
            screenToLatLon: ScreenToLatLon,
            latLonToScreen: LatLonToScreen);

        // Tools (pick, measure) were registered by the view-model in its
        // constructor; the window hands them the active map's context
        // (BindTools), and a pointer event over this map hands them this
        // one, so a tool works from any pane (#1733, D12).

        // Hand the same controller to the interaction controller so pointer
        // events are offered to the active tool first.
        interactionController.SetToolController(tools, context);

        // The measure and range and bearing state is shared: every map draws it (D12).
        _toolOverlay = new ToolOverlayController(
            Host,
            _services.GetRequiredService<MeasureSession>(),
            viewModel.MapTools.RangeBearing.State,
            _services.GetRequiredService<IMeasureOverlayAppearanceProvider>(),
            _services.GetRequiredService<ViewerSettingsService>(),
            UiThread.RunOrPost,
            Host.RequestRedraw);

        // The cross section stays on every map until it's closed, each with the
        // width at its own time (#2126, D3).
        _crossSectionOverlay = new CrossSections.CrossSectionOverlayController(
            Host,
            _services.GetRequiredService<CrossSections.CrossSectionService>(),
            Id,
            _services.GetRequiredService<IMeasureOverlayAppearanceProvider>(),
            UiThread.RunOrPost,
            Host.RequestRedraw);

        // Own ship on the map (own-ship UX design P3): select, drag and the
        // context menu, with its handles drawn on every map.
        if (_services.GetService<DynamicSources.OwnShip.OwnShipMapEditor>() is { } ownShipEditor)
        {
            var gestures = new OwnShipMapGestures(
                ownShipEditor,
                ScreenToLatLon,
                LatLonToScreen,
                () => Pane.MapControl.Map?.Navigator?.Viewport.Resolution ?? 1.0);
            interactionController.OwnShip = gestures;
            _ownShipOverlay = new OwnShipSelectionOverlayController(
                Host,
                ownShipEditor,
                _services.GetRequiredService<DynamicSources.OwnShip.IOwnShipPositionProvider>(),
                gestures,
                _services.GetRequiredService<IMeasureOverlayAppearanceProvider>(),
                Pane.MapControl.Map?.Navigator,
                UiThread.RunOrPost,
                Host.RequestRedraw);
        }

        // The route overlay is persistent (unlike the measure overlay, which
        // only exists while its tool is active): routes stay visible whether
        // or not the editor tool is engaged. The view owns the layer and
        // rebuilds it whenever the route store or theme/accent changes.
        InitializeRouteOverlay();

        // Tool selection is intentionally not persisted across launches —
        // entering Pick or Measure mode must be an explicit user action.
    }

    /// <summary>
    /// Creates the persistent route overlay layer, adds it to the map, and
    /// subscribes to the route store and appearance provider so the overlay
    /// reflects the current routes and theme at all times.
    /// </summary>
    private void InitializeRouteOverlay()
    {
        var services = _services;
        _routeStore = _viewModel!.RoutesService;
        _routeAppearance = services.GetRequiredService<IMeasureOverlayAppearanceProvider>();

        // The route band sits below own ship (dynamic-feature band), so a
        // waypoint marker never covers the vessel (#2031).
        _routeOverlayLayer = RouteOverlayLayer.Create();
        Host.AddRouteLayer(_routeOverlayLayer);

        _routeStore.Changed += OnRouteStoreChanged;
        _routeStore.EditModeChanged += OnRouteStoreChanged;
        _routeStore.CheckModeChanged += OnRouteStoreChanged;
        _routeAppearance.Changed += OnRouteStoreChanged;

        // Check passage (#901): the route is coloured by UKC state while the
        // mode is on, and redrawn whenever a result (or the cursor) changes.
        _passageCheck = services.GetService<PassageCheckService>();
        _routeMariner = services.GetService<IMarinerSettingsProvider>();
        _routeTimeFormat = services.GetService<ITimeFormatProvider>();
        if (_passageCheck is not null)
        {
            _passageCheck.Changed += OnRouteStoreChanged;

            // #902: hovering the checked route moves the Clearance cursor (and the ghost).
            Pane.MapControl.AddHandler(InputElement.PointerMovedEvent, OnMapPointerMovedForCheck, RoutingStrategies.Tunnel, handledEventsToo: true);
        }

        // #905: the selected finding is outlined on the map with its chip.
        _routeFindings = services.GetService<RouteFindingsService>();
        if (_routeFindings is not null)
            _routeFindings.Changed += OnRouteStoreChanged;

        // The vessels predicted to pass close along the active route.
        _routeTraffic = services.GetService<RouteTraffic.RouteTrafficService>();
        _vesselTraffic = services.GetService<DynamicSources.Ais.VesselTrafficState>();
        if (_routeTraffic is not null)
            _routeTraffic.Changed += OnRouteTrafficChanged;

        // Fleet vessels' routes (#2151): the selected one's route stands out,
        // and a vessel off its route is tethered to it.
        _voyages = services.GetService<Voyages.VoyageBindingService>();
        _selectedVessel = services.GetService<DynamicSources.Ais.SelectedVessel>();
        if (_voyages is not null)
        {
            _voyages.BindingsChanged += OnRouteStoreChanged;
            _voyages.Changed += OnVoyagesChanged;
        }

        if (_selectedVessel is not null)
            _selectedVessel.Changed += OnRouteStoreChanged;

        _ownShipFollower = services.GetService<DynamicSources.OwnShip.OwnShipRouteFollower>();
        if (_ownShipFollower is not null)
            _ownShipFollower.Changed += OnRouteStoreChanged;

        // #959 C6: clicking a finding's marker selects it; clicking a cluster zooms in.
        Pane.MapControl.AddHandler(InputElement.PointerPressedEvent, OnMapPointerPressedForCheck, RoutingStrategies.Tunnel);

        RebuildRouteOverlay();
    }

    private void OnMapPointerPressedForCheck(object? sender, PointerPressedEventArgs e)
    {
        var mapControl = Pane.MapControl;
        if (_routeOverlayLayer is null || _routeFindings is null
            || !e.GetCurrentPoint(mapControl).Properties.IsLeftButtonPressed
            || RouteOverlayLayer.SceneOf(_routeOverlayLayer).Check is not { } check)
            return;

        var placement = RouteCheckMapLayout.Place(check.Map, LatLonToScreen);
        if (RouteCheckMapLayout.HitTest(placement, e.GetPosition(mapControl)) is not { } hit)
            return;

        e.Handled = true;
        if (hit.Marker is { } marker)
        {
            if (_routeFindings.Findings.FirstOrDefault(f => f.Id == marker.Mark.FindingId) is { } finding)
                _routeFindings.Select(finding, zoom: false);
        }
        else if (hit.Cluster is { } cluster && mapControl.Map?.Navigator is { } navigator)
        {
            // Two zoom steps on the cluster: its markers are within 24 px, so
            // at four times the scale they stand apart.
            var world = navigator.Viewport.ScreenToWorld(cluster.Center.X, cluster.Center.Y + RouteCheckMapLayout.StemLength);
            Host.AnimateToCenterAndResolution(world, navigator.Viewport.Resolution / 4, 250);
        }
    }

    private void OnMapPointerMovedForCheck(object? sender, PointerEventArgs e)
    {
        if (_passageCheck is not { IsActive: true, Current: { } current })
            return;

        var pointer = e.GetPosition(Pane.MapControl);
        double? nearest = null;
        var best = CheckHoverRadiusPx * CheckHoverRadiusPx;
        foreach (var sample in current.Result.Samples)
        {
            if (LatLonToScreen(sample.Position) is not { } p)
                continue;
            var dx = p.X - pointer.X;
            var dy = p.Y - pointer.Y;
            var d2 = (dx * dx) + (dy * dy);
            if (d2 < best)
            {
                best = d2;
                nearest = sample.DistanceMeters;
            }
        }

        if (nearest is { } distance)
            _passageCheck.SetCursor(distance);
    }

    private void OnRouteTrafficChanged(object? sender, EventArgs e)
    {
        // It changes every few seconds, mostly with no vessel to draw before or after.
        if (_routeTraffic is { Current.Vessels.Count: > 0 }
            || (_routeOverlayLayer is { } layer && RouteOverlayLayer.SceneOf(layer).Traffic is not null))
        {
            OnRouteStoreChanged(sender, e);
        }
    }

    private void OnVoyagesChanged(object? sender, EventArgs e)
    {
        // Assessed every few seconds, mostly with no vessel off its route before or after.
        if (_drawsVoyages || _voyages?.Assessments.Values.Any(a => a.Status is Tracking.Voyage.VoyageStatus.OffTrack or Tracking.Voyage.VoyageStatus.Diverted) == true)
            OnRouteStoreChanged(sender, e);
    }

    // The route of the fleet vessel selected in the Vessels panel.
    private Routing.Route? HighlightedVoyageRoute()
    {
        if (_voyages is null || _selectedVessel?.Mmsi is not { } mmsi
            || _voyages.Fleets.FindProfile(mmsi) is not { } vessel)
        {
            return null;
        }

        return _voyages.RouteOf(vessel.Key);
    }

    private Tools.VoyageOverlay? BuildVoyageOverlay(MeasureOverlayAppearance appearance)
    {
        if (_voyages is null)
            return null;
        var inputs = new List<Tools.VoyageMapInput>();
        foreach (var (key, assessment) in _voyages.Assessments)
        {
            if (_voyages.Fleets.FindProfile(key) is { } vessel)
                inputs.Add(new Tools.VoyageMapInput(Voyages.VoyageBindingService.NameOf(vessel), assessment, _voyages.PositionOf(key)));
        }

        return Tools.VoyageOverlay.Build(inputs, appearance);
    }

    private void OnRouteStoreChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(RebuildRouteOverlay);

    /// <summary>
    /// Rebuilds the persistent route overlay from the current
    /// <see cref="RoutesService"/> state and schedules a redraw.
    /// </summary>
    private void RebuildRouteOverlay()
    {
        if (_disposed || _routeOverlayLayer is null || _routeStore is null || _routeAppearance is null)
            return;

        var voyages = BuildVoyageOverlay(_routeAppearance.Current);
        _drawsVoyages = voyages is not null;
        RouteOverlayLayer.Update(
            _routeOverlayLayer,
            _routeStore.Routes,
            _routeStore.SelectedWaypointIndex,
            _routeStore.SelectedLegIndex,
            _routeStore.IsEditModeActive,
            _routeAppearance.Current,
            RouteCheckOverlay.Build(
                _routeStore.IsCheckModeActive && _passageCheck is not null,
                _passageCheck?.Current,
                _passageCheck?.IsStale ?? false,
                _passageCheck?.Cursor,
                _routeAppearance.Current,
                _routeMariner?.Current.DepthUnit ?? EncDotNet.S100.Pipelines.DepthUnit.Metres,
                _routeTimeFormat?.Current ?? TimeFormat.Local,
                _routeFindings?.Selected,
                _routeFindings?.Findings,
                hasDraft: _passageCheck?.Input is not { HasDraft: false },
                route: _routeStore.Routes.ActiveRoute,
                viewTime: _routeStore.ViewTime.Current,
                remaining: _passageCheck?.Input is { Remaining: not null } input ? input.Plan : null) is { } check
                ? check with { LegendReserve = _routeCheckLegendReserve }
                : null,
            // Native-mode received routes are drawn by their dataset (#960).
            route => ReceivedRoutesService.DrawsWithRouteRenderer(_routeStore, route),
            RouteTrafficOverlay.Build(
                _routeTraffic?.Current,
                _routeTraffic?.SelectedMmsi,
                TimeSpan.FromMinutes(_vesselTraffic?.Current.CourseVectorMinutes ?? 0),
                _routeAppearance.Current,
                _routeTimeFormat?.Current ?? TimeFormat.Local),
            HighlightedVoyageRoute(),
            voyages,
            _ownShipFollower?.FollowedRoute);
        Host.RequestRedraw();
    }

    /// <summary>
    /// Converts a pointer position (in the pane's map control client
    /// coordinates) to a WGS-84 lat/lon, or <c>null</c> when the pointer
    /// projects to an invalid Mercator location. Mirrors the projection
    /// math used by the mouse lat/lon readout in
    /// <see cref="MapInteractionController"/>.
    /// </summary>
    private GeoPosition? ScreenToLatLon(Point screen)
    {
        if (Pane.MapControl.Map?.Navigator is not { } navigator)
            return null;

        var world = navigator.Viewport.ScreenToWorld(screen.X, screen.Y);
        var (lon, lat) = SphericalMercator.ToLonLat(world.X, world.Y);
        if (double.IsNaN(lat) || double.IsNaN(lon) ||
            double.IsInfinity(lat) || double.IsInfinity(lon) ||
            lat < -90.0 || lat > 90.0)
        {
            return null;
        }

        // Normalize longitude into the canonical (-180, 180] range so paths
        // that cross the antimeridian render with consistent endpoints.
        lon = ((lon + 540.0) % 360.0) - 180.0;
        return new GeoPosition(lat, lon);
    }

    /// <summary>
    /// Converts a WGS-84 lat/lon to a pointer position in the pane's map
    /// control client coordinates, or <c>null</c> when no viewport is
    /// available. Inverse of <see cref="ScreenToLatLon"/>; used by editing
    /// tools to hit-test pointer gestures against world-space features.
    /// </summary>
    private Point? LatLonToScreen(GeoPosition world)
    {
        if (Pane.MapControl.Map?.Navigator is not { } navigator)
            return null;

        var (x, y) = SphericalMercator.FromLonLat(world.Longitude, world.Latitude);
        var screen = navigator.Viewport.WorldToScreen(x, y);
        if (double.IsNaN(screen.X) || double.IsNaN(screen.Y) ||
            double.IsInfinity(screen.X) || double.IsInfinity(screen.Y))
        {
            return null;
        }

        return new Point(screen.X, screen.Y);
    }

    private void OnLayerStackChanged() => _interaction?.RefreshOverscale();

    /// <summary>
    /// Detaches the probes, overlays, dynamic sources and subscriptions this
    /// view made, then disposes the map host.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        var services = _services;

        if (_linkNavigator is not null && _linkViewportChanged is not null)
            _linkNavigator.ViewportChanged -= _linkViewportChanged;
        _linkNavigator = null;
        _linkViewportChanged = null;
        _animationWatchdog?.Dispose();
        _animationWatchdog = null;

        _validationOverlay?.Dispose();
        _validationOverlay = null;

        if (_layerStackLoader is not null)
            _layerStackLoader.LayerStackChanged -= OnLayerStackChanged;
        _layerStackLoader = null;

        // Detach this map's render-activity wiring; the window clears its
        // probes with the last map (MapViewProbes).
        if (_renderActivityMonitor is not null)
        {
            Pane.MapControl.ActivitySink = null;
            if (_renderActivityMap is not null && _renderActivityRefreshHandler is not null)
            {
                _renderActivityMap.RefreshGraphicsRequest -= _renderActivityRefreshHandler;
            }
            _renderActivityMonitor = null;
            _renderActivityMap = null;
            _renderActivityRefreshHandler = null;
        }

        if (_viewerSettingsService is not null)
        {
            _viewerSettingsService.DistanceUnitChanged -= OnDistanceUnitChanged;
            _viewerSettingsService.BasemapModeChanged -= OnBasemapModeChanged;
        }
        if (_viewModel is not null)
            _viewModel.MapTools.Tools.ActiveToolChanged -= OnActiveToolChanged;
        if (_routeStore is not null)
        {
            _routeStore.Changed -= OnRouteStoreChanged;
            _routeStore.EditModeChanged -= OnRouteStoreChanged;
            _routeStore.CheckModeChanged -= OnRouteStoreChanged;
        }
        if (_routeAppearance is not null)
            _routeAppearance.Changed -= OnRouteStoreChanged;
        if (_passageCheck is not null)
            _passageCheck.Changed -= OnRouteStoreChanged;
        if (_routeFindings is not null)
            _routeFindings.Changed -= OnRouteStoreChanged;
        if (_routeTraffic is not null)
            _routeTraffic.Changed -= OnRouteTrafficChanged;
        if (_voyages is not null)
        {
            _voyages.BindingsChanged -= OnRouteStoreChanged;
            _voyages.Changed -= OnVoyagesChanged;
        }

        if (_selectedVessel is not null)
            _selectedVessel.Changed -= OnRouteStoreChanged;
        if (_ownShipFollower is not null)
            _ownShipFollower.Changed -= OnRouteStoreChanged;

        foreach (var reg in _dynamicSourceRegistrations) reg.Dispose();
        _dynamicSourceRegistrations.Clear();
        if (_dynamicSourceOverlayHost is not null)
            services.GetRequiredService<DynamicSources.DynamicFeatureSourceRegistryAccessor>().Detach(_dynamicSourceOverlayHost);
        _dynamicSourceOverlayHost?.Dispose();
        _dynamicSourceOverlayHost = null;
        _toolOverlay?.Dispose();
        _toolOverlay = null;
        _crossSectionOverlay?.Dispose();
        _crossSectionOverlay = null;
        _sonarOverlay?.Dispose();
        _sonarOverlay = null;
        _ownShipLookAheadOverlay?.Dispose();
        _ownShipLookAheadOverlay = null;
        _watchOverlay?.Dispose();
        _watchOverlay = null;
        _ownShipOverlay?.Dispose();
        _ownShipOverlay = null;
        _splitOverlay?.Dispose();
        _splitOverlay = null;
        _pickHighlightController?.Dispose();
        _pickHighlightController = null;
        _legendFindController?.Dispose();
        _legendFindController = null;
        _extentIndicatorController?.Dispose();
        _extentIndicatorController = null;
        _amlOutlineController?.Dispose();
        _amlOutlineController = null;
        _libraryCoverageController?.Dispose();
        _libraryCoverageController = null;
        _adjustedAreaBoundary?.Dispose();
        _adjustedAreaBoundary = null;
        _overscaleCurtainController?.Dispose();
        _overscaleCurtainController = null;

        _settledViewport.Dispose();
        _viewport.Dispose();
        Host.Dispose();
    }
}
