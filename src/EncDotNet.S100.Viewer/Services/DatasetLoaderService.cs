using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Input.Platform;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Core;
using EncDotNet.S100.Core.Scheduling;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S57;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Rendering.Engine;
using EncDotNet.S100.Viewer.Diagnostics;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Caching;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.ViewModels;
using Mapsui.Layers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Default <see cref="IDatasetLoaderService"/> implementation. Coordinates
/// Viewer load policy and layer rendering while processor lifetime is delegated
/// to <see cref="DatasetProcessorOwner"/>.
/// </summary>
internal sealed class DatasetLoaderService : IDatasetLoaderService, IMapDepthAdjustmentController
{
    private readonly ViewerSettings _settings;
    private readonly PortrayalCatalogueManager _catalogueManager;
    private readonly CatalogueRegistry _catalogues;
    private readonly DatasetPipelineFactory _pipelineFactory;
    private readonly IRecentFilesService _recentFiles;
    private readonly CollectionLibrary _library;
    private readonly MapTimes _times;
    private readonly TimeRefreshProgress? _timeProgress;
    private readonly INotificationService _notifications;
    private readonly DatasetProcessorOwner _processorOwner;
    /// <summary>
    /// Lets a standalone dataset load hold its progress notification in the
    /// "loading" state until the map has actually painted the new dataset,
    /// so the terminal success only appears once the data is visible rather
    /// than merely parsed. Optional: <see langword="null"/> (e.g. in tests,
    /// or before the map control exists) disables the wait.
    /// </summary>
    private readonly IRenderActivityMonitor? _renderActivityMonitor;
    private readonly ILogger _logger;

    private readonly Dictionary<MapDatasetId, DatasetEntry> _processorEntries = [];
    private readonly Dictionary<MapDatasetId, DatasetEntry> _sessionEntries = [];
    private readonly ConditionalWeakTable<DatasetEntry, LoadGeneration> _loadGenerations = new();
    private readonly ConditionalWeakTable<DatasetEntry, SemaphoreSlim> _loadGates = new();
    // The parse a load drawn from a stored scene finishes in the background,
    // per entry; a newer load or an unload cancels it.
    private readonly ConditionalWeakTable<DatasetEntry, CancellationTokenSource> _storedCompletions = new();
    private readonly CellSceneStore? _cellScenes;
    private readonly HashSet<DatasetEntry> _subscribedEntries = new();
    // Entries ReloadEntriesAsync is opening again after a catalogue change.
    private readonly HashSet<DatasetEntry> _redraws = [];

    // Every map's dataset session (split map, #1731): the loader keeps one
    // dataset model and drives them all; dataset state is read back from the
    // primary one.
    private readonly MapSessionSet _sessions;
    private MapViews? _views;
    private MapPresentationState _presentation;

    private MapPresentationState CurrentPresentation =>
        Volatile.Read(ref _presentation);

    /// <inheritdoc />
    public bool IsInitialized => _views is not null && _sessions.Primary is not null;

    public DatasetLoaderService(
        ViewerSettings settings,
        PortrayalCatalogueManager catalogueManager,
        CatalogueRegistry catalogues,
        DatasetPipelineFactory pipelineFactory,
        IRecentFilesService recentFiles,
        CollectionLibrary library,
        MapPresentationState presentation,
        MapTimes times,
        INotificationService notifications,
        DatasetProcessorOwner processorOwner,
        IRenderActivityMonitor? renderActivityMonitor,
        TimeRefreshProgress? timeProgress,
        CellSceneStore? cellScenes,
        ILogger<DatasetLoaderService>? logger = null,
        Sources.SourceDatasetService? sources = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(catalogueManager);
        ArgumentNullException.ThrowIfNull(catalogues);
        ArgumentNullException.ThrowIfNull(pipelineFactory);
        ArgumentNullException.ThrowIfNull(recentFiles);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(presentation);
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(notifications);
        ArgumentNullException.ThrowIfNull(processorOwner);

        _settings = settings;
        _timeProgress = timeProgress;
        _catalogueManager = catalogueManager;
        _catalogues = catalogues;
        _pipelineFactory = pipelineFactory;
        _recentFiles = recentFiles;
        _library = library;
        _presentation = presentation;
        _times = times;
        _notifications = notifications;
        _processorOwner = processorOwner;
        _renderActivityMonitor = renderActivityMonitor;
        _logger = logger ?? (ILogger)NullLogger.Instance;
        _sessions = new MapSessionSet(_logger);
        _cellScenes = CellScenesEnabled ? cellScenes : null;
        _sources = sources;
    }

    private readonly Sources.SourceDatasetService? _sources;

    /// <summary>
    /// Whether loads draw from and store cell scenes (map rendering slice 11).
    /// <c>S100_CELL_SCENES=0</c> turns it off, for A/B measurement.
    /// </summary>
    private static bool CellScenesEnabled { get; } =
        Environment.GetEnvironmentVariable("S100_CELL_SCENES") != "0";

    // Each map's session draws that map's time (split map step 3 §2.2): a
    // map whose time moved re-renders alone, so scrubbing an unlinked pane
    // leaves the others be. A change with no map is the time while no map is
    // open, which no session draws.
    private void OnMapTimeChanged(object? sender, MapViewId? map)
    {
        if (map is { } one)
            ReRenderMapAtTime(one);
    }

    private void ReRenderMapAtTime(MapViewId map)
    {
        if (_times.TimeOf(map) is { } time)
            _ = ReRenderMapAtTimeAsync(map, time, CancellationToken.None);
    }

    /// <summary>
    /// Re-applies the time gate when the aggregate timeline shifts (a
    /// dataset registered or unregistered). Datasets that finish loading
    /// before the global clock exists are rendered in full; once
    /// registration establishes (or moves) the clock this snaps every
    /// registered dataset to each map's time and hides those outside their
    /// covered window. Each session's debounce collapses a bulk exchange-set
    /// load (many rapid registrations) into a single gate pass.
    /// </summary>
    private void OnGlobalRangeChanged()
    {
        if (!_times.Range.IsActive)
            return;
        foreach (var map in _sessions.Views)
            ReRenderMapAtTime(map);
    }

    public DatasetProcessorSnapshot AcquireProcessors()
    {
        var snapshot = new Dictionary<DatasetEntry, IDatasetProcessor>();
        var leases = new List<IDisposable>();
        foreach (var entry in _processorEntries.Values.ToArray())
        {
            if (!_processorOwner.TryAcquire(entry.Id, out var lease))
                continue;

            leases.Add(lease);
            snapshot[entry] = lease.Processor;
        }
        return new DatasetProcessorSnapshot(
            new ReadOnlyDictionary<DatasetEntry, IDatasetProcessor>(snapshot),
            leases);
    }
    public IReadOnlyDictionary<DatasetEntry, IReadOnlyList<ILayer>> EntryLayers
    {
        get
        {
            var layers = new Dictionary<DatasetEntry, IReadOnlyList<ILayer>>();
            if (_sessions.Reader is not { } session)
                return layers;

            foreach (var snapshot in session.GetDatasets())
            {
                if (_sessionEntries.TryGetValue(snapshot.Dataset.Id, out var entry))
                    layers[entry] = snapshot.Layers;
            }
            return layers;
        }
    }

    public IReadOnlyList<ILayer> CurrentStackedLayers =>
        _sessions.Reader?.GetStackedLayers() ?? [];

    public Task<IReadOnlyList<S100Pick>> PickAsync(GeographicPickQuery query, MapViewId? map, CancellationToken cancellationToken = default)
    {
        // The picked map's own session (split map step 3 §2.8), else the active map's.
        var session = (map is { } picked ? _sessions.SessionOf(picked) : null) ?? _sessions.Reader;
        return session is null
            ? Task.FromResult<IReadOnlyList<S100Pick>>([])
            : session.Query.PickAsync(query, cancellationToken);
    }

    public IReadOnlyList<LayerStackEntry> CurrentStackEntries =>
        _sessions.Reader?.GetLayerStackEntries() ?? [];

    public event Action? LayerStackChanged;

    public event Action<string>? ActiveChanged;

    public bool GetActive(string datasetId)
    {
        ArgumentException.ThrowIfNullOrEmpty(datasetId);
        var entry = FindEntry(datasetId);
        return entry?.IsActive ?? true;
    }

    public void SetActive(string datasetId, bool active)
    {
        ArgumentException.ThrowIfNullOrEmpty(datasetId);
        var entry = FindEntry(datasetId);
        if (entry is null || entry.IsActive == active) return;
        entry.IsActive = active;
        ApplyEntryState(entry);
        ActiveChanged?.Invoke(datasetId);
    }

    public event Action<DatasetEntry>? DatasetLoaded;

    public event Action<DatasetEntry>? DatasetRemoved;

    /// <inheritdoc />
    public bool SuppressAutoZoom { get; set; }

    /// <summary>
    /// Surfaces problems encountered while applying S-101 sequential updates
    /// as a non-blocking warning toast. Successful update application is a
    /// routine, internal part of loading and is not surfaced — only a partial
    /// or failed apply (which may leave the chart missing corrections) warrants
    /// the user's attention. Updates are applied best-effort, so a partial
    /// result never prevents the dataset from rendering. S-101 / S-100 Part 10a.
    /// </summary>
    private void SurfaceUpdateReport(DatasetEntry entry, S101UpdateReport report)
    {
        var problem = report.Messages
            .FirstOrDefault(m => m.Severity >= S101UpdateSeverity.Warning);

        if (problem.Severity >= S101UpdateSeverity.Warning)
        {
            var appliedCount = report.AppliedThroughUpdateNumber - report.BaseUpdateNumber;
            var msg = Strings.Status_ExchangeSetUpdatesPartial.Format(appliedCount, entry.DisplayName, problem.Text);
            _notifications.Create(Strings.Toast_Warning)
                .WithSeverity(NotificationSeverity.Warning)
                .WithContent(msg)
                .Show();
        }
    }

    /// <summary>
    /// Surfaces problems with an S-57 cell's updates as a warning toast, as
    /// <see cref="SurfaceUpdateReport(DatasetEntry, S101UpdateReport)"/> does
    /// for S-101: an update refused for its edition, a gap in the sequence, or
    /// an update that cancels the cell. S-57 Part 3, sequential updating.
    /// </summary>
    private void SurfaceUpdateReport(DatasetEntry entry, S57UpdateReport report)
    {
        string msg;
        if (report.CancelledByUpdateNumber is { } cancelledBy)
        {
            msg = string.Format(Strings.Status_CellCancelled, entry.DisplayName, cancelledBy);
        }
        else if (report.Messages.FirstOrDefault(m => m.Severity >= S57UpdateSeverity.Warning) is { Text: { } text })
        {
            var appliedCount = report.AppliedThroughUpdateNumber - report.BaseUpdateNumber;
            msg = Strings.Status_ExchangeSetUpdatesPartial.Format(appliedCount, entry.DisplayName, text);
        }
        else
        {
            return;
        }

        _notifications.Create(Strings.Toast_Warning)
            .WithSeverity(NotificationSeverity.Warning)
            .WithContent(msg)
            .Show();
    }

    public void Initialize(MapViews views, ViewerCommandSettings? options)
    {
        ArgumentNullException.ThrowIfNull(views);
        if (_views is not null)
            throw new InvalidOperationException("DatasetLoaderService has already been initialized.");

        _views = views;
        _sessions.LayersChanged += OnSessionLayersChanged;
        _sessions.ReaderChanged += OnSessionLayersChanged;
        // The layer stack, Legend, picks and overscale read the active map (#1732, D6).
        _sessions.SetReader(views.Active?.Id);
        views.ActiveChanged += (_, _) => _sessions.SetReader(views.Active?.Id);
        _sessions.DatasetRenderFailed += OnDatasetRenderFailed;
        if (_timeProgress is { } progress)
        {
            _sessions.DatasetRenderStarted += (_, e) =>
            {
                if (e.Kind == MapSessionRenderKind.TimeRefresh)
                    progress.Started(e.DatasetId.Value);
            };
            _sessions.DatasetRenderCompleted += (_, e) =>
            {
                if (e.Kind == MapSessionRenderKind.TimeRefresh)
                    progress.Finished(e.DatasetId.Value);
            };
            _sessions.DatasetRenderFailed += (_, e) =>
            {
                if (e.Kind == MapSessionRenderKind.TimeRefresh)
                    progress.Finished(e.DatasetId.Value);
            };
        }
        _sessions.SetMarinerSettings(CurrentPresentation.Mariner);
        _times.TimeChanged += OnMapTimeChanged;
        _times.Range.RangeChanged += OnGlobalRangeChanged;
        views.ViewAdded += (_, view) => AddView(view);
        views.ViewRemoved += (_, view) => RemoveView(view);
        foreach (var view in views.All)
            AddView(view);

        _catalogues.Initialize(options?.FeatureCatalogues, options?.PortrayalCatalogues, options?.CatalogueEdition);

    }

    /// <summary>
    /// Starts driving a map's session: it catches up to the datasets, order,
    /// settings and time the other maps show (split map, #1731).
    /// </summary>
    private void AddView(IMapViewCapabilities view)
    {
        var session = view.DatasetSession;
        // Attach first, so the session has the app's clock before it renders,
        // and record the map's own time, which MapTimes seeded before this,
        // so the catch-up renders at it (split map step 3 §2.2).
        _times.Range.AttachTo(session);
        if (_times.TimeOf(view.Id) is { } time)
            _sessions.SetCurrentTime(view.Id, time);
        _ = ObserveCatchUpAsync(
            view.Id,
            _sessions.AddAsync(view.Id, session, view.Viewport, CurrentPresentation));
    }

    private async Task ObserveCatchUpAsync(MapViewId id, Task adding)
    {
        try
        {
            await adding.ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "Catching map {Map} up to the loaded datasets failed", id);
        }
    }

    /// <summary>Stops driving a map's session and takes the datasets off its map.</summary>
    private void RemoveView(IMapViewCapabilities view)
    {
        if (_sessions.Remove(view.Id) is { } session)
            _times.Range.Detach(session);
    }

    public async Task LoadAsync(DatasetEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        EnsureInitialized();

        var loadGeneration = BeginLoad(entry);
        entry.IsLoading = true;
        StoredPublish? published = null;
        try
        {
            var gate = _loadGates.GetValue(entry, static _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(cancellationToken).ConfigureAwait(true);
            try
            {
                if (IsCurrentLoad(entry, loadGeneration))
                {
                    // A cell with a stored scene draws from it now; the parse
                    // that gives it picks, validation and its info runs after
                    // this load returns (map rendering slice 11).
                    published = await TryPublishStoredSceneAsync(
                        entry, loadGeneration, cancellationToken).ConfigureAwait(true);
                    if (published is not { Published: true })
                    {
                        await LoadCoreAsync(
                            entry,
                            loadGeneration,
                            cancellationToken,
                            published?.SceneKey).ConfigureAwait(true);
                    }
                }
            }
            finally
            {
                gate.Release();
            }

            if (published is { Published: true } stored)
                _ = CompleteStoredLoadAsync(entry, loadGeneration, stored);
        }
        finally
        {
            // A newer load of the same entry keeps it loading.
            if (IsCurrentLoad(entry, loadGeneration))
                entry.IsLoading = false;
        }
    }

    private async Task LoadCoreAsync(
        DatasetEntry entry,
        long loadGeneration,
        CancellationToken cancellationToken,
        string? sceneKey,
        StoredPublish? afterStored = null)
    {
        using var __cmd = ViewerObservability.BeginCommand("dataset.open");

        // Create a linked CTS so the caller's token and the toast's
        // Cancel button both feed into a single token.
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = cts.Token;

        // Exchange-set entries carry an explicit ProductSpec from the
        // catalogue and never require path-based detection or recent-
        // files updates (the relative path inside a ZIP is not
        // meaningful as a recent-file entry).
        var fromExchangeSet = entry.IsFromExchangeSet;
        // A source entry (design note D3) has no file: its spec is its
        // registration's, it needs no catalogue, and it has no extent to zoom
        // to or path to remember.
        var isSource = entry.IsSource;

        // Coordinator policy: resolve the product spec and require its portrayal
        // catalogue, warning the user and abandoning the load if either is missing.
        var spec = isSource ? entry.ProductSpec : ResolveSpecOrWarn(entry, fromExchangeSet);
        if (spec is null || (!isSource && !HasRequiredCatalogueOrWarn(spec)))
            return;

        // Exchange-set loads open many datasets at once, so their per-dataset
        // progress stays at Debug; a standalone open is a user action.
        var progressLevel = fromExchangeSet ? LogLevel.Debug : LogLevel.Information;
        _logger.Log(progressLevel, "Opening {Spec} dataset {Dataset} from {Path}",
            spec, entry.DisplayName, entry.FilePath);
        var loadStart = Stopwatch.GetTimestamp();
        TimeSpan parseTime = default;
        TimeSpan portrayalTime = default;

        // Standalone loads hold a single progress notification across the whole
        // load; exchange-set entries are covered by the aggregate exchange-set
        // progress notification, so they get no per-dataset one.
        // A redraw after a catalogue change (ReloadEntriesAsync) is quiet
        // too: no progress toast and no zoom, the dataset is already shown.
        var redraw = _redraws.Contains(entry);
        var loadNotification = fromExchangeSet || redraw
            ? null
            : CreateLoadProgressNotification(entry, cts);

        IDatasetProcessor? callerOwnedProcessor = null;
        IDatasetProcessor? registeredProcessor = null;
        var loadCompleted = false;
        try
        {
            var parseStart = Stopwatch.GetTimestamp();
            IDatasetProcessor processor;
            // The parse stage of the warm-load breakdown (s100.cell.parse,
            // then s100.cell.portray, s100.cell.scene_build, s100.cell.stack_wait).
            using (EncDotNet.S100.Viewer.Diagnostics.Telemetry.ActivitySource.StartActivity("s100.cell.parse"))
            {
                processor = await CreateProcessorAsync(
                    entry, spec, fromExchangeSet, token).ConfigureAwait(true);
            }
            parseTime = Stopwatch.GetElapsedTime(parseStart);
            callerOwnedProcessor = processor;
            // Parsing cannot be interrupted, but a load cancelled meanwhile
            // stops here, before registering or rendering anything.
            token.ThrowIfCancellationRequested();
            if (!IsCurrentLoad(entry, loadGeneration))
            {
                DriveLoadAbandoned(loadNotification, fromExchangeSet, entry);
                return;
            }
            if (!_processorOwner.TryRegister(entry.Id, processor))
            {
                DriveLoadAbandoned(loadNotification, fromExchangeSet, entry);
                return;
            }
            callerOwnedProcessor = null;
            registeredProcessor = processor;
            _processorEntries[entry.Id] = entry;
            _sessionEntries[entry.Id] = entry;
            var wasKnownBySession = afterStored?.WasKnownBySession
                ?? _sessions.Primary!.GetDataset(entry.Id) is not null;

            ApplyPostRegistrationPolicies(entry, processor, spec, wasKnownBySession);

            entry.SetVersionAssessment(processor.VersionAssessment);
            // ValuesNotInEdition was counted on the worker (CreateProcessorAsync).
            entry.SetCatalogueEdition(
                (processor as ICatalogueEditionProcessor)?.CatalogueEdition,
                (processor as S101DatasetProcessor)?.ValuesNotInEdition ?? 0);
            entry.SetAxisOrder(processor.AxisOrder);
            entry.SetDataDynamicity(
                (processor as ITimeAwareDatasetProcessor)?.DataDynamicity,
                (processor as ITimeAwareDatasetProcessor)?.IssueTime);
            entry.SetPortrayalSpec(processor.PortrayalSpec.Name);
            entry.SetTranslatedEdition((processor as S57DatasetProcessor)?.DrawnWithEdition);
            // AML rows, outlines and the MARKING pill follow the portrayal's
            // real drawn state (#1371), not a fixed "not drawn".
            entry.SetAml(processor is AmlDatasetProcessor aml
                ? new ViewModels.AmlCellState(aml.Info, aml.Drawn, aml.Features.Count, aml.Coverage)
                : null);
            entry.AvailableTimes = [];
            entry.CurrentTime = null;
            entry.SetLoadedState(processor.Metadata);
            if (entry.MapDataset is null)
                throw new InvalidOperationException(
                    "A loaded entry must expose renderer-neutral dataset state.");
            SetSessionDataset(entry);
            ProjectSessionState(entry);
            SubscribeEntry(entry);
            var initialTime = entry.CurrentTime;
            var gatedHidden = entry.AvailableTimes.Count > 0
                && initialTime is null;

            // Snapshot the paint counter *before* the layers are swapped in,
            // so the post-load wait can confirm the map actually painted the
            // new dataset (PaintCount increased) rather than merely settling
            // on the minimum-quiet floor before any paint occurred.
            var paintsBeforeRender = _renderActivityMonitor?.PaintCount ?? 0;

            MapsuiDatasetResult? result = null;
            if (gatedHidden)
            {
                // Present but empty: registers in the panel / timeline and
                // draws nothing until a scrub brings it into range.
                await ReplaceLayersAsync(entry, processor, token).ConfigureAwait(true);
            }
            else
            {
                var portrayalStart = Stopwatch.GetTimestamp();
                result = await RenderAndReplaceAsync(
                    entry,
                    processor,
                    presentation: null,
                    token).ConfigureAwait(true);
                portrayalTime = Stopwatch.GetElapsedTime(portrayalStart);
                if (result is null)
                {
                    DriveLoadAbandoned(loadNotification, fromExchangeSet, entry);
                    return;
                }

                StoreScene(entry, spec, sceneKey, processor, result);
                // Record the dataset's mercator extent so the panel can zoom to
                // it (double-click reveal) and the out-of-scale extent indicator
                // can outline it, even for exchange-set entries that opt out of
                // the auto-zoom below (issue #446).
                entry.MercatorExtent = result.Extent;
                // Exchange-set entries opt out of the per-dataset auto-zoom so
                // the union-extent zoom from `IExchangeSetService` (or the
                // user's manual Zoom-to-Extent toolbar action) wins. Without
                // this, the last-completed dataset would race with the bulk
                // load and "win" the viewport.
                if (!fromExchangeSet && !isSource && !redraw && !SuppressAutoZoom)
                {
                    _views?.Active?.ViewportController.ZoomToExtent(result.Extent);
                }
            }

            entry.IsLoaded = true;
            entry.Summary = result?.Summary;
            // Matched on the first render, so normally cached by now (design
            // note encoding-independent-portrayal.md §6).
            entry.SetPortrayalWorkarounds(await ReadPortrayalWorkaroundsAsync(processor, token).ConfigureAwait(true));
            // Run the spec's normative validation rule pack against
            // the parsed dataset. Validation is a pure function of the
            // parsed model so we only do this once per load; ECDIS
            // / palette / time-step changes never re-run it. A null
            // report means the spec has no rule pack defined yet —
            // distinct from an empty report and from a check that
            // failed — and the Validation tab has a message for each.
            if (!_processorOwner.TryAcquire(entry.Id, out var validationLease)
                || !ReferenceEquals(validationLease.Processor, processor))
            {
                validationLease?.Dispose();
                DriveLoadAbandoned(loadNotification, fromExchangeSet, entry);
                return;
            }

            entry.BeginValidation();
            (EncDotNet.S100.Validation.ValidationReport? Report, bool Failed) validation;
            using (validationLease)
            {
                // Validation runs in the scheduler's lowest class, whatever
                // the load's demand, so it never delays drawing (map
                // rendering slice 5).
                Task<(EncDotNet.S100.Validation.ValidationReport? Report, bool Failed)> validating;
                using (WorkDemand.Enter(null))
                {
                    validating = WorkScheduler.Shared.RunAsync(
                        WorkStage.Validate,
                        _ => SafeValidate(processor),
                        token,
                        WorkPriority.Validation());
                }

                validation = await validating.ConfigureAwait(true);
            }
            if (!IsCurrentLoad(entry, loadGeneration)
                || !OwnsProcessor(entry, processor))
            {
                DriveLoadAbandoned(loadNotification, fromExchangeSet, entry);
                return;
            }
            if (validation.Failed)
                entry.FailValidation();
            else
                entry.SetValidationReport(validation.Report);
            ApplyEntryState(entry);

            // Hold the progress notification in its indeterminate "loading"
            // state until the map has actually painted the new dataset — not
            // merely parsed it. The layers were added (ReplaceLayers) and the
            // viewport framed (ZoomToExtent) above; both only *schedule* an
            // asynchronous paint. Waiting for the render to settle here means
            // the terminal success appears once the dataset is visible, which
            // matches the user's mental model of "loaded". Skipped for hidden
            // (out-of-range) entries that draw nothing, for exchange-set
            // entries (covered by the aggregate notification), for an already
            // dismissed/absent notification, and when no monitor is wired
            // (e.g. tests) — each has nothing to wait for.
            if (!fromExchangeSet
                && !gatedHidden
                && loadNotification is { IsDismissed: false }
                && _renderActivityMonitor is not null)
            {
                await WaitForDatasetPaintedAsync(paintsBeforeRender, token).ConfigureAwait(true);
            }
            if (!IsCurrentLoad(entry, loadGeneration)
                || !OwnsProcessor(entry, processor))
            {
                DriveLoadAbandoned(loadNotification, fromExchangeSet, entry);
                return;
            }

            // Drive the held progress notification to its terminal Success
            // state (auto-dismissing) instead of dismissing + re-creating a
            // separate toast. Exchange-set entries are covered by the
            // aggregate notification, so they have no per-dataset one.
            // A live feed's count of features at load is only a starting
            // point (a tide feed's is 0 until its station list arrives), and
            // its row says what it's doing, so there's no success toast (#1630).
            if (!fromExchangeSet)
            {
                if (!isSource)
                {
                    DriveTerminal(
                        loadNotification,
                        NotificationSeverity.Success,
                        string.Format(CultureInfo.CurrentCulture, Strings.Toast_DatasetOpenedFormat, entry.DisplayName),
                        DatasetSummaryText.Opened(result?.Summary));
                }
                else
                {
                    loadNotification?.Dismiss();
                }
            }

            // Recent files only makes sense for plain file loads. An
            // exchange-set entry's FilePath is a relative path inside
            // a folder/ZIP source and not openable on its own.
            if (!fromExchangeSet && !isSource)
            {
                _recentFiles.Add(entry.FilePath);
            }

            // A source starts once it's loaded, and follows the entry's
            // visibility and the view from then on.
            if (isSource)
                _sources?.Attach(entry, processor);

            _logger.Log(progressLevel,
                "Loaded {Spec} dataset {Dataset} in {ElapsedMs:F0} ms (parse {ParseMs:F0} ms, portrayal {PortrayalMs:F0} ms{StoredScene})",
                spec, entry.DisplayName,
                Stopwatch.GetElapsedTime(loadStart).TotalMilliseconds,
                parseTime.TotalMilliseconds,
                portrayalTime.TotalMilliseconds,
                afterStored is null
                    ? string.Empty
                    : result?.ReusedStoredLayers == result?.Layers.Count
                        ? ", after its stored scene; kept"
                        : ", after its stored scene; replaced");
            DatasetLoaded?.Invoke(entry);
            loadCompleted = true;
        }
        catch (OperationCanceledException)
        {
            _logger.Log(progressLevel, "Loading {Spec} dataset {Dataset} was cancelled", spec, entry.DisplayName);
            if (!fromExchangeSet)
            {
                DriveTerminal(
                    loadNotification, NotificationSeverity.Info, Strings.Toast_DatasetCancelled, entry.DisplayName);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Could not load {Spec} dataset {Dataset} from {Path}: {Reason}",
                spec, entry.DisplayName, entry.FilePath, CodedError.From(ex));
            if (!fromExchangeSet)
            {
                // Shape the notification around the innermost structured
                // S-100 exception (when present) so the user sees a friendly
                // one-liner instead of a raw stack trace. The full
                // ToString() is still available via the "Copy details"
                // action button; the notification stays persistent until
                // explicitly dismissed.
                var failure = LoadFailureViewModel.FromException(
                    entry.DisplayName, entry.FilePath, ex);
                var errorTitle = string.Format(Strings.Toast_DatasetErrorTitle, entry.DisplayName);
                var copyDetails = new NotificationActionDescriptor(
                    Strings.LoadFailureToast_CopyDetails,
                    () => CopyTextToClipboard(failure.Details),
                    IsPrimary: false,
                    DismissOnInvoke: false);

                if (loadNotification is not null && !loadNotification.IsDismissed)
                {
                    loadNotification.CancelAutoDismiss();
                    loadNotification.ClearProgress();
                    loadNotification.Update(
                        title: errorTitle,
                        message: failure.PrimaryMessage,
                        severity: NotificationSeverity.Error);
                    loadNotification.SetErrorCode(failure.ErrorCode);
                    loadNotification.SetActions(copyDetails);
                }
                else
                {
                    _notifications.Create(errorTitle)
                        .WithSeverity(NotificationSeverity.Error)
                        .WithContent(failure.PrimaryMessage)
                        .WithErrorCode(failure.ErrorCode)
                        .Persistent()
                        .WithAction(
                            copyDetails.Label,
                            copyDetails.Invoke,
                            isPrimary: false,
                            dismissOnInvoke: false)
                        .Show();
                }
            }
        }
        finally
        {
            if (!loadCompleted && registeredProcessor is not null)
                RollBackLoad(entry, registeredProcessor);
            else if (!loadCompleted && afterStored is not null && IsCurrentLoad(entry, loadGeneration))
                RollBackStoredScene(entry);
            if (callerOwnedProcessor is IDisposable disposableProcessor)
                disposableProcessor.Dispose();
        }
    }

    /// <summary>The outcome of looking for a cell's stored scene.</summary>
    /// <param name="SceneKey">The cell's scene key, or null when it can't use one.</param>
    /// <param name="Published">Whether the stored scene is on the map.</param>
    /// <param name="WasKnownBySession">Whether the session knew the dataset before the stored scene registered it.</param>
    private sealed record StoredPublish(string? SceneKey, bool Published, bool WasKnownBySession);

    /// <summary>
    /// Draws an exchange-set cell from the scene an earlier session stored
    /// for it, before parsing it (map rendering slice 11): registers the
    /// dataset with its stored metadata and publishes its chart-stack entries
    /// from the stored scene. Returns null when cell scenes are off or the
    /// cell can't use one; otherwise the key, and whether it drew.
    /// </summary>
    private async Task<StoredPublish?> TryPublishStoredSceneAsync(
        DatasetEntry entry,
        long loadGeneration,
        CancellationToken token)
    {
        // A redraw after a catalogue change neither reads nor writes a stored
        // scene: it must draw with the new catalogues, whatever was stored.
        // Lazily loaded cells key on the catalogues in effect.
        if (_cellScenes is null
            || !entry.IsFromExchangeSet
            || _redraws.Contains(entry)
            || entry.ProductSpec is not { } spec
            || CellSceneKey.For(entry, spec, CurrentPresentation, _settings, _catalogues.Identity) is not { } key)
        {
            return null;
        }

        var start = Stopwatch.GetTimestamp();
        MapsuiDatasetResult? result = null;
        StoredCellScene? stored = null;
        using (var activity = EncDotNet.S100.Viewer.Diagnostics.Telemetry.ActivitySource.StartActivity("s100.cell.scene_read"))
        {
            // The read and decode run off the UI thread; binding the layers
            // (partitioning each scene and building its spatial index) runs on
            // the work scheduler at the load's priority.
            stored = await _cellScenes.TryReadAsync(key, token).ConfigureAwait(true);
            activity?.SetTag("s100.cell.scene.hit", stored is not null);
            if (stored is not null)
            {
                result = await WorkScheduler.Shared.RunAsync(
                    WorkStage.Scene,
                    _ => MapsuiDatasetRenderer.FromStoredScene(stored),
                    token).ConfigureAwait(true);
                entry.SetLoadedState(stored.Metadata);
            }
        }

        if (result is null || !IsCurrentLoad(entry, loadGeneration) || entry.MapDataset is null)
            return new StoredPublish(key, Published: false, WasKnownBySession: false);

        var wasKnownBySession = _sessions.Primary!.GetDataset(entry.Id) is not null;
        _sessionEntries[entry.Id] = entry;
        try
        {
            SetSessionDataset(entry);
            ProjectSessionState(entry);
            SubscribeEntry(entry);
            // Each other map draws its own copy of the stored scene.
            if (!await _sessions.PublishStoredAsync(
                    entry.Id,
                    result,
                    ct => WorkScheduler.Shared.RunAsync(
                        WorkStage.Scene,
                        _ => MapsuiDatasetRenderer.FromStoredScene(stored!),
                        ct),
                    token).ConfigureAwait(true)
                || !IsCurrentLoad(entry, loadGeneration))
            {
                if (IsCurrentLoad(entry, loadGeneration))
                    RollBackStoredScene(entry);
                return new StoredPublish(key, Published: false, wasKnownBySession);
            }
        }
        catch (Exception ex)
        {
            if (IsCurrentLoad(entry, loadGeneration))
                RollBackStoredScene(entry);
            if (ex is OperationCanceledException)
                throw;
            _logger.LogWarning(ex, "Could not draw {Dataset} from its stored scene; parsing it instead", entry.DisplayName);
            return new StoredPublish(key, Published: false, wasKnownBySession);
        }

        entry.MercatorExtent = result.Extent;
        entry.IsLoaded = true;
        entry.Summary = result.Summary;
        ApplyEntryState(entry);
        _logger.LogDebug(
            "Drew {Spec} dataset {Dataset} from its stored scene in {ElapsedMs:F0} ms",
            spec, entry.DisplayName, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        return new StoredPublish(key, Published: true, wasKnownBySession);
    }

    /// <summary>
    /// Finishes a load drawn from a stored scene: parses the cell in the
    /// background class, then renders it, which keeps the stored layers when
    /// the portrayal keys them the same, and validates it.
    /// </summary>
    private async Task CompleteStoredLoadAsync(DatasetEntry entry, long loadGeneration, StoredPublish published)
    {
        var cts = new CancellationTokenSource();
        lock (_storedCompletions)
        {
            if (_storedCompletions.TryGetValue(entry, out var previous))
                previous.Cancel();
            _storedCompletions.AddOrUpdate(entry, cts);
        }

        try
        {
            var gate = _loadGates.GetValue(entry, static _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(cts.Token).ConfigureAwait(true);
            try
            {
                if (!IsCurrentLoad(entry, loadGeneration))
                    return;

                // Nothing waits on this parse to draw, so all of it (parse,
                // portrayal, the reuse check, validation) runs in the
                // background class of the work scheduler.
                using (WorkDemand.Enter(new WorkDemand(WorkPriority.Background())))
                {
                    await LoadCoreAsync(entry, loadGeneration, cts.Token, published.SceneKey, published)
                        .ConfigureAwait(true);
                }
            }
            finally
            {
                gate.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Finishing the load of {Dataset} after its stored scene failed", entry.DisplayName);
        }
        finally
        {
            lock (_storedCompletions)
            {
                if (_storedCompletions.TryGetValue(entry, out var current) && ReferenceEquals(current, cts))
                    _storedCompletions.Remove(entry);
            }

            cts.Dispose();
        }
    }

    private void CancelStoredCompletion(DatasetEntry entry)
    {
        lock (_storedCompletions)
        {
            if (_storedCompletions.TryGetValue(entry, out var cts))
                cts.Cancel();
        }
    }

    /// <summary>Takes a stored scene's drawing off the map when its load fails before a processor registers.</summary>
    private void RollBackStoredScene(DatasetEntry entry)
    {
        if (_processorOwner.TryAcquire(entry.Id, out var lease))
        {
            lease.Dispose();
            return;
        }

        _sessionEntries.Remove(entry.Id);
        _sessions.RemoveDataset(entry.Id);
        entry.IsLoaded = false;
        entry.Summary = null;
    }

    /// <summary>
    /// Stores the cell's scene after a render that built it, when the cell
    /// has a scene key that still matches the presentation the render used.
    /// The encode and write run in the background.
    /// </summary>
    private void StoreScene(
        DatasetEntry entry,
        string spec,
        string? sceneKey,
        IDatasetProcessor processor,
        MapsuiDatasetResult result)
    {
        if (_cellScenes is not { } store
            || sceneKey is null
            || result.SceneLayers is null
            || CellSceneKey.For(entry, spec, CurrentPresentation, _settings, _catalogues.Identity) != sceneKey
            || StoredCellScene.TryCreate(result, processor.Metadata) is not { } scene)
        {
            return;
        }

        using (WorkDemand.Enter(null))
        {
            _ = WorkScheduler.Shared.RunAsync(
                WorkStage.Encode,
                _ =>
                {
                    store.Write(sceneKey, scene);
                    return true;
                },
                CancellationToken.None,
                WorkPriority.Background()).ContinueWith(
                    t => _logger.LogDebug(t.Exception, "Could not store the scene of {Dataset}", entry.DisplayName),
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted,
                    TaskScheduler.Default);
        }
    }

    /// <summary>
    /// Coordinator policy: resolves the product spec for a load. Exchange-set
    /// entries carry an explicit spec; standalone files are detected from the
    /// path. Returns <see langword="null"/> (after warning the user) when a
    /// standalone file's type is unrecognized.
    /// </summary>
    private string? ResolveSpecOrWarn(DatasetEntry entry, bool fromExchangeSet)
    {
        if (fromExchangeSet)
            return entry.ProductSpec;

        var spec = DatasetPipelineFactory.DetectProductSpec(entry.FilePath);
        if (spec is null)
        {
            _logger.LogWarning(
                "{Code}: Could not open {Path}: the file type {Extension} is not a recognized S-100 dataset. {Reason}",
                FileErrors.TypeUnrecognized, entry.FilePath, Path.GetExtension(entry.FilePath),
                DatasetPipelineFactory.DescribeUnrecognizedDataset(entry.FilePath));
            _notifications.Create(Strings.Toast_Warning)
                .WithSeverity(NotificationSeverity.Warning)
                .WithContent(UnrecognizedFileMessage.For(entry.FilePath))
                .WithErrorCode(FileErrors.TypeUnrecognized)
                .Show();
        }

        return spec;
    }

    /// <summary>
    /// Opens Add catalogue… with the product and kind fixed
    /// (<see cref="ViewModels.CataloguesViewModel.ChooseCatalogue"/>): the
    /// missing-catalogue toast's <b>Choose catalogue…</b> (catalogue-panels
    /// D10, CR3). Set by the app once the Catalogues activity exists; while
    /// null, the toast has no action.
    /// </summary>
    internal Func<string, CatalogueKind, Task>? ChooseCatalogue { get; set; }

    /// <summary>
    /// Shows the missing-catalogue warning for <paramref name="spec"/>, with
    /// <b>Choose catalogue…</b> when <paramref name="choose"/> is set
    /// (catalogue-panels D10).
    /// </summary>
    /// <param name="notifications">Shows the toast.</param>
    /// <param name="spec">The product whose portrayal catalogue is missing, e.g. <c>"S-101"</c>.</param>
    /// <param name="choose">Opens Add catalogue… for the product; null leaves the toast without an action.</param>
    /// <param name="logger">Logs a failure of <paramref name="choose"/>.</param>
    internal static INotificationHandle ShowMissingCatalogueToast(
        INotificationService notifications,
        string spec,
        Func<string, CatalogueKind, Task>? choose,
        ILogger logger)
    {
        var toast = notifications.Create(Strings.Toast_Warning)
            .WithSeverity(NotificationSeverity.Warning)
            .WithContent(string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.Status_SelectPortrayalCatalogue, spec));
        if (choose is not null)
            toast = toast.WithAction(
                Strings.Catalogues_ChooseCatalogue,
                () => _ = ChooseLoggingFailuresAsync(),
                isPrimary: true);
        return toast.Show();

        async Task ChooseLoggingFailuresAsync()
        {
            try
            {
                await choose(spec, CatalogueKind.Portrayal).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Couldn't choose a {Spec} portrayal catalogue", spec);
            }
        }
    }

    /// <summary>
    /// Coordinator policy: ensures the portrayal catalogue a spec needs is
    /// present, warning the user and returning <see langword="false"/> if not.
    /// A product drawn by an application portrayal (S-104, whose specification
    /// defines none) needs no catalogue; S-57 is checked against the S-101
    /// catalogue (its <see cref="ProductRegistration.PortrayalSpec"/>). An inland S-57 cell is
    /// portrayed with S-401, which the processor resolves when it is built; this
    /// pre-load check cannot know which kind of S-57 cell it has.
    /// </summary>
    private bool HasRequiredCatalogueOrWarn(string spec)
    {
        var requiredCatalogue = ProductRegistry.Default.PortrayalSpecName(spec);
        if (ProductRegistry.Default.PortrayalOf(spec) is PortrayalBasis.CatalogueBasis
            && !_catalogueManager.HasCatalogue(requiredCatalogue))
        {
            _logger.LogWarning(
                "Could not open a {Spec} dataset: the {Catalogue} portrayal catalogue is not installed",
                spec, requiredCatalogue);
            ShowMissingCatalogueToast(_notifications, requiredCatalogue, ChooseCatalogue, _logger);
            return false;
        }

        return true;
    }

    /// <summary>
    /// Creates the standalone-load progress notification: indeterminate while
    /// loading with a Cancel action, later mutated in place to its terminal
    /// state (success / cancelled / error) instead of dismissing and
    /// re-creating toasts.
    /// </summary>
    private INotificationHandle CreateLoadProgressNotification(
        DatasetEntry entry,
        CancellationTokenSource cts) =>
        _notifications.Create(Strings.Toast_Loading)
            .WithSeverity(NotificationSeverity.Info)
            .WithContent(string.Format(Strings.Status_LoadingFile, entry.DisplayName))
            // It ends by saying why nothing is drawn, or that the data is not
            // for navigation: neither may be cut off.
            .WithWholeMessage()
            .AsProgress(indeterminate: true)
            .Persistent()
            .WithAction(Strings.Toast_Cancel, () => cts.Cancel(), dismissOnInvoke: false)
            .Show();

    /// <summary>
    /// Builds the dataset processor off the UI thread. A standalone file uses
    /// the filesystem-update path; an exchange-set entry collapses a base cell
    /// and its in-set sequential updates into a single up-to-date dataset
    /// (S-101 / S-57 / S-100 Part 10a; S-57 Part 3), dispatching on the
    /// declared spec because the update-application path differs per product.
    /// </summary>
    private Task<IDatasetProcessor> CreateProcessorAsync(
        DatasetEntry entry,
        string spec,
        bool fromExchangeSet,
        CancellationToken token)
    {
        // DatasetEntry is UI-thread state: read it here, not on the worker.
        var filePath = entry.FilePath;
        var source = entry.Source;
        var relativePath = entry.RelativePath;
        var updates = entry.UpdateRelativePaths;
        var sourceId = entry.SourceId;
        var sourceOptions = entry.SourceOptions;
        if (sourceId is not null)
        {
            var sources = _sources
                ?? throw new InvalidOperationException("Data sources aren't available in this host.");
            return WorkScheduler.Shared.RunAsync(
                WorkStage.Parse, _ => sources.CreateProcessor(sourceId, sourceOptions), token);
        }

        // On the work scheduler, at the priority of the load that asked for
        // it (a lazy load's tier), else as visible work (map rendering slice 5).
        return WorkScheduler.Shared.RunAsync(WorkStage.Parse, ct =>
        {
            var processor = !fromExchangeSet
                ? _pipelineFactory.CreateProcessorWithFilesystemUpdates(filePath)
                : CreateExchangeSetCellProcessor(_pipelineFactory, source!, relativePath!, updates, spec);

            // Count a converted chart's dropped values here, off the UI
            // thread, for its Datasets row and inspector (D7, D9).
            if (processor is S101DatasetProcessor { CatalogueEdition.IsConverted: true } s101)
                _ = s101.ValuesNotInEdition;
            return processor;
        }, token);
    }

    /// <summary>
    /// Builds the processor for an exchange-set cell: the base cell alone, or
    /// collapsed with its in-set sequential updates into a single up-to-date
    /// dataset (S-101 / S-57 / S-100 Part 10a; S-57 Part 3). Shared with the
    /// background portrayal-cache warmer so both open a cell the same way and
    /// so portray it under the same cache key.
    /// </summary>
    /// <param name="factory">The pipeline factory to build the processor with.</param>
    /// <param name="source">The exchange set's asset source.</param>
    /// <param name="relativePath">The base cell's path within <paramref name="source"/>.</param>
    /// <param name="updateRelativePaths">The cell's sequential updates, in order; empty for none.</param>
    /// <param name="spec">The cell's declared product specification.</param>
    /// <returns>The processor; the caller owns it.</returns>
    internal static IDatasetProcessor CreateExchangeSetCellProcessor(
        DatasetPipelineFactory factory,
        EncDotNet.S100.Core.IAssetSource source,
        string relativePath,
        IReadOnlyList<string> updateRelativePaths,
        string spec)
    {
        if (updateRelativePaths.Count == 0)
            return factory.CreateProcessor(source, relativePath, spec);

        return spec switch
        {
            "S-57" => factory.CreateS57ProcessorWithUpdates(source, relativePath, updateRelativePaths),
            _ => factory.CreateS101ProcessorWithUpdates(source, relativePath, updateRelativePaths),
        };
    }

    /// <summary>
    /// Applies Viewer load defaults once a processor is registered: collapse
    /// duplicate coverage variants, default an S-104 gridded surface to hidden,
    /// surface S-101 update diagnostics, and register S-128 catalogues.
    /// </summary>
    private Func<DatasetEntry, IDatasetProcessor, MapViewId?, IReadOnlySet<string>?>? _hiddenFeaturesOnLoad;

    /// <inheritdoc />
    public void SetHiddenFeaturesOnLoad(Func<DatasetEntry, IDatasetProcessor, MapViewId?, IReadOnlySet<string>?>? policy) =>
        _hiddenFeaturesOnLoad = policy;

    private Func<DatasetEntry, IDatasetProcessor, MapViewId?, PortrayalTime?>? _portrayalTimeOnLoad;

    /// <inheritdoc />
    public void SetPortrayalTimeOnLoad(Func<DatasetEntry, IDatasetProcessor, MapViewId?, PortrayalTime?>? policy) =>
        _portrayalTimeOnLoad = policy;

    private Func<DatasetEntry, IDatasetProcessor, bool?>? _activeOnLoad;

    /// <inheritdoc />
    public void SetActiveOnLoad(Func<DatasetEntry, IDatasetProcessor, bool?>? policy) =>
        _activeOnLoad = policy;

    private Func<DatasetEntry, string, bool?>? _subLayerVisibilityOnLoad;

    // Sub-layers the policy has decided, so a lazy reload or a re-render
    // keeps the mariner's own toggle afterwards. Cleared with each new policy.
    private readonly HashSet<(MapDatasetId Dataset, string Key)> _subLayersDecided = [];

    /// <inheritdoc />
    public void SetSubLayerVisibilityOnLoad(Func<DatasetEntry, string, bool?>? policy)
    {
        _subLayerVisibilityOnLoad = policy;
        _subLayersDecided.Clear();
    }

    private void ApplyPostRegistrationPolicies(
        DatasetEntry entry,
        IDatasetProcessor processor,
        string spec,
        bool wasKnownBySession)
    {
        // Each open map at its own time (split map step 3 §2.2); with none
        // open, the value every map starts from.
        var maps = _views?.All.Select(view => view.Id).ToArray() ?? [];
        if (_hiddenFeaturesOnLoad is { } hiddenFeatures)
        {
            if (maps.Length == 0)
                entry.HiddenFeatures = hiddenFeatures(entry, processor, null);
            foreach (var map in maps)
                entry.SetHiddenFeaturesIn(map, hiddenFeatures(entry, processor, map));
        }
        if (_portrayalTimeOnLoad is { } portrayalTime)
        {
            if (maps.Length == 0)
                entry.PortrayalTime = portrayalTime(entry, processor, null);
            foreach (var map in maps)
                entry.SetPortrayalTimeIn(map, portrayalTime(entry, processor, map));
        }

        // The active display combination decides whether the dataset takes
        // part in the S-98 rules, before the first stack evaluation, so a
        // product it leaves out never paints for a frame. Only on the
        // session's first load: a lazy reload keeps whatever the mariner set
        // since.
        if (!wasKnownBySession && _activeOnLoad?.Invoke(entry, processor) is { } active)
            entry.IsActive = active;

        // Collapse duplicate coverage products: S-111/S-104 exchange sets
        // routinely bundle several variants of the same cell (e.g. neap /
        // spring tidal regime, depth bands) — often shipped as separate
        // exchange sets, each with its own CATALOG.XML. They share the same
        // dataset name, cover the same area and time, so the purely-temporal
        // gate lets them all draw and their arrows stack on the same
        // locations — looking like several time-steps at once. Keep the
        // first-loaded variant visible and default the rest to hidden; the
        // user can re-enable any of them from the Datasets list (the row
        // dims and the eye icon reflects the hidden state).
        if (entry.IsFromExchangeSet && DuplicateCoverageDetector.IsCollapsibleSpec(spec))
        {
            foreach (var other in _processorEntries.Values)
            {
                if (ReferenceEquals(other, entry) || !other.IsFromExchangeSet)
                    continue;
                if (!string.Equals(other.ProductSpec, spec, StringComparison.Ordinal))
                    continue;
                if (DuplicateCoverageDetector.IsSameCoverage(
                        entry.RelativePath, other.RelativePath))
                {
                    // A load policy: hidden in every map (split map step 2 §2.3).
                    entry.SetVisible(false);
                    break;
                }
            }
        }

        // S-104 gridded (dcf2) water-level surfaces are a synthesised,
        // non-normative colour-band heatmap (S-104 Edition 2.0.0 defines no
        // official portrayal catalogue and treats water level as ECDIS
        // vertical-adjustment input, not a chart layer). Default the surface
        // to hidden so it never dominates the display uninvited; the user
        // opts in via the eye icon in the Datasets list (issue #483).
        // Fixed-station (dcf8) glyphs are discrete symbols at genuine
        // stations and stay visible.
        // Default the surface to hidden only on the session's first load.
        // Lazy unload retains session state and its order slot, so a reload
        // preserves a surface the user had opted into (issue #483).
        if (processor is S104DatasetProcessor { IsGriddedSurface: true }
            && !wasKnownBySession)
        {
            // A load policy: hidden in every map (split map step 2 §2.3).
            entry.SetVisible(false);
        }

        // Surface any S-101 update-application diagnostics. Updates are
        // applied best-effort: a partial/failed apply never blocks the
        // load, but the user is warned so stale or skipped updates are
        // visible. S-101 / S-100 Part 10a.
        if (processor is S101DatasetProcessor { UpdateReport: { } updateReport })
        {
            SurfaceUpdateReport(entry, updateReport);
        }
        else if (processor is S57DatasetProcessor { UpdateReport: { } s57UpdateReport })
        {
            SurfaceUpdateReport(entry, s57UpdateReport);
        }

        // Surface S-128 catalogues in the Library panel's session collection.
        if (processor is S128DatasetProcessor s128)
        {
            _library.AddSessionCatalogue(entry.DisplayName, entry.FilePath, s128.Dataset);
        }
    }

    /// <summary>
    /// Drives a held progress notification to a non-error terminal state:
    /// clears the progress bar and any actions, applies the terminal
    /// severity/title/message, and schedules a severity-derived auto-dismiss.
    /// A no-op when no handle was created or it was already dismissed.
    /// </summary>
    private static void DriveTerminal(
        INotificationHandle? handle,
        NotificationSeverity severity,
        string title,
        string? message)
    {
        if (handle is null || handle.IsDismissed)
            return;

        handle.ClearProgress();
        handle.SetActions();
        handle.Update(title: title, message: message, severity: severity);
        handle.ScheduleAutoDismiss(NotificationService.DefaultDelayFor(severity));
    }

    private static void DriveLoadAbandoned(
        INotificationHandle? handle,
        bool fromExchangeSet,
        DatasetEntry entry)
    {
        if (!fromExchangeSet)
        {
            DriveTerminal(
                handle,
                NotificationSeverity.Info,
                Strings.Toast_DatasetCancelled,
                entry.DisplayName);
        }
    }

    /// <summary>
    /// Blocks until the live map has actually painted the newly loaded
    /// dataset, so the terminal "loaded" notification never precedes the
    /// chart becoming visible. <see cref="IRenderActivityMonitor.WaitForIdleAsync"/>
    /// only guarantees a <em>minimum</em> quiet wait — it can report idle on
    /// the floor before the dataset's first paint lands (or the paint may
    /// occur during the preceding validation await, before the wait even
    /// begins). This method therefore gates on the monotonic
    /// <see cref="IRenderActivityMonitor.PaintCount"/> rising above the value
    /// captured before the layers were swapped in, then lets the view settle.
    /// </summary>
    /// <param name="paintsBeforeRender">
    /// The monitor's <see cref="IRenderActivityMonitor.PaintCount"/> sampled
    /// immediately before the new layers were added to the map.
    /// </param>
    /// <param name="token">Cancels the wait when the load is cancelled.</param>
    private async Task WaitForDatasetPaintedAsync(long paintsBeforeRender, CancellationToken token)
    {
        var monitor = _renderActivityMonitor;
        if (monitor is null)
            return;

        var quiet = TimeSpan.FromMilliseconds(150);
        var deadline = Environment.TickCount64 + (long)TimeSpan.FromSeconds(5).TotalMilliseconds;

        // Phase 1: ensure at least one paint has landed since the layer swap.
        // If the paint already occurred (e.g. during the validation await),
        // PaintCount is already ahead and this loop is skipped entirely.
        while (monitor.PaintCount <= paintsBeforeRender)
        {
            var remaining = deadline - Environment.TickCount64;
            if (remaining <= 0)
                return;

            var result = await monitor
                .WaitForIdleAsync(quiet, TimeSpan.FromMilliseconds(remaining), token)
                .ConfigureAwait(true);

            // A paint landed during the wait — the dataset is on screen.
            if (result.PaintsObserved > 0)
                break;

            // The map settled with no paint and the budget elapsed: give up
            // waiting rather than hold the progress notification indefinitely.
            if (result.TimedOut)
                return;
        }

        // Phase 2: let any fetch-driven follow-up repaints settle so the
        // success appears once the view is stable, not mid-paint.
        var settleBudget = deadline - Environment.TickCount64;
        if (settleBudget > 0)
        {
            await monitor
                .WaitForIdleAsync(quiet, TimeSpan.FromMilliseconds(settleBudget), token)
                .ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Copies <paramref name="text"/> to the system clipboard via the
    /// active main window. Used by the load-failure toast's
    /// "Copy details" action. Best-effort: any failure is swallowed so
    /// a flaky clipboard backend never crashes the dataset open path.
    /// </summary>
    private static void CopyTextToClipboard(string text)
    {
        try
        {
            if (Avalonia.Application.Current?.ApplicationLifetime
                is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
                && desktop.MainWindow is { } mainWindow
                && Avalonia.Controls.TopLevel.GetTopLevel(mainWindow)?.Clipboard is { } clipboard)
            {
                _ = clipboard.SetTextAsync(text);
            }
        }
        catch
        {
            // Best-effort; clipboard access can fail on some Linux WMs.
        }
    }

    /// <summary>
    /// Re-renders one map's time-aware datasets at <paramref name="t"/>, using
    /// each adapter's snap rule (nearest for S-104/S-111; at-or-before for
    /// S-411). The session debounces, so rapid scrubs collapse into one pass
    /// and a superseded one is cancelled.
    /// </summary>
    private async Task ReRenderMapAtTimeAsync(MapViewId map, DateTime t, CancellationToken cancellationToken)
    {
        using var __cmd = ViewerObservability.BeginCommand("timeline.scrub");
        _sessions.SetCurrentTime(map, t);
        if (_sessions.Views.Contains(map))
        {
            // The Timeline shows "Drawing … · N of M layers ready" for the
            // active map until its latest refresh returns (#709); a
            // superseded one returns quietly.
            var generation = map == _views?.ActiveId ? _timeProgress?.Begin(t) : null;
            try
            {
                await _sessions.RefreshTimeAsync(
                    map,
                    CurrentPresentation,
                    cancellationToken).ConfigureAwait(true);
            }
            finally
            {
                if (generation is { } g)
                    _timeProgress!.End(g);
            }
        }
    }

    /// <inheritdoc />
    public async Task SetPresentationAsync(
        MapPresentationState presentation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        cancellationToken.ThrowIfCancellationRequested();

        using var __cmd = ViewerObservability.BeginCommand("presentation.apply");
        _sessions.SetMarinerSettings(presentation.Mariner);
        // Each map renders with its own water level adjustment (MapSessionSet).
        Volatile.Write(ref _presentation, WithoutDepthAdjustment(presentation));
        presentation = CurrentPresentation;
        // Re-portray only the cells currently in each map's view; off-view
        // cells are deferred and re-portrayed lazily as they scroll in (see
        // RefreshRevealedAsync). A map with no viewport yet (not laid out)
        // re-portrays everything.
        if (await _sessions.RefreshAsync(presentation, cancellationToken).ConfigureAwait(true))
        {
            _notifications.Create(Strings.Toast_Success)
                .WithSeverity(NotificationSeverity.Success)
                .WithContent(Strings.Toast_SettingsApplied)
                .Show();
        }
    }

    /// <inheritdoc />
    public Task<bool> SetDepthAdjustmentAsync(
        MapPresentationState presentation,
        CancellationToken cancellationToken = default) =>
        SetDepthAdjustmentAsync(null, presentation, cancellationToken);

    /// <inheritdoc />
    public async Task<bool> SetDepthAdjustmentAsync(
        MapViewId? map,
        MapPresentationState presentation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        cancellationToken.ThrowIfCancellationRequested();

        using var __cmd = ViewerObservability.BeginCommand("presentation.depthAdjustment");
        // The adjustment is the map's own (split map step 3 §2.5): the set
        // keeps it, and the loader's presentation carries none.
        _sessions.SetDepthAdjustment(map, presentation.DepthAdjustment);
        Volatile.Write(ref _presentation, WithoutDepthAdjustment(presentation));
        return await _sessions.RefreshDepthAdjustedAsync(map, CurrentPresentation, cancellationToken).ConfigureAwait(true);
    }

    private static MapPresentationState WithoutDepthAdjustment(MapPresentationState presentation) =>
        presentation.DepthAdjustment is null ? presentation : presentation.WithDepthAdjustment(null);

    /// <summary>
    /// Re-portrays cells that a prior viewport-gated presentation change deferred
    /// as off-view and that now intersect each map's viewport;
    /// <paramref name="snapshot"/> stands in for a map whose viewport isn't
    /// known yet. Must be invoked on the UI thread (it composes the map layer
    /// stacks).
    /// </summary>
    public Task RefreshRevealedAsync(MapViewportSnapshot? snapshot) =>
        _sessions.RefreshRevealedAsync(snapshot);

    private async Task<MapsuiDatasetResult?> RenderAndReplaceAsync(
        DatasetEntry entry,
        IDatasetProcessor processor,
        MapPresentationState? presentation,
        CancellationToken cancellationToken,
        Action<MapsuiDatasetResult>? onApplied = null)
    {
        return await RenderAndReplaceCoreAsync(
            entry,
            processor,
            presentation,
            cancellationToken,
            onApplied).ConfigureAwait(true);
    }

    private Task ReplaceLayersAsync(
        DatasetEntry entry,
        IDatasetProcessor processor,
        CancellationToken cancellationToken,
        Action? onApplied = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OwnsProcessor(entry, processor))
            return Task.CompletedTask;

        _sessions.ClearLayers(entry.Id);
        onApplied?.Invoke();
        ApplyEntryState(entry);
        return Task.CompletedTask;
    }

    private async Task<MapsuiDatasetResult?> RenderAndReplaceCoreAsync(
        DatasetEntry entry,
        IDatasetProcessor processor,
        MapPresentationState? presentation,
        CancellationToken cancellationToken,
        Action<MapsuiDatasetResult>? onApplied = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OwnsProcessor(entry, processor))
            return null;

        var result = await _sessions.RenderAsync(
            entry.Id,
            presentation ?? CurrentPresentation,
            cancellationToken).ConfigureAwait(true);

        cancellationToken.ThrowIfCancellationRequested();
        if (result is null || !OwnsProcessor(entry, processor))
            return null;

        ProjectSessionState(entry);
        onApplied?.Invoke(result);
        ApplyEntryState(entry);
        return result;
    }

    private bool OwnsProcessor(DatasetEntry entry, IDatasetProcessor processor) =>
        _processorOwner.Owns(entry.Id, processor);

    public void RemoveEntry(DatasetEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        RemoveEntries([entry]);
    }

    /// <inheritdoc />
    public void RemoveEntries(IReadOnlyList<DatasetEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
            return;

        foreach (var entry in entries)
        {
            InvalidateLoad(entry);

            UnsubscribeSubLayers(entry);
            entry.SubLayers.Clear();
            UnsubscribeEntry(entry);
        }

        // The loader owns the processors and retires them once; the map removes
        // the datasets without retiring them (split map, #1728).
        var ids = entries.Select(entry => entry.Id).ToHashSet();
        _processorOwner.Retire([.. ids], () => _sessions.RemoveDatasets(ids, preserveState: false));
        _subLayersDecided.RemoveWhere(decided => ids.Contains(decided.Dataset));
        foreach (var entry in entries)
        {
            _processorEntries.Remove(entry.Id);
            _sessionEntries.Remove(entry.Id);
            _library.RemoveSessionCatalogue(entry.DisplayName);
            // Removing a feed from the panel stops it. Whether it comes back is
            // the Library's (LiveFeedLibrary, design note D8).
            if (entry.SourceId is not null)
                _sources?.Detach(entry.Id);
            entry.IsLoaded = false;
        }

        foreach (var entry in entries)
            DatasetRemoved?.Invoke(entry);
    }

    /// <summary>
    /// Unloads a lazily-loaded exchange-set cell's <em>bytes</em> (layers,
    /// sub-layers, and processor) while leaving the <see cref="DatasetEntry"/>
    /// registered in the Datasets panel, and marks it
    /// <see cref="DatasetEntry.IsDeferred"/> again so it reverts to an extent
    /// outline that can be reloaded when it next enters the viewport. This is
    /// the LRU-eviction counterpart to <see cref="LoadAsync"/>; unlike
    /// <see cref="RemoveEntry"/> it does not fire <see cref="DatasetRemoved"/>
    /// or drop the entry from the collection. No-op for an entry that owns no
    /// layers. See issue #458.
    /// </summary>
    /// <param name="entry">The exchange-set cell entry to unload.</param>
    public void UnloadEntry(DatasetEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        UnloadEntries([entry]);
    }

    /// <inheritdoc />
    public void UnloadEntries(IReadOnlyList<DatasetEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
            return;

        foreach (var entry in entries)
            InvalidateLoad(entry);

        // One removal for the whole set, so the S-98 layer stack and time
        // state are rebuilt once rather than once per evicted cell. The loader
        // retires the processors once (#1728).
        var ids = entries.Select(entry => entry.Id).ToArray();
        _processorOwner.Retire(ids, () => _sessions.RemoveDatasets(ids, preserveState: true));
        foreach (var entry in entries)
        {
            _processorEntries.Remove(entry.Id);
            if (entry.IsSource)
                _sources?.Detach(entry.Id);
            entry.IsLoaded = false;
            entry.IsDeferred = true;
        }
    }

    /// <inheritdoc />
    public async Task ReloadEntriesAsync(IReadOnlyList<DatasetEntry> entries, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var loaded = entries.Where(e => e.IsLoaded && !e.IsSource).Distinct().ToList();
        if (loaded.Count == 0)
            return;

        foreach (var entry in loaded)
        {
            InvalidateLoad(entry);
            _redraws.Add(entry);
        }

        try
        {
            // Retire the old processors but keep each dataset's place, active
            // flag and time state, as a lazy-load eviction does, then open
            // them again with the current catalogues.
            var ids = loaded.Select(entry => entry.Id).ToArray();
            _processorOwner.Retire(ids, () => _sessions.RemoveDatasets(ids, preserveState: true));
            foreach (var entry in loaded)
            {
                _processorEntries.Remove(entry.Id);
                entry.IsLoaded = false;
            }

            await Task.WhenAll(loaded.Select(entry => LoadAsync(entry, cancellationToken))).ConfigureAwait(true);
        }
        finally
        {
            foreach (var entry in loaded)
                _redraws.Remove(entry);
        }
    }

    public void SetEntryOrder(IReadOnlyList<DatasetEntry> orderedEntries)
    {
        ArgumentNullException.ThrowIfNull(orderedEntries);
        // The Viewer list is top-first; the reusable session and Mapsui dataset
        // band use bottom-to-top paint order.
        _sessions.SetOrder(
            orderedEntries
                .Reverse()
                .Select(entry => entry.Id)
                .ToArray());
    }

    /// <summary>
    /// Runs the processor's spec-specific validation rule pack and
    /// swallows any exception so a buggy rule cannot abort a dataset
    /// load. Returns the processor's report, which is null when the spec
    /// has no rule pack, and whether it threw instead.
    /// </summary>
    private (EncDotNet.S100.Validation.ValidationReport? Report, bool Failed) SafeValidate(IDatasetProcessor processor)
    {
        try
        {
            return (processor.Validate(), false);
        }
        catch (Exception ex)
        {
            // Defensive — individual rule failures are already
            // captured as synthetic Error findings by ValidationRuleSet.
            // This catches the unlikely case where projection or rule
            // pack construction itself throws.
            _logger.LogWarning(ex, "Validation of a {Spec} dataset failed", processor.Spec.Name);
            return (null, true);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<OverscaleCellInput> GetOverscaleCells() =>
        _sessions.Reader is { } session ? MapOverscaleCells.Of(session) : [];

    private void ProjectSessionState(DatasetEntry entry)
    {
        var snapshot = _sessions.Primary?.GetDataset(entry.Id);
        if (snapshot is null)
            return;

        var existing = entry.SubLayers.ToDictionary(s => s.Key, s => s);
        var projected = new List<DatasetSubLayer>(snapshot.Dataset.SubLayers.Count);
        var decided = false;
        foreach (var state in snapshot.Dataset.SubLayers)
        {
            if (!existing.TryGetValue(state.Key, out var subLayer))
            {
                subLayer = new DatasetSubLayer(
                    state.Key,
                    ResolveSubLayerDisplayName(state.Key));
            }
            subLayer.PropertyChanged -= OnSubLayerPropertyChanged;
            subLayer.IsVisible = state.IsVisible;
            subLayer.Opacity = state.Opacity;
            // The active display combination decides a sub-layer once, the
            // first time the dataset produces it (s104.isolines, s111.arrows).
            if (_subLayerVisibilityOnLoad is { } policy
                && _subLayersDecided.Add((entry.Id, state.Key))
                && policy(entry, state.Key) is { } visible
                && visible != subLayer.IsVisible)
            {
                subLayer.IsVisible = visible;
                decided = true;
            }
            subLayer.PropertyChanged += OnSubLayerPropertyChanged;
            projected.Add(subLayer);
        }

        foreach (var stale in existing.Values.Except(projected))
            stale.PropertyChanged -= OnSubLayerPropertyChanged;

        // Every layer change re-projects every dataset; leave a dataset's list
        // alone when it already holds these sub-layers in this order, so an
        // unchanged dataset does not rebuild its map state.
        if (!entry.SubLayers.SequenceEqual(projected))
        {
            entry.SubLayers.Clear();
            foreach (var subLayer in projected)
                entry.SubLayers.Add(subLayer);
        }

        entry.AvailableTimes = snapshot.Dataset.AvailableTimes;
        entry.CurrentTime = snapshot.Dataset.CurrentTime;
        entry.Summary = snapshot.Summary;
        entry.ContentMaxVisibleResolution = snapshot.ContentMaxVisibleResolution;

        // Hand the decided sub-layers back to the session. Each key is
        // decided once, so the projection this causes changes nothing more.
        if (decided)
            ApplyEntryState(entry);
    }

    private void UnsubscribeSubLayers(DatasetEntry entry)
    {
        foreach (var s in entry.SubLayers)
            s.PropertyChanged -= OnSubLayerPropertyChanged;
    }

    /// <summary>
    /// Maps stable processor-supplied sub-layer keys to localized
    /// display names. Unknown keys fall back to the key itself so a
    /// new processor that forgets to add a translation still shows
    /// something readable.
    /// </summary>
    internal static string ResolveSubLayerDisplayName(string key) => key switch
    {
        "s111.arrows" => Strings.SubLayer_S111_Arrows,
        "weather.wave.height" => Strings.SubLayer_Weather_WaveHeight,
        "weather.wind.speed" => Strings.SubLayer_Weather_WindSpeed,
        "weather.wind.barbs" => Strings.SubLayer_Weather_WindBarbs,
        "weather.wave.direction" => Strings.SubLayer_Weather_WaveDirection,
        "weather.pressure.isobars" => Strings.SubLayer_Weather_Isobars,
        "weather.sea.temperature" => Strings.SubLayer_Weather_SeaTemperature,
        "weather.sea.temperature.isotherms" => Strings.SubLayer_Weather_Isotherms,
        "weather.current.arrows" => Strings.SubLayer_Weather_Currents,
        "weather.visibility" => Strings.SubLayer_Weather_Visibility,
        "weather.spray" => Strings.SubLayer_Weather_FreezingSpray,
        "weather.air.temperature.isotherms" => Strings.SubLayer_Weather_AirTemperature,
        "weather.precipitation" => Strings.SubLayer_Weather_Precipitation,
        "weather.precipitation.amount" => Strings.SubLayer_Weather_PrecipitationAmount,
        "weather.cape" => Strings.SubLayer_Weather_ThunderstormRisk,
        "weather.cloud" => Strings.SubLayer_Weather_CloudCover,
        _ => key,
    };

    private void SubscribeEntry(DatasetEntry entry)
    {
        if (_subscribedEntries.Add(entry))
        {
            entry.PropertyChanged += OnEntryPropertyChanged;
            entry.VisibilityChanged += OnEntryVisibilityChanged;
            entry.MapPortrayalChanged += OnEntryMapPortrayalChanged;
        }
    }

    private void UnsubscribeEntry(DatasetEntry entry)
    {
        if (_subscribedEntries.Remove(entry))
        {
            entry.PropertyChanged -= OnEntryPropertyChanged;
            entry.VisibilityChanged -= OnEntryVisibilityChanged;
            entry.MapPortrayalChanged -= OnEntryMapPortrayalChanged;
        }
    }

    // Each map's session gets the entry's state with that map's visibility
    // (split map step 2 §2.2). The set asks the entry again when it replays
    // the dataset to a map opened later, which MapDatasetVisibility has
    // seeded by then.
    private void SetSessionDataset(DatasetEntry entry) =>
        _sessions.SetDataset(
            entry.Id,
            entry.MapDatasetFor,
            entry.MinimumDisplayScale,
            entry.MaximumDisplayScale);

    private void ApplyEntryState(DatasetEntry entry)
    {
        if (_sessions.Primary is not { } primary || entry.MapDataset is null)
            return;

        SetSessionDataset(entry);
        entry.ContentMaxVisibleResolution =
            primary.GetDataset(entry.Id)?.ContentMaxVisibleResolution;
    }

    // A change in one map re-sets that map's session only; one in every map
    // re-sets them all.
    private void OnEntryVisibilityChanged(object? sender, MapViewId? map)
    {
        if (sender is not DatasetEntry entry || entry.MapDataset is null)
            return;
        if (map is { } one)
            _sessions.ReapplyDataset(entry.Id, one);
        else
            ApplyEntryState(entry);
    }

    // One map's portrayal time or hidden features moved with its time (split
    // map step 3 §2.2): re-set and re-render that map's session alone.
    private void OnEntryMapPortrayalChanged(object? sender, MapViewId map)
    {
        if (sender is not DatasetEntry entry || entry.MapDataset is null)
            return;
        _sessions.ReapplyDataset(entry.Id, map);
        _ = RenderInMapAsync(entry, map);
    }

    private async Task RenderInMapAsync(DatasetEntry entry, MapViewId map)
    {
        if (!_processorOwner.TryAcquire(entry.Id, out var lease))
            return;
        IDatasetProcessor processor;
        using (lease)
            processor = lease.Processor;
        try
        {
            if (await _sessions.RenderAsync(entry.Id, map, CurrentPresentation, CancellationToken.None).ConfigureAwait(true) is not null
                && OwnsProcessor(entry, processor))
            {
                _sessions.ReapplyDataset(entry.Id, map);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "Re-rendering dataset {Dataset} in map {Map} after a time change failed", entry.DisplayName, map);
        }
    }

    private void OnEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not DatasetEntry entry) return;
        if (e.PropertyName is nameof(DatasetEntry.ViewingGroups) or nameof(DatasetEntry.HiddenFeatures)
            or nameof(DatasetEntry.PortrayalTime))
        {
            ApplyEntryState(entry);
            _ = RenderViewingGroupsAsync(entry);
            return;
        }
        // Visibility arrives through VisibilityChanged, per map.
        if (e.PropertyName is not (
            nameof(DatasetEntry.IsHiddenByDisplay)
            or nameof(DatasetEntry.IsActive)
            or nameof(DatasetEntry.Opacity)))
            return;
        ApplyEntryState(entry);
    }

    // A dataset's own viewing groups, hidden features and portrayal time
    // change what its portrayal draws (Check route keeps only a received
    // route's action points; S-124 parts not in force and S-101 features out
    // of their dates aren't drawn), so unlike the eye or
    // opacity the dataset re-renders. A failed render keeps the old
    // layers.
    private async Task RenderViewingGroupsAsync(DatasetEntry entry)
    {
        if (_sessions.Primary is null || !_processorOwner.TryAcquire(entry.Id, out var lease))
            return;
        IDatasetProcessor processor;
        using (lease)
            processor = lease.Processor;
        try
        {
            await RenderAndReplaceAsync(entry, processor, presentation: null, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "Re-rendering dataset {Dataset} after a viewing-group change failed", entry.DisplayName);
        }
    }

    private void OnSubLayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not DatasetSubLayer sub) return;
        if (e.PropertyName is not (nameof(DatasetSubLayer.IsVisible) or nameof(DatasetSubLayer.Opacity)))
            return;

        foreach (var entry in _processorEntries.Values)
        {
            if (entry.SubLayers.Contains(sub))
            {
                ApplyEntryState(entry);
                break;
            }
        }
    }

    private DatasetEntry? FindEntry(string datasetId)
    {
        var loadedEntry = _processorEntries.Values.FirstOrDefault(entry =>
            string.Equals(entry.Id.Value, datasetId, StringComparison.Ordinal));
        return loadedEntry ?? _sessionEntries.Values.FirstOrDefault(entry =>
            string.Equals(entry.Id.Value, datasetId, StringComparison.Ordinal));
    }

    private void OnSessionLayersChanged(object? sender, EventArgs e)
    {
        foreach (var snapshot in _sessions.Primary?.GetDatasets() ?? [])
        {
            if (_sessionEntries.TryGetValue(snapshot.Dataset.Id, out var entry))
                ProjectSessionState(entry);
        }
        LayerStackChanged?.Invoke();
    }

    private void OnDatasetRenderFailed(
        object? sender,
        MapSessionDatasetRenderFailedEventArgs e)
    {
        var source = _sessionEntries.TryGetValue(e.DatasetId, out var entry)
            ? entry.FilePath
            : e.DatasetId.Value;
        Console.Error.WriteLine(
            $"Failed to refresh {source} ({e.Kind}):{Environment.NewLine}{e.Exception}");
    }

    private void EnsureInitialized()
    {
        if (!IsInitialized)
            throw new InvalidOperationException("DatasetLoaderService.Initialize must be called, with a map, before LoadAsync.");
    }

    private long BeginLoad(DatasetEntry entry)
    {
        var generation = Interlocked.Increment(ref _loadGenerations.GetOrCreateValue(entry).Value);
        CancelStoredCompletion(entry);
        return generation;
    }

    private void InvalidateLoad(DatasetEntry entry)
    {
        Interlocked.Increment(ref _loadGenerations.GetOrCreateValue(entry).Value);
        CancelStoredCompletion(entry);
        // The superseded load no longer counts as in progress.
        entry.IsLoading = false;
    }

    private bool IsCurrentLoad(DatasetEntry entry, long generation)
        => Volatile.Read(ref _loadGenerations.GetOrCreateValue(entry).Value) == generation;

    private void RollBackLoad(DatasetEntry entry, IDatasetProcessor processor)
    {
        if (!_processorOwner.Remove(entry.Id, processor))
            return;

        _processorEntries.Remove(entry.Id);
        _sessionEntries.Remove(entry.Id);
        _sessions.RemoveDataset(entry.Id);
        UnsubscribeSubLayers(entry);
        entry.SubLayers.Clear();
        UnsubscribeEntry(entry);
        _library.RemoveSessionCatalogue(entry.DisplayName);
        entry.IsLoaded = false;
        entry.Summary = null;
        entry.ResetValidation();
    }

    private sealed class LoadGeneration
    {
        public long Value;
    }

    // The portrayal workarounds the processor matched for its catalogue, read
    // off the UI thread (a GML catalogue matches on first use, which reads
    // rule files); null when it has none or the match fails.
    private static async Task<EncDotNet.S100.Portrayals.PortrayalWorkaroundSet?> ReadPortrayalWorkaroundsAsync(
        IDatasetProcessor processor, CancellationToken token)
    {
        if (processor is not IPortrayalWorkaroundSource source)
            return null;
        try
        {
            return await Task.Run(() => source.GetPortrayalWorkaroundsAsync(token).AsTask(), token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceWarning("Couldn't read the portrayal workarounds: {0}", ex.Message);
            return null;
        }
    }
}
