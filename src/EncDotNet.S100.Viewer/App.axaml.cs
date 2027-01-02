using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Viewer.Diagnostics;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.Position;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Updates;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Activities;
using EncDotNet.S100.Viewer.Views;
using FluentIcons.Avalonia;
using FluentIcons.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShadUI;

namespace EncDotNet.S100.Viewer;

public partial class App : Application
{
    internal static ViewerCommandSettings? StartupOptions { get; set; }

    /// <summary>The environment variable holding the password of <c>--secom-identity</c> (#832).</summary>
    internal const string SecomIdentityPasswordVariable = "SOUNDCHARTS_SECOM_IDENTITY_PASSWORD";

    /// <summary>The id of the Own ship activity tab (own-ship UX design P4).</summary>
    internal const string OwnShipTabId = "OwnShip";

    /// <summary>
    /// The User-Agent of the Library's weather requests and downloads (#1075): SoundCharts, its
    /// version and the project's address, as the NWS API asks; no personal contact.
    /// </summary>
    internal static readonly string WeatherUserAgent =
        EncDotNet.S100.Collections.Net.LibraryHttp.ProductUserAgent("SoundCharts", typeof(App).Assembly);

    /// <summary>
    /// Checks the MCP identities for revocation now (the Keys &amp;
    /// certificates page repeats it daily), tells the user when one is
    /// revoked, with a way to the page (#845 C5, H4), and starts reading
    /// SECOM sources again when identities or trusted authorities change (#880, #883).
    /// </summary>
    private void WatchSecomIdentity()
    {
        var keys = _services!.GetRequiredService<ViewModels.Keys.KeysAndCertificatesViewModel>();
        var trust = _services!.GetRequiredService<EncDotNet.S100.Collections.Secom.SecomServerTrust>();
        var notifications = _services!.GetService<EncDotNet.S100.Viewer.Services.Notifications.INotificationService>();
        trust.IdentityRevoked += (_, e) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            notifications?.Create(string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.Keys_Revoked_TitleFormat,
                    _services!.GetRequiredService<EncDotNet.S100.Viewer.Services.Secom.SecomIdentityStore>().Identities
                        .FirstOrDefault(r => string.Equals(r.Thumbprint, e.Identity.Certificate.Thumbprint, StringComparison.OrdinalIgnoreCase))?.DisplayName
                        ?? e.Identity.Subject))
                .WithSeverity(EncDotNet.S100.Viewer.Services.Notifications.NotificationSeverity.Error)
                .WithContent(Strings.Keys_Revoked_Notification)
                .WithAction(Strings.Keys_Revoked_NotificationAction,
                    () => _services!.GetRequiredService<Services.Secom.KeysNavigator>().Open(ViewModels.Keys.KeysTab.Identities))
                .Persistent()
                .Show());
        _ = keys.CheckRevocationAsync();
        _ = _services!.GetRequiredService<EncDotNet.S100.Collections.Library.SecomTrustRefresh>();
        // Replacing or removing an identity moves the sources that name it (#883).
        _services!.GetRequiredService<EncDotNet.S100.Viewer.Services.Secom.SecomIdentityStore>().Library =
            _services!.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>();
    }

    private static IServiceProvider? _services;

    /// <summary>
    /// Records the most recent unhandled error so the feedback reporter
    /// can include it. Assigned once the service container is built; the
    /// global exception handlers funnel through <see cref="LogCrash"/>
    /// which forwards here.
    /// </summary>
    private static EncDotNet.S100.Viewer.Diagnostics.ILastErrorTracker? _lastErrorTracker;

    /// <summary>
    /// Previous viewer sessions that terminated without a clean shutdown
    /// (detected via <see cref="Diagnostics.UncleanShutdownSentinel"/>),
    /// or empty when the last run(s) exited normally. Set once during
    /// startup; the main window reads it to surface a crash-recovery
    /// notification. May contain more than one entry when several
    /// instances crashed since the last clean launch.
    /// </summary>
    internal static IReadOnlyList<EncDotNet.S100.Viewer.Diagnostics.PreviousSession> PreviousUncleanShutdowns { get; private set; } =
        Array.Empty<EncDotNet.S100.Viewer.Diagnostics.PreviousSession>();

    /// <summary>
    /// Application-wide service container. Populated during
    /// <see cref="OnFrameworkInitializationCompleted"/>; throws if accessed
    /// before the framework is initialized.
    /// </summary>
    internal static IServiceProvider Services =>
        _services ?? throw new InvalidOperationException(
            "Service provider has not been initialized yet.");

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
#if DEBUG
        if (AttachesDeveloperTools)
        {
            this.AttachDeveloperTools();
        }
#endif
        ConfigureMacApplicationMenu();
    }

    /// <summary>
    /// Whether <see cref="Initialize"/> attaches Avalonia's developer tools, in
    /// Debug builds. They can be attached only once per process, so an app
    /// that is initialized more than once (a headless test session builds one
    /// per test) must not attach them.
    /// </summary>
    protected virtual bool AttachesDeveloperTools => true;

    /// <summary>
    /// On macOS, replaces the auto-generated application-menu "About"
    /// item (which would otherwise show Avalonia's built-in about box)
    /// with one that opens this app's About dialog.
    /// </summary>
    /// <remarks>
    /// The macOS application menu is read from
    /// <see cref="NativeMenu.GetMenu(Avalonia.AvaloniaObject)"/> on the
    /// <see cref="Application"/> exactly once, early during framework
    /// setup (after <see cref="Initialize"/> but before the main window
    /// exists). Setting it here ensures Avalonia adopts our menu instead
    /// of synthesizing the default; the standard Services/Hide/Quit items
    /// are appended to it automatically. The About item is wired on other
    /// platforms through the Help menu instead (see
    /// <see cref="Services.NativeMenuBuilder"/>).
    /// </remarks>
    private void ConfigureMacApplicationMenu()
    {
        if (!OperatingSystem.IsMacOS())
            return;

        var aboutItem = new NativeMenuItem(Strings.Menu_About);
        aboutItem.Click += (_, _) =>
        {
            try
            {
                Services.GetRequiredService<AppCommandsViewModel>().ShowAboutCommand.Execute(null);
            }
            catch (InvalidOperationException)
            {
                // Services not yet initialized; ignore the early click.
            }
        };

        NativeMenu.SetMenu(this, new NativeMenu { aboutItem });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LogCrash("UnhandledException", e.ExceptionObject?.ToString() ?? "(null)");
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LogCrash("UnobservedTaskException", e.Exception?.ToString() ?? "(null)");
            e.SetObserved();
        };
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            LogCrash("UIThread.UnhandledException", e.Exception?.ToString() ?? "(null)");
            e.Handled = true;
        };

        _services = ConfigureServices();
        // The sonar's alerts (#2139) show with its panel closed, so they start with the app.
        _services.GetRequiredService<EncDotNet.S100.Viewer.Services.Sonar.SonarAlertService>();
        // Own-ship live UKC and look-ahead grounding alerts (#2317) run with the Own ship panel closed.
        _services.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipLookAheadAlertService>();
        // Add-ins' alerts (#2178) show whatever is open.
        _services.GetRequiredService<EncDotNet.S100.Viewer.Services.Addins.AddinAlertService>();
        _services.GetRequiredService<AmlDisplayService>().Attach(
            _services.GetRequiredService<DatasetsViewModel>(),
            _services.GetRequiredService<IDatasetLoaderService>());
        // Links to the Legend tab (#1410, legends D3): Show legend on Datasets
        // rows and the In legend key lines in Object information.
        var legend = _services.GetRequiredService<EncDotNet.S100.Viewer.Services.Legends.LegendService>();
        _services.GetRequiredService<DatasetsViewModel>().AttachLegend(legend);
        _services.GetRequiredService<PickReportViewModel>().AttachLegend(legend);
        // Drawn as (symbol dictionary R10, #1679): the picked feature's drawn
        // parts, read from the stack's display lists, as terms with glyphs.
        // Why this symbol (R11, #1680) matches each part's rule cases against
        // the pick's values and the display settings, whose links open Settings;
        // for Lua products, a trace of the rule then gives the case it took.
        var drawnAsSettings = _services.GetRequiredService<ViewerSettingsService>();
        var drawnAsServices = _services;
        _services.GetRequiredService<PickReportViewModel>().AttachDrawnAs(new PickDrawnAsViewModel(
            legend.DrawnParts,
            _services.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ReferenceTerms>(),
            _services.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ChartReferenceService>().GetArtwork,
            UiThread.RunOrPost,
            parameter => EncDotNet.S100.Viewer.Services.ChartReference.ReferenceTargets.Value(drawnAsSettings.BuildMarinerSettings(), parameter),
            code => ShowChartSetting(drawnAsServices, code),
            parameter => EncDotNet.S100.Viewer.Services.ChartReference.ReferenceTargets.CurrentValue(drawnAsSettings, parameter),
            // R12b (#1719): Lua products' reasons come from a rule trace.
            new EncDotNet.S100.Viewer.Services.ChartReference.PickRuleTracer(
                _services.GetRequiredService<IDatasetLoaderService>(),
                drawnAsSettings.BuildMarinerSettings).TraceAsync));
        // Links to Settings › Catalogues (catalogue-panels D10, CR3): the
        // Datasets version warning, the inspector's Drawn with line and the
        // missing-catalogue toast.
        var services = _services;
        var cataloguesVm = _services.GetRequiredService<CataloguesViewModel>();
        cataloguesVm.ContentBecameAvailable += (_, _) =>
        {
            services.GetRequiredService<SettingsViewModel>().SelectedCategory = SettingsCategory.Catalogues;
            services.GetRequiredService<ShellLayoutViewModel>().SelectTab("Settings");
        };
        var datasetsVm = _services.GetRequiredService<DatasetsViewModel>();
        datasetsVm.AttachLayerStack(_services.GetRequiredService<LayerStackViewModel>());
        datasetsVm.AttachCatalogues(
            _services.GetRequiredService<CatalogueRegistry>(),
            spec => cataloguesVm.ShowProduct(spec));
        // The dock's Validation tab (validation-findings-ux D14–D16): the row
        // badge and the inspector's Show findings open it, while the window is
        // wide enough for the dock.
        var layout = _services.GetRequiredService<ShellLayoutViewModel>();
        var datasetsForValidation = _services.GetRequiredService<DatasetsViewModel>();
        datasetsForValidation.AttachValidation(layout.ShowValidation, () => !layout.IsWindowNarrow);
        layout.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellLayoutViewModel.IsWindowNarrow))
                datasetsForValidation.RefreshValidationAvailability();
        };
        _services.GetRequiredService<DatasetsViewModel>().AttachSchemeAdministrators(
            () => services.GetRequiredService<Services.Secom.KeysNavigator>().Open(ViewModels.Keys.KeysTab.SchemeAdministrators));
        _services.GetRequiredService<DatasetsViewModel>().AttachProtectedData(
            () => services.GetRequiredService<Services.ProtectedData.ProtectedDataGuide>().OpenTab());
        _services.GetRequiredService<DatasetLoaderService>().ChooseCatalogue =
            (spec, kind) => services.GetRequiredService<CataloguesViewModel>().ChooseCatalogue(spec, kind);
        _services.GetRequiredService<ViewerPresentationCoordinator>();
        _services.GetRequiredService<LayerTimeCoordinator>();
        _services.GetRequiredService<PresentationRevealCoordinator>();

        // Now that the container exists, route recorded crashes into the
        // feedback reporter's last-error tracker (the global handlers above
        // funnel through LogCrash).
        _lastErrorTracker = _services.GetRequiredService<
            EncDotNet.S100.Viewer.Diagnostics.ILastErrorTracker>();

        // Re-root the warm tile disk cache under the active data directory
        // when one is in use (--data-dir / S100_DATA_DIR), so an isolated
        // instance keeps its tile cache self-contained. An explicit
        // S100_VECTOR_TILE_DISK_DIR env var still wins (the setter is a
        // no-op when env-pinned). Must run before the tile renderer creates
        // its shared disk cache below.
        if (!EncDotNet.S100.Rendering.Engine.ChartEngine.Options.TileDiskDirectoryEnvExplicit)
        {
            EncDotNet.S100.Rendering.Engine.ChartEngine.ContentStore =
                _services.GetRequiredService<Services.Caching.ViewerContentStores>().Render;
        }

        // Detect an unclean shutdown from the previous run (native crash,
        // FailFast, kill, … — none of which the managed handlers above can
        // catch) and route it into the last-error tracker so the feedback
        // reporter and the startup notification can surface it. Disabled
        // for ephemeral automation runs so automation never writes a
        // marker or reports a stale one.
        DetectPreviousUncleanShutdown();

        // ShadUI resolves custom dialog content by an explicit
        // view/context-view-model registration on the DialogManager (a
        // DataTemplate alone is not sufficient). Register the feedback
        // dialog now that the singleton manager exists.
        _services.GetRequiredService<ShadUI.DialogManager>()
            .Register<Views.FeedbackDialogView, ViewModels.FeedbackDialogViewModel>();
        _services.GetRequiredService<ShadUI.DialogManager>()
            .Register<Views.AboutDialogView, ViewModels.AboutDialogViewModel>();
        _services.GetRequiredService<ShadUI.DialogManager>()
            .Register<Views.AddToLibraryDialogView, ViewModels.AddToLibraryDialogViewModel>()
            .Register<Views.AddCatalogueSheetView, ViewModels.AddCatalogueSheetViewModel>();
        _services.GetRequiredService<ShadUI.DialogManager>()
            .Register<Views.AddOnlineCatalogueWizardView, ViewModels.AddOnlineCatalogueWizardViewModel>()
            .Register<Views.SharedFeedDialogView, ViewModels.SharedFeedDialogViewModel>()
            .Register<Views.AisInputDialogView, ViewModels.AisInputDialogViewModel>()
            .Register<Views.FleetSourcesDialogView, ViewModels.FleetSourcesDialogViewModel>()
            .Register<Views.RouteSourcesDialogView, ViewModels.RouteSourcesDialogViewModel>()
            .Register<Views.AddinReviewDialogView, ViewModels.Addins.AddinReviewDialogViewModel>()
            .Register<Views.AddCollectionManifestDialogView, ViewModels.AddCollectionManifestDialogViewModel>()
            .Register<Views.ImportIdentityDialogView, ViewModels.Keys.ImportIdentityDialogViewModel>()
            .Register<Views.RouteCopyDialogView, ViewModels.RouteCopyDialogViewModel>()
            .Register<Views.RouteExportDialogView, ViewModels.RouteExportDialogViewModel>()
            .Register<Views.RouteImportErrorDialogView, ViewModels.RouteImportErrorDialogViewModel>()
            .Register<Views.AddAuthorityDialogView, ViewModels.Keys.AddAuthorityDialogViewModel>()
            .Register<Views.AddSchemeAdministratorDialogView, ViewModels.Keys.AddSchemeAdministratorDialogViewModel>()
            .Register<Views.AddSystemDialogView, ViewModels.Keys.AddSystemDialogViewModel>()
            .Register<Views.RenameSystemDialogView, ViewModels.Keys.RenameSystemDialogViewModel>()
            .Register<Views.AddPermitDialogView, ViewModels.Keys.AddPermitDialogViewModel>()
            .Register<Views.PermitDetailsDialogView, ViewModels.Keys.PermitDetailsDialogViewModel>()
            .Register<Views.CertificateDetailsDialogView, ViewModels.Keys.CertificateDetailsDialogViewModel>()
            .Register<Views.RemoveIdentityDialogView, ViewModels.Keys.RemoveIdentityDialogViewModel>()
            .Register<Views.ExportChartSheetDialogView, ViewModels.ExportChartSheetDialogViewModel>();

        // Register every S-100 style and layer renderer before instrumentation
        // wraps Mapsui's style registry. The renderer package owns the required
        // dependency order so hosts do not have to reproduce it.
        EncDotNet.S100.Renderers.Mapsui.S100MapsuiRendering.Register();

        EncDotNet.S100.Viewer.Diagnostics.MapPaintInstrumentation.Install();

        // The viewer uses a plain ServiceCollection (no generic IHost),
        // so the IHostedService registered by AddOpenTelemetry() never
        // runs — meaning the TracerProvider / MeterProvider would
        // otherwise stay un-built and no ActivityListener / MeterListener
        // would ever subscribe. Resolving them here forces construction
        // and wires up the OTel pipeline before any instrumented code
        // runs (dataset open, pipeline process, render, etc.).
        _ = _services.GetService(typeof(OpenTelemetry.Trace.TracerProvider));
        _ = _services.GetService(typeof(OpenTelemetry.Metrics.MeterProvider));

        // Hook the logger factory into the static BeginCommand path so
        // each viewer command also emits a structured log entry.
        ViewerObservability.AttachLoggerFactory(
            _services.GetRequiredService<ILoggerFactory>());

        // Emit a startup span + log so the viewer always shows up in
        // a connected OpenTelemetry collector even before the user
        // performs any traceable action. Any subscribed exporter
        // (e.g. the .NET Aspire dashboard launched via the AppHost
        // project) will pick this up and confirm the OTEL_* wiring.
        using (var startup = Telemetry.ActivitySource.StartActivity(
                   "s100.viewer.startup", System.Diagnostics.ActivityKind.Internal))
        {
            startup?.SetTag("s100.viewer.version",
                typeof(App).Assembly.GetName().Version?.ToString() ?? "0.0.0");
            var logger = _services
                .GetRequiredService<ILoggerFactory>()
                .CreateLogger("EncDotNet.S100.Viewer");
            logger.LogInformation(
                "EncDotNet.S100.Viewer started (version {Version}).",
                typeof(App).Assembly.GetName().Version?.ToString() ?? "0.0.0");
        }

        // Start (or leave disabled) the MCP server based on persisted settings.
        // Failures are logged but never block app startup.
        var mcpHost = _services.GetRequiredService<McpServerHost>();
        // The status bar listens for the server's port conflict, so it has to
        // exist before the first Apply below; the main window comes later.
        _services.GetRequiredService<StatusBarViewModel>();
        var viewerSettings = _services.GetRequiredService<ViewerSettingsService>();
        // Judges which S-124 warnings the map draws from the first load on (#993),
        // and has the map stamp say "Display Not Real Time" while they're loaded
        // and the view time is pinned (S-98 §12.7.2).
        _services.GetRequiredService<EncDotNet.S100.Viewer.Services.NavigationalWarningDrawingService>();
        // AML (#1371): the MARKING pill and the first-open notification per set.
        _services.GetRequiredService<EncDotNet.S100.Viewer.Services.Aml.AmlSessionService>();
        // The close approach notification.
        _services.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.TrafficAlertToast>();
        // Proactive fleet and voyage alerts (#2223).
        _services.GetRequiredService<EncDotNet.S100.Viewer.Services.Voyages.FleetAlertToast>();
        // External fleet.provider.v1 add-in and remote HTTPS sync (#2226).
        _services.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.FleetSyncService>().Start();
        // S-101 features with date ranges count too (S-98 §12.8.2): their
        // drawing follows the view time as well.
        {
            var warningsService = _services.GetRequiredService<EncDotNet.S100.Viewer.Services.NavigationalWarningsService>();
            var datedDrawing = _services.GetRequiredService<EncDotNet.S100.Viewer.Services.DateDependentDrawingService>();
            var timeline = _services.GetRequiredService<TimelineViewModel>();
            void Update() => timeline.HasDateDependentData = warningsService.HasWarningDatasets || datedDrawing.HasDateDependentData;
            warningsService.Changed += (_, _) => Update();
            datedDrawing.Changed += (_, _) => Update();
            Update();
        }
        WatchSecomIdentity();
        viewerSettings.McpSettingsChanged += () =>
        {
            _ = mcpHost.Apply().ContinueWith(t =>
            {
                if (t.Exception is not null)
                    LogCrash("McpServerHost", t.Exception.GetBaseException().ToString());
            }, TaskScheduler.Default);
        };

        // Live-refresh the examiner affordances in the Catalogues and pick panels when
        // the user toggles the integration or edits the base URL (issue #442),
        // so the buttons appear/disappear without a catalogue reload or a new
        // pick.
        // Created now so it hears every catalogue change.
        _services.GetRequiredService<CatalogueRedrawCoordinator>();

        var catalogueRegistry = _services.GetRequiredService<CatalogueRegistry>();
        viewerSettings.ChartThemeChanged += theme => catalogueRegistry.SetChartTheme(theme);

        viewerSettings.ExaminerSettingsChanged += () =>
        {
            _services.GetService<CataloguesViewModel>()?.RefreshExaminerAvailability();
            _services.GetService<PickReportViewModel>()?.RefreshExaminerAvailability();
            _services.GetService<EncDotNet.S100.Viewer.ViewModels.ChartReference.ChartReferenceViewModel>()?.ProductHeader?.Refresh();
        };
        _ = mcpHost.Apply().ContinueWith(t =>
        {
            if (t.Exception is not null)
            {
                LogCrash("McpServerHost", t.Exception.GetBaseException().ToString());
            }
        }, TaskScheduler.Default);

        // Apply persisted chrome theme + wire chrome→map coupling. The
        // chrome theme is the user's primary axis; the map palette
        // follows (per docs/design/s100-chrome-theme-spike.md §5)
        // unless the user subsequently overrides SelectedPalette
        // independently.
        var themeService = _services.GetRequiredService<IThemeService>();
        themeService.SetTheme(viewerSettings.SelectedChromeTheme);
        viewerSettings.ChromeThemeChanged += chromeTheme =>
        {
            themeService.SetTheme(chromeTheme);
            viewerSettings.SelectedPalette = ChromeThemes.GetDefaultPaletteFor(chromeTheme);
        };

        // Re-publish own-ship fix when vessel dimensions change. Resolve
        // the concrete settings-backed provider directly: the public
        // IOwnShipVesselGeometryProvider is now the overridable wrapper
        // (pirate mode), so the cast would otherwise miss.
        var ownShipGeom = _services.GetService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.SettingsOwnShipVesselGeometryProvider>();
        if (ownShipGeom is not null)
        {
            viewerSettings.OwnShipGeometryChanged += () => ownShipGeom.NotifyChanged();
        }

        // Toggle the simulated own-ship overlay live from Settings. The
        // source's IsEnabled gate empties (or republishes) the feature,
        // so flipping the checkbox shows/hides the glyph without a
        // restart.
        var ownShipSource = _services.GetService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipSource>();
        if (ownShipSource is not null)
        {
            viewerSettings.OwnShipOverlayEnabledChanged += enabled => ownShipSource.IsEnabled = enabled;
        }

        // --own-ship-pos turns own ship on; the main window moves it there once
        // the map is up. Turned on before the placement below is wired, so it
        // isn't first placed at the centre of a view that isn't there yet.
        if (StartupOptions?.ParsedOwnShipPosition is not null)
            viewerSettings.OwnShipOverlayEnabled = true;

        // One gate (own-ship UX design P1): the Layer Stack's own-ship row
        // mirrors the Settings switch. Turned on with its position out of
        // view, own ship is placed at the centre of the view, held.
        _ = new EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipLayerMirror(
            viewerSettings,
            _services.GetRequiredService<EncDotNet.S100.Renderers.Mapsui.DynamicSources.IS100DynamicSourceRegistry>());
        var ownShipPlacement = new EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipPlacement(
            _services.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipPositionProvider>(),
            _services.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipHelm>(),
            _services.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipHelmState>(),
            () => _services.GetService<EncDotNet.S100.Viewer.Services.IMapViewportNotifier>()?.Current,
            _services.GetRequiredService<EncDotNet.S100.Viewer.Services.Notifications.INotificationService>(),
            () => _services.GetRequiredService<ShellLayoutViewModel>().SelectTab(OwnShipTabId));
        viewerSettings.OwnShipOverlayEnabledChanged += enabled =>
        {
            if (enabled)
                ownShipPlacement.PlaceInView();
        };

        // Own ship's link to an AIS vessel (own-ship UX design P7): Start from
        // this vessel and Shadow this vessel on a vessel's card and in the
        // pick report, Release in the Own ship panel, Object information,
        // Vessels and the map's context menu. The coordinator persists the
        // source selection and turns own ship on through the settings
        // service, so the checkbox + persisted flag stay in sync.
        var pirateController = _services.GetService<EncDotNet.S100.Viewer.Services.DynamicSources.PirateModeController>();
        var pickReport = _services.GetService<PickReportViewModel>();

        // Shore watch (#2043, mocks A2 and A3): Watch this area and Stop
        // watching on a charted VTS area, ship reporting area or anchorage.
        if (pickReport is not null
            && _services.GetService<EncDotNet.S100.Viewer.Services.Watch.WatchAreaWorkflow>() is { } watchWorkflow)
        {
            EncDotNet.S100.Viewer.Services.Watch.WatchAreaPickActions.Register(
                EncDotNet.S100.Datasets.Pipelines.PickActionRegistry.Default,
                _services.GetRequiredService<EncDotNet.S100.Viewer.Services.Watch.WatchAreaState>());
            pickReport.PickActionRequested += (_, request) =>
            {
                var hit = request.Hit;
                switch (request.Action.Id)
                {
                    case EncDotNet.S100.Viewer.Services.Watch.WatchAreaPickActions.WatchId:
                        watchWorkflow.Watch(hit.DatasetFileName, hit.FeatureRef, hit.FeatureType);
                        break;
                    case EncDotNet.S100.Viewer.Services.Watch.WatchAreaPickActions.StopId:
                        watchWorkflow.StopWatching(hit.FeatureRef, hit.FeatureType);
                        break;
                    default:
                        return;
                }

                pickReport.RefreshActions();
            };
        }
        if (pirateController is not null)
        {
            var vesselLink = _services.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.PirateModeCoordinator>();

            if (pickReport is not null)
            {
                // P4: Start from and Shadow are pick actions on any picked
                // vessel with an MMSI, whatever source it came from.
                pickReport.PickActionRequested += (_, request) =>
                {
                    if (EncDotNet.S100.Viewer.Services.DynamicSources.TakeHelmPickAction.ModeOf(request.Action.Id) is { } mode
                        && EncDotNet.S100.Viewer.Services.DynamicSources.TakeHelmPickAction.MmsiOf(request.Hit.Sections) is { } mmsi)
                    {
                        vesselLink.Engage(mmsi, mode);
                    }
                };
                EncDotNet.S100.Viewer.Services.DynamicSources.TakeHelmPickAction.Register(
                    EncDotNet.S100.Datasets.Pipelines.PickActionRegistry.Default);
            }

            // Start from, Shadow and Release from the Vessels panel. Engaging
            // hides the vessel, so after engaging refresh the list and select
            // the own-ship row (HandleHelmEngaged) to keep Release reachable.
            var vesselList = _services.GetService<VesselListViewModel>();
            if (vesselList is not null)
            {
                vesselList.HelmRequested += (_, request) =>
                {
                    vesselLink.Engage(request.Mmsi, request.Mode);
                    vesselList.HandleHelmEngaged();
                };
                vesselList.ReleaseHelmRequested += (_, _) => vesselLink.Release();

                // Every change of the link (a release from anywhere, a
                // shadowed vessel lost or found) refreshes own ship's row.
                vesselLink.Changed += (_, _) => UiThread.RunOrPost(vesselList.HandleHelmDisengaged);
            }

            // If the user turns the own-ship overlay off while a vessel is
            // linked, release it: otherwise the vessel stays excluded
            // (hidden) while own ship is also hidden, making it vanish
            // entirely. Release clears the exclusion + geometry override and
            // reverts the source to Simulated.
            viewerSettings.OwnShipOverlayEnabledChanged += enabled =>
            {
                if (!enabled && pirateController.IsActive)
                    vesselLink.Release();
            };

            // Re-attach at launch to the vessel own ship last started from or
            // shadowed, without copying it again (own ship comes back held).
            vesselLink.RestoreFromSettings();

            // The map's context menu on own ship offers Release.
            _services.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipMapEditor>().VesselLink = vesselLink;
        }

        // Keep live position inputs started only while own ship is shown and in PositionInput mode.
        var ownShipCoordinator = _services.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipPositionCoordinator>();
        viewerSettings.OwnShipOverlayEnabledChanged += ownShipCoordinator.OnOverlayEnabledChanged;
        var ownShipMapEditor = _services.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipMapEditor>();
        ownShipMapEditor.SourceController = ownShipCoordinator;
        var mapNotifications = _services.GetService<EncDotNet.S100.Viewer.Services.Notifications.INotificationService>();
        if (mapNotifications is not null)
        {
            ownShipMapEditor.NotifyWarning = (title, message) =>
                mapNotifications.Create(title)
                    .WithSeverity(EncDotNet.S100.Viewer.Services.Notifications.NotificationSeverity.Warning)
                    .WithContent(message)
                    .AutoDismiss(TimeSpan.FromSeconds(5))
                    .Show();
        }

        // Own ship's pick card (own-ship UX design P8): "Simulated position",
        // or live source provenance, with Open own ship and Centre.
        EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipSection.Register(
            EncDotNet.S100.Datasets.Pipelines.PickSectionKindRegistry.Default);
        PickSectionPresenters.Default.Register(
            EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipSection.KindName,
            section => section is EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipSection ownShip
                ? new OwnShipPickCardViewModel(
                    ownShip,
                    () => _services.GetRequiredService<ShellLayoutViewModel>().SelectTab(OwnShipTabId),
                    () => _services.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipMapEditor>().Centre(),
                    _services.GetService<EncDotNet.S100.Viewer.Services.DynamicSources.IOwnShipVesselLink>(),
                    _services.GetOperationalTime())
                : null);

        // The vessel's engine-order speeds (own-ship UX design Q7) follow Settings › Vessels.
        viewerSettings.OwnShipHandlingChanged += () =>
            _services.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipHelm>()
                .SetEngineOrderSpeeds(viewerSettings.OwnShipHandling.Speeds);

        // Slice 7d: a picked predicted tide or current station shows its card,
        // presented from its pick section.
        var tideCards = _services.GetService<EncDotNet.S100.Viewer.Services.Tides.TideStationCardFactory>();
        var currentCards = _services.GetService<EncDotNet.S100.Viewer.Services.Tides.CurrentStationCardFactory>();
        if (tideCards is not null)
            PickSectionPresenters.Default.Register(EncDotNet.S100.Viewer.Services.Tides.PredictedStationSection.TideKind, tideCards.Present);
        if (currentCards is not null)
            PickSectionPresenters.Default.Register(EncDotNet.S100.Viewer.Services.Tides.PredictedStationSection.CurrentKind, currentCards.Present);

        // A picked AIS target shows the Vessels panel's detail.
        EncDotNet.S100.Viewer.Services.DynamicSources.Ais.VesselsPanelServiceCollectionExtensions.RegisterVesselCard(
            PickSectionPresenters.Default, _services.GetRequiredService<VesselListViewModel>());

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Load persisted routes before the main window (and its route
            // overlay / panel) are built so they observe the saved set on
            // first render; the coordinator then writes changes back.
            var routePersistence =
                _services.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutePersistenceService>();
            routePersistence.Initialize();
            // Opens the Cross section tab when a line is placed (#2126).
            _ = _services.GetRequiredService<EncDotNet.S100.Viewer.Services.CrossSections.CrossSectionPresenter>();
            _ = _services.GetRequiredService<EncDotNet.S100.Viewer.Services.ReceivedRoutesService>();
            // RTZ files open at the last close come back (F8, #961).
            _ = _services.GetRequiredService<EncDotNet.S100.Viewer.Services.RouteExchangeService>().ReopenFilesAsync();
            // External routes.provider.v1 add-in and remote HTTPS route catalog sync.
            _services.GetRequiredService<EncDotNet.S100.Viewer.Services.RouteSyncService>().Start();

            // Load the dataset collections and start background re-indexing
            // (cached indexes appear immediately; nothing is loaded).
            var library = _services.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>();
            _ = _services.GetRequiredService<EncDotNet.S100.Collections.Library.LibrarySync>();  // syncs from the first index
            _ = _services.GetRequiredService<Library.LibraryShowOnMapService>();  // and restores sources shown on the map
            _ = _services.GetRequiredService<Library.WeatherRunMonitor>();  // keeps loaded weather up to date (#1395)
            library.Initialize();

            desktop.MainWindow = _services.GetRequiredService<MainWindow>();

            // Portray load-as-you-pan cells into the portrayal cache while the
            // map is idle (#1266). Started on the UI thread: its loop reads the
            // dataset entries there and portrays on the pool.
            var portrayalWarmer = _services.GetRequiredService<EncDotNet.S100.Viewer.Services.LazyLoading.PortrayalCacheWarmer>();
            portrayalWarmer.Start();

            // Give committed GC memory back after load and pre-warm bursts, once
            // the map is idle (map rendering slice 4, #1276 item 1).
            var idleCompactor = StartIdleCompactor(_services.GetService<ILogger<App>>());

            var addinHostManager = _services.GetRequiredService<EncDotNet.S100.Addins.Host.AddinHostManager>();
            var nmeaLineHub = _services.GetRequiredService<EncDotNet.S100.Nmea.NmeaLineHub>();
            var positionInputs = _services.GetRequiredService<PositionInputService>();
            var aisInputs = _services.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.AisInputService>();
            // The AIS targets layer carries the credit its inputs ask for, such as
            // Open Waters' attribution, to its inspector and pick reports.
            var aisDatasets = _services.GetRequiredService<DatasetsViewModel>();
            aisInputs.Changed += (_, _) => UiThread.Post(() =>
            {
                if (aisDatasets.FindSource(S100Sources.AisStreamId) is { } aisEntry)
                    aisEntry.Credit = aisInputs.Credit;
            });
            positionInputs.Start();
            var startupPositionSpec = (StartupOptions ?? new ViewerCommandSettings()).ResolveOwnShipInput();
            if (startupPositionSpec is not null)
            {
                if (PositionInputService.TryParseStartupSpec(startupPositionSpec, out var runtimeInput, out var specError)
                    && runtimeInput is not null)
                {
                    positionInputs.AddEphemeralInput(runtimeInput);
                    ownShipCoordinator.UsePositionInput(persist: false);
                }
                else
                {
                    _services.GetService<ILogger<App>>()?.LogWarning(
                        "Ignoring invalid startup position input '{Spec}': {Error}",
                        startupPositionSpec,
                        specError);
                    ownShipCoordinator.RestoreFromSettings();
                }
            }
            else
            {
                ownShipCoordinator.RestoreFromSettings();
            }
            aisInputs.Start();
            if (StartupOptions?.SonarInput is { } sonarValue
                && EncDotNet.S100.Viewer.Services.Sonar.SonarInput.FromStartupValue(sonarValue, out _) is { } sonarInput)
            {
                _services.GetRequiredService<EncDotNet.S100.Viewer.Services.Sonar.SonarState>().UseForThisRun(sonarInput);
            }

            // Drain the tiled renderer's background Skia workers before the
            // process tears down. Avalonia raises ShutdownRequested on every
            // exit path (explicit Shutdown(), last-window-close, OS quit), so
            // hooking it here covers every graceful quit path. Without this,
            // the managed runtime can begin destroying libSkiaSharp while a
            // worker is mid-rasterise → native SIGSEGV.
            // Own ship's position and orders are saved as they change and on
            // the way out, so the next launch puts it back held (P2, Q2), still
            // in Track when it followed a route (#2032). The saved routes are
            // loaded by now; a dataset route that comes later is waited for.
            // Fleet vessels' routes (#2151): the saved routes are open by now,
            // and a received route that opens later finds its vessel then.
            var voyages = _services.GetRequiredService<EncDotNet.S100.Viewer.Services.Voyages.VoyageBindingService>();
            var voyageRisks = _services.GetRequiredService<EncDotNet.S100.Viewer.Services.Voyages.VoyageRiskService>();
            var ownShipFollower = _services.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipRouteFollower>();
            if (EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipStatePersistence.SavedTrackRouteId(
                    _services.GetRequiredService<ViewerSettings>()) is { } ownShipRouteId)
                ownShipFollower.RestoreTrack(ownShipRouteId);
            var ownShipState = new EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipStatePersistence(
                _services.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.SteerableOwnShipPositionProvider>(),
                _services.GetRequiredService<ViewerSettings>(),
                _services.GetRequiredService<TimeProvider>(),
                UiThread.Post,
                EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipStatePersistence.DefaultSaveInterval,
                () => ownShipFollower.RestoringRouteId);

            var inputSets = _services.GetRequiredService<EncDotNet.S100.Viewer.Services.InputSets.InputSetService>();
            desktop.ShutdownRequested += (_, _) =>
            {
                // Flush any pending debounced route save so the last edit is
                // not lost to the debounce window.
                // Before anything closes a route, so the assignments stay saved.
                _services.GetService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipLookAheadAlertService>()?.Dispose();
                _services.GetService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipLookAheadService>()?.Dispose();
                _services.GetService<EncDotNet.S100.Viewer.Services.Voyages.FleetAlertToast>()?.Dispose();
                (_services.GetService<EncDotNet.S100.Viewer.Services.Voyages.IFleetAlertService>() as IDisposable)?.Dispose();
                voyageRisks.Dispose();
                voyages.Dispose();
                routePersistence.Flush();
                ownShipState.Flush();
                ownShipState.Dispose();
                _services.GetService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.FleetState>()?.Dispose();
                ownShipCoordinator.Dispose();

                // First, so that the user's inputs aren't connected again on the way out.
                inputSets.Dispose();
                positionInputs.Dispose();
                aisInputs.Dispose();
                nmeaLineHub.Dispose();
                Task.Run(async () => await addinHostManager.DisposeAsync().ConfigureAwait(false)).GetAwaiter().GetResult();
                portrayalWarmer.Dispose();
                idleCompactor?.Dispose();
                library.Dispose();
                EncDotNet.S100.Rendering.Engine.S100VectorTileRenderer.ShutdownAndDrain(TimeSpan.FromSeconds(5));
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Starts the idle compacting collection (map rendering slice 4, #1276
    /// item 1) unless <c>S100_IDLE_GC=0</c>, logging what each one gives back.
    /// </summary>
    private static EncDotNet.S100.Rendering.Engine.IdleMemoryCompactor? StartIdleCompactor(ILogger? logger)
    {
        if (!EncDotNet.S100.Rendering.Engine.IdleMemoryCompactor.EnabledByEnvironment)
        {
            return null;
        }

        var compactor = EncDotNet.S100.Rendering.Engine.IdleMemoryCompactor.Start();
        if (logger is not null)
        {
            compactor.Compacted += c => logger.LogInformation(
                "Idle GC compaction: committed {Before} MB -> {After} MB, heap {HeapBefore} MB -> {HeapAfter} MB, pause {PauseMs} ms, trim {TrimS} s",
                c.CommittedBefore / (1024 * 1024),
                c.CommittedAfter / (1024 * 1024),
                c.HeapBefore / (1024 * 1024),
                c.HeapAfter / (1024 * 1024),
                (long)c.Pause.TotalMilliseconds,
                (int)c.Trim.TotalSeconds);
        }

        return compactor;
    }

    /// <summary>
    /// The map view as geographic bounds for narrowing a source to it (#807),
    /// shifted into −180…180; <see langword="null"/> when there is no view, or
    /// it spans the whole world.
    /// </summary>
    private static EncDotNet.S100.Collections.GeoBounds? MapViewOf(MapViewportSnapshot? view)
    {
        if (view is null || view.LongitudeSpanDegrees >= 360)
            return null;
        var centre = (view.MinLongitude + view.MaxLongitude) / 2;
        var shift = Math.Round(centre / 360) * 360;
        return new EncDotNet.S100.Collections.GeoBounds(
            view.MinLatitude, Math.Max(-180, view.MinLongitude - shift), view.MaxLatitude, Math.Min(180, view.MaxLongitude - shift));
    }

    /// <summary>
    /// The share of the portrayal and pattern-clip kinds' budget shares
    /// (<see cref="Services.Caching.ViewerContentStores"/>) background pre-warming
    /// may fill. The rest is left to interactive loads, so pre-warming never
    /// makes the cache evict entries in use (#1266).
    /// </summary>
    private const double PortrayalPrewarmCacheShare = 0.75;

    /// <summary>
    /// The viewer's own MCP tools, one group per area of the app. The order is
    /// the order the tools are listed in.
    /// </summary>
    private static IReadOnlyList<McpTools.Groups.IViewerMcpToolGroup> CreateMcpToolGroups(IServiceProvider sp)
    {
        var settings = sp.GetRequiredService<ViewerSettings>();
        var catalog = sp.GetRequiredService<ViewerDatasetCatalog>();
        var viewport = sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>();
        var routes = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>();
        var passageCheck = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.PassageCheckService>();
        var timeline = sp.GetRequiredService<IViewerTimelineController>();
        var depthBasis = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Depth.DepthBasisService>();
        var displayCombinations = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DisplayCombinations.DisplayCombinationService>();
        var perfHarness = sp.GetRequiredService<McpTools.PerfHarnessServices>();
        return
        [
            new McpTools.Groups.MapViewMcpToolGroup(
                viewport,
                sp.GetRequiredService<ICapabilityAccessor<IMapCoordinateConverter>>(),
                catalog,
                sp.GetRequiredService<ICapabilityAccessor<EncDotNet.S100.Datasets.Pipelines.Query.IMapDrawState>>(),
                sp.GetRequiredService<IGeographicPickPresenter>(),
                perfHarness.Settle,
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapSplitControllerAccessor>()),
            new McpTools.Groups.PresentationMcpToolGroup(
                sp.GetRequiredService<IRenderStateControllerAccessor>(),
                sp.GetRequiredService<MapPresentationStateProjection>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapTimes>(),
                sp.GetRequiredService<ICapabilityAccessor<IImageRenderer>>(),
                sp.GetRequiredService<IDatasetLoadGateway>(),
                catalog,
                new EncDotNet.S100.Viewer.Services.McpCapabilities.ViewerCatalogueEditionController(
                    sp.GetRequiredService<CatalogueRegistry>(),
                    sp.GetRequiredService<CatalogueRedrawCoordinator>(),
                    () => sp.GetRequiredService<DatasetsViewModel>().Entries,
                    UiThread.InvokeAsync),
                new EncDotNet.S100.Viewer.Services.McpCapabilities.ViewerChartThemeController(
                    sp.GetRequiredService<ViewerSettingsService>(),
                    sp.GetRequiredService<CatalogueRegistry>(),
                    sp.GetRequiredService<CatalogueRedrawCoordinator>(),
                    UiThread.InvokeAsync),
                sp.GetRequiredService<IChartSheetExportService>()),
            new McpTools.Groups.DisplaySettingsMcpToolGroup(
                sp.GetRequiredService<EcdisDisplayPanelViewModel>(),
                sp.GetRequiredService<ViewerSettingsService>(),
                displayCombinations,
                depthBasis,
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapViews>()),
            new McpTools.Groups.DiagnosticsMcpToolGroup(
                sp.GetRequiredService<IRenderActivityMonitor>(),
                perfHarness,
                settings,
                viewport,
                sp.GetRequiredService<EncDotNet.S100.Viewer.Diagnostics.LogBuffer>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapViews>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapSplitControllerAccessor>()),
            new McpTools.Groups.ShellMcpToolGroup(
                sp.GetRequiredService<IViewerUiControllerAccessor>(),
                sp.GetRequiredService<IAppScreenshotProvider>(),
                displayCombinations),
            new McpTools.Groups.ViewerStateMcpToolGroup(
                timeline,
                new ViewerDatasetStateController(
                    sp.GetRequiredService<DatasetsViewModel>(),
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapSplitControllerAccessor>(),
                    UiThread.InvokeAsync),
                new ViewerNotificationController(
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Notifications.INotificationService>(),
                    UiThread.InvokeAsync),
                new McpTools.OwnShipMcpServices(
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipPositionProvider>(),
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipHelm>(),
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipHelmState>(),
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>(),
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipRouteFollower>(),
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.IOwnShipVesselLink>(),
                    () => sp.GetRequiredService<ViewerSettingsService>().OwnShipOverlayEnabled,
                    shown => sp.GetRequiredService<ViewerSettingsService>().OwnShipOverlayEnabled = shown,
                    () => sp.GetService<IMapViewportNotifier>()?.Current,
                    () => sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipMapEditor>().Centre(),
                    () => sp.GetRequiredService<ViewerSettingsService>().OwnShipHandling,
                    UiThread.InvokeAsync,
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipSourceController>()),
                sp.GetRequiredService<Services.Liveness.LiveStatusService>()),
            new McpTools.Groups.LibraryMcpToolGroup(
                sp.GetRequiredService<ViewerLibraryController>(),
                new ViewerLibraryEditor(
                    sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>(),
                    sp.GetRequiredService<ViewerLibraryController>(),
                    new EncDotNet.S100.Mcp.Tools.Library.LibrarySourceAdder(
                        sp.GetRequiredService<EncDotNet.S100.Collections.Library.LibraryCatalogueReaders>(),
                        () => sp.GetRequiredService<Library.UserCatalogueStore>().Sources,
                        sp.GetRequiredService<EncDotNet.S100.Collections.KnownSources.CatalogueUrlRecognizer>(),
                        sp.GetRequiredService<TimeProvider>()),
                    UiThread.InvokeAsync,
                    new ViewerLibraryActions(
                        sp.GetRequiredService<Library.LibraryRows>(),
                        sp.GetRequiredService<ViewerLibraryController>(),
                        sp.GetRequiredService<Library.OpenLibraryItemsWorkflow>(),
                        sp.GetRequiredService<Library.DownloadLibraryItemsWorkflow>(),
                        sp.GetRequiredService<Library.ILibraryDownloader>(),
                        new EncDotNet.S100.Collections.Library.LibraryActivityTracker()),
                    sp.GetRequiredService<Library.LibrarySourceNames>()),
                sp.GetRequiredService<EncDotNet.S100.Collections.Secom.SecomServiceDirectory>(),
                sp.GetRequiredService<EncDotNet.S100.Collections.Secom.SecomServerTrust>(),
                new Services.Secom.SecomIdentityReferences(sp.GetRequiredService<Services.Secom.SecomIdentityStore>())),
            new McpTools.Groups.TidesMcpToolGroup(
                McpTools.Groups.TidesMcpToolGroup.FileSource(sp.GetRequiredService<ViewerDataPaths>()),
                sp.GetOperationalTime()),
            new McpTools.Groups.TideDisplayMcpToolGroup(
                sp.GetRequiredService<Services.Tides.TideStationsOverlay>(),
                sp.GetRequiredService<ViewerSettingsService>(),
                sp.GetRequiredService<Services.Depth.TidePredictionSourceService>(),
                sp.GetRequiredService<Services.Tides.TideStationListService>(),
                // Slice 7d: the stations are live feeds, subscribed to in the Library.
                (feedId, on) => sp.GetRequiredService<Services.Sources.LiveFeedLibrary>().SetSubscribed(feedId, on)),
            // Only with --mcp-test-hooks: set_test_clock and the ui_* tools are for scripted testing.
            new McpTools.Groups.TestHooksMcpToolGroup(
                settings,
                sp.GetRequiredService<EncDotNet.S100.Timing.AdjustableTimeProvider>(),
                settings.McpTestHooks ? ViewerUiAutomation.ForApplication() : null),
            new McpTools.Groups.NavigationalWarningsMcpToolGroup(
                sp.GetRequiredService<NavigationalWarningsViewModel>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.NavigationalWarningsService>(),
                sp.GetRequiredService<PickReportViewModel>()),
            // Fleets and their voyages (#2153, #2223), over the Vessels panel's services.
            new McpTools.Groups.FleetMcpToolGroup(
                new McpTools.Groups.ViewerFleetHost(
                    sp.GetRequiredService<Services.Voyages.VoyageBindingService>(),
                    sp.GetRequiredService<Services.Voyages.VoyageRiskService>(),
                    () => sp.GetRequiredService<Services.DynamicSources.Ais.AisLayerSession>().Current,
                    UiThread.InvokeAsync,
                    sp.GetRequiredService<Services.Voyages.IFleetAlertService>())),
            // The shore watch (#2051) and chart compliance (#2221), over the Watch panel's services.
            new McpTools.Groups.WatchMcpToolGroup(
                new McpTools.Groups.ViewerShoreWatch(
                    new McpTools.Groups.ViewerShoreWatchServices
                    {
                        Areas = sp.GetRequiredService<Services.Watch.WatchAreaState>(),
                        Workflow = sp.GetRequiredService<Services.Watch.WatchAreaWorkflow>(),
                        Features = sp.GetRequiredService<Services.Watch.ChartWatchFeatures>(),
                        Encounters = sp.GetRequiredService<Services.Watch.WatchEncounterService>(),
                        Reports = sp.GetRequiredService<Services.Watch.WatchReportingService>(),
                        Anchors = sp.GetRequiredService<Services.Watch.WatchAnchorService>(),
                        Ais = sp.GetRequiredService<Services.DynamicSources.Ais.AisLayerSession>(),
                        Time = sp.GetOperationalTime(),
                    },
                    UiThread.InvokeAsync),
                new McpTools.Groups.ViewerVesselTagging(
                    sp.GetRequiredService<Services.DynamicSources.Ais.VesselTagState>(),
                    UiThread.InvokeAsync),
                new McpTools.Groups.ViewerComplianceHost(
                    sp.GetRequiredService<ViewerDatasetCatalog>(),
                    sp.GetRequiredService<Services.DynamicSources.Ais.AisLayerSession>(),
                    sp.GetRequiredService<Services.DynamicSources.Ais.FleetState>(),
                    sp.GetRequiredService<Services.Watch.WatchAreaState>(),
                    sp.GetOperationalTime(),
                    sp.GetRequiredService<Services.Watch.IWatchCompliance>(),
                    sp.GetRequiredService<Services.ViewerSettingsService>(),
                    UiThread.InvokeAsync)),
            new McpTools.Groups.SonarMcpToolGroup(
                new McpTools.Groups.ViewerLiveSonar(
                    sp.GetRequiredService<Services.Sonar.SonarService>(),
                    sp.GetOperationalTime(),
                    () => sp.GetRequiredService<EncDotNet.S100.Datasets.Pipelines.Navigation.RouteCheckSourceCache>().TidePredictions?.Retrieved)),
            new McpTools.Groups.RouteMcpToolGroup(
                routes,
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RouteExchangeService>(),
                sp.GetRequiredService<ClearanceViewModel>(),
                // #1628: waypoint edits report the water as sample reads it.
                new McpTools.WaypointWater(new EncDotNet.S100.Mcp.Tools.SampleTool(
                    sp.GetRequiredService<ViewerDatasetCatalog>(),
                    new EncDotNet.S100.Crs.ProjNet.ProjNetCrsTransformFactory(),
                    sp.GetRequiredService<EncDotNet.S100.Datasets.Pipelines.Navigation.RouteCheckSourceCache>(),
                    sp.GetOperationalTime()))),
            new McpTools.Groups.PassageCheckMcpToolGroup(
                routes,
                passageCheck,
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.RouteFindingsService>(),
                depthBasis,
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.FollowPassageService>(),
                timeline),
            new McpTools.Groups.LegendMcpToolGroup(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Legends.LegendService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Legends.PositionLegendService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.ViewModels.Legends.LegendViewModel>(),
                sp.GetRequiredService<IViewerUiControllerAccessor>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Legends.LegendFindService>(),
                depthBasis,
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapViews>()),
            new McpTools.Groups.ChartReferenceMcpToolGroup(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ChartReferenceService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ReferenceNavigator>()),
            new McpTools.Groups.CataloguesMcpToolGroup(
                sp.GetRequiredService<CatalogueRegistry>(),
                sp.GetRequiredService<CatalogueRedrawCoordinator>()),
            new McpTools.Groups.MeasuringMcpToolGroup(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MeasureSession>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.ViewModels.MeasureCardViewModel>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Tools.RangeBearingState>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.CrossSections.CrossSectionService>(),
                settings),
        ];
    }

    // Opens Settings > Chart at a display setting's switch (R11, #1680): from a
    // reason in Why this symbol, or the Reference tab's Change in Display settings.
    private static void ShowChartSetting(IServiceProvider services, string code)
    {
        services.GetRequiredService<ShellLayoutViewModel>().SelectTab("Settings");
        services.GetRequiredService<SettingsViewModel>().ShowSetting(SettingsCategory.Chart, code);
    }

    internal static IServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();

        // Resolved on-disk locations for this run (settings + caches),
        // honouring --data-dir / S100_DATA_DIR (and --settings for the
        // settings file). A single shared instance drives the settings
        // file, the disk caches, the logs, and the crash-marker directory.
        var dataPaths = ViewerDataPaths.Resolve(StartupOptions);
        services.AddSingleton(dataPaths);

        // The content stores every disk cache lives in, under one byte budget
        // (map rendering slice 11). The tile kind's share is the tile-cache
        // size setting (an environment variable wins), read once: a change
        // applies on the next start, as before.
        services.AddSingleton(sp =>
        {
            var options = EncDotNet.S100.Rendering.Engine.ChartEngine.Options;
            if (sp.GetRequiredService<ViewerSettings>().TileDiskMb is { } tileDiskMb)
            {
                options.TileDiskMb = tileDiskMb;
            }

            return new Services.Caching.ViewerContentStores(dataPaths, (long)(options.TileDiskMb * 1024 * 1024));
        });

        // OpenTelemetry tracing/metrics/logging — opt-in via OTEL_* env vars.
        // CLI --log-file / --verbose add a file sink and lower the log
        // floor for agent runs. Rolling logs under the data directory are
        // always on, except for ephemeral automation runs.
        services.AddS100Observability(
            logFilePath: StartupOptions?.LogFile,
            verbose: StartupOptions?.Verbose ?? false,
            rollingLogDirectory: StartupOptions?.Ephemeral == true ? null : dataPaths.LogsDirectory,
            crashMarkerDirectory: dataPaths.CrashMarkersDirectory);

        // Persisted user settings, with any command-line overrides
        // (settings path / --ephemeral / MCP / palette / display
        // category) layered on top for this run only.
        services.AddSingleton<ViewerSettings>(sp =>
            StartupSettingsFactory.Create(StartupOptions, sp.GetRequiredService<ViewerDataPaths>()));

        // Shared application-level state
        // The manager builds each product's effective catalogue (its portrayal
        // workarounds' overlays applied), which the ECDIS panel, text toolbar
        // and Chart reference list viewing groups and display modes from (#2117).
        services.AddSingleton(_ => new PortrayalCatalogueManager(ProductRegistry.Default.ResolveEffectiveCatalogueAsync));

        // Dataset collections (issue #655): indexed metadata of local folders,
        // exchange sets, online feeds and S-128 catalogues, never the data.
        services.AddSingleton(sp => new EncDotNet.S100.Collections.Indexing.NoaaEncFeedIndexer(
            new System.Net.Http.HttpClient(EncDotNet.S100.Collections.Net.HardenedTls.CreateHandler()) { Timeout = TimeSpan.FromMinutes(2) },
            sp.GetRequiredService<ViewerDataPaths>().CollectionFeedCacheDirectory));
        services.AddSingleton(sp => new EncDotNet.S100.Collections.Indexing.UsaceIencFeedIndexer(
            new System.Net.Http.HttpClient(EncDotNet.S100.Collections.Net.HardenedTls.CreateHandler()) { Timeout = TimeSpan.FromMinutes(2) },
            sp.GetRequiredService<ViewerDataPaths>().CollectionFeedCacheDirectory));
        services.AddSingleton(sp => new EncDotNet.S100.Collections.Indexing.S100FeedIndexer(
            new System.Net.Http.HttpClient(EncDotNet.S100.Collections.Net.HardenedTls.CreateHandler()) { Timeout = TimeSpan.FromMinutes(2) },
            sp.GetRequiredService<ViewerDataPaths>().CollectionFeedCacheDirectory));
        // Remote S-100 exchange catalogues, e.g. NOAA's S-102 on AWS (issue #685).
        services.AddSingleton(sp => new EncDotNet.S100.Collections.Indexing.S100CatalogueFeedIndexer(
            new System.Net.Http.HttpClient(EncDotNet.S100.Collections.Net.HardenedTls.CreateHandler()) { Timeout = TimeSpan.FromMinutes(2) },
            sp.GetRequiredService<ViewerDataPaths>().CollectionFeedCacheDirectory));
        // S-100 forecast feeds, e.g. NOAA's S-111 on AWS (issue #685).
        services.AddSingleton(sp => new EncDotNet.S100.Collections.Indexing.S100ForecastFeedIndexer(
            new System.Net.Http.HttpClient(EncDotNet.S100.Collections.Net.HardenedTls.CreateHandler()) { Timeout = TimeSpan.FromMinutes(2) },
            sp.GetRequiredService<ViewerDataPaths>().CollectionFeedCacheDirectory));
        // Weather services (#1075): NOMADS, NOAA's GFS on AWS, api.weather.gov alerts and ERDDAP.
        // The NWS API asks clients to identify themselves: SoundCharts and the project's address, no personal contact.
        services.AddSingleton(sp =>
        {
            var http = new System.Net.Http.HttpClient(EncDotNet.S100.Collections.Net.HardenedTls.CreateHandler()) { Timeout = TimeSpan.FromMinutes(2) };
            http.DefaultRequestHeaders.UserAgent.TryParseAdd(WeatherUserAgent);
            return new EncDotNet.S100.Collections.Weather.WeatherFeedIndexer(
                http, sp.GetRequiredService<ViewerDataPaths>().DownloadsDirectory, sp.GetRequiredService<TimeProvider>());
        });
        services.AddSingleton(sp =>
        {
            // Community lists index downloaded packages' cells from the downloads folder.
            var paths = sp.GetRequiredService<ViewerDataPaths>();
            var metadata = sp.GetRequiredService<IDatasetMetadataReader>();
            return new EncDotNet.S100.Collections.Indexing.ChartCatalogsFeedIndexer(
                new System.Net.Http.HttpClient(EncDotNet.S100.Collections.Net.HardenedTls.CreateHandler()) { Timeout = TimeSpan.FromMinutes(2) },
                paths.CollectionFeedCacheDirectory,
                paths.DownloadsDirectory,
                (path, _) => metadata.TryRead(path));
        });
        // SECOM requests trust MCP-issued server certificates (#829); every
        // SECOM client below gets a handler from this one validator, and no
        // other client does.
        // Revocation of MCP-issued certificates (#833): CRLs are fetched over
        // plain HTTP and kept with the feed cache; signers and servers share them.
        services.AddSingleton(sp => new EncDotNet.S100.Collections.Secom.SecomRevocation(
            new System.Net.Http.HttpClient(EncDotNet.S100.Collections.Net.HardenedTls.CreateHandler()),
            sp.GetRequiredService<ViewerDataPaths>().CollectionFeedCacheDirectory));
        // Keys & certificates (#845): private keys of imported MCP identities
        // live in the platform key store; a run whose settings are not saved
        // keeps them in memory, so nothing outlives it.
        services.AddSingleton<Services.Secom.ISecomKeyStore>(sp => sp.GetRequiredService<ViewerSettings>().IsReadOnly
            ? new Services.Secom.InMemorySecomKeyStore()
            : new Services.Secom.PlatformSecomKeyStore());
        services.AddSingleton(sp =>
        {
            var settings = sp.GetRequiredService<ViewerSettings>();
            var logger = sp.GetService<ILogger<App>>();
            // --secom-identity overrides the stored identity for this run (#832, #845 H2).
            EncDotNet.S100.Collections.Secom.SecomClientIdentity? commandLine = null;
            if (StartupOptions?.SecomIdentity is { Length: > 0 } identityPath)
            {
                try
                {
                    commandLine = EncDotNet.S100.Collections.Secom.SecomClientIdentity.Load(
                        identityPath, Environment.GetEnvironmentVariable(SecomIdentityPasswordVariable));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    logger?.LogError(ex, "The SECOM identity {Path} could not be loaded", identityPath);
                }
            }

            return new Services.Secom.SecomCredentials(
                settings,
                sp.GetRequiredService<EncDotNet.S100.Collections.Secom.SecomRevocation>(),
                sp.GetRequiredService<Services.Secom.ISecomKeyStore>(),
                commandLine,
                logger);
        });
        services.AddSingleton(sp => sp.GetRequiredService<Services.Secom.SecomCredentials>().Trust);
        services.AddSingleton(sp => sp.GetRequiredService<Services.Secom.SecomCredentials>().Identities);
        services.AddSingleton(sp => sp.GetRequiredService<Services.Secom.SecomCredentials>().Authorities);
        services.AddSingleton(sp => new Services.SchemeAdministratorStore(sp.GetRequiredService<ViewerSettings>()));
        services.AddSingleton<EncDotNet.S100.Viewer.Services.IRouteDialogs>(sp => new EncDotNet.S100.Viewer.Services.RouteDialogs(
            sp.GetRequiredService<ShadUI.DialogManager>(),
            sp.GetRequiredService<IFileDialogService>(),
            sp.GetRequiredService<ViewerSettings>().McpTestHooks
                ? (Func<string?>)(static () => Environment.GetEnvironmentVariable(EncDotNet.S100.Viewer.Services.Secom.KeysDialogs.TestPickVariable))
                : null,
            sp.GetRequiredService<ViewerSettings>().McpTestHooks
                ? (Func<string?>)(static () => Environment.GetEnvironmentVariable(EncDotNet.S100.Viewer.Services.RouteDialogs.TestSaveVariable))
                : null));
        services.AddSingleton<ViewModels.Keys.IKeysDialogs>(sp => new Services.Secom.KeysDialogs(
            sp.GetRequiredService<ShadUI.DialogManager>(),
            sp.GetRequiredService<IFileDialogService>(),
            sp.GetRequiredService<ViewerSettings>().McpTestHooks
                ? (Func<string?>)(static () => Environment.GetEnvironmentVariable(EncDotNet.S100.Viewer.Services.Secom.KeysDialogs.TestPickVariable))
                : null));
        services.AddSingleton(sp => new ViewModels.Keys.KeysAndCertificatesViewModel(
            sp.GetRequiredService<Services.Secom.SecomIdentityStore>(),
            sp.GetRequiredService<Services.Secom.TrustedAuthorityStore>(),
            sp.GetRequiredService<ViewModels.Keys.IKeysDialogs>(),
            sp.GetRequiredService<TimeProvider>(),
            UiThread.Post,
            sp.GetRequiredService<Services.SchemeAdministratorStore>(),
            new ViewModels.Keys.ProtectedDataTabViewModel(
                sp.GetRequiredService<Services.ProtectedData.ProtectedDataKeyring>(),
                sp.GetRequiredService<Services.ProtectedData.InstalledPermitStore>(),
                sp.GetRequiredService<Services.SchemeAdministratorStore>(),
                sp.GetRequiredService<ViewModels.Keys.IKeysDialogs>(),
                sp.GetRequiredService<TimeProvider>(),
                UiThread.Post,
                // Through the navigator: a permit can be dropped on the map while Settings is closed.
                () => sp.GetRequiredService<Services.Secom.KeysNavigator>().Open(ViewModels.Keys.KeysTab.SchemeAdministrators),
                sp.GetRequiredService<IUrlOpener>())));
        services.AddSingleton(sp =>
        {
            // SECOM services (issue #804): objects get bounds once downloaded.
            var paths = sp.GetRequiredService<ViewerDataPaths>();
            var metadata = sp.GetRequiredService<IDatasetMetadataReader>();
            var trust = sp.GetRequiredService<EncDotNet.S100.Collections.Secom.SecomServerTrust>();
            return new EncDotNet.S100.Collections.Indexing.SecomSourceIndexer(
                new System.Net.Http.HttpClient(trust.CreateHandler()) { Timeout = TimeSpan.FromMinutes(2) },
                paths.CollectionFeedCacheDirectory,
                paths.DownloadsDirectory,
                (path, _) => metadata.TryRead(path))
            {
                Revocation = sp.GetRequiredService<EncDotNet.S100.Collections.Secom.SecomRevocation>(),
                // Each source presents, and signs SECOM 2.0 requests with, its own identity (#838, #883).
                Trust = trust,
            };
        });
        services.AddSingleton(sp =>
        {
            var metadata = sp.GetRequiredService<IDatasetMetadataReader>();
            return EncDotNet.S100.Collections.Indexing.CollectionIndexer.CreateDefault(
                probe: (path, _) => metadata.TryRead(path),
                feeds:
                [
                    sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.NoaaEncFeedIndexer>(),
                    sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.UsaceIencFeedIndexer>(),
                    sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.ChartCatalogsFeedIndexer>(),
                    sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.S100FeedIndexer>(),
                    sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.S100CatalogueFeedIndexer>(),
                    sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.S100ForecastFeedIndexer>(),
                    sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.SecomSourceIndexer>(),
                    sp.GetRequiredService<EncDotNet.S100.Collections.Weather.WeatherFeedIndexer>(),
                    new EncDotNet.S100.Collections.Indexing.LiveFeedIndexer(),
                ]);
        });
        services.AddSingleton(sp =>
        {
            var paths = sp.GetRequiredService<ViewerDataPaths>();
            return new EncDotNet.S100.Collections.Library.CollectionLibrary(
                sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.CollectionIndexer>(),
                new EncDotNet.S100.Collections.Library.CollectionLibraryOptions(paths.CollectionsFilePath, paths.CollectionIndexCacheDirectory)
                {
                    ReadOnly = sp.GetRequiredService<ViewerSettings>().IsReadOnly,
                    SessionCollectionName = EncDotNet.S100.Viewer.Resources.Strings.Library_SessionCollectionName,
                },
                sp.GetService<Microsoft.Extensions.Logging.ILogger<EncDotNet.S100.Collections.Library.CollectionLibrary>>());
        });
        services.AddSingleton<Library.UserCatalogueStore>();
        services.AddSingleton<Func<Uri, CancellationToken, Task<EncDotNet.S100.Collections.KnownSources.CatalogueProbe>>>(sp =>
        {
            // Recognises catalogues the user adds by URL (issue #670); SECOM is asked through the SECOM client.
            var http = new System.Net.Http.HttpClient(EncDotNet.S100.Collections.Net.HardenedTls.CreateHandler()) { Timeout = TimeSpan.FromSeconds(30) };
            var secom = new System.Net.Http.HttpClient(sp.GetRequiredService<EncDotNet.S100.Collections.Secom.SecomServerTrust>().CreateHandler())
            {
                Timeout = TimeSpan.FromSeconds(30),
            };
            return (uri, ct) => EncDotNet.S100.Collections.KnownSources.CatalogueFormatDetector.ProbeAsync(http, uri, secom, ct);
        });
        services.AddSingleton<Library.ILibraryDownloader>(sp =>
        {
            // One managed folder per provider, chosen by download host, unless
            // the item names its own (community lists: one per list).
            var downloads = sp.GetRequiredService<ViewerDataPaths>().DownloadsDirectory;
            var http = new System.Net.Http.HttpClient(EncDotNet.S100.Collections.Net.HardenedTls.CreateHandler()) { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.TryParseAdd(WeatherUserAgent);
            var trust = sp.GetRequiredService<EncDotNet.S100.Collections.Secom.SecomServerTrust>();
            var secom = new System.Net.Http.HttpClient(trust.CreateHandler())
            {
                Timeout = TimeSpan.FromMinutes(10),
            };
            return new Library.LibraryDownloadService(
                new EncDotNet.S100.Collections.Library.LibraryDownloads(
                    EncDotNet.S100.Collections.Library.LibraryDownloads.ManagedFolders(
                        // Signers are judged against the anchors the user chose (#845); each object
                        // presents its source's identity (#883).
                        http, downloads, secom, sp.GetRequiredService<EncDotNet.S100.Collections.Secom.SecomRevocation>(), trust))
                {
                    Logger = sp.GetService<ILogger<EncDotNet.S100.Collections.Library.LibraryDownloads>>(),
                },
                sp.GetService<Services.Notifications.INotificationService>());
        });
        services.AddSingleton(sp =>
        {
            // Synced SECOM sources keep every listed object downloaded (#807);
            // a copy open in the Datasets panel is not pruned.
            var datasets = sp.GetRequiredService<DatasetsViewModel>();
            bool IsOpen(string folder)
            {
                var prefix = folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                return Avalonia.Threading.Dispatcher.UIThread.Invoke(() => datasets.Entries.Any(e =>
                    e.FilePath.StartsWith(prefix, StringComparison.Ordinal)
                    || string.Equals(e.FilePath, folder, StringComparison.Ordinal)));
            }

            return new EncDotNet.S100.Collections.Library.LibrarySync(
                sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>(),
                ((Library.LibraryDownloadService)sp.GetRequiredService<Library.ILibraryDownloader>()).Downloads,
                new EncDotNet.S100.Collections.Library.LibrarySyncOptions { IsInUse = IsOpen },
                sp.GetService<Microsoft.Extensions.Logging.ILogger<EncDotNet.S100.Collections.Library.LibrarySync>>());
        });
        services.AddSingleton(sp => new Library.LibraryShowOnMapService(
            // Sources shown on the map keep their datasets loading as you pan (#809).
            sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>(),
            (Library.LibraryLoadService)sp.GetRequiredService<Library.ILibraryLoader>(),
            sp.GetRequiredService<Library.ILibraryDownloader>(),
            sp.GetRequiredService<Library.LibrarySourceNames>().Of,
            sp.GetRequiredService<EncDotNet.S100.Collections.Library.LibrarySync>(),
            UiThread.Post));
        services.AddSingleton<Library.ILibraryLoader>(sp => new Library.LibraryLoadService(
            sp.GetRequiredService<IExchangeSetService>(),
            sp.GetRequiredService<DatasetsViewModel>(),
            sp.GetService<Services.Notifications.INotificationService>()));
        // Reads online catalogues for the Add-to-Library dialog and the Library tools (#792).
        services.AddSingleton(sp =>
        {
            var feeds = sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.NoaaEncFeedIndexer>();
            var usace = sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.UsaceIencFeedIndexer>();
            var community = sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.ChartCatalogsFeedIndexer>();
            var s100Feeds = sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.S100FeedIndexer>();
            var s100Catalogues = sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.S100CatalogueFeedIndexer>();
            var forecasts = sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.S100ForecastFeedIndexer>();
            var secom = sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.SecomSourceIndexer>();
            var weather = sp.GetRequiredService<EncDotNet.S100.Collections.Weather.WeatherFeedIndexer>();
            return new EncDotNet.S100.Collections.Library.LibraryCatalogueReaders
            {
                NoaaEnc = (uri, ct) => feeds.GetCatalogAsync(uri, cancellationToken: ct),
                UsaceIenc = (uri, ct) => usace.GetCatalogAsync(uri, cancellationToken: ct),
                CommunityList = (uri, ct) => community.GetCatalogAsync(uri, cancellationToken: ct),
                S100Feed = (uri, ct) => s100Feeds.GetFeedAsync(uri, cancellationToken: ct),
                S100Catalogue = (uri, ct) => s100Catalogues.GetCatalogueAsync(uri, cancellationToken: ct),
                ListS100Folders = (catalogue, folders, ct) => s100Catalogues.ListAsync(catalogue, folders, ct),
                ForecastModels = (uri, models, ct) => forecasts.GetModelsAsync(uri, models, ct),
                Secom = (uri, area, identity, ct) => secom.DescribeAsync(uri, area, identity, ct),
                CurrentMapView = () => MapViewOf(sp.GetService<IMapViewportNotifier>()?.Current),
                Weather = (source, ct) => weather.DescribeAsync(source, ct),
                MarineZones = area => EncDotNet.S100.Datasets.Cap.MarineZoneLayer.Default.CodesIn(area.South, area.West, area.North, area.East),
            };
        });
        services.AddTransient(sp => new AddToLibraryDialogViewModel(
            sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>(),
            sp.GetRequiredService<EncDotNet.S100.Collections.Library.LibraryCatalogueReaders>(),
            sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<Func<AddToLibraryDialogViewModel>>(sp => sp.GetRequiredService<AddToLibraryDialogViewModel>);
        services.AddTransient(sp => new CatalogueDirectoryDialogViewModel(
            EncDotNet.S100.Collections.KnownSources.KnownCatalogueSources.All,
            sp.GetRequiredService<IUrlOpener>(),
            sp.GetRequiredService<Library.AddCatalogueByUrlWorkflow>(),
            sp.GetRequiredService<EncDotNet.S100.Collections.Secom.SecomServiceDirectory>(),
            sp.GetRequiredService<CatalogueDirectorySession>()));
        // Recognises a catalogue URL, for the directory's Add by URL and MCP add_library_source (#1399).
        services.AddSingleton(sp => new EncDotNet.S100.Collections.KnownSources.CatalogueUrlRecognizer(
            sp.GetRequiredService<Func<Uri, CancellationToken, Task<EncDotNet.S100.Collections.KnownSources.CatalogueProbe>>>()));
        services.AddSingleton(sp => new Library.AddCatalogueByUrlWorkflow(
            sp.GetRequiredService<EncDotNet.S100.Collections.KnownSources.CatalogueUrlRecognizer>(),
            sp.GetRequiredService<Library.UserCatalogueStore>()));
        // The registry's S-100 services, for the directory and MCP list_secom_services (#1399).
        services.AddSingleton(sp => new EncDotNet.S100.Collections.Secom.SecomServiceDirectory(
            sp.GetRequiredService<EncDotNet.S100.Collections.Secom.SecomRegistry>()));
        // The directory's last source and category, for the app's lifetime (Q5).
        services.AddSingleton<CatalogueDirectorySession>();
        // SECOM services from the MCP service registry (#822), cached with the feeds.
        services.AddSingleton(sp =>
        {
            var trust = sp.GetRequiredService<EncDotNet.S100.Collections.Secom.SecomServerTrust>();
            return new EncDotNet.S100.Collections.Secom.SecomRegistry(
                new System.Net.Http.HttpClient(trust.CreateHandler()) { Timeout = TimeSpan.FromSeconds(20) },
                sp.GetRequiredService<ViewerDataPaths>().CollectionFeedCacheDirectory,
                serverTrust: trust);
        });
        // The identities SECOM sources choose from (#883).
        services.AddSingleton(sp => new Services.Secom.SecomIdentityDirectory(
            sp.GetRequiredService<Services.Secom.SecomIdentityStore>(), sp.GetRequiredService<TimeProvider>()));
        services.AddTransient(sp => new AddOnlineCatalogueWizardViewModel(
            sp.GetRequiredService<CatalogueDirectoryDialogViewModel>(),
            sp.GetRequiredService<Func<AddToLibraryDialogViewModel>>(),
            sp.GetRequiredService<Services.Secom.KeysNavigator>().Open,
            // A SECOM service's Connection step: its identity, probed with each choice (#883).
            (source, openKeys) => new ViewModels.Secom.SecomConnectionStepViewModel(
                source,
                sp.GetRequiredService<Services.Secom.SecomIdentityDirectory>(),
                (uri, identity, ct) => sp.GetRequiredService<EncDotNet.S100.Collections.Secom.SecomRegistry>().ProbeAsync(uri, identity, ct),
                openKeys)));
        // The way from a SECOM certificate problem to Settings → Keys & certificates (#880).
        services.AddSingleton(sp => new Services.Secom.KeysNavigator(
            () => sp.GetRequiredService<ViewModels.Keys.KeysAndCertificatesViewModel>(),
            () => sp.GetRequiredService<SettingsViewModel>(),
            () => sp.GetRequiredService<ShellLayoutViewModel>()));
        // Reads SECOM sources again when the identity or trusted authorities change (#880).
        services.AddSingleton(sp => new EncDotNet.S100.Collections.Library.SecomTrustRefresh(
            sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>(),
            sp.GetRequiredService<EncDotNet.S100.Collections.Secom.SecomServerTrust>()));
        services.AddSingleton<Func<AddOnlineCatalogueWizardViewModel>>(sp => sp.GetRequiredService<AddOnlineCatalogueWizardViewModel>);
        services.AddTransient(sp => new SharedFeedDialogViewModel(
            sp.GetRequiredService<Func<Uri, CancellationToken, Task<EncDotNet.S100.Collections.KnownSources.CatalogueProbe>>>()));
        services.AddSingleton<Func<SharedFeedDialogViewModel>>(sp => sp.GetRequiredService<SharedFeedDialogViewModel>);
        services.AddSingleton<ILibraryImporter>(sp => new LibraryImportCoordinator(
            sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>(),
            sp.GetRequiredService<IFileDialogService>(),
            sp.GetRequiredService<ShadUI.DialogManager>(),
            sp.GetRequiredService<Func<AddToLibraryDialogViewModel>>(),
            sp.GetRequiredService<Func<AddOnlineCatalogueWizardViewModel>>(),
            sp.GetRequiredService<Func<SharedFeedDialogViewModel>>(),
            sp.GetService<IViewerUiControllerAccessor>(),
            sp.GetService<Services.Notifications.INotificationService>()));

        // Catalogues (design note catalogue-panels.md D7): the registry owns
        // which feature and portrayal catalogue each product uses (command
        // line > custom > built-in) and applies them to the two managers,
        // whose parse caches survive across factory rebuilds. The feature
        // catalogue manager is the registry's, so bundled catalogues are
        // registered before anything reads it.
        services.AddSingleton(sp => new CatalogueRegistry(
            sp.GetRequiredService<ViewerSettings>(),
            new EncDotNet.S100.Features.FeatureCatalogueManager(),
            sp.GetRequiredService<PortrayalCatalogueManager>(),
            sp.GetService<Microsoft.Extensions.Logging.ILogger<CatalogueRegistry>>()));
        services.AddSingleton(sp => sp.GetRequiredService<CatalogueRegistry>().FeatureCatalogues);
        // A catalogue change redraws the loaded datasets of that product (A5).
        services.AddSingleton(sp =>
        {
            var datasets = sp.GetRequiredService<DatasetsViewModel>();
            return new CatalogueRedrawCoordinator(
                sp.GetRequiredService<CatalogueRegistry>(),
                () => datasets.Entries,
                sp.GetRequiredService<IDatasetLoaderService>(),
                sp.GetService<Microsoft.Extensions.Logging.ILogger<CatalogueRedrawCoordinator>>());
        });
        services.AddSingleton<EncDotNet.S100.Datasets.Pipelines.Interoperability.IInteroperabilityAuthorityProvider>(sp =>
            new EncDotNet.S100.Datasets.Pipelines.Interoperability.InteroperabilityAuthorityProvider(
                new EncDotNet.S100.Datasets.Pipelines.Interoperability.InteroperabilityAuthority(
                    EncDotNet.S100.Datasets.Pipelines.ProductRegistry.Default.DisplayPlanes)));
        services.AddSingleton<EncDotNet.S100.Datasets.Pipelines.Interoperability.IDisplayPlaneAuthorityProvider>(
            _ => new EncDotNet.S100.Datasets.Pipelines.Interoperability.DisplayPlaneAuthorityProvider());
        services.AddSingleton(sp =>
        {
            // One process-wide disk cache shared by every S-101 processor so the
            // cold first open of a previously-seen cell skips the multi-second
            // NetTopologySuite pattern-fill clip, even across restarts. The clip
            // geometry is palette-independent and the cache key is content-hash +
            // FormatVersion stamped, so persisted entries auto-invalidate.
            return new EncDotNet.S100.Rendering.Engine.DiskPatternClipCache(
                sp.GetRequiredService<Services.Caching.ViewerContentStores>().PatternClips);
        });
        services.AddSingleton<EncDotNet.S100.Rendering.Engine.IPatternClipCache>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Rendering.Engine.DiskPatternClipCache>());
        services.AddSingleton(sp =>
        {
            // One process-wide disk cache shared by every S-101 and S-57 processor so a
            // fresh open of a previously-portrayed cell skips the multi-second
            // Part 9A Lua run, even across restarts. The cache key is
            // the portrayal-content hash (dataset bytes + FC/PC content +
            // pipeline / Lua engine assemblies) so persisted entries auto-invalidate
            // when anything affecting the instruction list changes.
            return new EncDotNet.S100.Pipelines.Vector.Caching.DiskPortrayalInstructionCache(
                sp.GetRequiredService<Services.Caching.ViewerContentStores>().Portrayal);
        });
        services.AddSingleton<EncDotNet.S100.Pipelines.Vector.Caching.IPortrayalInstructionCache>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Pipelines.Vector.Caching.DiskPortrayalInstructionCache>());
        services.AddSingleton(sp =>
            // Cell scenes on disk (map rendering slice 11): a warm cell draws
            // from the scene an earlier session stored before it is parsed.
            new EncDotNet.S100.Renderers.Mapsui.CellSceneStore(
                sp.GetRequiredService<Services.Caching.ViewerContentStores>().Scenes));
        services.AddSingleton<EncDotNet.S100.Core.Metadata.IDatasetMetadataCache>(sp =>
        {
            // One process-wide disk cache of per-dataset "peek" metadata so a
            // previously-probed dataset (e.g. framing a loose-cell folder) costs
            // zero parse on a later session. Entries key on the source file's
            // mtime + size, so editing or replacing a dataset auto-invalidates.
            return new EncDotNet.S100.Core.Metadata.DiskDatasetMetadataCache(
                sp.GetRequiredService<Services.Caching.ViewerContentStores>().Metadata);
        });
        services.AddSingleton<IDatasetMetadataReader>(sp =>
            new CachingDatasetMetadataReader(
                sp.GetRequiredService<EncDotNet.S100.Core.Metadata.IDatasetMetadataCache>(),
                ProductRegistry.Default));
        services.AddSingleton<Services.Caching.IS57CatalogCache>(sp =>
        {
            // Cross-session cache of an S-57 exchange set's base-cell
            // descriptor list, keyed by the CATALOG.031 file's mtime + size,
            // so a large set re-opens (and feeds lazy registration) without
            // re-parsing the binary ISO 8211 catalogue. Descriptors are tiny,
            // so a modest cap holds many sets.
            return new Services.Caching.DiskS57CatalogCache(
                sp.GetRequiredService<Services.Caching.ViewerContentStores>().S57Catalogs);
        });
        services.AddSingleton<EncDotNet.S100.Datasets.Pipelines.DatasetPipelineFactory>(sp =>
            new EncDotNet.S100.Datasets.Pipelines.DatasetPipelineFactory(
                sp.GetRequiredService<PortrayalCatalogueManager>(),
                ViewerLuaEngine.Create(sp.GetRequiredService<ViewerSettings>().ResolveLuaEngine()),
                new EncDotNet.S100.Crs.ProjNet.ProjNetCrsTransformFactory(),
                sp.GetRequiredService<EncDotNet.S100.Features.FeatureCatalogueManager>(),
                sp.GetRequiredService<EncDotNet.S100.Datasets.Pipelines.Interoperability.IDisplayPlaneAuthorityProvider>(),
                sp.GetRequiredService<EncDotNet.S100.Pipelines.Vector.Caching.IPortrayalInstructionCache>(),
                catalogueEditions: sp.GetRequiredService<CatalogueRegistry>().Editions));

        // Background portrayal of load-as-you-pan cells into the portrayal cache
        // (#1266). Its own pipeline factory shares the catalogue managers and the
        // disk cache (wrapped to learn each cell's keys) but has its own Lua
        // engine, so it never shares Lua state with a load on the map.
        services.AddSingleton(sp =>
            new EncDotNet.S100.Viewer.Services.LazyLoading.PortrayalWarmRecorder(
                sp.GetRequiredService<EncDotNet.S100.Pipelines.Vector.Caching.DiskPortrayalInstructionCache>(),
                sp.GetRequiredService<EncDotNet.S100.Rendering.Engine.DiskPatternClipCache>()));
        services.AddSingleton(sp =>
        {
            var recorder = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.LazyLoading.PortrayalWarmRecorder>();
            var factory = new EncDotNet.S100.Datasets.Pipelines.DatasetPipelineFactory(
                sp.GetRequiredService<PortrayalCatalogueManager>(),
                ViewerLuaEngine.Create(sp.GetRequiredService<ViewerSettings>().ResolveLuaEngine()),
                new EncDotNet.S100.Crs.ProjNet.ProjNetCrsTransformFactory(),
                sp.GetRequiredService<EncDotNet.S100.Features.FeatureCatalogueManager>(),
                sp.GetRequiredService<EncDotNet.S100.Datasets.Pipelines.Interoperability.IDisplayPlaneAuthorityProvider>(),
                recorder.InstructionCache,
                catalogueEditions: sp.GetRequiredService<CatalogueRegistry>().Editions);
            var renderer = new EncDotNet.S100.Renderers.Mapsui.MapsuiDatasetRenderer(
                new EncDotNet.S100.Crs.ProjNet.ProjNetCrsTransformFactory(),
                recorder.PatternClipCache);
            var projection = sp.GetRequiredService<MapPresentationStateProjection>();
            return new EncDotNet.S100.Viewer.Services.LazyLoading.ExchangeSetCellPortrayer(
                factory, renderer, recorder, projection.CreateSnapshot);
        });
        services.AddSingleton(sp =>
        {
            var datasets = sp.GetRequiredService<DatasetsViewModel>();
            var settings = sp.GetRequiredService<ViewerSettings>();
            var cache = sp.GetRequiredService<EncDotNet.S100.Pipelines.Vector.Caching.DiskPortrayalInstructionCache>();
            var clips = sp.GetRequiredService<EncDotNet.S100.Rendering.Engine.DiskPatternClipCache>();
            var recorder = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.LazyLoading.PortrayalWarmRecorder>();
            var portrayer = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.LazyLoading.ExchangeSetCellPortrayer>();
            // Every map's viewport (#1730): any map moving counts as busy, and
            // cells near any map warm first.
            var viewports = sp.GetRequiredService<IMapViewportSet>();
            var projection = sp.GetRequiredService<MapPresentationStateProjection>();
            var paths = sp.GetRequiredService<ViewerDataPaths>();
            var viewMoves = new EncDotNet.S100.Viewer.Services.LazyLoading.ViewportActivity(
                viewports, sp.GetRequiredService<TimeProvider>());
            var options = EncDotNet.S100.Viewer.Services.LazyLoading.PortrayalWarmOptions.Default;
            var prewarmOverride = sp.GetRequiredService<McpTools.PortrayalPrewarmOverride>();
            return new EncDotNet.S100.Viewer.Services.LazyLoading.PortrayalCacheWarmer(
                candidates: () => datasets.Entries.Where(e => e.IsDeferred && e.IsFromExchangeSet).ToList(),
                portrayAsync: portrayer.PortrayAsync,
                // Busy while the map loads, draws or moves: a pan over tiles
                // already drawn does neither of the first two.
                isBusy: () => EncDotNet.S100.Rendering.Engine.S100VectorTileRenderer.HasVisibleTileWork
                    || viewMoves.MovedWithin(options.QuietPeriod)
                    || datasets.Entries.Any(e => e.IsLoading),
                views: () => viewports.Current,
                // The perf harness can switch it off for a session (portrayal_prewarm).
                isEnabled: () => prewarmOverride.Enabled ?? settings.PortrayalPrewarmEnabled,
                // Pre-warming stops short of the cap, so it never makes the cache
                // evict entries the map is using.
                hasCacheRoom: () => cache.TotalBytes < cache.Kind.ShareBytes * PortrayalPrewarmCacheShare
                    && clips.TotalBytes < clips.Kind.ShareBytes * PortrayalPrewarmCacheShare,
                isCached: recorder.IsCached,
                signature: () => EncDotNet.S100.Viewer.Services.LazyLoading.PortrayalWarmSignature.Of(
                    projection.CreateSnapshot(), settings, sp.GetRequiredService<CatalogueRegistry>().Identity),
                ledger: new EncDotNet.S100.Viewer.Services.LazyLoading.PortrayalWarmLedger(
                    settings.IsReadOnly ? null : Path.Combine(paths.PortrayalInstructionCacheDirectory, "prewarm-ledger.json")),
                options: options,
                // Several cells at once while the map is idle: as many as the
                // work scheduler admits allocation-heavy background jobs, a
                // limit its GC pause governor backs off when pauses climb
                // (map rendering slices 3 and 5).
                concurrencyLimit: () => EncDotNet.S100.Core.Scheduling.WorkScheduler.Shared.AllocationHeavyLimit,
                time: sp.GetRequiredService<TimeProvider>(),
                logger: sp.GetRequiredService<ILogger<EncDotNet.S100.Viewer.Services.LazyLoading.PortrayalCacheWarmer>>());
        });
        services.AddSingleton(sp => new PortrayalWarmStatusViewModel(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.LazyLoading.PortrayalCacheWarmer>()));

        // The Mapsui renderer owns the processor -> ILayer conversion (issue
        // #189): it holds the process-wide pattern-clip cache and the CRS
        // transform factory used by the coverage renderers. #213 will later
        // unify it under IS100DatasetRenderer<IReadOnlyList<ILayer>>.
        services.AddSingleton<EncDotNet.S100.Renderers.Mapsui.MapsuiDatasetRenderer>(sp =>
            new EncDotNet.S100.Renderers.Mapsui.MapsuiDatasetRenderer(
                new EncDotNet.S100.Crs.ProjNet.ProjNetCrsTransformFactory(),
                sp.GetRequiredService<EncDotNet.S100.Rendering.Engine.IPatternClipCache>()));

        // Leaf services extracted in phase 2
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<IRecentFilesService, RecentFilesService>();
        services.AddSingleton<IDataMaintenanceService, DataMaintenanceService>();
        services.AddSingleton<IApplicationControlService, ApplicationControlService>();
        services.AddSingleton<EncDotNet.S100.Viewer.Tools.IMeasureOverlayAppearanceProvider, MeasureOverlayAppearanceProvider>();
        // Each map's view time (split map step 3 §2.1, #1797) and the kinds
        // consumers read: the active map's, and the picked map's.
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.MapTimes(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapViews>(),
            sp.GetRequiredService<TimelineRange>(),
            sp.GetOperationalTime(),
            UiThread.RunOrPost));
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.ActiveViewTime(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapTimes>(), sp.GetOperationalTime()));
        services.AddSingleton<EncDotNet.S100.Viewer.Services.IViewTime>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ActiveViewTime>());
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.PickedViewTime(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapTimes>(), sp.GetOperationalTime()));
        services.AddSingleton<EncDotNet.S100.Viewer.Services.RoutesService>();
        // The measure tool's path and geometry (#1130), shared by the tool, its card and MCP.
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.MeasureSession(sp.GetRequiredService<ViewerSettings>()));
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.ViewModels.MeasureCardViewModel(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MeasureSession>()));
        // One set of route-check sources per set of loaded datasets, shared by every route check.
        services.AddSingleton(_ => new EncDotNet.S100.Datasets.Pipelines.Navigation.RouteCheckSourceCache(
            new EncDotNet.S100.Crs.ProjNet.ProjNetCrsTransformFactory()));
        // The Navigational warnings panel's list, as the warnings the route check reads (#957).
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.PassageCheck.PanelRouteWarningSource(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.NavigationalWarningsService>()));
        // Check route (#901, #1034): one RouteChecker over the loaded datasets and the panel's
        // warnings, recomputed off the UI thread with its report delivered on it.
        services.AddSingleton<EncDotNet.S100.Viewer.Services.PassageCheck.PassageCheckService>(sp =>
            new EncDotNet.S100.Viewer.Services.PassageCheck.PassageCheckService(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>(),
                sp.GetRequiredService<ViewerDatasetCatalog>(),
                sources: sp.GetRequiredService<EncDotNet.S100.Datasets.Pipelines.Navigation.RouteCheckSourceCache>(),
                checks: EncDotNet.S100.Viewer.Services.PassageCheck.PassageCheckService.BuiltInChecks,
                warnings: sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.PanelRouteWarningSource>(),
                mariner: sp.GetService<IMarinerSettingsProvider>(),
                weather: sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.IRouteWeatherLimits>(),
                post: action =>
                {
                    if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
                        action();
                    else
                        Avalonia.Threading.Dispatcher.UIThread.Post(action);
                },
                options: null));
        // Follow passage (#904): pins the view time to the ETA at the profile cursor.
        services.AddSingleton<EncDotNet.S100.Viewer.Services.PassageCheck.FollowPassageService>(sp =>
            new EncDotNet.S100.Viewer.Services.PassageCheck.FollowPassageService(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.PassageCheckService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapTimes>()));
        // Findings list (#905): the report's findings in the viewer's wording; selecting one
        // zooms the map to it and moves the profile cursor there.
        services.AddSingleton<EncDotNet.S100.Viewer.Services.PassageCheck.RouteFindingsService>(sp =>
            new EncDotNet.S100.Viewer.Services.PassageCheck.RouteFindingsService(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.PassageCheckService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>(),
                sp.GetRequiredService<ViewerDatasetCatalog>(),
                sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>(),
                sp.GetService<IMarinerSettingsProvider>(),
                sp.GetService<ITimeFormatProvider>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.NavigationalWarningsService>()));
        // The Check route map legend's fold, kept per user (#959, C8).
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.PassageCheck.RouteCheckLegendState(
            sp.GetRequiredService<ViewerSettings>()));
        // The Range & bearing tool's model, shared by the map tool, its card and
        // the MCP tools; its geometry is kept per user (#1130 D15).
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Tools.RangeBearingState(
            sp.GetRequiredService<ViewerSettings>()));
        // The cross section (#2126): its line, shared by the map tool, the tab and
        // the MCP tools, and the section worked out off the UI thread.
        services.AddSingleton<EncDotNet.S100.Viewer.Tools.CrossSectionState>();
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.CrossSections.CrossSectionService(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Tools.CrossSectionState>(),
            sp.GetRequiredService<ViewerDatasetCatalog>(),
            sp.GetRequiredService<EncDotNet.S100.Datasets.Pipelines.Navigation.RouteCheckSourceCache>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapTimes>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>(),
            sp.GetService<IMarinerSettingsProvider>(),
            sp.GetService<ITimeFormatProvider>(),
            UiThread.RunOrPost));
        // Loads persisted routes at startup and writes them back (debounced)
        // on change, so user/agent routes survive a restart. Eagerly
        // initialized in OnFrameworkInitializationCompleted and flushed on
        // ShutdownRequested.
        services.AddSingleton<EncDotNet.S100.Viewer.Services.RoutePersistenceService>();
        // Shared check-settings and pin store for file-backed and provider-backed received routes.
        services.AddSingleton(sp =>
        {
            var checkSettings = new EncDotNet.S100.Viewer.Routing.Persistence.CheckSettingsStore(
                sp.GetRequiredService<ViewerSettings>().IsReadOnly ? null : sp.GetRequiredService<ViewerDataPaths>().CheckSettingsFilePath);
            checkSettings.Load();
            return checkSettings;
        });
        // Received routes (#960): S-421 datasets opened as routes (Import route…,
        // the Library's Open as route) become read-only routes; their check
        // settings are kept by route ID + edition.
        services.AddSingleton(sp =>
        {
            var datasets = sp.GetRequiredService<DatasetsViewModel>();
            return new EncDotNet.S100.Viewer.Services.ReceivedRoutesService(
                sp.GetRequiredService<IDatasetLoaderService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Routing.Persistence.CheckSettingsStore>(),
                entry => datasets.Entries.Remove(entry),
                sp.GetService<EncDotNet.S100.Viewer.Services.Notifications.INotificationService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.FollowPassageService>(),
                EncDotNet.S100.Viewer.Services.ReceivedRoutesService.ReadDataset);
        });
        // External routes.provider.v1 add-in and remote HTTPS route catalog sync + offline cache.
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Routing.Persistence.RouteSourceCache(
            sp.GetRequiredService<ViewerDataPaths>().RouteSourcesCacheFilePath,
            readOnly: sp.GetRequiredService<ViewerSettings>().IsReadOnly));
        services.AddSingleton(sp =>
        {
            var settingsService = sp.GetRequiredService<ViewerSettingsService>();
            return new EncDotNet.S100.Viewer.Services.RouteSyncService(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Routing.Persistence.CheckSettingsStore>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Routing.Persistence.RouteSourceCache>(),
                sp.GetRequiredService<EncDotNet.S100.Addins.Host.AddinHostManager>(),
                sp.GetService<EncDotNet.S100.Viewer.Services.Secrets.ISecretStore>(),
                () => settingsService.RouteSources,
                settingsService.SaveRouteSources,
                sp.GetRequiredService<TimeProvider>(),
                UiThread.Post,
                sp.GetService<ViewerDataPaths>()?.AddinsDirectory,
                sp.GetService<EncDotNet.S100.Viewer.Services.Notifications.INotificationService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.FollowPassageService>(),
                loggerFactory: sp.GetService<ILoggerFactory>());
        });
        // Import route…, Copy to edit and Export… (#960), shared by the Routes panel and MCP.
        services.AddSingleton(sp =>
        {
            var datasets = sp.GetRequiredService<DatasetsViewModel>();
            return new EncDotNet.S100.Viewer.Services.RouteExchangeService(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ReceivedRoutesService>(),
                // A file already open as a dataset is opened as a route as it is.
                openDataset: path => datasets.Entries.FirstOrDefault(e => e.IsLoaded && !e.IsFromExchangeSet && EncDotNet.S100.Viewer.Services.ReceivedRoutesService.SamePath(e.FilePath, path)) is { } open
                    ? Task.FromResult<DatasetEntry?>(open)
                    : datasets.LoadFromPathAsync(path),
                // As select_dataset finds a list_datasets id: by name, then by id.
                findDataset: id => datasets.Entries.FirstOrDefault(e => string.Equals(e.DisplayName, id, StringComparison.Ordinal))
                    ?? datasets.Entries.FirstOrDefault(e => string.Equals(e.Id.Value, id, StringComparison.Ordinal)),
                    formats: EncDotNet.S100.Viewer.Routing.Exchange.RouteFormatRegistry.Default);
        });

        // Phase 3 services: dataset orchestration, pick dispatch, file dialogs
        services.AddSingleton<TimelineRange>(sp => new TimelineRange { Clock = sp.GetOperationalTime() });
        services.AddSingleton<TimeRefreshProgress>();
        services.AddSingleton(sp => new LayerTimeCoordinator(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ActiveViewTime>(),
            sp.GetRequiredService<DatasetsViewModel>(),
            sp.GetRequiredService<TimeRefreshProgress>(),
            sp.GetOperationalTime(),
            sp.GetService<ITimeFormatProvider>(),
            UiThread.RunOrPost,
            () => sp.GetService<ILibraryTimeSource>()));
        services.AddSingleton<EcdisDisplayState>(sp =>
            EcdisDisplayStatePersistence.Create(sp.GetRequiredService<ViewerSettings>()));
        services.AddSingleton<IUiDispatcher, AvaloniaUiDispatcher>();
        // Real time, and the operational time that vessels, alerts and forecasts follow (#2234).
        services.AddClocks();
        services.AddSingleton<INotificationService>(sp => new NotificationService(
            sp.GetRequiredService<IUiDispatcher>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<IUrlOpener>(),
            // Looked up on use: the feedback dialog itself shows notifications.
            reportError: code => sp.GetRequiredService<AppCommandsViewModel>().ReportErrorCommand.Execute(code)));

        // Feedback reporting: diagnostics capture + modal dialog plumbing.
        services.AddSingleton<EncDotNet.S100.Viewer.Diagnostics.ILastErrorTracker,
            EncDotNet.S100.Viewer.Diagnostics.LastErrorTracker>();
        services.AddSingleton<EncDotNet.S100.Viewer.Diagnostics.ICrashHistory,
            EncDotNet.S100.Viewer.Diagnostics.CrashHistory>();
        services.AddSingleton<IAppScreenshotProvider, AppScreenshotProvider>();
        services.AddSingleton<ShadUI.DialogManager>();
        services.AddSingleton<IFeedbackService, FeedbackService>();
        services.AddTransient<FeedbackDialogViewModel>();
        services.AddSingleton<Func<FeedbackDialogViewModel>>(sp =>
            sp.GetRequiredService<FeedbackDialogViewModel>);

        // About dialog + GitHub-release update check (issue #379).
        services.AddSingleton<IUrlOpener>(sp =>
            new ProcessUrlOpener(sp.GetService<ILogger<ProcessUrlOpener>>()));
        // S-100 Feature Catalogue eXaminer deep-links (issue #442).
        services.AddSingleton<IS100ExaminerLinkBuilder>(
            sp => new S100ExaminerLinkBuilder(sp.GetRequiredService<ViewerSettings>()));
        services.AddSingleton(sp => new ExaminerLinks(
            sp.GetRequiredService<IS100ExaminerLinkBuilder>(),
            sp.GetRequiredService<IUrlOpener>()));
        services.AddSingleton<EncDotNet.S100.Viewer.Services.Updates.IAppVersionProvider>(
            _ => new EncDotNet.S100.Viewer.Services.Updates.AssemblyAppVersionProvider(assembly: null));
        services.AddSingleton<EncDotNet.S100.Viewer.Services.Updates.IGitHubReleaseClient>(sp =>
            new EncDotNet.S100.Viewer.Services.Updates.GitHubReleaseClient(
                new System.Net.Http.HttpClient(EncDotNet.S100.Collections.Net.HardenedTls.CreateHandler()) { Timeout = TimeSpan.FromSeconds(10) },
                sp.GetService<ILogger<EncDotNet.S100.Viewer.Services.Updates.GitHubReleaseClient>>()));
        services.AddSingleton<EncDotNet.S100.Viewer.Services.Updates.IUpdateService>(sp =>
            new EncDotNet.S100.Viewer.Services.Updates.UpdateService(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Updates.IGitHubReleaseClient>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Updates.IAppVersionProvider>(),
                sp.GetRequiredService<ViewerSettings>(),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetService<ILogger<EncDotNet.S100.Viewer.Services.Updates.UpdateService>>()));
        services.AddSingleton<IUpdateNotificationCoordinator, UpdateNotificationCoordinator>();
        // Help › About lists every product's catalogues (catalogue-panels §6.5, CR3).
        services.AddTransient(sp => new AboutDialogViewModel(
            sp.GetRequiredService<ShadUI.DialogManager>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Updates.IUpdateService>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Updates.IAppVersionProvider>(),
            sp.GetRequiredService<IUrlOpener>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<CatalogueRegistry>(),
            spec => sp.GetRequiredService<CataloguesViewModel>().ShowProduct(spec)));
        services.AddSingleton<Func<AboutDialogViewModel>>(sp =>
            sp.GetRequiredService<AboutDialogViewModel>);

        services.AddSingleton<DatasetProcessorOwner>();
        EncDotNet.S100.Viewer.Services.Addins.AddinsServiceCollectionExtensions.AddAddinHost(services, StartupOptions?.AllowAddins, StartupOptions?.AddinDirectories);
        services.AddPositionInputs();
        services.AddAisInputs();
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.VesselTrafficState>();
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.DynamicSources.Ais.VesselTagState(
            sp.GetRequiredService<ViewerSettings>(),
            sp.GetOperationalTime()));
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.DynamicSources.Ais.FleetState(
            sp.GetRequiredService<ViewerSettingsService>(),
            sp.GetOperationalTime(),
            UiThread.Post));
        services.AddSingleton(sp =>
        {
            // Routes assigned to fleet vessels (#2151).
            var settings = sp.GetRequiredService<ViewerSettingsService>();
            var aisSession = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.AisLayerSession>();
            return new EncDotNet.S100.Viewer.Services.Voyages.VoyageBindingService(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.FleetState>(),
                () => aisSession.Current?.Tracker,
                settings.Voyages,
                settings.SaveVoyages,
                sp.GetOperationalTime(),
                UiThread.Post,
                sp.GetService<EncDotNet.S100.Viewer.Services.Notifications.INotificationService>());
        });
        // What lies ahead of the fleet vessels on those routes (#2152).
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.Voyages.VoyageRiskService(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Voyages.VoyageBindingService>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.PassageCheckService>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.RouteFindingsService>(),
            sp.GetOperationalTime(),
            UiThread.Post));
        EncDotNet.S100.Viewer.Services.DynamicSources.Ais.VesselsPanelServiceCollectionExtensions.AddFleetAlerts(services);
        EncDotNet.S100.Viewer.Services.DynamicSources.Ais.VesselsPanelServiceCollectionExtensions.AddFleetSync(services);
        services.AddSingleton<EncDotNet.S100.Viewer.Services.Sources.ISourceHostExtension>(sp =>
            new EncDotNet.S100.Viewer.Services.DynamicSources.Ais.FleetWatchTargetsExtension(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.FleetState>()));
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.AisLayerSession>();
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.SelectedVessel>();
        services.AddSingleton(sp =>
        {
            // D9 (slice 11a): SoundCharts has its own registry, with its own
            // wrappers: AIS for pirate mode + multi-provider aggregation, and
            // the tide and current stations.
            var registry = EncDotNet.S100.Datasets.Pipelines.SourceRegistry.CreateDefault();
            // Open Waters is one of the AIS layer's inputs here, not a layer of its own.
            registry.Remove(EncDotNet.S100.Datasets.Pipelines.S100Sources.OpenWatersId);
            registry.AddDataSource(EncDotNet.S100.Viewer.Services.DynamicSources.Ais.AisSource.Registration(
                () => sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.AisInputService>().WidestArea), replace: true);
            registry.AddDataSource(
                S100Sources.CreateNmeaWeather(sp.GetRequiredService<EncDotNet.S100.Nmea.NmeaLineHub>()),
                replace: true);
            var tides = new Lazy<EncDotNet.S100.Viewer.Services.Tides.TideStationsOverlay>(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Tides.TideStationsOverlay>);
            registry.AddDataSource(EncDotNet.S100.Viewer.Services.Tides.TideFeeds.TideStations(() => tides.Value));
            registry.AddDataSource(EncDotNet.S100.Viewer.Services.Tides.TideFeeds.CurrentStations(() => tides.Value));
            return registry;
        });
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.Sources.SourceDatasetService(
            sp.GetRequiredService<EncDotNet.S100.Datasets.Pipelines.SourceRegistry>(),
            // Every map's settled viewport: a hosted source runs while any map is in
            // its activation range (#1730), sharing one centralized settle timer.
            sp.GetService<EncDotNet.S100.Viewer.Services.ISettledMapViewportSet>(),
            sp.GetService<Microsoft.Extensions.Logging.ILoggerFactory>(),
            sp.GetService<EncDotNet.S100.Viewer.Services.Secrets.ISecretStore>(),
            sp.GetServices<EncDotNet.S100.Viewer.Services.Sources.ISourceHostExtension>(),
            // The viewer's one clock, so a source's "now" is the maps' "now".
            sp.GetOperationalTime(),
            // D8: a source's row status changes off the UI thread.
            UiThread.RunOrPost));
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.Sources.LiveFeedLibrary(
            sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Sources.SourceDatasetService>(),
            sp.GetRequiredService<DatasetsViewModel>(),
            sp.GetRequiredService<ViewerSettings>(),
            UiThread.RunOrPost,
            name => sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Notifications.INotificationService>()
                .Create(string.Format(System.Globalization.CultureInfo.CurrentCulture, EncDotNet.S100.Viewer.Resources.Strings.Toast_SourceRemovedFormat, name))
                .WithSeverity(EncDotNet.S100.Viewer.Services.Notifications.NotificationSeverity.Info)
                .Show()));
        services.AddSingleton<DatasetLoaderService>();
        services.AddSingleton<IDatasetLoaderService>(sp =>
            sp.GetRequiredService<DatasetLoaderService>());
        services.AddSingleton<IMapPresentationController>(sp =>
            sp.GetRequiredService<DatasetLoaderService>());
        services.AddSingleton<IMapDepthAdjustmentController>(sp =>
            sp.GetRequiredService<DatasetLoaderService>());
        services.AddSingleton<IPickService, PickService>();
        services.AddSingleton<IGeographicPickPresenter>(sp =>
            new DispatcherGeographicPickPresenter(
                sp.GetRequiredService<IPickService>(),
                UiThread.RunOrPost,
                sp.GetService<EncDotNet.S100.Viewer.Services.DynamicSources.IDynamicSourcePickService>(),
                () => sp.GetService<EncDotNet.S100.Viewer.Services.IMapViewportNotifier>()?.Current?.MercatorResolution));
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.IDynamicSourcePickService>(sp =>
            new EncDotNet.S100.Viewer.Services.DynamicSources.DynamicSourcePickService(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.DynamicFeatureSourceRegistryAccessor>()));
        services.AddSingleton<IFeatureSearchService, FeatureSearchService>();
        services.AddSingleton<IFileDialogService, FileDialogService>();
        services.AddSingleton(sp => new Services.ProtectedData.InstalledPermitStore(
            sp.GetRequiredService<ViewerSettings>(),
            sp.GetRequiredService<Services.SchemeAdministratorStore>(),
            sp.GetRequiredService<ViewerDataPaths>().PermitsDirectory));
        services.AddSingleton(sp => new Services.ProtectedData.ProtectedDataKeyring(
            sp.GetRequiredService<ViewerSettings>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Secrets.ISecretStore>(),
            sp.GetRequiredService<Services.SchemeAdministratorStore>(),
            sp.GetRequiredService<Services.ProtectedData.InstalledPermitStore>()));
        services.AddSingleton(sp => new Services.ProtectedData.ProtectedDataGuide(
            () => sp.GetRequiredService<ViewModels.Keys.KeysAndCertificatesViewModel>().ProtectedData,
            tab => sp.GetRequiredService<Services.Secom.KeysNavigator>().Open(tab),
            () => sp.GetRequiredService<DatasetOpeningViewModel>().ExchangeSetOpener));
        services.AddSingleton<IExchangeSetService, ExchangeSetService>();

        // The map's demand planner (map rendering slice 9): the map session
        // reports views, fling and animation targets to it, its chart tiles
        // and stack read it, and the lazy-load coordinator takes cell demand
        // from it.
        services.AddSingleton(_ => new EncDotNet.S100.Rendering.Engine.Prediction.DemandPlanner());

        // Every map's planner, which the lazy-load coordinator reads the union
        // of cell demand from (split map, #1728). One map for now.
        services.AddSingleton(sp => new EncDotNet.S100.Rendering.Engine.Prediction.DemandPlannerSet(
            sp.GetRequiredService<EncDotNet.S100.Rendering.Engine.Prediction.DemandPlanner>()));

        // Viewport-driven lazy loading of large exchange sets (issue #458):
        // registers cells without loading them and loads only what is in view.
        services.AddSingleton<EncDotNet.S100.Viewer.Services.LazyLoading.ExchangeSetLazyLoadCoordinator>(sp =>
        {
            var datasets = sp.GetRequiredService<DatasetsViewModel>();
            var loader = sp.GetRequiredService<IDatasetLoaderService>();
            // Every map's settled viewport, so a map the user isn't working in
            // still gets its cells (#1730) while sharing the central settle timer.
            var viewports = sp.GetRequiredService<
                EncDotNet.S100.Viewer.Services.ISettledMapViewportSet>();
            var coordinator = new EncDotNet.S100.Viewer.Services.LazyLoading.ExchangeSetLazyLoadCoordinator(
                viewports,
                (entry, ct) => datasets.RequestLoadAsync(entry, ct),
                loader.UnloadEntry,
                logger: sp.GetService<ILogger<
                    EncDotNet.S100.Viewer.Services.LazyLoading.ExchangeSetLazyLoadCoordinator>>(),
                marshal: action =>
                {
                    if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess()) action();
                    else Avalonia.Threading.Dispatcher.UIThread.Post(action);
                },
                hasVisibleTileWork: () =>
                    EncDotNet.S100.Rendering.Engine.S100VectorTileRenderer.HasVisibleTileWork,
                unloadMany: loader.UnloadEntries,
                planners: sp.GetRequiredService<EncDotNet.S100.Rendering.Engine.Prediction.DemandPlannerSet>(),
                options: null);
            // A route check asks the catalog for the charts on the route, which no map may have shown.
            sp.GetRequiredService<ViewerDatasetCatalog>().AttachAreaReader(coordinator);
            return coordinator;
        });

        // Own-ship dynamic source. The steerable driver dead-reckons own
        // ship; on a first run it is seeded at Solent (50.8°N 1.3°W)
        // tracking due east at 5 m/s (~9.7 kn), and afterwards it comes
        // back held where it was saved (own-ship UX design P2, Q2). It
        // exposes IOwnShipHelm so map gestures,
        // the helm panel, the MCP set_own_ship tool, and pirate mode can
        // steer it. A future real-GPS / NMEA-replay driver implements
        // IOwnShipPositionProvider instead. The source is also exposed as
        // IDynamicFeatureSource so the overlay host discovers it via
        // GetServices&lt;IDynamicFeatureSource&gt;().
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.SteerableOwnShipPositionProvider>(sp =>
        {
            var provider = new EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.SteerableOwnShipPositionProvider(
                start: new EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipPosition(
                    Latitude: 50.8,
                    Longitude: -1.3,
                    CourseOverGround: EncDotNet.S100.Quantities.Angle.FromDegrees(90.0),
                    SpeedOverGround: EncDotNet.S100.Quantities.Speed.FromMetresPerSecond(5.0),
                    Timestamp: sp.GetOperationalTime().GetUtcNow()),
                time: sp.GetOperationalTime(),
                cadence: TimeSpan.FromSeconds(1));
            provider.SetEngineOrderSpeeds(sp.GetRequiredService<ViewerSettingsService>().OwnShipHandling.Speeds);
            EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipStatePersistence.Restore(
                provider, sp.GetRequiredService<ViewerSettings>());
            return provider;
        });
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipPositionCoordinator>(sp =>
            new EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipPositionCoordinator(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.SteerableOwnShipPositionProvider>(),
                sp.GetRequiredService<EncDotNet.S100.DynamicSources.Position.AggregatedPositionProvider>(),
                sp.GetRequiredService<ViewerSettings>(),
                () => sp.GetRequiredService<ViewerSettingsService>().OwnShipOverlayEnabled,
                enabled => sp.GetRequiredService<ViewerSettingsService>().OwnShipOverlayEnabled = enabled,
                onBeforeUsePositionInput: () =>
                {
                    if (sp.GetService<EncDotNet.S100.Viewer.Services.DynamicSources.PirateModeController>() is { IsActive: true })
                    {
                        sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.PirateModeCoordinator>().Release();
                    }
                }));
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipPositionProvider>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipPositionCoordinator>());
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipSourceController>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipPositionCoordinator>());
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipHelm>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.SteerableOwnShipPositionProvider>());
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipHelmState>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.SteerableOwnShipPositionProvider>());

        // Own ship on the map (own-ship UX design P1, P3): the selection,
        // drags, keys, undo, context menu, Centre and Follow, shared by every
        // map of a split and by the right rail's Own ship button.
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipMapEditor>(sp =>
        {
            var settings = sp.GetRequiredService<ViewerSettingsService>();
            var traffic = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.VesselTrafficState>();
            var viewport = sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>();
            var editor = new EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipMapEditor(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipPositionProvider>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipHelm>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipHelmState>(),
                () => settings.OwnShipOverlayEnabled,
                shown => settings.OwnShipOverlayEnabled = shown,
                () => TimeSpan.FromMinutes(traffic.Current.CourseVectorMinutes),
                () => sp.GetService<IMapViewportNotifier>()?.Current,
                () => viewport.Current,
                () => sp.GetRequiredService<ShellLayoutViewModel>().SelectTab(OwnShipTabId),
                () => sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipRouteFollower>().CanFollowActiveRoute,
                () => sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipRouteFollower>().FollowActiveRoute(),
                UiThread.RunOrPost);
            settings.OwnShipOverlayEnabledChanged += editor.NotifyShownChanged;
            return editor;
        });
        services.AddSingleton<OwnShipMapViewModel>();

        // Vessel geometry provider — reads user-configured dimensions
        // from ViewerSettings.OwnShip and pushes them onto every
        // DynamicFeature so VesselPortrayal.OwnShip can draw a true-scale hull.
        // The settings provider is wrapped by the overridable provider so
        // pirate mode can temporarily adopt an impersonated target's
        // dimensions without persisting them.
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.SettingsOwnShipVesselGeometryProvider>();
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OverridableOwnShipVesselGeometryProvider>(sp =>
            new EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OverridableOwnShipVesselGeometryProvider(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.SettingsOwnShipVesselGeometryProvider>()));
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipVesselGeometryProvider>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OverridableOwnShipVesselGeometryProvider>());
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipVesselGeometryOverride>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OverridableOwnShipVesselGeometryProvider>());

        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipSource>(sp =>
            new EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipSource(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipPositionProvider>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipVesselGeometryProvider>(),
                initiallyEnabled: sp.GetRequiredService<ViewerSettings>().OwnShipOverlayEnabled));
        services.AddSingleton<EncDotNet.S100.DynamicSources.IDynamicFeatureSource>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipSource>());

        // The maps in the window and the active one (split map, #1730). Each
        // MapView registers itself from MainWindow; registering or activating
        // a map rebinds the map capability accessors to it. The window-level
        // IMapViewportNotifier is the active map's viewport (legends, depth
        // basis, the AIS overlay's zoom-gated decorator — see
        // docs/design/ais-zoom-gated-subscription.md — and the rest), and
        // IMapViewportSet is every map's viewport, for the consumers that
        // serve all maps: lazy loading, pre-warm and hosted sources.
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.MapViews(
            sp.GetRequiredService<MapCapabilityAccessor<IMapViewportController>>(),
            sp.GetRequiredService<MapCapabilityAccessor<IMapCoordinateConverter>>(),
            sp.GetRequiredService<MapCapabilityAccessor<IImageRenderer>>(),
            sp.GetRequiredService<EncDotNet.S100.Rendering.Engine.Prediction.DemandPlannerSet>()));
        services.AddSingleton<EncDotNet.S100.Viewer.Services.IMapViewportSet>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapViews>());
        // The active map's id, for the services that follow the active pane's
        // visibility: Legend, DEPTHS, AML counts, feedback (split map step 2 §2.6).
        services.AddSingleton<EncDotNet.S100.Viewer.Services.IActiveMap>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapViews>());
        services.AddSingleton<EncDotNet.S100.Viewer.Services.ISettledMapViewportSet>(sp =>
            new EncDotNet.S100.Viewer.Services.DebouncedMapViewportSet(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.IMapViewportSet>(),
                sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.ActiveMapViewportNotifier(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapViews>()));
        services.AddSingleton<EncDotNet.S100.Viewer.Services.IMapViewportNotifier>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ActiveMapViewportNotifier>());
        services.AddSingleton<EncDotNet.S100.Viewer.Services.ISettledMapViewportNotifier>(sp =>
            new EncDotNet.S100.Viewer.Services.DebouncedMapViewportNotifier(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.IMapViewportNotifier>(),
                sp.GetRequiredService<TimeProvider>()));

        // Own-ship symbology: the code-defined VesselPortrayal, drawn through
        // the portrayal renderer under the "ownship" key the own-ship source
        // names (RendererKey = "ownship").
        services.AddKeyedSingleton<EncDotNet.S100.Renderers.Mapsui.DynamicSources.IDynamicFeatureRenderer>(
            EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipSource.FeatureKind,
            (sp, _) =>
            {
                var settings = new Lazy<ViewerSettingsService?>(sp.GetService<ViewerSettingsService>);
                return new EncDotNet.S100.Renderers.Mapsui.DynamicSources.PortrayedDynamicFeatureRenderer(
                    EncDotNet.S100.Portrayals.Application.VesselPortrayal.OwnShip,
                    () => settings.Value?.SelectedPalette ?? EncDotNet.S100.Pipelines.PaletteType.Day);
            });

        // Slice 7c (data source design note D8): AIS targets are a live feed
        // added in the Datasets panel. Pirate mode, the vessel list and the
        // Vessels tab follow the loaded entry through AisHostExtension.
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.AisPresence>();
        services.AddSingleton<EncDotNet.S100.Viewer.Services.Sources.ISourceHostExtension>(sp =>
        {
            var presence = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.AisPresence>();
            var ownShipSource = sp.GetService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipSource>();
            var ext = new EncDotNet.S100.Viewer.Services.DynamicSources.Ais.AisHostExtension(
                sp.GetService<EncDotNet.S100.Viewer.Services.DynamicSources.PirateModeController>(),
                () => sp.GetService<VesselListViewModel>(),
                loaded => UiThread.RunOrPost(() => presence.Set(loaded)),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.AisProviderRegistry>(),
                sp.GetService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipPositionProvider>(),
                sp.GetService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipVesselGeometryProvider>(),
                ownShipSource is null ? null : () => ownShipSource.IsEnabled,
                sp.GetOperationalTime(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.AisLayerSession>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.AisInputService>());
            if (ownShipSource is not null)
            {
                ownShipSource.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipSource.IsEnabled))
                        ext.RefreshOwnShip();
                };
            }

            return ext;
        });

        EncDotNet.S100.Viewer.Services.DynamicSources.Ais.TrafficAlertsServiceCollectionExtensions.AddTrafficAlerts(services);
        // Shore watch (#2043): watch areas, their drawing and the Watch panel.
        EncDotNet.S100.Viewer.Services.Watch.WatchServiceCollectionExtensions.AddWatch(services);
        EncDotNet.S100.Viewer.Services.Sonar.SonarServiceCollectionExtensions.AddSonar(services);
        EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipLookAheadServiceCollectionExtensions.AddOwnShipLookAhead(services);
        EncDotNet.S100.Viewer.Services.InputSets.InputSetsServiceCollectionExtensions.AddInputSets(services);
        EncDotNet.S100.Viewer.Services.RouteTraffic.RouteTrafficServiceCollectionExtensions
            .AddVesselPortrayalAndRouteTraffic(services);

        // #1070: NDBC buoy observations are a data source the user adds to
        // the Datasets panel (S100Sources.NdbcObservations, design note D3).

        // #1453: predicted tide stations. Hidden until the user ticks its
        // Layer Stack row (tide predictions design D4).
        EncDotNet.S100.Viewer.Services.Tides.TideStationsServiceCollectionExtensions
            .AddTideStations(services);

        // #1073: own-ship wind and water temperature from NMEA 0183 is a data
        // source (S100Sources.NmeaWeather), added at start-up when
        // SOUNDCHARTS_NMEA_INPUT names an input. The link forwards the
        // own-ship fix to it while it's loaded.
        services.AddSingleton(sp =>
        {
            var ownShipSource = sp.GetService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipSource>();
            var link = new EncDotNet.S100.Viewer.Services.DynamicSources.Nmea.NmeaOwnShipLink(
                sp.GetService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipPositionProvider>(),
                ownShipSource is null ? null : () => ownShipSource.IsEnabled);
            if (ownShipSource is not null)
            {
                ownShipSource.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipSource.IsEnabled))
                        link.Refresh();
                };
            }
            return link;
        });
        services.AddSingleton<EncDotNet.S100.Viewer.Services.Sources.ISourceHostExtension>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Nmea.NmeaOwnShipLink>());

        // Pirate mode: own-ship impersonates a selected live AIS target.
        // The controller reads the raw AIS source (via the exclusion
        // decorator's Inner) so it still sees the followed target, drives
        // the helm with each report, adopts the target's dimensions via
        // the geometry override, and tells the decorator to hide the
        // followed target so it is not double-drawn.
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.PirateModeController>(sp =>
            new EncDotNet.S100.Viewer.Services.DynamicSources.PirateModeController(
                exclusion: null, // Attached while an AIS entry is loaded (AisHostExtension).
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipHelm>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipVesselGeometryOverride>(),
                sp.GetOperationalTime()));
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.DynamicSources.PirateModeCoordinator(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.PirateModeController>(),
            sp.GetRequiredService<ViewerSettings>(),
            enabled => sp.GetRequiredService<ViewerSettingsService>().OwnShipOverlayEnabled = enabled,
            sp.GetOperationalTime(),
            onBeforeEngage: () => sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipPositionCoordinator>()
                .DetachPositionInputForExternalMode()));
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.IOwnShipVesselLink>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.PirateModeCoordinator>());

        // PR-D2.1: dynamic-source registry accessor. The real registry
        // is the reusable S100DynamicSourceHost constructed in MainWindow
        // (it needs map layer capabilities, which only exist after the MapControl
        // initialises). The accessor is the indirection: view-models
        // depend on it through IS100DynamicSourceRegistry; MainWindow
        // assigns Current once the host is built. Mirrors
        // typed map capability accessors below.
        services.AddSingleton<EncDotNet.S100.Viewer.Services.DynamicSources.DynamicFeatureSourceRegistryAccessor>();
        services.AddSingleton<EncDotNet.S100.Renderers.Mapsui.DynamicSources.IS100DynamicSourceRegistry>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.DynamicFeatureSourceRegistryAccessor>());

        // MCP server (loopback-only, off by default). The catalog adapter
        // observes the existing dataset loader and re-opens dataset files
        // for read-only MCP queries; the host owns server lifecycle.
        services.AddSingleton<ViewerDatasetCatalog>();
        services.AddSingleton<MapCapabilityAccessor<IImageRenderer>>();
        services.AddSingleton<ICapabilityAccessor<IImageRenderer>>(sp =>
            sp.GetRequiredService<MapCapabilityAccessor<IImageRenderer>>());
        services.AddSingleton<MapCapabilityAccessor<IMapViewportController>>();
        services.AddSingleton<ICapabilityAccessor<IMapViewportController>>(sp =>
            sp.GetRequiredService<MapCapabilityAccessor<IMapViewportController>>());
        services.AddSingleton<MapCapabilityAccessor<IMapCoordinateConverter>>();
        services.AddSingleton<ICapabilityAccessor<IMapCoordinateConverter>>(sp =>
            sp.GetRequiredService<MapCapabilityAccessor<IMapCoordinateConverter>>());
        services.AddSingleton<IRenderStateControllerAccessor, RenderStateControllerAccessor>();
        services.AddSingleton<IViewerUiControllerAccessor, ViewerUiControllerAccessor>();
        // The window's split as the MCP map tools drive it (split map D28, #1735).
        services.AddSingleton<EncDotNet.S100.Viewer.Services.MapSplitControllerAccessor>();
        services.AddSingleton<EncDotNet.S100.Viewer.Diagnostics.RenderActivityMonitor>();
        services.AddSingleton<IRenderActivityMonitor>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Viewer.Diagnostics.RenderActivityMonitor>());
        // Gateway over the existing GUI load/unload code path, used by the
        // mutating open_dataset / close_dataset / close_all_datasets MCP tools
        // so they reuse the same Add + LoadAsync / Remove + RemoveEntry flow
        // as the file-open command rather than a parallel loader.
        services.AddSingleton<IDatasetLoadGateway>(sp => new DatasetLoadGateway(
            sp.GetRequiredService<DatasetsViewModel>(),
            sp.GetRequiredService<IDatasetLoaderService>(),
            sp.GetRequiredService<IExchangeSetService>(),
            UiThread.InvokeAsync));
        // What each map draws now, at its own time (split map step 3 §2.10),
        // for the MCP server's queries and pick_features: a tool's map
        // argument names one, and no map is the active one.
        services.AddSingleton<ICapabilityAccessor<EncDotNet.S100.Datasets.Pipelines.Query.IMapDrawState>>(sp =>
            new ViewerMapDrawStates(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapTimes>(),
                sp.GetRequiredService<ViewerDatasetCatalog>()));
        // The Timeline as the MCP tools drive it, shared by the timeline and Check passage tools.
        services.AddSingleton<IViewerTimelineController>(sp => new ViewerTimelineController(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ActiveViewTime>(),
            sp.GetRequiredService<TimelineViewModel>(),
            sp.GetRequiredService<DatasetsViewModel>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Tides.ITidePredictionsInView>(),
            sp.GetOperationalTime(),
            UiThread.InvokeAsync));
        // Settle harness and render metrics (map rendering slice 1).
        services.AddSingleton(sp => new McpTools.PerfHarnessServices(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Diagnostics.ViewSettleMonitor>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Diagnostics.ProcessMetricsSampler>(),
            () => sp.GetRequiredService<EncDotNet.S100.Viewer.Services.LazyLoading.PortrayalCacheWarmer>().Status,
            sp.GetRequiredService<McpTools.PortrayalPrewarmOverride>(),
            () => sp.GetRequiredService<EncDotNet.S100.Viewer.Services.LazyLoading.PortrayalCacheWarmer>().ConcurrencyLimit,
            sp.GetRequiredService<ViewerDataPaths>().RenderCacheDirectory,
            sp.GetRequiredService<EncDotNet.S100.Rendering.Engine.Prediction.DemandPlanner>()));
        services.AddSingleton<McpServerHost>(sp => new McpServerHost(
            sp.GetRequiredService<ViewerDatasetCatalog>(),
            sp.GetRequiredService<ViewerSettings>(),
            new McpTools.ViewerPassageRouteProvider(sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>(), new McpTools.DispatcherRouteEditInvoker()),
            sp.GetRequiredService<EncDotNet.S100.Datasets.Pipelines.Navigation.RouteCheckSourceCache>(),
            sp.GetRequiredService<ICapabilityAccessor<EncDotNet.S100.Datasets.Pipelines.Query.IMapDrawState>>(),
            new EncDotNet.S100.Viewer.Services.ViewerDatasetMapPresence(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapSplitControllerAccessor>()),
            CreateMcpToolGroups(sp),
            sp.GetService<ILoggerFactory>()));
        // The settled signal and process metrics behind the perf harness's MCP
        // tools (map rendering slice 1). Both are inert until a tool uses them.
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Diagnostics.ViewSettleMonitor(
            enabled => EncDotNet.S100.Rendering.Engine.S100VectorTileRenderer.SettleTrackingEnabled = enabled)
        {
            LoadProbe = () => sp.GetRequiredService<
                EncDotNet.S100.Viewer.Services.LazyLoading.ExchangeSetLazyLoadCoordinator>().GetVisibleWork(),
        });
        services.AddSingleton(_ => new EncDotNet.S100.Viewer.Diagnostics.ProcessMetricsSampler(
            new EncDotNet.S100.Viewer.Diagnostics.RuntimeProcessMetricsSource(
                () => EncDotNet.S100.Rendering.Engine.S100VectorTileRenderer.GetTileCacheMemory().TotalBytes),
            Environment.ProcessorCount,
            new EncDotNet.S100.Viewer.Diagnostics.UiThreadStallMonitor(
                action => Avalonia.Threading.Dispatcher.UIThread.Post(action, Avalonia.Threading.DispatcherPriority.Send))));
        services.AddSingleton<McpTools.PortrayalPrewarmOverride>();
        services.AddSingleton(sp => new ViewerLibraryController(
            sp.GetRequiredService<LibraryTreeViewModel>(),
            sp.GetRequiredService<Library.LibraryRows>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ActiveViewTime>(),
            () => sp.GetRequiredService<Library.UserCatalogueStore>().Sources,
            UiThread.InvokeAsync));

        // View models
        // The Catalogues activity (catalogue-panels D1, CR2).
        services.AddSingleton<ICatalogueDialogs>(sp => new CatalogueDialogs(
            sp.GetRequiredService<ShadUI.DialogManager>(),
            sp.GetRequiredService<IFileDialogService>()));
        services.AddSingleton(sp =>
        {
            var redraw = sp.GetRequiredService<CatalogueRedrawCoordinator>();
            var catalogues = new CataloguesViewModel(
                sp.GetRequiredService<CatalogueRegistry>(),
                sp.GetRequiredService<ViewerSettings>(),
                sp.GetRequiredService<ICatalogueDialogs>(),
                sp.GetRequiredService<INotificationService>(),
                sp.GetRequiredService<ExaminerLinks>(),
                spec => redraw.AffectedBy(spec).Count,
                // D8: Chart reference at the product.
                openInChartReference: spec =>
                {
                    var reference = sp.GetRequiredService<EncDotNet.S100.Viewer.ViewModels.ChartReference.ChartReferenceViewModel>();
                    if (reference.Products.FirstOrDefault(p => string.Equals(p.Spec.Name, spec, StringComparison.OrdinalIgnoreCase)) is { } product)
                        reference.SelectedProduct = product;
                    sp.GetRequiredService<ShellLayoutViewModel>().ShowChartReferenceCommand.Execute(null);
                },
                // D11: Logs, filtered to the Catalogues area.
                showLogs: () =>
                {
                    sp.GetRequiredService<LogsViewModel>().SearchText = "area:Catalogues";
                    sp.GetRequiredService<ShellLayoutViewModel>().ShowLogsCommand.Execute(null);
                },
                // catalogue-versions-ux.md D2: which editions drew the loaded datasets.
                editionsInUse: spec => [.. redraw.AffectedBy(spec).Select(e => e.CatalogueEdition).OfType<EncDotNet.S100.Core.CatalogueEditionChoice>()]);
            // The Loaded pill and the rows' loaded counts follow the datasets.
            var loader = sp.GetRequiredService<IDatasetLoaderService>();
            loader.DatasetLoaded += _ => UiThread.RunOrPost(catalogues.Refresh);
            loader.DatasetRemoved += _ => UiThread.RunOrPost(catalogues.Refresh);
            return catalogues;
        });
        services.AddSingleton<DatasetsViewModel>();
        services.AddSingleton(sp =>
        {
            // A shared feed's status line reports whether its server was reachable.
            var feeds = sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.S100FeedIndexer>();
            var catalogues = sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.S100CatalogueFeedIndexer>();
            var forecasts = sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.S100ForecastFeedIndexer>();
            return new LibraryNodeStatus(
                sp.GetRequiredService<Library.ILibraryDownloader>(),
                sp.GetRequiredService<Library.DownloadLibraryItemsWorkflow>(),
                sp.GetRequiredService<EncDotNet.S100.Collections.Library.LibrarySync>(),
                source => source switch
                {
                    EncDotNet.S100.Collections.S100FeedSource feed => feeds.HealthOf(feed.FeedUri),
                    EncDotNet.S100.Collections.S100CatalogueFeedSource catalogue => catalogues.HealthOf(catalogue.CatalogUri),
                    EncDotNet.S100.Collections.S100ForecastFeedSource forecast => forecasts.HealthOf(forecast),
                    // A live feed missing a required option says so (slice 9b).
                    EncDotNet.S100.Collections.LiveFeedSource live => EncDotNet.S100.Viewer.Services.Sources.LiveFeedLibrary.HealthOf(
                        live, sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Sources.SourceDatasetService>().Find, Environment.GetEnvironmentVariable, sp.GetRequiredService<TimeProvider>()),
                    _ => null,
                },
                sp.GetOperationalTime());
        });
        services.AddSingleton(sp => new LibraryTreeViewModel(
            sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>(),
            sp.GetRequiredService<ILibraryImporter>(),
            sp.GetRequiredService<LibraryNodeStatus>(),
            sp.GetService<ITimeFormatProvider>(),
            UiThread.RunOrPost,
            sp.GetRequiredService<TimeProvider>(),
            // SECOM rows name their identity; a selected source's details choose it (#883).
            sp.GetRequiredService<Services.Secom.SecomIdentityDirectory>(),
            sp.GetRequiredService<Services.Secom.KeysNavigator>().Open)
        {
            // D8: a selected live feed's settings page.
            LiveFeedSettings = new LiveFeedSettingsViewModel(
                id => sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Sources.SourceDatasetService>().Find(id),
                (collectionId, source) => sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>().UpdateSource(collectionId, source),
                sp.GetService<EncDotNet.S100.Viewer.Services.Secrets.ISecretStore>()),
        });
        services.AddSingleton(sp => new LibraryDetailsViewModel(
            sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>(),
            sp.GetRequiredService<Library.ILibraryDownloader>(),
            sp.GetRequiredService<Library.OpenLibraryItemsWorkflow>(),
            sp.GetRequiredService<Library.DownloadLibraryItemsWorkflow>(),
            sp.GetRequiredService<Library.OpenLibraryItemAsRouteWorkflow>(),
            sp.GetRequiredService<Library.LoadLatestWeatherRunWorkflow>(),
            sp.GetRequiredService<Library.PinWeatherRunWorkflow>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ActiveViewTime>()));
        services.AddSingleton(sp => new LibraryListViewModel(
            sp.GetRequiredService<LibraryTreeViewModel>(),
            sp.GetRequiredService<Library.LibraryRows>(),
            sp.GetRequiredService<Library.ILibraryDownloader>(),
            sp.GetRequiredService<Library.OpenLibraryItemsWorkflow>(),
            sp.GetRequiredService<Library.DownloadLibraryItemsWorkflow>(),
            sp.GetRequiredService<Services.Notifications.IUiDispatcher>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ActiveViewTime>()));
        services.AddSingleton(sp => new LibraryPanelViewModel(
            sp.GetRequiredService<LibraryTreeViewModel>(),
            sp.GetRequiredService<LibraryListViewModel>(),
            sp.GetRequiredService<LibraryDetailsViewModel>(),
            sp.GetRequiredService<PortrayalWarmStatusViewModel>(),
            sp.GetRequiredService<AisInputsViewModel>()));
        // The Library's rows and workflows (#1394): the panel, the Timeline and
        // the MCP Library tools open and download items through the same ones.
        services.AddSingleton(sp => new Library.LibrarySourceNames(
            sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>()));
        services.AddSingleton(sp => new Library.OpenLibraryItemsWorkflow(
            sp.GetRequiredService<Library.ILibraryLoader>(),
            sp.GetRequiredService<Library.LibrarySourceNames>()));
        services.AddSingleton(sp => new Library.DownloadLibraryItemsWorkflow(
            sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>(),
            sp.GetRequiredService<Library.ILibraryDownloader>(),
            sp.GetRequiredService<Library.ILibraryLoader>(),
            sp.GetRequiredService<Library.OpenLibraryItemsWorkflow>(),
            sp.GetRequiredService<INotificationService>()));
        services.AddSingleton(sp => new Library.OpenLibraryItemAsRouteWorkflow(
            sp.GetRequiredService<Library.OpenLibraryItemsWorkflow>(),
            // Open as route: with Import route…, the only way a dataset becomes a route.
            new LibraryRouteOpener(
                sp.GetRequiredService<Library.ILibraryLoader>(),
                sp.GetRequiredService<ReceivedRoutesService>(),
                () => sp.GetRequiredService<ShellLayoutViewModel>().SelectTab("Routes"),
                sp.GetRequiredService<INotificationService>())));
        services.AddSingleton(sp => new Library.LibraryRows(
            sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>(),
            sp.GetRequiredService<Library.ILibraryLoader>(),
            sp.GetRequiredService<Library.ILibraryDownloader>(),
            sp.GetRequiredService<Library.DownloadLibraryItemsWorkflow>(),
            sp.GetOperationalTime(),
            sp.GetRequiredService<ITimeFormatProvider>()));
        // Weather runs (#1395): Load latest run, pinning, and keeping loaded
        // weather up to date on its own.
        services.AddSingleton(sp => new Library.MarkFinalStormsWorkflow(
            sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>(),
            sp.GetRequiredService<Library.ILibraryLoader>(),
            sp.GetRequiredService<Library.ILibraryDownloader>(),
            sp.GetRequiredService<Library.OpenLibraryItemsWorkflow>(),
            sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(sp => new Library.LoadLatestWeatherRunWorkflow(
            sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>(),
            sp.GetRequiredService<Library.ILibraryDownloader>(),
            sp.GetRequiredService<Library.LibraryRows>(),
            sp.GetRequiredService<Library.DownloadLibraryItemsWorkflow>(),
            sp.GetRequiredService<Library.OpenLibraryItemsWorkflow>(),
            sp.GetRequiredService<Library.MarkFinalStormsWorkflow>()));
        services.AddSingleton(sp => new Library.PinWeatherRunWorkflow(
            sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>(),
            sp.GetRequiredService<Library.ILibraryDownloader>()));
        services.AddSingleton(sp => new Library.StormAdvisoryWatch(
            sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>(),
            sp.GetRequiredService<Library.MarkFinalStormsWorkflow>(),
            sp.GetRequiredService<Library.LoadLatestWeatherRunWorkflow>(),
            sp.GetRequiredService<INotificationService>()));
        services.AddSingleton(sp => new Library.WeatherRunMonitor(
            sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>(),
            sp.GetRequiredService<Library.LibraryRows>(),
            sp.GetRequiredService<Library.LoadLatestWeatherRunWorkflow>(),
            sp.GetRequiredService<Library.StormAdvisoryWatch>(),
            sp.GetRequiredService<TimeProvider>(),
            UiThread.RunOrPost));
        services.AddSingleton<LibraryTimeSource>(sp => new LibraryTimeSource(
            sp.GetRequiredService<Library.LibraryRows>(),
            sp.GetRequiredService<Library.OpenLibraryItemsWorkflow>(),
            sp.GetRequiredService<Library.DownloadLibraryItemsWorkflow>(),
            (sourceId, key) => sp.GetRequiredService<LibraryListViewModel>().Reveal(sourceId, key),
            sp.GetOperationalTime(),
            // Always defers, even on the UI thread, so a burst of changes raises Changed once.
            UiThread.Post));
        services.AddSingleton<ILibraryTimeSource>(sp => sp.GetRequiredService<LibraryTimeSource>());
        services.AddSingleton<LayerStackViewModel>();
        // Each hit's feature type is a Chart reference term (symbol dictionary R9b, #1681).
        services.AddSingleton(sp => new FeatureSearchViewModel(
            sp.GetRequiredService<IFeatureSearchService>(),
            sp.GetRequiredService<IPickService>())
        {
            Terms = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ReferenceTerms>(),
        });
        EncDotNet.S100.Viewer.Services.DynamicSources.Ais.VesselsPanelServiceCollectionExtensions.AddVesselsPanel(services);
        // Settings (#1398): one service holds them; the Settings panel lists
        // its pages, each registered as an ISettingsPage.
        // Data source design note D7: API keys live in the platform secret store.
        services.AddSingleton<EncDotNet.S100.Viewer.Services.Secrets.ISecretStore>(
            _ => EncDotNet.S100.Viewer.Services.Secrets.PlatformSecretStore.Create());
        services.AddSingleton<ViewerSettingsService>();
        services.AddSingleton<EncDotNet.S100.Viewer.Services.Depth.IWaterLevelAdjustmentSettings>(sp =>
            sp.GetRequiredService<ViewerSettingsService>());
        services.AddSingleton<EncDotNet.S100.Viewer.Services.PassageCheck.IRouteWeatherLimits>(sp =>
            sp.GetRequiredService<ViewerSettingsService>());
        services.AddSingleton<ResetApplicationDataWorkflow>();
        services.AddSingleton(UiLanguages.Installed);
        services.AddSettingsPage<GeneralSettingsPageViewModel>();
        services.AddSettingsPage<AppearanceSettingsPageViewModel>();
        services.AddSettingsPage<ChartSettingsPageViewModel>();
        services.AddSingleton<ISettingsPage>(sp => sp.GetRequiredService<CataloguesViewModel>());
        services.AddSettingsPage<VesselsSettingsPageViewModel>();
        services.AddSettingsPage<IntegrationsSettingsPageViewModel>();
        services.AddSingleton<ISettingsPage>(sp => sp.GetRequiredService<ViewModels.Keys.KeysAndCertificatesViewModel>());
        services.AddSettingsPage<AdvancedSettingsPageViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<PaletteMenuViewModel>();
        services.AddSingleton<IMarinerSettingsProvider, MarinerSettingsProvider>();
        services.AddSingleton<MapPresentationStateProjection>();
        services.AddSingleton(sp =>
            sp.GetRequiredService<MapPresentationStateProjection>().CreateSnapshot());
        // AML display controls (#1374): product switches and scale bands, and
        // the CLB presence they decide. Attached to the datasets once the
        // container is built, since the presentation projection reads it.
        services.AddSingleton(sp => new AmlDisplayService(
            sp.GetRequiredService<EcdisDisplayState>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ISettledMapViewportNotifier>(),
            sp.GetRequiredService<IActiveMap>(),
            UiThread.RunOrPost));
        services.AddSingleton<IAmlClbPresence>(sp => sp.GetRequiredService<AmlDisplayService>());
        services.AddSingleton<ViewerPresentationCoordinator>();
        services.AddSingleton<PresentationRevealCoordinator>();
        services.AddSingleton<ITimeFormatProvider, TimeFormatProvider>();
        // What the S-104, S-111 and depth charts of Object Information follow (#1401).
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.StationChartContext(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PickedViewTime>(),
            sp.GetRequiredService<ITimeFormatProvider>(),
            sp.GetRequiredService<IMarinerSettingsProvider>(),
            sp.GetRequiredService<IThemeService>()));
        // Warning cards link to, zoom through and open in the warnings panel (#932).
        services.AddSingleton(sp => new PickWarningCardsViewModel(
            sp.GetRequiredService<NavigationalWarningsViewModel>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PickedViewTime>(),
            sp.GetRequiredService<ITimeFormatProvider>()));
        services.AddSingleton<PickReportViewModel>(sp =>
        {
            var pick = new PickReportViewModel(
                sp.GetRequiredService<IPickService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.StationChartContext>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ExaminerLinks>(),
                sp.GetRequiredService<PickWarningCardsViewModel>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ObjectInformationSelection>());
            // Symbol dictionary R9 (#1678): names and listed values are terms,
            // and F1 / Open in reference open the feature type's entry.
            pick.Terms = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ReferenceTerms>();
            pick.Post = UiThread.RunOrPost;
            // What the live sonar saw at the pick, under the depth card (#2139).
            pick.AttachSonar(sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Sonar.SonarService>());
            // Object information reads the picked map's time (split map step 3 D11).
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PickedViewTime>().Follow(pick);
            // The depth card's "The chart shows charted depths" line (#1191).
            if (sp.GetService<EncDotNet.S100.Viewer.Services.Depth.DepthBasisService>() is { } depthBasis)
            {
                pick.SetDepthBasis(depthBasis.Current);
                depthBasis.Changed += (_, _) => pick.SetDepthBasis(depthBasis.Current);
            }
            return pick;
        });
        services.AddSingleton<IForecastRunRefresher>(sp => new LibraryForecastRunRefresher(sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>()));
        services.AddSingleton<TimelineMapScope>(sp => new TimelineMapScope(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ISettledMapViewportNotifier>(),
            sp.GetRequiredService<DatasetsViewModel>()));
        services.AddSingleton<ITimelineMapScope>(sp => sp.GetRequiredService<TimelineMapScope>());
        // Depth basis indicator (#1191) and chart-wide water level adjustment
        // (#1132): one service builds the water level the depth layers add and
        // reports what the drawn chart applies.
        // Tide predictions as a water-level source (#1451, design D1): the switch
        // hands the cached station list to the shared source cache.
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.Depth.TidePredictionSourceService(
            sp.GetRequiredService<ViewerSettingsService>(),
            sp.GetRequiredService<EncDotNet.S100.Datasets.Pipelines.Navigation.RouteCheckSourceCache>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Tides.TideStationListService>(),
            UiThread.RunOrPost));
        services.AddSingleton(sp =>
        {
            // The water level reads the source cache, so the prediction switch
            // must be applied to it before the first read.
            _ = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Depth.TidePredictionSourceService>();
            return new EncDotNet.S100.Viewer.Services.Depth.ViewerWaterLevelCatalog(
                sp.GetRequiredService<ViewerDatasetCatalog>(),
                sp.GetRequiredService<EncDotNet.S100.Datasets.Pipelines.Navigation.RouteCheckSourceCache>());
        });
        // One setting, applied at each map's own time (split map step 3 §2.5).
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.Depth.ChartWaterLevelAdjustmentService(
            sp.GetRequiredService<ViewerSettingsService>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapTimes>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Depth.ViewerWaterLevelCatalog>()));
        services.AddSingleton<EncDotNet.S100.Viewer.Services.Depth.IWaterLevelAdjustmentState>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Depth.ChartWaterLevelAdjustmentService>());
        services.AddSingleton<EncDotNet.S100.Viewer.Services.Depth.IDepthAdjustmentRequests>(sp =>
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Depth.ChartWaterLevelAdjustmentService>());
        // Chart reference (#1635, symbol dictionary R2): one index per product,
        // built on first use and dropped when its catalogues change. The
        // product list puts those with datasets open first (D4).
        services.AddSingleton(sp =>
        {
            var datasets = sp.GetRequiredService<DatasetsViewModel>();
            return new EncDotNet.S100.Viewer.Services.ChartReference.ChartReferenceService(
                sp.GetRequiredService<EncDotNet.S100.Features.FeatureCatalogueManager>(),
                sp.GetRequiredService<PortrayalCatalogueManager>(),
                () => datasets.Entries.Where(e => !e.IsSource).Select(e => e.PortrayalSpec),
                // Probe results (R13a): committed ones for the bundled catalogues;
                // others are probed in the background on LuaCSharp, whichever
                // engine draws the map, and cached here.
                probeCacheDirectory: sp.GetRequiredService<ViewerDataPaths>().RuleProbeCacheDirectory,
                traceEngine: () => ViewerLuaEngine.Create(EncDotNet.S100.Scripting.LuaEngineKind.LuaCSharp),
                // It describes the edition the policy draws with (D15).
                editions: sp.GetRequiredService<CatalogueRegistry>().Editions);
        });
        // Chart reference glyphs (#1636, R3): drawn once per entry, palette and
        // size, and drawn again after a palette change.
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.ChartReference.ChartReferenceGlyphCache(
            sp.GetRequiredService<ViewerSettingsService>()));
        // The Chart reference activity (#1637, R4). The product combo follows
        // the Datasets panel's rows, as LegendService does: the service's
        // product list has no change event of its own.
        services.AddSingleton(sp =>
        {
            var datasets = sp.GetRequiredService<DatasetsViewModel>();
            var reference = new EncDotNet.S100.Viewer.ViewModels.ChartReference.ChartReferenceViewModel(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ChartReferenceService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ChartReferenceGlyphCache>(),
                sp.GetRequiredService<ViewerSettingsService>(),
                UiThread.RunOrPost);
            datasets.Entries.CollectionChanged += (_, _) => UiThread.RunOrPost(reference.RefreshProducts);
            datasets.EntryPortrayalSpecChanged += (_, _) => UiThread.RunOrPost(reference.RefreshProducts);
            // In view and hover to find (#1638, R5) read the Legend tab's services.
            reference.ConnectMap(new EncDotNet.S100.Viewer.Services.ChartReference.ChartReferenceMap(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Legends.LegendService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Legends.LegendFindService>()));
            // Open as page (#1639); the layout is resolved on click, since it
            // is built from the tabs, which hold this view model.
            reference.OpenPageCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(
                () => sp.GetRequiredService<ShellLayoutViewModel>().ShowChartReferencePageCommand.Execute(null));
            // Selecting a row opens its entry in the Reference tab (R7, #1650).
            reference.OpenEntry = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ReferenceNavigator>().Open;
            // The product header (catalogue-panels D8, D9, CR4): the catalogues
            // in use, Catalogues… at the product, and the eXaminer link. The
            // Catalogues activity is resolved on click, since it resolves this
            // view model for Open in Chart reference.
            reference.ProductHeader = new EncDotNet.S100.Viewer.ViewModels.ChartReference.ChartReferenceProductHeaderViewModel(
                reference,
                sp.GetRequiredService<CatalogueRegistry>(),
                sp.GetRequiredService<ExaminerLinks>(),
                spec => sp.GetRequiredService<CataloguesViewModel>().ShowProduct(spec),
                UiThread.RunOrPost);
            return reference;
        });
        // The Reference tab's trail (R7, #1650): one entry at a time, with
        // back, forward and a breadcrumb; MCP open_chart_reference uses it too.
        services.AddSingleton<EncDotNet.S100.Viewer.Services.ChartReference.ReferenceNavigator>();
        // Terms and peeks (R8, #1651): the Legend tab's catalogue key rows and
        // the mariner settings' names open entries in the Reference tab; each
        // entry reads them over its own index.
        services.AddSingleton(sp =>
        {
            var settings = sp.GetRequiredService<ViewerSettingsService>();
            return EncDotNet.S100.Viewer.Services.ChartReference.ReferenceTerms.For(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ChartReferenceService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ChartReferenceGlyphCache>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ReferenceNavigator>(),
                sp.GetRequiredService<IS100ExaminerLinkBuilder>(),
                sp.GetRequiredService<IUrlOpener>(),
                () => settings.SimplifiedSymbols);
        });
        services.AddSingleton(sp =>
        {
            var tab = new EncDotNet.S100.Viewer.ViewModels.ChartReference.ReferenceViewModel(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ReferenceNavigator>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ChartReferenceService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ChartReferenceGlyphCache>(),
                sp.GetRequiredService<ViewerSettingsService>(),
                UiThread.RunOrPost);
            // A feature type's In view and Find read the Legend tab's services, as R5 does.
            tab.ConnectMap(new EncDotNet.S100.Viewer.Services.ChartReference.ChartReferenceMap(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Legends.LegendService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Legends.LegendFindService>()));
            tab.Terms = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ReferenceTerms>();
            // The layout is resolved on click, since it is built from the tabs, which hold this view model.
            tab.ShowChartReferenceCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(
                () => sp.GetRequiredService<ShellLayoutViewModel>().ShowChartReferenceCommand.Execute(null));
            // Change in Display settings: the mariner settings are on Settings > Chart,
            // opened at the setting's switch (#1680).
            tab.ChangeSetting = code => ShowChartSetting(sp, code);
            return tab;
        });
        // The Chart reference page (#1639, R6): the same view model as the
        // activity, as tiles over the map. Its switches preview only.
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.ViewModels.ChartReference.ChartReferencePageViewModel(
            sp.GetRequiredService<EncDotNet.S100.Viewer.ViewModels.ChartReference.ChartReferenceViewModel>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ChartReferenceService>(),
            sp.GetRequiredService<ViewerSettingsService>(),
            UiThread.RunOrPost));
        // Legends (#1402, D1): one service gathers every legend row; the
        // Legend tab, the route-check card and MCP get_legend read it.
        services.AddSingleton(sp =>
        {
            var settings = sp.GetRequiredService<ViewerSettingsService>();
            var legend = new EncDotNet.S100.Viewer.Services.Legends.LegendService(
                sp.GetRequiredService<IDatasetLoaderService>(),
                sp.GetRequiredService<DatasetsViewModel>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ISettledMapViewportNotifier>(),
                sp.GetRequiredService<IActiveMap>(),
                settings.SelectedPalette,
                UiThread.PostBackground);
            settings.PaletteChanged += legend.SetPalette;
            // #1408 (D5, D6): the route check's section goes on top while Check
            // route is on; the map card draws the same section.
            legend.AddSource(new EncDotNet.S100.Viewer.Services.PassageCheck.RouteCheckLegendSource(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>(),
                sp.GetService<EncDotNet.S100.Viewer.Services.PassageCheck.PassageCheckService>(),
                () => legend.Palette));
            // #1453 (tide predictions D4): the predicted tide stations' key,
            // shown while their live feed is on.
            var tideStations = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Tides.TideStationsOverlay>();
            var viewTime = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.IViewTime>();
            var timeFormat = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ITimeFormatProvider>();
            legend.AddSource(new EncDotNet.S100.Viewer.Services.Tides.TideStationLegendSource(
                tideStations,
                () => legend.Palette,
                () => timeFormat.Current,
                () => viewTime.Current.UtcDateTime));
            // #1454 (D16): the current stations' key.
            legend.AddSource(new EncDotNet.S100.Viewer.Services.Tides.CurrentStationLegendSource(
                tideStations,
                () => legend.Palette,
                () => timeFormat.Current,
                () => viewTime.Current.UtcDateTime));
            return legend;
        });
        // Hover to find (#1412, legends D19): a hovered Legend row rings its features.
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.Legends.LegendFindService(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Legends.LegendService>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.IMapViewportNotifier>(),
            sp.GetRequiredService<TimeProvider>(),
            UiThread.RunOrPost));
        // The tide stations in a view: DEPTHS and each pane's time chip (split map step 3 D25).
        services.AddSingleton<EncDotNet.S100.Viewer.Services.Tides.ITidePredictionsInView>(sp =>
            new EncDotNet.S100.Viewer.Services.Tides.TidePredictionsInViewSource(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Tides.TideStationListService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Depth.TidePredictionSourceService>()));
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.Depth.DepthBasisService(
            sp.GetRequiredService<IDatasetLoaderService>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.IMapViewportNotifier>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.IViewTime>(),
            map => sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapTimes>().CurrentOf(map),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Depth.IWaterLevelAdjustmentState>(),
            sp.GetRequiredService<ITimelineMapScope>(),
            UiThread.PostBackground,
            Task.Run,
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Tides.ITidePredictionsInView>()));
        // The S-98 position legend (#1407, legends D17): the Legend tab's first row.
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.Legends.PositionLegendService(
            sp.GetRequiredService<IDatasetLoaderService>(),
            sp.GetRequiredService<DatasetsViewModel>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.IMapViewportNotifier>(),
            sp.GetRequiredService<IActiveMap>(),
            sp.GetRequiredService<IMarinerSettingsProvider>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Depth.DepthBasisService>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Legends.LegendService>(),
            UiThread.PostBackground,
            Task.Run));
        services.AddSingleton<TimelineViewModel>(sp =>
        {
            var timeline = new TimelineViewModel(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ActiveViewTime>(),
                sp.GetRequiredService<ITimeFormatProvider>(),
                UiThread.RunOrPost,
                sp.GetRequiredService<IForecastRunRefresher>(),
                sp.GetRequiredService<TimeRefreshProgress>(),
                sp.GetRequiredService<ITimelineMapScope>(),
                sp.GetRequiredService<ILibraryTimeSource>());
            // Passage lanes and Follow passage (#904).
            timeline.AttachPassage(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.PassageCheckService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.FollowPassageService>());
            // Tide predictions lane (#1453, D14), and the view time while
            // predictions are on with nothing timed loaded.
            var tideStations = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Tides.TideStationsOverlay>().Source;
            timeline.AttachTidePredictions(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Tides.TideStationListService>(),
                tideStations,
                sp.GetService<EncDotNet.S100.Viewer.Services.ISettledMapViewportNotifier>());
            _ = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Tides.TidePredictionTimeService>();
            return timeline;
        });
        services.AddSingleton<DisplayToolbarViewModel>();
        services.AddSingleton<TextGroupToolbarViewModel>();
        services.AddSingleton<DisplayModeToolbarViewModel>();
        services.AddSingleton<EcdisLabelOverrideProvider>();
        // Predefined display combinations (#1192): the View pill and the
        // Display controls' View section.
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.DisplayCombinations.DisplayCombinationService(
            sp.GetRequiredService<EcdisDisplayState>(),
            sp.GetRequiredService<IDatasetLoaderService>(),
            sp.GetRequiredService<DatasetsViewModel>(),
            sp.GetRequiredService<ViewerSettings>(),
            action => Avalonia.Threading.Dispatcher.UIThread.Post(action)));
        services.AddSingleton(sp => new DisplayCombinationsViewModel(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DisplayCombinations.DisplayCombinationService>(),
            sp.GetRequiredService<IViewerUiControllerAccessor>()));
        services.AddSingleton(sp =>
        {
            var legend = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Legends.LegendService>();
            return new AmlDisplaySectionViewModel(
                sp.GetRequiredService<AmlDisplayService>(),
                sectionId => legend.Show(sectionId));
        });
        services.AddSingleton<EcdisDisplayPanelViewModel>();
        AddOwnShipPanel(services);
        // The Routes panel (#1400): its Check route content and exchange footer are built here.
        services.AddSingleton(sp => new DisplayFormatting(
            sp.GetRequiredService<ITimeFormatProvider>(),
            sp.GetRequiredService<IMarinerSettingsProvider>()));
        services.AddSingleton(sp => new RouteFindingsViewModel(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.RouteFindingsService>(),
            // The findings list's inline Warning cards open warnings through the panel (#959 E1).
            sp.GetRequiredService<NavigationalWarningsViewModel>()));
        services.AddSingleton(sp => new PassageCheckViewModel(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.PassageCheckService>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>(),
            sp.GetRequiredService<DisplayFormatting>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.RouteFindingsService>(),
            sp.GetRequiredService<RouteFindingsViewModel>()));
        services.AddSingleton(sp => new RouteExchangeFooterViewModel(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RouteExchangeService>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.IRouteDialogs>(),
            sp.GetRequiredService<IUrlOpener>()));
        services.AddSingleton(sp => new RoutesPanelViewModel(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>(),
            sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>(),
            sp.GetRequiredService<DisplayFormatting>(),
            sp.GetRequiredService<PassageCheckViewModel>(),
            sp.GetRequiredService<RouteExchangeFooterViewModel>(),
            route => sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipRouteFollower>().Follow(route),
            sp.GetRequiredService<RouteTrafficViewModel>(),
            sp.GetService<EncDotNet.S100.Viewer.Services.Voyages.VoyageBindingService>(),
            sp.GetService<EncDotNet.S100.Viewer.Services.RouteSyncService>(),
            sp.GetService<EncDotNet.S100.Viewer.Services.RouteSyncService>() is { } routeSync
                ? (Action)(() =>
                {
                    var dialogs = sp.GetRequiredService<ShadUI.DialogManager>();
                    var dialog = new RouteSourcesDialogViewModel(
                        routeSync,
                        sp.GetService<EncDotNet.S100.Viewer.Services.Addins.IAddinReviewShell>(),
                        time: sp.GetRequiredService<TimeProvider>(),
                        post: UiThread.Post);
                    dialog.Closed += (_, _) =>
                    {
                        dialogs.Close(dialog);
                        dialog.Dispose();
                    };
                    dialogs.CreateDialog(dialog).Dismissible().WithMaxWidth(560).Show();
                })
                : null,
            sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.Aml.AmlNoticeStore(
            sp.GetRequiredService<ViewerDataPaths>().AmlNoticesFilePath,
            sp.GetRequiredService<ViewerSettings>().IsReadOnly,
            sp.GetService<Microsoft.Extensions.Logging.ILogger<EncDotNet.S100.Viewer.Services.Aml.AmlNoticeStore>>()));
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.Aml.AmlSessionService(
            sp.GetRequiredService<DatasetsViewModel>(),
            sp.GetRequiredService<StatusBarViewModel>().AmlMarking,
            sp.GetRequiredService<INotificationService>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Aml.AmlNoticeStore>(),
            UiThread.Post,
            Task.Delay,
            (cell, header) => EncDotNet.S100.Viewer.Services.Aml.AmlNoticeDetails.Open(
                cell,
                header,
                sp.GetRequiredService<LibraryPanelViewModel>(),
                sp.GetRequiredService<DatasetsViewModel>(),
                sp.GetRequiredService<ShellLayoutViewModel>())));
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.NavigationalWarningSeenStore(
            sp.GetRequiredService<ViewerDataPaths>().NavigationalWarningsFilePath,
            sp.GetRequiredService<ViewerSettings>().IsReadOnly,
            sp.GetService<Microsoft.Extensions.Logging.ILogger<EncDotNet.S100.Viewer.Services.NavigationalWarningSeenStore>>()));
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.NavigationalWarningClassificationStore(
            sp.GetRequiredService<ViewerDataPaths>().NavigationalWarningClassificationsFilePath,
            sp.GetRequiredService<ViewerSettings>().IsReadOnly,
            sp.GetService<Microsoft.Extensions.Logging.ILogger<EncDotNet.S100.Viewer.Services.NavigationalWarningClassificationStore>>()));
        services.AddSingleton<EncDotNet.S100.Viewer.Services.INavigationalWarningSources>(sp =>
        {
            // A warning's source and freshness: SECOM services and shared feeds report when they last answered (#932).
            var secom = sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.SecomSourceIndexer>();
            var feeds = sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.S100FeedIndexer>();
            var catalogues = sp.GetRequiredService<EncDotNet.S100.Collections.Indexing.S100CatalogueFeedIndexer>();
            return new EncDotNet.S100.Viewer.Services.LibraryNavigationalWarningSources(
                sp.GetRequiredService<EncDotNet.S100.Collections.Library.CollectionLibrary>(),
                sp.GetRequiredService<DatasetsViewModel>(),
                sp.GetRequiredService<Library.ILibraryDownloader>(),
                source => source switch
                {
                    EncDotNet.S100.Collections.SecomSource service => secom.HealthOf(service),
                    EncDotNet.S100.Collections.S100FeedSource feed => feeds.HealthOf(feed.FeedUri),
                    EncDotNet.S100.Collections.S100CatalogueFeedSource catalogue => catalogues.HealthOf(catalogue.CatalogUri),
                    _ => null,
                },
                sp.GetRequiredService<Library.LibrarySourceNames>().Of,
                UiThread.Post);
        });
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.NavigationalWarningsService(
            sp.GetRequiredService<IDatasetLoaderService>(),
            sp.GetRequiredService<DatasetsViewModel>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.INavigationalWarningSources>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.NavigationalWarningSeenStore>(),
            sp.GetOperationalTime(),
            // The NEW distance filter measures from own ship while it is shown, and the active route (#997).
            ownShip: () =>
            {
                var source = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipSource>();
                var fix = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipPositionProvider>().Current;
                return source.IsEnabled && fix is { } f ? new EncDotNet.S100.DataModel.GeoPosition(f.Latitude, f.Longitude) : null;
            },
            activeRoute: () => sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>().Routes.ActiveRoute?.Waypoints
                .Select(w => w.Position).ToList(),
            classifications: sp.GetRequiredService<EncDotNet.S100.Viewer.Services.NavigationalWarningClassificationStore>()));
        // What Object Information shows (#1397): the pick report publishes it,
        // the warnings panel and the warning drawing follow it.
        services.AddSingleton<EncDotNet.S100.Viewer.Services.ObjectInformationSelection>();
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.OpenNavigationalWarningWorkflow(
            sp.GetRequiredService<IPickService>(),
            sp.GetRequiredService<IDatasetLoaderService>(),
            sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.NavigationalWarningsService>()));
        services.AddSingleton(sp => new NavigationalWarningsViewModel(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.NavigationalWarningsService>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.OpenNavigationalWarningWorkflow>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ObjectInformationSelection>(),
            // #959 E3: the checked route's warnings.
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.RouteFindingsService>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.NavigationalWarningDrawingService>(),
            new NavigationalWarningNewOptionsViewModel(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.NavigationalWarningsService>(),
                sp.GetRequiredService<ViewerSettings>(),
                sp.GetOperationalTime()),
            // #2050: the area filter; the watch areas need only the settings.
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Watch.WatchAreaState>(),
            sp.GetService<EncDotNet.S100.Viewer.Services.IViewTime>(),
            sp.GetService<ITimeFormatProvider>(),
            sp.GetOperationalTime()));
        // The docks and activity tabs (#1203: split out of MainViewModel).
        services.AddSingleton(sp => new ShellLayoutViewModel(
            sp.GetRequiredService<ViewerSettings>(),
            sp.GetServices<EncDotNet.S100.Viewer.ViewModels.Activities.IActivityTab>(),
            sp.GetRequiredService<TimelineViewModel>(),
            UiThread.Post));
        services.AddSingleton(sp => new MapToolsViewModel(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MeasureSession>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.ViewModels.MeasureCardViewModel>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Tools.RangeBearingState>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Tools.CrossSectionState>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>(),
            sp.GetRequiredService<ViewerSettingsService>(),
            sp.GetService<EncDotNet.S100.Viewer.Services.Watch.WatchAreaEditor>()));
        services.AddSingleton(sp => new StatusBarViewModel(
            sp.GetRequiredService<McpServerHost>(),
            sp.GetRequiredService<INotificationService>(),
            UiThread.Post,
            sp.GetRequiredService<TrafficIndicatorViewModel>(),
            sp.GetRequiredService<OwnShipStatusViewModel>()));
        services.AddSingleton<IChartSheetExportService>(sp => new ChartSheetExportService(
            sp.GetRequiredService<ICapabilityAccessor<IImageRenderer>>(),
            sp.GetRequiredService<ICapabilityAccessor<IMapCoordinateConverter>>(),
            sp.GetRequiredService<ViewerDatasetCatalog>(),
            () => sp.GetRequiredService<ViewerSettingsService>().SelectedPalette,
            () => sp.GetRequiredService<CatalogueRegistry>().ChartTheme));
        services.AddSingleton<Func<ExportChartSheetDialogViewModel>>(sp => () =>
        {
            var dialogManager = sp.GetRequiredService<ShadUI.DialogManager>();
            var files = sp.GetRequiredService<IFileDialogService>();
            var notifications = sp.GetRequiredService<INotificationService>();
            var testSave = StartupOptions?.McpTestHooks == true
                ? Environment.GetEnvironmentVariable(RouteDialogs.TestSaveVariable)
                : null;
            return new ExportChartSheetDialogViewModel(
                sp.GetRequiredService<IChartSheetExportService>(),
                pickSaveFileAsync: (suggested, ext) =>
                    !string.IsNullOrWhiteSpace(testSave)
                        ? Task.FromResult<string?>(testSave)
                        : files.SaveChartSheetAsync(
                            (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow,
                            suggested,
                            ext),
                close: d => dialogManager.Close(d),
                onExported: savedPath => notifications
                    .Create(Strings.ExportChartSheet_SavedTitle)
                    .WithSeverity(NotificationSeverity.Success)
                    .WithContent(string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.ExportChartSheet_SavedBody, savedPath))
                    .Show());
        });

        services.AddSingleton(sp => new AppCommandsViewModel(
            sp.GetRequiredService<IThemeService>(),
            sp.GetRequiredService<ShadUI.DialogManager>(),
            sp.GetRequiredService<Func<FeedbackDialogViewModel>>(),
            sp.GetRequiredService<Func<AboutDialogViewModel>>(),
            sp.GetRequiredService<Func<ExportChartSheetDialogViewModel>>()));
        services.AddSingleton(sp => new DatasetOpeningViewModel(
            sp.GetRequiredService<IRecentFilesService>(),
            sp.GetRequiredService<INotificationService>(),
            sp.GetRequiredService<DatasetsViewModel>(),
            sp.GetRequiredService<ShellLayoutViewModel>()));
        services.AddSingleton(sp => new MapChromeViewModel(
            sp.GetRequiredService<DisplayToolbarViewModel>(),
            sp.GetRequiredService<TextGroupToolbarViewModel>(),
            sp.GetRequiredService<DisplayModeToolbarViewModel>(),
            sp.GetRequiredService<DisplayCombinationsViewModel>(),
            sp.GetRequiredService<NavigationalWarningsViewModel>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.NavigationalWarningDrawingService>(),
            sp.GetRequiredService<NotLiveIndicatorViewModel>()));
        services.AddSingleton<Services.Liveness.LiveStatusService>();
        services.AddSingleton(sp => new NotLiveIndicatorViewModel(
            sp.GetRequiredService<Services.Liveness.LiveStatusService>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ITimeFormatProvider>(),
            UiThread.Post));
        services.AddSingleton<MainViewModel>();
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.DateDependentDrawingService(
            sp.GetRequiredService<IDatasetLoaderService>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapTimes>(),
            sp.GetService<EncDotNet.S100.Viewer.Services.ITimeFormatProvider>(),
            sp.GetOperationalTime(),
            UiThread.Post));
        services.AddSingleton(sp =>
        {
            var drawing = new EncDotNet.S100.Viewer.Services.NavigationalWarningDrawingService(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.NavigationalWarningsService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapTimes>(),
                sp.GetRequiredService<ViewerSettings>(),
                sp.GetRequiredService<IDatasetLoaderService>(),
                sp.GetOperationalTime(),
                UiThread.Post,
                sp.GetRequiredService<EcdisDisplayState>());
            drawing.Follow(sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ObjectInformationSelection>());
            return drawing;
        });

        // Activity-tab registry. Adding a new tab is a single AddActivityTab
        // line plus the VM registration above and a View under Views/ — no
        // edits to MainWindow.axaml. Ids match the legacy ActivityKind enum
        // names so existing ViewerSettings.LastSelectedActivity values
        // round-trip unchanged.
        // Activity tabs are ordered by importance via IActivityTab.Order
        // (ascending top-to-bottom). Data sources come first, then the
        // display / interaction tools, then the live overlays, then the
        // reference catalogues; Settings is pinned to the bottom
        // (order >= 1000). Tabs that can be hidden (Vessels) are
        // never persisted as last-selected so they can't be restored
        // while hidden.
        services.AddActivityTab<DatasetsViewModel, DatasetsView>(
            id: "Datasets",
            order: 10,
            title: static () => Strings.Pane_Datasets,
            name: Strings.Label_Activity_Datasets,
            tooltip: Strings.Tooltip_Datasets,
            iconFactory: static () => new FluentIcon { Icon = Icon.Layer, IconVariant = IconVariant.Regular, FontSize = 22 });
        services.AddActivityTab<LibraryPanelViewModel, LibraryPanelView>(
            id: LibraryImportCoordinator.LibraryPanelId,
            order: 20,
            title: static () => Strings.Pane_Library,
            name: Strings.Label_Activity_Library,
            tooltip: Strings.Tooltip_Library,
            iconFactory: static () => new FluentIcon { Icon = Icon.Library, IconVariant = IconVariant.Regular, FontSize = 22 });
        // Navigational warnings (#932): shown only while warning datasets or
        // collections are loaded.
        services.AddActivityTab<NavigationalWarningsViewModel, NavigationalWarningsView>(
            id: "NavigationalWarnings",
            order: 25,
            title: static () => Strings.Pane_NavigationalWarnings,
            name: Strings.Label_Activity_NavigationalWarnings,
            tooltip: Strings.Tooltip_NavigationalWarnings,
            iconFactory: static () => new FluentIcon { Icon = Icon.Warning, IconVariant = IconVariant.Regular, FontSize = 22 },
            persistAsLastSelected: false,
            visibilitySourceFactory: static sp =>
                new EncDotNet.S100.Viewer.ViewModels.Activities.NavigationalWarningsVisibilitySource(
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.NavigationalWarningsService>()));
        services.AddActivityTab<EcdisDisplayPanelViewModel, EcdisDisplayPanelView>(
            id: "EcdisDisplay",
            order: 30,
            title: static () => Strings.Pane_EcdisDisplay,
            name: Strings.Label_Activity_EcdisDisplay,
            tooltip: Strings.Tooltip_EcdisDisplay,
            iconFactory: static () => new FluentIcon { Icon = Icon.Eye, IconVariant = IconVariant.Regular, FontSize = 22 });
        services.AddActivityTab<FeatureSearchViewModel, FeatureSearchView>(
            id: "Search",
            order: 50,
            title: static () => Strings.Pane_Search,
            name: Strings.Label_Activity_Search,
            tooltip: Strings.Tooltip_Search,
            iconFactory: static () => new FluentIcon { Icon = Icon.Search, IconVariant = IconVariant.Regular, FontSize = 22 });
        // Chart reference (#1637, symbol dictionary D1, D2): after Feature search.
        services.AddActivityTab<EncDotNet.S100.Viewer.ViewModels.ChartReference.ChartReferenceViewModel, ChartReferenceView>(
            id: ShellLayoutViewModel.ChartReferenceTabId,
            order: 52,
            title: static () => Strings.Pane_ChartReference,
            name: Strings.Label_Activity_ChartReference,
            tooltip: Strings.Tooltip_ChartReference,
            iconFactory: static () => new FluentIcon { Icon = Icon.BookCompass, IconVariant = IconVariant.Regular, FontSize = 22 },
            // The Legend tab's Show all opens it (#1638, R5).
            autoOpenOnContentSignal: true);
        // Its page (#1639): across the content area, as Settings is, and with
        // no activity-bar button; only Open as page shows it.
        services.AddActivityTab<EncDotNet.S100.Viewer.ViewModels.ChartReference.ChartReferencePageViewModel, ChartReferencePageView>(
            id: ShellLayoutViewModel.ChartReferencePageTabId,
            order: 53,
            title: static () => Strings.Pane_ChartReference,
            name: Strings.Label_Activity_ChartReference,
            tooltip: Strings.Tooltip_ChartReferenceOpenPage,
            iconFactory: static () => new FluentIcon { Icon = Icon.BookCompass, IconVariant = IconVariant.Regular, FontSize = 22 },
            persistAsLastSelected: false,
            fillsContent: true,
            showsInActivityBar: false);
        services.AddActivityTab<RoutesPanelViewModel, RoutesView>(
            id: "Routes",
            order: 55,
            title: static () => Strings.Pane_Routes,
            name: Strings.Label_Activity_Routes,
            tooltip: Strings.Tooltip_RoutesPanel,
            iconFactory: static () => new FluentIcon { Icon = Icon.Flow, IconVariant = IconVariant.Regular, FontSize = 22 },
            persistAsLastSelected: false);
        // Vessels tab — shown only while an AIS entry is loaded (AisPresence).
        services.AddActivityTab<VesselListViewModel, VesselListView>(
            id: "Vessels",
            order: 60,
            title: static () => Strings.Pane_Vessels,
            name: Strings.Label_Activity_Vessels,
            tooltip: Strings.Tooltip_Vessels,
            iconFactory: static () => new FluentIcon { Icon = Icon.VehicleShip, IconVariant = IconVariant.Regular, FontSize = 22 },
            persistAsLastSelected: false,
            visibilitySourceFactory: static sp =>
                new EncDotNet.S100.Viewer.ViewModels.Activities.AisOverlayVisibilitySource(
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.AisPresence>()),
            badgeFactory: static sp =>
                EncDotNet.S100.Viewer.ViewModels.Activities.TrafficAlertBadge.ForOwnShip(
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.ITrafficAlertService>(),
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Voyages.IFleetAlertService>()));
        // Watch (shore watch design note P2, #2043): next to Vessels, shown
        // whenever AIS is on, so "Nothing watched" has a home.
        services.AddActivityTab<EncDotNet.S100.Viewer.ViewModels.Watch.WatchPanelViewModel, EncDotNet.S100.Viewer.Views.WatchPanelView>(
            id: EncDotNet.S100.Viewer.Services.Watch.WatchServiceCollectionExtensions.PanelId,
            order: 62,
            title: static () => Strings.Pane_Watch,
            name: Strings.Label_Activity_Watch,
            tooltip: Strings.Tooltip_Watch,
            iconFactory: static () => new FluentIcon { Icon = Icon.Radar, IconVariant = IconVariant.Regular, FontSize = 22 },
            persistAsLastSelected: false,
            visibilitySourceFactory: static sp =>
                new EncDotNet.S100.Viewer.ViewModels.Activities.AisOverlayVisibilitySource(
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.AisPresence>()),
            badgeFactory: static sp =>
                EncDotNet.S100.Viewer.ViewModels.Activities.TrafficAlertBadge.ForWatch(
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.ITrafficAlertService>(),
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Watch.IWatchReports>()));
        // Own ship tab (own-ship UX design P4) — shown only while own ship is enabled.
        services.AddActivityTab<OwnShipPanelViewModel, OwnShipPanelView>(
            id: OwnShipTabId,
            order: 70,
            title: static () => Strings.Pane_OwnShip,
            name: Strings.Label_Activity_OwnShip,
            tooltip: Strings.Tooltip_OwnShip,
            iconFactory: static () => new FluentIcon { Icon = Icon.TopSpeed, IconVariant = IconVariant.Regular, FontSize = 22 },
            persistAsLastSelected: false,
            visibilitySourceFactory: static sp =>
                new EncDotNet.S100.Viewer.ViewModels.Activities.OwnShipVisibilitySource(
                    sp.GetRequiredService<ViewerSettingsService>()));
        // Forward-looking sonar (#2139): shown only while sonar is enabled.
        services.AddActivityTab<SonarPanelViewModel, SonarPanelView>(
            id: EncDotNet.S100.Viewer.Services.Sonar.SonarServiceCollectionExtensions.PanelId,
            order: 72,
            title: static () => Strings.Pane_Sonar,
            name: Strings.Label_Activity_Sonar,
            tooltip: Strings.Tooltip_Sonar,
            iconFactory: static () => new FluentIcon { Icon = Icon.SoundWaveCircle, IconVariant = IconVariant.Regular, FontSize = 22 },
            persistAsLastSelected: false,
            visibilitySourceFactory: static sp =>
                new EncDotNet.S100.Viewer.ViewModels.Activities.SonarVisibilitySource(
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Sonar.SonarState>()));
        services.AddActivityTab<SettingsViewModel, SettingsView>(
            id: "Settings",
            order: 1000,
            title: static () => Strings.Pane_Settings,
            name: Strings.Label_Activity_Settings,
            tooltip: Strings.Tooltip_Settings,
            iconFactory: static () => new FluentIcon { Icon = Icon.Settings, IconVariant = IconVariant.Regular, FontSize = 22 },
            persistAsLastSelected: false,
            fillsContent: true);

        // PR-M4: Pick Report lives in the right dock; auto-opens when a
        // feature is picked. No switcher UI; chrome bar in MainWindow
        // owns the close button. Title reuses the existing pane string.
        services.AddActivityTab<PickReportViewModel, PickReportView>(
            id: ShellLayoutViewModel.PickReportTabId,
            order: 10,
            title: static () => Strings.Pick_PanelTitle,
            name: Strings.Label_Activity_PickReport,
            tooltip: Strings.Pick_PanelTitle,
            iconFactory: static () => new FluentIcon { Icon = Icon.Cursor, IconVariant = IconVariant.Regular, FontSize = 22 },
            persistAsLastSelected: false,
            dock: TabDock.Right,
            autoOpenOnContentSignal: true);

        // Legends (#1404, D2): the Legend tab after Object information. It never
        // opens by itself (D14); LegendService.Show raises its content signal.
        services.AddSingleton(sp =>
        {
            var legend = new EncDotNet.S100.Viewer.ViewModels.Legends.LegendViewModel(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Legends.LegendService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.IViewTime>(),
                sp.GetRequiredService<ITimeFormatProvider>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Legends.LegendFindService>(),
                // D7, symbol dictionary R5: Show all in Chart reference.
                spec => sp.GetRequiredService<EncDotNet.S100.Viewer.ViewModels.ChartReference.ChartReferenceViewModel>().ShowAllInView(spec));
            // D7, symbol dictionary R8: catalogue key rows are terms.
            legend.Terms = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.ChartReference.ReferenceTerms>();
            // D17: the S-98 position legend is the fixed first row (#1407).
            legend.PinnedRows.Insert(0, new EncDotNet.S100.Viewer.ViewModels.Legends.PositionLegendRowViewModel(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Legends.PositionLegendService>()));
            return legend;
        });
        services.AddActivityTab<EncDotNet.S100.Viewer.ViewModels.Legends.LegendViewModel, LegendView>(
            id: ShellLayoutViewModel.LegendTabId,
            order: 20,
            title: static () => Strings.Legend_TabTitle,
            name: Strings.Label_Activity_Legend,
            tooltip: Strings.Tooltip_Legend,
            iconFactory: static () => new FluentIcon { Icon = Icon.ColorLine, IconVariant = IconVariant.Regular, FontSize = 22 },
            persistAsLastSelected: false,
            dock: TabDock.Right,
            autoOpenOnContentSignal: true);

        // The Reference tab (symbol dictionary R7, #1650; legends D13, D22):
        // always in the strip, after Object information and the Legend. An
        // entry opened from Chart reference, a link or MCP switches to it.
        services.AddActivityTab<EncDotNet.S100.Viewer.ViewModels.ChartReference.ReferenceViewModel, ReferenceView>(
            id: ShellLayoutViewModel.ReferenceTabId,
            order: 30,
            title: static () => Strings.Reference_TabTitle,
            name: Strings.Label_Activity_Reference,
            tooltip: Strings.Tooltip_Reference,
            iconFactory: static () => new FluentIcon { Icon = Icon.BookInformation, IconVariant = IconVariant.Regular, FontSize = 22 },
            persistAsLastSelected: false,
            dock: TabDock.Right,
            autoOpenOnContentSignal: true);

        // PR-M4: Timeline lives in the bottom dock; auto-opens when a
        // time-aware dataset is loaded.
        services.AddActivityTab<TimelineViewModel, TimelineView>(
            id: "Timeline",
            order: 10,
            title: static () => Strings.TimelinePanel_Title,
            name: Strings.Label_Activity_Timeline,
            tooltip: Strings.TimelinePanel_Title,
            iconFactory: static () => new FluentIcon { Icon = Icon.Clock, IconVariant = IconVariant.Regular, FontSize = 22 },
            persistAsLastSelected: false,
            dock: TabDock.Bottom,
            // The Time HUD shows time-aware data on the map; the dock opens on request (#712 F5).
            autoOpenOnContentSignal: false);

        // Clearance (#902): the profile along the checked route, next to the
        // Timeline in the bottom dock while Check passage is on.
        services.AddSingleton(sp => new ClearanceViewModel(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.PassageCheck.PassageCheckService>(),
            sp.GetService<IMarinerSettingsProvider>(),
            sp.GetService<ITimeFormatProvider>(),
            sp.GetService<IThemeService>()));
        services.AddActivityTab<ClearanceViewModel, ClearanceView>(
            id: ShellLayoutViewModel.ClearanceTabId,
            order: 20,
            title: static () => Strings.Clearance_Title,
            name: Strings.Label_Activity_Clearance,
            tooltip: Strings.Clearance_Title,
            iconFactory: static () => new FluentIcon { Icon = Icon.ChartMultiple, IconVariant = IconVariant.Regular, FontSize = 22 },
            persistAsLastSelected: false,
            dock: TabDock.Bottom,
            visibilitySourceFactory: static sp =>
                new EncDotNet.S100.Viewer.ViewModels.Activities.CheckModeVisibilitySource(
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>()));

        // Cross section (#2126): shown only while there's a section; placing B opens it.
        services.AddSingleton(sp =>
        {
            var settings = sp.GetRequiredService<ViewerSettingsService>();
            return new CrossSectionChartViewModel(
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.CrossSections.CrossSectionService>(),
                sp.GetRequiredService<EncDotNet.S100.Viewer.Services.Depth.IWaterLevelAdjustmentState>(),
                () => settings.WaterLevelAdjustment = EncDotNet.S100.Viewer.Services.Depth.WaterLevelAdjustmentMode.AtViewTime,
                sp.GetService<ITimeFormatProvider>());
        });
        services.AddSingleton(sp => new CrossSectionViewModel(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.CrossSections.CrossSectionService>(),
            sp.GetRequiredService<CrossSectionChartViewModel>(),
            sp.GetService<IMarinerSettingsProvider>(),
            sp.GetService<ITimeFormatProvider>()));
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.CrossSections.CrossSectionPresenter(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Tools.CrossSectionState>(),
            sp.GetRequiredService<ShellLayoutViewModel>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.MapViews>(),
            sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>(),
            UiThread.PostBackground));
        services.AddActivityTab<CrossSectionViewModel, CrossSectionView>(
            id: ShellLayoutViewModel.CrossSectionTabId,
            order: 22,
            title: static () => Strings.CrossSection_Title,
            name: Strings.Label_Activity_CrossSection,
            tooltip: Strings.CrossSection_Title,
            iconFactory: static () => new FluentIcon { Icon = Icon.DataArea, IconVariant = IconVariant.Regular, FontSize = 22 },
            persistAsLastSelected: false,
            dock: TabDock.Bottom,
            visibilitySourceFactory: static sp =>
                new EncDotNet.S100.Viewer.ViewModels.Activities.CrossSectionVisibilitySource(
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Tools.CrossSectionState>()));

        // Validation (validation-findings-ux D1): the selected dataset's
        // findings, between Clearance and Logs. It never opens by itself.
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.ViewModels.Validation.ValidationViewModel(
            sp.GetRequiredService<DatasetsViewModel>()));
        services.AddActivityTab<EncDotNet.S100.Viewer.ViewModels.Validation.ValidationViewModel, ValidationView>(
            id: ShellLayoutViewModel.ValidationTabId,
            order: 25,
            title: static () => Strings.Validation_Title,
            name: Strings.Label_Activity_Validation,
            tooltip: Strings.Tooltip_Validation,
            iconFactory: static () => new FluentIcon { Icon = Icon.ShieldError, IconVariant = IconVariant.Regular, FontSize = 22 },
            persistAsLastSelected: false,
            dock: TabDock.Bottom);

        // Logs (#1080): the recent entries of the always-on log buffer, next to
        // the Timeline and Clearance. Always visible; it never opens by itself.
        services.AddSingleton(sp => new LogsViewModel(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Diagnostics.LogBuffer>(),
            showFeedback: () => sp.GetRequiredService<AppCommandsViewModel>().ShowFeedbackCommand.Execute(null),
            post: UiThread.RunOrPostBackground,
            timeFormat: sp.GetService<ITimeFormatProvider>(),
            time: sp.GetRequiredService<TimeProvider>()));
        services.AddActivityTab<LogsViewModel, LogsView>(
            id: ShellLayoutViewModel.LogsTabId,
            order: 30,
            title: static () => Strings.Pane_Logs,
            name: Strings.Label_Activity_Logs,
            tooltip: Strings.Tooltip_Logs,
            iconFactory: static () => new FluentIcon { Icon = Icon.TextBulletListSquare, IconVariant = IconVariant.Regular, FontSize = 22 },
            persistAsLastSelected: false,
            dock: TabDock.Bottom);

        // Main window — receives only the StartupOptions plus the small set
        // of cross-cutting services it still owns directly. Per-dataset
        // orchestration lives in IDatasetLoaderService / IPickService.
        services.AddSingleton<MainWindow>(sp => new MainWindow(
            StartupOptions,
            sp.GetRequiredService<MainViewModel>(),
            sp.GetRequiredService<ILibraryImporter>(),
            sp.GetRequiredService<IRecentFilesService>(),
            sp.GetRequiredService<IDatasetLoaderService>(),
            sp.GetRequiredService<IPickService>(),
            sp.GetRequiredService<IFileDialogService>(),
            sp.GetRequiredService<IExchangeSetService>(),
            sp.GetRequiredService<IUpdateNotificationCoordinator>()));

        return services.BuildServiceProvider();
    }

    private static void LogCrash(string label, string message)
    {
        Console.Error.WriteLine($"[{label}] {message}");
        CrashLog.Append(label, message);
        _lastErrorTracker?.Record(label, message);
    }

    /// <summary>
    /// Configures the unclean-shutdown sentinel for this run, then begins
    /// a session. When a previous run's marker survived (an unclean
    /// termination), captures every detected crash — with a tail of the
    /// crash log — into the dedicated <see cref="Diagnostics.ICrashHistory"/>
    /// so the feedback report always carries it, and stashes the list on
    /// <see cref="PreviousUncleanShutdowns"/> for the main window to report.
    /// </summary>
    /// <remarks>
    /// Crashes are deliberately routed to the sticky crash history rather
    /// than the single-slot <see cref="Diagnostics.ILastErrorTracker"/>: a
    /// crash is a stronger signal than an ordinary runtime exception and must
    /// not be evicted by a later, non-fatal error before the user sends
    /// feedback.
    /// </remarks>
    private static void DetectPreviousUncleanShutdown()
    {
        var options = StartupOptions;

        // Skip automation runs (--ephemeral, --mcp…, --no-crash-notice):
        // they are force-quit on purpose, so they leave no marker behind and
        // don't surface a stale crash. A crash a normal run left behind stays
        // in place for the next normal launch to report.
        var enabled = options?.CrashDetectionEnabled ?? true;

        var version = typeof(App).Assembly.GetName().Version?.ToString() ?? "0.0.0";

        // Route crash markers under the active data directory so an
        // isolated --data-dir instance keeps them self-contained.
        var markersDir = _services?.GetService<ViewerDataPaths>()?.CrashMarkersDirectory;
        EncDotNet.S100.Viewer.Diagnostics.UncleanShutdownSentinel.Configure(enabled, markersDir);
        var crashed = EncDotNet.S100.Viewer.Diagnostics.UncleanShutdownSentinel.BeginSession(
            version, CaptureCrashes);
        if (crashed.Count == 0)
            return;

        PreviousUncleanShutdowns = crashed;
    }

    /// <summary>
    /// Captures every detected crash (with a tail of the crash log and of
    /// the most recent crashed session's rolling log) into the sticky crash
    /// history so the feedback report always includes it, independent of
    /// any runtime errors recorded later this session.
    /// </summary>
    /// <remarks>
    /// Runs before the sentinel removes the crash markers: while they exist,
    /// another running viewer's log cleanup keeps the crashed session's
    /// newest log file, so the tail read here can't have been pruned.
    /// </remarks>
    private static void CaptureCrashes(
        IReadOnlyList<EncDotNet.S100.Viewer.Diagnostics.PreviousSession> crashed)
    {
        var tail = CrashLog.ReadTail(8000);
        var mostRecent = crashed[^1];
        var sessionLogTail = _services?.GetService<ViewerDataPaths>() is { } paths
            ? EncDotNet.S100.Viewer.Diagnostics.RollingFileLoggerProvider.ReadSessionTail(
                paths.LogsDirectory, mostRecent.Pid, mostRecent.StartedUtc, 16000)
            : null;
        _services?.GetService<EncDotNet.S100.Viewer.Diagnostics.ICrashHistory>()
            ?.Capture(crashed, tail, sessionLogTail);
    }

    /// <summary>
    /// The Own ship panel, its status cell, Centre/Follow and Pick on map
    /// (own-ship UX design P4, P5, P5a).
    /// </summary>
    private static void AddOwnShipPanel(IServiceCollection services)
    {
        services.AddSingleton(sp => new EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipRouteFollower(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipPositionProvider>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipHelm>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipHelmState>(),
            () => sp.GetRequiredService<ViewerSettingsService>().OwnShipOverlayEnabled,
            shown => sp.GetRequiredService<ViewerSettingsService>().OwnShipOverlayEnabled = shown,
            () =>
            {
                var ownShipSettings = sp.GetRequiredService<ViewerSettingsService>();
                if (!ownShipSettings.OwnShipOverlayEnabled)
                    ownShipSettings.OwnShipOverlayEnabled = true;
                sp.GetRequiredService<ShellLayoutViewModel>().SelectTab(OwnShipTabId);
            }));
        services.AddSingleton(sp => new OwnShipPanelViewModel(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipPositionProvider>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipHelm>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipHelmState>(),
            sp.GetRequiredService<ViewerSettingsService>(),
            new OwnShipPanelServices
            {
                Picker = new EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipMapPicker(
                    sp.GetRequiredService<MapToolsViewModel>().Tools,
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipHelm>()),
                MapEditor = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipMapEditor>(),
                ViewCentre = () => sp.GetService<IMapViewportNotifier>()?.Current is { } view
                    ? ToGeo(EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipPlacement.Centre(view))
                    : null,
                RouteStart = () => sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>().Routes.ActiveRoute is { Waypoints.Count: > 0 } route
                    ? route.Waypoints[0].Position
                    : null,
                SelectedWaypoint = () =>
                {
                    var routes = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.RoutesService>();
                    return routes.Routes.ActiveRoute is { } route
                        && routes.SelectedWaypointIndex is { } index
                        && index >= 0 && index < route.Waypoints.Count
                        ? route.Waypoints[index].Position
                        : null;
                },
                SelectedVessel = () =>
                    sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.SelectedVessel>().Mmsi is { } mmsi
                    && sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.Ais.AisLayerSession>().Current is { } layer
                    && layer.Tracker.TryGetTarget(Tracking.TargetId.ForMmsi(mmsi), out var target)
                    && target is not null
                        ? target.LastPosition
                        : null,
                VesselLink = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.IOwnShipVesselLink>(),
                RouteFollower = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.OwnShipRouteFollower>(),
                OpenVesselSettings = () =>
                {
                    sp.GetRequiredService<ShellLayoutViewModel>().SelectTab("Settings");
                    sp.GetRequiredService<SettingsViewModel>().SelectedCategory = SettingsCategory.Vessels;
                },
                SourceController = sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipSourceController>(),
                PositionInputs = sp.GetRequiredService<PositionInputService>(),
                Notifications = sp.GetService<EncDotNet.S100.Viewer.Services.Notifications.INotificationService>(),
                Time = sp.GetOperationalTime(),
                LookAhead = sp.GetService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipLookAhead>(),
                Mariner = sp.GetService<IMarinerSettingsProvider>(),
                CentreOn = pos => sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>().Current?.CenterOn(pos.Latitude, pos.Longitude),
            }));
        services.AddSingleton(sp => new OwnShipStatusViewModel(
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipPositionProvider>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipHelmState>(),
            sp.GetRequiredService<ViewerSettingsService>(),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.IOwnShipVesselLink>(),
            () => sp.GetRequiredService<ShellLayoutViewModel>().SelectTab(OwnShipTabId),
            sp.GetRequiredService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipSourceController>(),
            sp.GetOperationalTime(),
            sp.GetService<EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip.IOwnShipLookAhead>(),
            sp.GetService<IMarinerSettingsProvider>()));

        static EncDotNet.S100.DataModel.GeoPosition ToGeo((double Latitude, double Longitude) p) => new(p.Latitude, p.Longitude);
    }
}
