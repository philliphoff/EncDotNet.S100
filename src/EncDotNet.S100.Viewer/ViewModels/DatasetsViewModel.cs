using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Validation;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.ViewModels;

internal sealed partial class DatasetEntry : ViewModelBase
{
    private readonly MapDatasetId _id;
    private MapDataset? _mapDataset;

    /// <summary>
    /// Stable renderer-neutral identity projected from <see cref="MapDataset"/>
    /// after the dataset has loaded.
    /// </summary>
    public MapDatasetId Id => _mapDataset?.Id ?? _id;

    /// <summary>
    /// Renderer-neutral loaded state projected by this view-model, or
    /// <c>null</c> until the entry first loads. Lazy eviction retains the last
    /// snapshot so user-controlled display state survives a later reload.
    /// Its <see cref="MapDataset.IsVisible"/> is whether some map draws the
    /// dataset; a map's session gets <see cref="MapDatasetFor"/> instead.
    /// </summary>
    public MapDataset? MapDataset => _mapDataset;

    /// <summary>
    /// The loaded state map <paramref name="map"/>'s session draws: as
    /// <see cref="MapDataset"/>, visible when <see cref="IsVisibleIn"/> that
    /// map and not <see cref="IsHiddenByDisplay"/> (split map step 2 §2.2),
    /// at that map's <see cref="PortrayalTimeIn"/> and without its
    /// <see cref="HiddenFeaturesIn"/> (step 3 §2.2).
    /// </summary>
    /// <param name="map">The map.</param>
    /// <returns>The state for that map.</returns>
    /// <exception cref="InvalidOperationException">The entry hasn't loaded.</exception>
    public MapDataset MapDatasetFor(MapViewId map)
    {
        var dataset = _mapDataset
            ?? throw new InvalidOperationException("The dataset hasn't loaded.");
        var visible = IsVisibleIn(map) && !_isHiddenByDisplay;
        var hidden = HiddenFeaturesIn(map);
        var portrayalTime = PortrayalTimeIn(map);
        return visible == dataset.IsVisible
            && SameFeatures(hidden, dataset.HiddenFeatures)
            && Equals(portrayalTime, dataset.PortrayalTime)
            ? dataset
            : CreateMapDataset(dataset.Metadata, visible, hidden, portrayalTime);
    }

    public string FilePath { get; }
    public string DisplayName { get; }
    public string ProductSpec { get; }

    /// <summary>
    /// "SoundCharts portrayal: S-104 Ed 2.0.0 defines no symbology" when the
    /// product's specification defines no portrayal; <see langword="null"/>
    /// otherwise. Shown in the inspector's Dataset tab (issue #937).
    /// </summary>
    public string? PortrayalNote => PortrayalNoteText.For(ProductSpec);

    /// <summary>True when <see cref="PortrayalNote"/> has a value to show.</summary>
    public bool HasPortrayalNote => PortrayalNote is not null;

    /// <summary>
    /// The specification whose catalogues portray this dataset. Until the
    /// dataset loads this is the conventional mapping of
    /// <see cref="ProductSpec"/> (<see cref="ProductRegistry.PortrayalSpecName"/>);
    /// once loaded it is the processor's own
    /// <see cref="IDatasetProcessor.PortrayalSpec"/>, which for an S-57 cell
    /// depends on the cell (S-101 for a maritime ENC, S-401 for an inland one).
    /// </summary>
    public string PortrayalSpec => _portrayalSpec ?? ProductRegistry.Default.PortrayalSpecName(ProductSpec);

    private string? _portrayalSpec;

    /// <summary>
    /// Records the loaded processor's portrayal spec, raising
    /// <see cref="PortrayalSpec"/> change notification when it differs.
    /// </summary>
    internal void SetPortrayalSpec(string portrayalSpec)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(portrayalSpec);
        var changed = !string.Equals(PortrayalSpec, portrayalSpec, StringComparison.OrdinalIgnoreCase);
        _portrayalSpec = portrayalSpec;
        if (changed)
            OnPropertyChanged(nameof(PortrayalSpec));
    }

    /// <summary>
    /// Optional asset source backing this dataset. When non-null, the
    /// loader reads the dataset bytes from <see cref="Source"/> at
    /// <see cref="RelativePath"/> instead of opening
    /// <see cref="FilePath"/> directly. Set when the entry was added
    /// from an exchange set (folder or ZIP); null for plain file
    /// loads. Lifetime is owned by the producer (typically
    /// <see cref="EncDotNet.S100.Viewer.Services.IExchangeSetService"/>).
    /// </summary>
    public IAssetSource? Source { get; }

    /// <summary>
    /// Path of this dataset relative to <see cref="Source"/>, or
    /// <c>null</c> when the entry is a plain file load.
    /// </summary>
    public string? RelativePath { get; }

    /// <summary>True when this entry's bytes live inside an exchange-set asset source.</summary>
    public bool IsFromExchangeSet => Source is not null;

    /// <summary>
    /// Source-relative paths of the S-101 sequential update files
    /// (<c>….001</c>, <c>….002</c>, …) to apply over the base cell at
    /// <see cref="RelativePath"/>, in ascending update-number order.
    /// Empty for plain file loads, non-S-101 datasets, and S-101 cells
    /// with no in-set updates. When non-empty, the loader builds the
    /// up-to-date dataset via
    /// <see cref="EncDotNet.S100.Datasets.Pipelines.DatasetPipelineFactory.CreateS101ProcessorWithUpdates"/>.
    /// S-101 / S-100 Part 10a.
    /// </summary>
    public IReadOnlyList<string> UpdateRelativePaths { get; }

    /// <summary>True when this entry has in-set S-101 updates to apply.</summary>
    public bool HasUpdates => UpdateRelativePaths.Count > 0;

    /// <summary>
    /// The coarsest scale denominator (largest value) at which this cell is
    /// intended to display, from the exchange-set catalogue's
    /// <c>dataCoverage/minimumDisplayScale</c> (S-100 Part 17;
    /// S-101 FC §3.1.1 <c>DataCoverage</c>). <see langword="null"/> for plain
    /// file loads and exchange sets that omit the metadata (e.g. S-57).
    /// </summary>
    /// <remarks>
    /// Drives the hole-safe per-cell zoom-out visibility window (issue #438
    /// Phase 1): a cell stops drawing once the viewport is zoomed out beyond
    /// this denominator, so finer nested cells (smaller
    /// <see cref="MinimumDisplayScale"/>) drop out first and the coarser cell
    /// underneath remains — removing the redundant overlapping stack without
    /// leaving gaps.
    /// </remarks>
    public int? MinimumDisplayScale { get; }

    /// <summary>
    /// The finest scale denominator (smallest value) at which this cell is
    /// intended to display, from the exchange-set catalogue's
    /// <c>dataCoverage/maximumDisplayScale</c> (S-100 Part 17;
    /// S-101 FC §3.1.1 <c>DataCoverage</c>). <see langword="null"/> when the
    /// metadata is absent.
    /// </summary>
    /// <remarks>
    /// Carried for completeness / future use. The zoom-in (under-scale) cutoff
    /// it would drive is <em>not</em> applied in Phase 1 because hiding a
    /// coarser cell where a finer cell covers only part of its footprint would
    /// leave holes; that suppression is deferred to the coverage-clipping work
    /// (issue #438 Phase 2).
    /// </remarks>
    public int? MaximumDisplayScale { get; }

    /// <summary>
    /// The cell's geographic (EPSG:4326) footprint as declared in the
    /// exchange-set catalogue, known <em>before</em> the dataset is parsed.
    /// <see langword="null"/> for plain file loads and catalogues that omit
    /// coverage (e.g. container-style features). Drives viewport-driven lazy
    /// loading: the coordinator culls out-of-view cells by this box without
    /// touching their bytes. See issue #458.
    /// </summary>
    public ExchangeSets.BoundingBox? GeographicBounds { get; }

    /// <summary>
    /// The cell's compilation scale denominator from its catalogue (for example
    /// the NOAA product catalogue's <c>cscale</c>), known before the cell is
    /// parsed; <see langword="null"/> when the catalogue doesn't give one. Ranks
    /// cells for lazy-load deferral (#1265) the way overlap suppression ranks
    /// loaded cells (<see cref="DataModel.CellScaleRanking"/>).
    /// </summary>
    public int? CompilationScale { get; }

    /// <summary>
    /// The cell's coverage from its catalogue as an EPSG:4326 geometry
    /// (x = longitude), known before the cell is parsed; <see langword="null"/>
    /// when the catalogue only gives a bounding box. Lazy loading defers a
    /// coarse cell while finer cells' coverage fills its part of the view (#1265).
    /// </summary>
    public NetTopologySuite.Geometries.Geometry? CatalogueCoverage { get; }

    /// <summary>
    /// The ENC navigational-purpose band (1&#160;Overview .. 6&#160;Berthing)
    /// parsed from an S-57 cell name (S-57 Ed 3.1 App&#160;B.1), or
    /// <see langword="null"/> for other products or unrecognised names.
    /// Used as a load-free scale proxy for lazy loading (issue #458).
    /// </summary>
    public int? UsageBand { get; }

    /// <summary>
    /// Whether the exchange-set catalogue's discovery metadata marks the
    /// dataset not for navigation (S-100 Part 17 <c>notForNavigation</c>).
    /// False for plain file loads, which have no catalogue.
    /// </summary>
    public bool NotForNavigation { get; }

    private string? _credit;

    /// <summary>
    /// The data's credit from its Library source (#1075): attribution and
    /// licence, "NOAA/NCEP GFS-Wave · Public domain"; null when it has none or
    /// the dataset wasn't opened from the Library. Shown with the layer and in
    /// its pick reports.
    /// </summary>
    public string? Credit
    {
        get => _credit;
        set
        {
            if (SetProperty(ref _credit, value))
            {
                OnPropertyChanged(nameof(CreditText));
                OnPropertyChanged(nameof(HasCredit));
            }
        }
    }

    /// <summary>"Data: …" for <see cref="Credit"/>, or null.</summary>
    public string? CreditText => _credit is { } credit ? string.Format(System.Globalization.CultureInfo.CurrentCulture, Resources.Strings.Library_DataCreditFormat, credit) : null;

    /// <summary>True when <see cref="Credit"/> is set.</summary>
    public bool HasCredit => _credit is not null;

    private bool _isDeferred;
    /// <summary>
    /// True when this entry has been <em>registered</em> from a large exchange
    /// set but its bytes have not yet been loaded — it appears in the Datasets
    /// panel (dimmed) and as a map extent outline, and is loaded on demand when
    /// it enters the viewport at a relevant scale. Cleared once the cell loads.
    /// See issue #458.
    /// </summary>
    public bool IsDeferred
    {
        get => _isDeferred;
        set
        {
            if (SetProperty(ref _isDeferred, value))
                OnPropertyChanged(nameof(RowOpacity));
        }
    }

    private Mapsui.MRect? _mercatorExtent;
    /// <summary>
    /// The dataset's EPSG:3857 (web-mercator) extent, captured from the
    /// renderer's <c>MapsuiDatasetResult.Extent</c> the first time the dataset is
    /// rendered. <see langword="null"/> until the dataset has been loaded (and
    /// for out-of-range time-gated entries that produced no layers). Used to
    /// zoom/pan the map to this dataset (double-click reveal) and to draw the
    /// out-of-scale extent indicator (issue #446).
    /// </summary>
    public Mapsui.MRect? MercatorExtent
    {
        get => _mercatorExtent;
        set => SetProperty(ref _mercatorExtent, value);
    }

    private double? _contentMaxVisibleResolution;
    /// <summary>
    /// The coarsest EPSG:3857 resolution (metres per pixel) at which this
    /// dataset's content still draws, i.e. the whole-cell zoom-out cutoff that
    /// <see cref="EncDotNet.S100.Renderers.Mapsui.MapsuiDatasetRenderer.ApplyCellScaleWindow"/>
    /// imposed from <see cref="MinimumDisplayScale"/> (issue #438 Phase 1).
    /// Once the viewport resolution exceeds this value the dataset renders
    /// nothing; the out-of-scale extent indicator (issue #446) uses it as its
    /// <c>MinVisible</c> so the accent border appears exactly when the content
    /// drops out. <see langword="null"/> when no scale window was applied (no
    /// <see cref="MinimumDisplayScale"/>, or the mariner opted to ignore scale
    /// minima), meaning the dataset never disappears on zoom-out.
    /// </summary>
    public double? ContentMaxVisibleResolution
    {
        get => _contentMaxVisibleResolution;
        set => SetProperty(ref _contentMaxVisibleResolution, value);
    }

    private bool _isLoaded;
    public bool IsLoaded
    {
        get => _isLoaded;
        set
        {
            // An unload abandons a check that's still running.
            if (SetProperty(ref _isLoaded, value) && !value && ValidationState == DatasetValidationState.Checking)
                SetValidationState(DatasetValidationState.NotLoaded);
        }
    }

    private bool _isLoading;

    /// <summary>
    /// Whether a load of this dataset is in progress: set when the loader
    /// starts and cleared when it finishes, whether it succeeded, failed or
    /// was cancelled.
    /// </summary>
    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            if (SetProperty(ref _isLoading, value) && IsAml)
                OnPropertyChanged(nameof(AmlStateText));
        }
    }

    /// <summary>
    /// True when the dataset's declared product-spec edition diverges from
    /// the edition this build implements in a way that may degrade rendering
    /// (issue #248). Drives the persistent warning badge in the dataset list.
    /// </summary>
    public bool HasVersionWarning => VersionAssessment?.IsWarning == true;

    /// <summary>
    /// The human-readable warning shown as the badge tooltip, or <c>null</c>
    /// when <see cref="HasVersionWarning"/> is false.
    /// </summary>
    public string? VersionWarningTooltip =>
        VersionAssessment is { IsWarning: true } a
            ? EditionNotIncludedWarning
                ?? string.Format(CultureInfo.CurrentCulture, Strings.Datasets_EditionWarning, a.Declared.Name, a.Declared.Edition, a.Implemented)
            : null;

    private SpecVersionAssessment? _versionAssessment;
    private SpecVersionAssessment? VersionAssessment =>
        _mapDataset?.VersionAssessment ?? _versionAssessment;

    /// <summary>
    /// Records the dataset's spec-version assessment, raising the warning
    /// badge when the divergence is significant. A <c>null</c> assessment or
    /// a non-warning assessment clears the badge.
    /// </summary>
    public void SetVersionAssessment(SpecVersionAssessment? assessment)
    {
        if (ReferenceEquals(VersionAssessment, assessment)) return;

        _versionAssessment = assessment;
        UpdateMapDataset();
        OnPropertyChanged(nameof(HasVersionWarning));
        OnPropertyChanged(nameof(VersionWarningTooltip));
        OnPropertyChanged(nameof(HasDatasetWarning));
        OnPropertyChanged(nameof(DatasetWarningTooltip));
    }

    private AxisOrderAssessment? _axisOrder;

    /// <summary>
    /// True when the reader found the dataset's latitude and longitude
    /// swapped, or its positions inconsistent with its declared extent
    /// (issue #650). An unverified order is reported by validation, not by
    /// the badge.
    /// </summary>
    public bool HasAxisOrderWarning => _axisOrder?.IsWarning == true;

    /// <summary>
    /// Records the axis-order assessment the dataset's reader made.
    /// </summary>
    public void SetAxisOrder(AxisOrderAssessment? assessment)
    {
        if (ReferenceEquals(_axisOrder, assessment)) return;

        _axisOrder = assessment;
        OnPropertyChanged(nameof(HasAxisOrderWarning));
        OnPropertyChanged(nameof(HasDatasetWarning));
        OnPropertyChanged(nameof(DatasetWarningTooltip));
    }

    /// <summary>
    /// How the dataset's values were produced (S-104 and S-111
    /// <c>dataDynamicity</c>; #1505), or null when it doesn't say. The Legend
    /// labels the product with it.
    /// </summary>
    public EncDotNet.S100.Datasets.Pipelines.DataDynamicity? DataDynamicity { get; private set; }

    /// <summary>When the producer issued the dataset (UTC): a forecast's run time in its label; null when unknown.</summary>
    public DateTime? IssueTime { get; private set; }

    /// <summary>Records how the dataset's values were produced and when it was issued (#1505).</summary>
    /// <param name="kind">How the values were produced, or null when the dataset doesn't say.</param>
    /// <param name="issueTime">When the producer issued it (UTC), or null.</param>
    public void SetDataDynamicity(EncDotNet.S100.Datasets.Pipelines.DataDynamicity? kind, DateTime? issueTime)
    {
        DataDynamicity = kind;
        IssueTime = issueTime;
    }

    /// <summary>
    /// True when the dataset row shows the warning badge: a significant
    /// spec-version divergence (<see cref="HasVersionWarning"/>) or an
    /// axis-order warning (<see cref="HasAxisOrderWarning"/>).
    /// </summary>
    public bool HasDatasetWarning => HasVersionWarning || HasAxisOrderWarning || RouteWarning is not null;

    private string? _routeWarning;

    /// <summary>
    /// Why an S-421 dataset opened explicitly didn't become a received route
    /// (for example "The route has fewer than two waypoints."), shown in the
    /// warning badge's tooltip; <c>null</c> otherwise (#960, #391 concern 12).
    /// </summary>
    public string? RouteWarning
    {
        get => _routeWarning;
        set
        {
            if (_routeWarning == value) return;
            _routeWarning = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasDatasetWarning));
            OnPropertyChanged(nameof(DatasetWarningTooltip));
        }
    }

    /// <summary>
    /// The badge tooltip: every active warning's message, one per line, or
    /// <c>null</c> when <see cref="HasDatasetWarning"/> is false.
    /// </summary>
    public string? DatasetWarningTooltip
    {
        get
        {
            var messages = new List<string>(2);
            if (VersionWarningTooltip is { } version) messages.Add(version);
            if (HasAxisOrderWarning) messages.Add(_axisOrder!.BuildMessage());
            if (RouteWarning is { } route) messages.Add(route);
            return messages.Count == 0 ? null : string.Join(Environment.NewLine + Environment.NewLine, messages);
        }
    }

    // ── Per-dataset display state ─────────────────────────────────────
    //
    // These properties drive the underlying Mapsui ILayer.Enabled and
    // ILayer.Opacity values via MapsuiDatasetLayerSession. They survive
    // re-renders (palette switches, time-step scrubs) because the session
    // reapplies them when replacing generated layers.

    // Per-map visibility (split map step 2 §2.1, #1766). The entry keeps a
    // default and the maps that differ from it. While the default is "shown",
    // the exceptions are the maps that hide the dataset, and an empty set
    // means it's shown in every map (step 1's behaviour). SetVisible(false)
    // flips the default, so a map opened later is hidden too until
    // MapDatasetVisibility seeds it from the active map. Writes happen on the
    // UI thread; the set is swapped, never mutated, so a hosted source's
    // activator can read IsVisibleIn from its debounce thread (#1768).
    private volatile bool _shownByDefault = true;
    private volatile ImmutableHashSet<MapViewId> _exceptions = [];

    /// <summary>
    /// Whether map <paramref name="map"/> draws this dataset's layers, before
    /// <see cref="IsHiddenByDisplay"/> (split map step 2 §2.1).
    /// </summary>
    /// <param name="map">The map.</param>
    /// <returns><see langword="true"/> when the dataset is shown in that map.</returns>
    public bool IsVisibleIn(MapViewId map) => _shownByDefault != _exceptions.Contains(map);

    /// <summary>
    /// Shows or hides this dataset in map <paramref name="map"/> only. Raises
    /// <see cref="VisibilityChanged"/> with that map when the value changes.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <param name="visible">Whether that map draws the dataset.</param>
    public void SetVisibleIn(MapViewId map, bool visible)
    {
        if (IsVisibleIn(map) == visible) return;
        _exceptions = visible == _shownByDefault ? _exceptions.Remove(map) : _exceptions.Add(map);
        OnVisibilityChanged(map);
    }

    /// <summary>
    /// Shows or hides this dataset in every map, including maps opened later.
    /// The single-pane eye, the hide-on-load policies and the exchange-set
    /// header's hide-all use it. Raises <see cref="VisibilityChanged"/> with
    /// <see langword="null"/> when anything changes.
    /// </summary>
    /// <param name="visible">Whether every map draws the dataset.</param>
    public void SetVisible(bool visible)
    {
        if (_shownByDefault == visible && _exceptions.Count == 0) return;
        _shownByDefault = visible;
        _exceptions = [];
        OnVisibilityChanged(null);
    }

    /// <summary>
    /// Whether some map draws this dataset. With one map it's that map's
    /// visibility. Work that serves every pane (lazy loading, hosted sources,
    /// Timeline lanes) reads it.
    /// </summary>
    /// <remarks>
    /// The entry doesn't know which maps are open: a dataset hidden one map at
    /// a time in every open map reads as hidden here once
    /// <see cref="RetainMaps"/> has run, which <c>MapDatasetVisibility</c>
    /// does after every per-map change.
    /// </remarks>
    public bool IsVisibleAnywhere => _shownByDefault || _exceptions.Count > 0;

    /// <summary>
    /// Raised after this dataset's visibility changes, with the map it changed
    /// in, or <see langword="null"/> when it changed in every map.
    /// </summary>
    public event EventHandler<MapViewId?>? VisibilityChanged;

    /// <summary>
    /// Drops every map not in <paramref name="openMaps"/> from the entry's
    /// per-map state, and folds "hidden (or shown) in each open map one by
    /// one" into the default, so <see cref="IsVisibleAnywhere"/> is exact.
    /// The visibility in every open map stays as it was, so nothing is raised
    /// but the property changes for <see cref="IsVisibleAnywhere"/>.
    /// </summary>
    /// <param name="openMaps">The maps open now.</param>
    internal void RetainMaps(IReadOnlyCollection<MapViewId> openMaps)
    {
        ArgumentNullException.ThrowIfNull(openMaps);
        var anywhere = IsVisibleAnywhere;
        RetainMapTimes(openMaps);
        _exceptions = _exceptions.Where(openMaps.Contains).ToImmutableHashSet();
        if (openMaps.Count > 0 && _exceptions.Count == openMaps.Count)
        {
            _shownByDefault = !_shownByDefault;
            _exceptions = [];
        }

        if (anywhere != IsVisibleAnywhere)
            RaiseVisibilityProperties();
    }

    private void OnVisibilityChanged(MapViewId? map)
    {
        UpdateMapDataset();
        RaiseVisibilityProperties();
        VisibilityChanged?.Invoke(this, map);
    }

    private void RaiseVisibilityProperties()
    {
        OnPropertyChanged(nameof(IsVisibleAnywhere));
        OnPropertyChanged(nameof(RowOpacity));
        OnPropertyChanged(nameof(ShowsAmlCoverageOutline));
    }

    private bool _isHiddenByDisplay;
    /// <summary>
    /// Whether a display control hides this dataset in every map, whatever
    /// <see cref="IsVisibleIn"/> says: today the AML product switches and scale
    /// bands (<c>AmlDisplayService</c>, AML handoff decisions 24 and 26). Unlike
    /// visibility it isn't the row's own setting, so the row's eye
    /// keeps its state. Changing it doesn't re-render the dataset.
    /// </summary>
    public bool IsHiddenByDisplay
    {
        get => _isHiddenByDisplay;
        set
        {
            if (_isHiddenByDisplay == value) return;
            _isHiddenByDisplay = value;
            UpdateMapDataset();
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowsAmlCoverageOutline));
        }
    }

    private ViewingGroupFilter? _viewingGroups;
    /// <summary>
    /// This dataset's own narrowing of viewing-group visibility, on top of the
    /// map-wide ECDIS display settings, or <c>null</c> for none. Unlike
    /// visibility it isn't a user setting: services set it (Check
    /// route keeps only a received S-421 route's action points). Changing it
    /// re-renders the dataset.
    /// </summary>
    public ViewingGroupFilter? ViewingGroups
    {
        get => _mapDataset?.ViewingGroups ?? _viewingGroups;
        set
        {
            if (Equals(ViewingGroups, value)) return;
            _viewingGroups = value;
            UpdateMapDataset();
            OnPropertyChanged();
        }
    }

    private IReadOnlySet<string>? _hiddenFeatures;
    /// <summary>
    /// Ids of this dataset's features every map doesn't draw, or <c>null</c>
    /// for none. Like <see cref="ViewingGroups"/> it isn't a user setting:
    /// <c>NavigationalWarningDrawingService</c> sets it to the S-124 parts not
    /// in force at the view time while no map is open, and sets each open
    /// map's own value (<see cref="SetHiddenFeaturesIn"/>) otherwise. Setting
    /// it drops the maps' own values and re-renders the dataset.
    /// </summary>
    public IReadOnlySet<string>? HiddenFeatures
    {
        get => _mapDataset is { } dataset ? dataset.HiddenFeatures : _hiddenFeatures;
        set
        {
            var normalised = value is { Count: > 0 } ? value : null;
            if (SameFeatures(HiddenFeatures, normalised) && _hiddenFeaturesIn.IsEmpty) return;
            _hiddenFeatures = normalised;
            ClearHiddenFeaturesIn();
            UpdateMapDataset();
            OnPropertyChanged();
        }
    }

    private PortrayalTime? _portrayalTime;
    /// <summary>
    /// The time every map draws this dataset's date-dependent instructions at
    /// (S-101 fixed and periodic date ranges), or <c>null</c> to draw them
    /// all. Like <see cref="HiddenFeatures"/> it isn't a user setting:
    /// <c>DateDependentDrawingService</c> sets it from the view time while no
    /// map is open, and sets each open map's own value
    /// (<see cref="SetPortrayalTimeIn"/>) otherwise. Setting it drops the
    /// maps' own values and re-renders the dataset.
    /// </summary>
    public PortrayalTime? PortrayalTime
    {
        get => _mapDataset is { } dataset ? dataset.PortrayalTime : _portrayalTime;
        set
        {
            if (Equals(PortrayalTime, value) && _portrayalTimeIn.IsEmpty) return;
            _portrayalTime = value;
            ClearPortrayalTimeIn();
            UpdateMapDataset();
            OnPropertyChanged();
        }
    }

    private static bool SameFeatures(IReadOnlySet<string>? a, IReadOnlySet<string>? b) =>
        a is null ? b is null : b is not null && a.Count == b.Count && a.SetEquals(b);

    private bool _isActive = true;
    /// <summary>
    /// Whether this dataset participates in S-98 composition and queries,
    /// independently of <see cref="IsVisibleIn"/>. It's one switch for
    /// every map (split map step 2, Q3).
    /// </summary>
    public bool IsActive
    {
        get => _mapDataset?.IsActive ?? _isActive;
        set
        {
            if (IsActive == value) return;
            _isActive = value;
            UpdateMapDataset();
            OnPropertyChanged();
        }
    }

    private string? _inactiveReason;
    /// <summary>
    /// Why the dataset is inactive, when a display combination made it so:
    /// "Not in Pilotage". <see langword="null"/> otherwise. Set by
    /// <see cref="Services.DisplayCombinations.DisplayCombinationService"/>
    /// and shown on the Datasets row and the layer stack's Active toggle.
    /// </summary>
    public string? InactiveReason
    {
        get => _inactiveReason;
        set
        {
            if (SetProperty(ref _inactiveReason, value))
                OnPropertyChanged(nameof(HasInactiveReason));
        }
    }

    /// <summary>True when <see cref="InactiveReason"/> has a value to show.</summary>
    public bool HasInactiveReason => _inactiveReason is not null;

    private double _opacity = 1.0;
    /// <summary>
    /// Opacity factor applied to this dataset's layers, in the range
    /// 0..1. Updates <see cref="Mapsui.Layers.ILayer.Opacity"/>.
    /// </summary>
    public double Opacity
    {
        get => _mapDataset?.Opacity ?? _opacity;
        set
        {
            var clamped = value < 0 ? 0 : value > 1 ? 1 : value;
            if (Opacity == clamped) return;
            _opacity = clamped;
            UpdateMapDataset();
            OnPropertyChanged();
            OnPropertyChanged(nameof(OpacityPercentText));
        }
    }

    /// <summary>Formatted percentage for the compact inspector opacity row (e.g. <c>"75%"</c>).</summary>
    public string OpacityPercentText => $"{Math.Round(Opacity * 100):0}%";

    /// <summary>
    /// UI helper: dims the row text when the dataset is hidden or still
    /// deferred (registered from a large exchange set but not yet loaded).
    /// </summary>
    public double RowOpacity => (!IsVisibleAnywhere || _isDeferred) ? 0.5 : 1.0;

    /// <summary>
    /// Shows or hides the dataset in every map (<see cref="SetVisible"/>),
    /// from <see cref="IsVisibleAnywhere"/>. Bound to the eye-icon button in
    /// the Datasets list so the action behaves as a transient command
    /// (icon swaps in response to state change) rather than a
    /// persistent toggle button (which would render as accent-checked).
    /// </summary>
    public ICommand ToggleVisibilityCommand { get; }

    // ── Sub-layers ────────────────────────────────────────────────────
    //
    // Products that emit more than one Mapsui ILayer (S-111 colour
    // band + arrows; future S-101 fan-out) expose them here so the
    // user can toggle each one independently. Single-layer products
    // leave this collection empty and the UI hides the disclosure
    // triangle. The collection is populated and reconciled by
    // MapsuiDatasetLayerSession and projected into these view models, so user toggles
    // survive palette switches and time-step scrubs.

    private readonly ObservableCollection<DatasetSubLayer> _subLayers = new();
    private readonly HashSet<DatasetSubLayer> _projectedSubLayers = [];
    public ObservableCollection<DatasetSubLayer> SubLayers => _subLayers;

    /// <summary>
    /// True when this dataset has more than one sub-layer and the
    /// disclosure UI should be shown.
    /// </summary>
    public bool HasSubLayers => _subLayers.Count > 1;

    private PortrayalSummary? _summary;

    /// <summary>What the dataset holds, from its last render, or <see langword="null"/> when it isn't drawn.</summary>
    public PortrayalSummary? Summary
    {
        get => _summary;
        set
        {
            if (SetProperty(ref _summary, value))
                OnPropertyChanged(nameof(SummaryText));
        }
    }

    /// <summary>The line under the dataset's name in the inspector: how much it holds and, when nothing is drawn, why.</summary>
    public string SummaryText => _summary is null
        ? string.Empty
        : DatasetSummaryText.Line(_summary);

    // ── Time-aware participation ──────────────────────────────────────
    //
    // Time-step navigation is global: per-entry prev/next/ComboBox
    // controls were replaced by a single timeline panel beneath the
    // map (TimelineView). Each entry exposes only:
    //   • the time samples the loader discovered for this dataset, and
    //   • the timestamp it is currently rendered at (a read-only label).

    private IReadOnlyList<DateTime>? _availableTimes;
    public IReadOnlyList<DateTime>? AvailableTimes
    {
        get => _mapDataset?.AvailableTimes ?? _availableTimes;
        set
        {
            if (!ReferenceEquals(_availableTimes, value))
            {
                _availableTimes = value;
                UpdateMapDataset();
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasTimeSteps));
            }
        }
    }

    /// <summary>True when this dataset has at least one time sample.</summary>
    public bool HasTimeSteps => AvailableTimes is { Count: > 0 };

    private DateTime? _currentTime;
    /// <summary>
    /// The timestamp this dataset is currently rendered at, or
    /// <c>null</c> when the dataset is not time-aware or has not yet
    /// been rendered. Set by <see cref="IDatasetLoaderService"/>.
    /// </summary>
    public DateTime? CurrentTime
    {
        get => _mapDataset?.CurrentTime ?? _currentTime;
        set
        {
            if (CurrentTime != value)
            {
                _currentTime = value;
                UpdateMapDataset();
                OnPropertyChanged();
                OnPropertyChanged(nameof(CurrentTimeLabel));
            }
        }
    }

    private EncDotNet.S100.Viewer.Services.LayerTime? _layerTime;
    private Action<DateTime>? _jumpToLayerData;

    /// <summary>
    /// What this time-aware layer draws at the view time (#709, handoff D3),
    /// or null for a layer without time. Set by the layer-time coordinator.
    /// </summary>
    public EncDotNet.S100.Viewer.Services.LayerTime? LayerTime => _layerTime;

    /// <summary>True when the row shows a layer time.</summary>
    public bool HasLayerTime => _layerTime is not null;

    /// <summary>The layer time as shown: "08:00Z · T+20 h", "no data · last 18:00Z, 6 h earlier", "drawing…".</summary>
    public string LayerTimeText => _layerTime?.Text ?? string.Empty;

    /// <summary>True when the layer has no data near the view time and hides (the amber Hidden tag).</summary>
    public bool IsLayerHidden => _layerTime?.IsHidden == true;

    /// <summary>True when the layer time is a warning with a tag: hidden, or out of range such as a storm beyond its forecast (V11).</summary>
    public bool IsLayerWarning => _layerTime?.IsWarning == true;

    /// <summary>The warning tag: "Hidden", or why, such as "Beyond forecast" for a tropical cyclone (V11).</summary>
    public string LayerTagText => _layerTime?.TagText ?? Strings.LayerTime_Hidden;

    /// <summary>True when the layer draws stale data at the view time: the Stale tag (a surface analysis over 6 hours old, §7).</summary>
    public bool IsLayerStale => _layerTime?.IsStale == true;

    /// <summary>True while the layer is drawing the view time.</summary>
    public bool IsLayerDrawing => _layerTime?.State == EncDotNet.S100.Viewer.Services.LayerTimeState.Drawing;

    /// <summary>Jumps the view time to this layer's nearest data (clicking a "no data" layer time).</summary>
    public ICommand JumpToLayerDataCommand { get; }

    /// <summary>Sets the layer time and what a click on it jumps with.</summary>
    internal void SetLayerTime(EncDotNet.S100.Viewer.Services.LayerTime? layerTime, Action<DateTime>? jump)
    {
        _jumpToLayerData = jump;
        if (Equals(_layerTime, layerTime))
            return;
        _layerTime = layerTime;
        OnPropertyChanged(nameof(LayerTime));
        OnPropertyChanged(nameof(HasLayerTime));
        OnPropertyChanged(nameof(LayerTimeText));
        OnPropertyChanged(nameof(IsLayerHidden));
        OnPropertyChanged(nameof(IsLayerWarning));
        OnPropertyChanged(nameof(LayerTagText));
        OnPropertyChanged(nameof(IsLayerDrawing));
        OnPropertyChanged(nameof(IsLayerStale));
    }

    /// <summary>
    /// Display label for <see cref="CurrentTime"/>, or empty when no
    /// time has been assigned. Formatted via
    /// <see cref="Strings.DatasetEntry_CurrentTimeFormat"/>.
    /// </summary>
    public string CurrentTimeLabel =>
        CurrentTime is { } t
            ? string.Format(CultureInfo.CurrentCulture, Strings.DatasetEntry_CurrentTimeFormat, t)
            : string.Empty;

    // ── Validation report ────────────────────────────────────────────
    //
    // Surfaced in the Validation tab of the dataset properties panel.
    // Populated once per load by DatasetLoaderService after Render
    // succeeds. ValidationState says why Validation is null; an empty
    // Findings collection on a non-null Validation means the rules ran
    // and found nothing.

    private ValidationReport? _validation;
    /// <summary>
    /// Aggregated validation findings for this dataset, or <c>null</c>
    /// when <see cref="ValidationState"/> isn't
    /// <see cref="DatasetValidationState.Ready"/>. Set once at load time
    /// by <see cref="Services.DatasetLoaderService"/> via
    /// <see cref="SetValidationReport"/>.
    /// </summary>
    public ValidationReport? Validation => _mapDataset?.Validation ?? _validation;

    /// <summary>Whether the dataset has been checked, and if not, why.</summary>
    internal DatasetValidationState ValidationState { get; private set; } = DatasetValidationState.NotLoaded;

    /// <summary>
    /// Read-only display models for the report's findings, in the
    /// order the rules emitted them. Empty when no rule pack ran or
    /// the report contains no findings.
    /// </summary>
    public IReadOnlyList<ValidationFindingViewModel> Findings { get; private set; } =
        Array.Empty<ValidationFindingViewModel>();

    /// <summary>Total findings across all severities.</summary>
    public int ValidationFindingCount =>
        Validation?.Findings.Count > 0 ? Validation.Findings.Count : 0;

    /// <summary>
    /// Finding counts by severity, with expected findings
    /// (<see cref="ValidationFinding.ExpectedBy"/>) counted apart. All zero
    /// when no rule pack ran.
    /// </summary>
    public ValidationCounts ValidationCounts => Validation?.Counts ?? default;

    /// <summary>Number of unexpected <see cref="ValidationSeverity.Critical"/> findings.</summary>
    public int ValidationCriticalCount => ValidationCounts.Critical;

    /// <summary>Number of unexpected <see cref="ValidationSeverity.Error"/> findings.</summary>
    public int ValidationErrorCount => ValidationCounts.Error;

    /// <summary>Number of unexpected <see cref="ValidationSeverity.Warning"/> findings.</summary>
    public int ValidationWarningCount => ValidationCounts.Warning;

    /// <summary>Number of unexpected <see cref="ValidationSeverity.Info"/> findings.</summary>
    public int ValidationInfoCount => ValidationCounts.Info;

    /// <summary>Number of expected findings (<see cref="ValidationFinding.ExpectedBy"/>), of any severity.</summary>
    public int ValidationExpectedCount => ValidationCounts.Expected;

    /// <summary><c>true</c> when the report contains at least one finding.</summary>
    public bool HasValidationFindings => ValidationFindingCount > 0;

    /// <summary>
    /// Drives the badge severity class: <c>true</c> when at least one
    /// unexpected Critical finding exists. Wired to a <c>Classes.Critical</c>
    /// binding on the badge Border so styling stays in XAML — no value converter.
    /// </summary>
    public bool BadgeIsCritical => ValidationCriticalCount > 0;

    /// <summary><c>true</c> when there are errors but no critical findings.</summary>
    public bool BadgeIsError => ValidationCriticalCount == 0 && ValidationErrorCount > 0;

    /// <summary><c>true</c> when there are warnings but no critical or error findings.</summary>
    public bool BadgeIsWarning =>
        ValidationCriticalCount == 0 && ValidationErrorCount == 0 && ValidationWarningCount > 0;

    /// <summary>
    /// <c>true</c> when only info-severity or expected findings are present.
    /// </summary>
    public bool BadgeIsInfo =>
        ValidationCriticalCount == 0 && ValidationErrorCount == 0 && ValidationWarningCount == 0
        && ValidationInfoCount + ValidationExpectedCount > 0;

    /// <summary>
    /// Localised tooltip for the count badge, e.g.
    /// <c>"3 validation findings (0 critical, 1 errors, 2 warnings, 0 info, 0 expected)"</c>.
    /// </summary>
    public string ValidationBadgeTooltip => Strings.Tooltip_ValidationBadge.Format(ValidationFindingCount, ValidationCriticalCount, ValidationErrorCount, ValidationWarningCount, ValidationInfoCount, ValidationExpectedCount);

    /// <summary>
    /// <c>true</c> when the dataset's row shows a findings badge: it has
    /// unexpected Critical or Error findings. The dataset still loads and
    /// draws as normal.
    /// </summary>
    public bool HasRowBadge => BadgeIsCritical || BadgeIsError;

    /// <summary>
    /// The row badge's number: the Critical count, or the Error count when
    /// nothing is Critical. The two are never added together.
    /// </summary>
    public int RowBadgeCount => BadgeIsCritical ? ValidationCriticalCount : ValidationErrorCount;

    /// <summary>
    /// Localised tooltip and accessible name for the row badge, e.g.
    /// <c>"2 critical findings"</c>; empty when there's no badge.
    /// </summary>
    public string RowBadgeTooltip
    {
        get
        {
            if (!HasRowBadge) return string.Empty;
            return (BadgeIsCritical ? Strings.Tooltip_ValidationRowBadge_Critical : Strings.Tooltip_ValidationRowBadge_Error).Format(RowBadgeCount);
        }
    }

    /// <summary>
    /// The row badge's tooltip: its name, then what a click does, e.g.
    /// "2 critical findings. Show them in Validation." (validation-findings-ux D15).
    /// </summary>
    public string RowBadgeHelp => HasRowBadge
        ? string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_ValidationRowBadgeShowFormat, RowBadgeTooltip)
        : string.Empty;

    /// <summary>
    /// The inspector's Validation line (validation-findings-ux D14): the counts
    /// that aren't zero, in words ("101 critical, 3 warnings"), or the state's
    /// message (not checked yet, checking, failed, no rules, no findings).
    /// </summary>
    public string ValidationLine => ValidationState == DatasetValidationState.Ready && ValidationFindingCount > 0
        ? ViewModels.Validation.ValidationSeverityKinds.CountsInWords(ValidationCounts)
        : ValidationEmptyStateMessage;

    /// <summary>
    /// Localised counts summary shown above the findings list when
    /// findings are present.
    /// </summary>
    public string ValidationCountsSummary => Strings.Pane_Validation_CountsSummary.Format(ValidationFindingCount, ValidationCriticalCount, ValidationErrorCount, ValidationWarningCount, ValidationInfoCount, ValidationExpectedCount);

    /// <summary>
    /// Localised message shown when there are no findings to list, which says
    /// whether the dataset is clean, unchecked, being checked, has no rules or
    /// couldn't be checked.
    /// </summary>
    public string ValidationEmptyStateMessage => ValidationState switch
    {
        DatasetValidationState.Ready => Strings.Pane_Validation_NoFindings.Format(Validation?.RulesEvaluated ?? 0),
        DatasetValidationState.NoRulePack => string.Format(CultureInfo.CurrentCulture, Strings.Pane_Validation_NoRulePack, ProductSpec),
        DatasetValidationState.Checking => string.Format(CultureInfo.CurrentCulture, Strings.Pane_Validation_Checking, DisplayName),
        DatasetValidationState.Failed => string.Format(CultureInfo.CurrentCulture, Strings.Pane_Validation_Failed, DisplayName),
        _ => string.Format(CultureInfo.CurrentCulture, Strings.Pane_Validation_NotLoaded, DisplayName),
    };

    /// <summary>
    /// Optional callback that zooms the live map to a finding's
    /// extent. Set by <see cref="DatasetsViewModel"/> once the entry
    /// is added to its <c>Entries</c> collection so finding
    /// view-models built by <see cref="SetValidationReport"/> can
    /// drive <see cref="Services.IMapViewportController.ZoomToExtent"/> through it.
    /// Stays <c>null</c> in tests that don't construct the
    /// view-model, in which case <see cref="ValidationFindingViewModel.ZoomToFindingCommand"/>
    /// is disabled.
    /// </summary>
    internal Action<Mapsui.MRect>? ZoomDispatcher { get; set; }

    /// <summary>
    /// Marks the dataset as being checked. A dataset that already has a report
    /// (a reload or a live feed's refresh) keeps showing it until
    /// <see cref="SetValidationReport"/> replaces it.
    /// </summary>
    internal void BeginValidation()
    {
        if (Validation is null)
            SetValidationState(DatasetValidationState.Checking);
    }

    /// <summary>
    /// Records a finished check. <c>null</c> means the product has no rule
    /// pack; <see cref="ValidationReport.Empty"/> or a report without findings
    /// means the dataset is clean. Raises change notifications for every
    /// derived property on the calling thread.
    /// </summary>
    public void SetValidationReport(ValidationReport? report) =>
        SetValidation(report, report is null ? DatasetValidationState.NoRulePack : DatasetValidationState.Ready);

    /// <summary>Records that the check itself failed, and drops any earlier report.</summary>
    internal void FailValidation() => SetValidation(null, DatasetValidationState.Failed);

    /// <summary>Returns the dataset to unchecked and drops any earlier report.</summary>
    internal void ResetValidation() => SetValidation(null, DatasetValidationState.NotLoaded);

    private void SetValidationState(DatasetValidationState state)
    {
        ValidationState = state;
        OnPropertyChanged(nameof(ValidationState));
        OnPropertyChanged(nameof(ValidationEmptyStateMessage));
        OnPropertyChanged(nameof(ValidationLine));
    }

    private void SetValidation(ValidationReport? report, DatasetValidationState state)
    {
        _validation = report;
        ValidationState = state;
        UpdateMapDataset();
        Findings = report is null || report.Findings.Count == 0
            ? Array.Empty<ValidationFindingViewModel>()
            : report.Findings.Select(f => new ValidationFindingViewModel(f, ZoomDispatcher)).ToArray();

        OnPropertyChanged(nameof(Validation));
        OnPropertyChanged(nameof(Findings));
        OnPropertyChanged(nameof(ValidationState));
        OnPropertyChanged(nameof(ValidationFindingCount));
        OnPropertyChanged(nameof(ValidationCounts));
        OnPropertyChanged(nameof(ValidationCriticalCount));
        OnPropertyChanged(nameof(ValidationErrorCount));
        OnPropertyChanged(nameof(ValidationWarningCount));
        OnPropertyChanged(nameof(ValidationInfoCount));
        OnPropertyChanged(nameof(ValidationExpectedCount));
        OnPropertyChanged(nameof(HasValidationFindings));
        OnPropertyChanged(nameof(BadgeIsCritical));
        OnPropertyChanged(nameof(BadgeIsError));
        OnPropertyChanged(nameof(BadgeIsWarning));
        OnPropertyChanged(nameof(BadgeIsInfo));
        OnPropertyChanged(nameof(ValidationBadgeTooltip));
        OnPropertyChanged(nameof(HasRowBadge));
        OnPropertyChanged(nameof(RowBadgeCount));
        OnPropertyChanged(nameof(RowBadgeTooltip));
        OnPropertyChanged(nameof(RowBadgeHelp));
        OnPropertyChanged(nameof(ValidationCountsSummary));
        OnPropertyChanged(nameof(ValidationEmptyStateMessage));
        OnPropertyChanged(nameof(ValidationLine));
    }

    public DatasetEntry(string filePath, string productSpec)
        : this(filePath, productSpec, source: null, relativePath: null, displayName: null)
    {
    }

    /// <summary>
    /// Creates a dataset entry whose bytes live inside
    /// <paramref name="source"/> at <paramref name="relativePath"/>.
    /// Used by <see cref="EncDotNet.S100.Viewer.Services.IExchangeSetService"/>
    /// for exchange-set ingestion.
    /// </summary>
    public DatasetEntry(
        string filePath,
        string productSpec,
        IAssetSource? source,
        string? relativePath,
        string? displayName,
        IReadOnlyList<string>? updateRelativePaths = null,
        int? minimumDisplayScale = null,
        int? maximumDisplayScale = null,
        ExchangeSets.BoundingBox? geographicBounds = null,
        bool notForNavigation = false,
        int? compilationScale = null,
        NetTopologySuite.Geometries.Geometry? catalogueCoverage = null,
        MapDatasetId? id = null)
    {
        FilePath = filePath;
        CompilationScale = compilationScale;
        CatalogueCoverage = catalogueCoverage;
        NotForNavigation = notForNavigation;
        ProductSpec = productSpec;
        Source = source;
        RelativePath = relativePath;
        UpdateRelativePaths = updateRelativePaths ?? Array.Empty<string>();
        MinimumDisplayScale = minimumDisplayScale;
        MaximumDisplayScale = maximumDisplayScale;
        GeographicBounds = geographicBounds;
        DisplayName = displayName ?? System.IO.Path.GetFileName(
            relativePath is { Length: > 0 } ? relativePath : filePath);
        _id = id ?? new MapDatasetId(
            filePath is { Length: > 0 }
                ? System.IO.Path.GetFileName(filePath)
                : DisplayName);
        // Only S-57 cell names encode the band as their third character;
        // S-101 names ("101AU005…") would otherwise parse as band 1.
        UsageBand = productSpec == "S-57"
            ? Services.LazyLoading.CellUsageBand.TryParse(DisplayName)
                ?? Services.LazyLoading.CellUsageBand.TryParse(relativePath)
            : null;
        JumpToLayerDataCommand = new RelayCommand(() =>
        {
            if (_layerTime?.Nearest is { } nearest)
                _jumpToLayerData?.Invoke(nearest);
        });
        ToggleVisibilityCommand = new RelayCommand(() => SetVisible(!IsVisibleAnywhere));

        _subLayers.CollectionChanged += (_, _) =>
        {
            ReconcileSubLayerProjectionSubscriptions();
            UpdateMapDataset();
            OnPropertyChanged(nameof(HasSubLayers));
            OnPropertyChanged(nameof(ShowsAmlCoverageOutline));
        };
    }

    /// <summary>
    /// Establishes the renderer-neutral state that becomes authoritative for
    /// this loaded entry. Registration-only fields remain on the view-model.
    /// </summary>
    internal void SetLoadedState(DatasetMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        _mapDataset = CreateMapDataset(metadata);
        OnPropertyChanged(nameof(MapDataset));
    }

    private void UpdateMapDataset()
    {
        if (_mapDataset is null) return;
        _mapDataset = CreateMapDataset(_mapDataset.Metadata);
        OnPropertyChanged(nameof(MapDataset));
    }

    private MapDataset CreateMapDataset(DatasetMetadata metadata) =>
        CreateMapDataset(metadata, IsVisibleAnywhere && !_isHiddenByDisplay);

    private MapDataset CreateMapDataset(DatasetMetadata metadata, bool isVisible) =>
        CreateMapDataset(metadata, isVisible, _hiddenFeatures, _portrayalTime);

    private MapDataset CreateMapDataset(
        DatasetMetadata metadata,
        bool isVisible,
        IReadOnlySet<string>? hiddenFeatures,
        PortrayalTime? portrayalTime) => new(
        _id,
        DisplayName,
        metadata,
        isVisible,
        _isActive,
        _opacity,
        _availableTimes,
        _currentTime,
        _subLayers.Select(subLayer => subLayer.State).ToArray(),
        _validation,
        _versionAssessment,
        _viewingGroups,
        hiddenFeatures,
        portrayalTime);

    private void ReconcileSubLayerProjectionSubscriptions()
    {
        foreach (var subLayer in _projectedSubLayers)
        {
            subLayer.PropertyChanged -= OnSubLayerProjectionChanged;
        }
        _projectedSubLayers.Clear();

        foreach (var subLayer in _subLayers)
        {
            subLayer.PropertyChanged += OnSubLayerProjectionChanged;
            _projectedSubLayers.Add(subLayer);
        }
    }

    private void OnSubLayerProjectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DatasetSubLayer.State))
        {
            UpdateMapDataset();
            if (_aml is not null)
                OnPropertyChanged(nameof(ShowsAmlCoverageOutline));
        }
    }
}

/// <summary>
/// Represents one of the Mapsui layers a dataset is rendered as,
/// surfaced with a per-layer visibility toggle and opacity slider.
/// The combined effective state is computed by
/// <see cref="EncDotNet.S100.Renderers.Mapsui.MapsuiDatasetLayerSession"/>:
///   <c>layer.Enabled = parent.IsVisible &amp;&amp; sub.IsVisible</c> and
///   <c>layer.Opacity = parent.Opacity * sub.Opacity</c>.
/// </summary>
internal sealed class DatasetSubLayer : ViewModelBase
{
    private MapDatasetSubLayer _state;
    private readonly string _displayName;

    /// <summary>Renderer-neutral state projected by this view-model.</summary>
    public MapDatasetSubLayer State => _state;

    /// <summary>
    /// Stable key supplied by the dataset processor (e.g.
    /// <c>"s111.arrows"</c>). Used to reconcile sub-layers across
    /// re-renders so a palette switch or time-scrub does not reset
    /// user-driven toggles.
    /// </summary>
    public string Key => _state.Key;

    public string DisplayName => _displayName;

    public bool IsVisible
    {
        get => _state.IsVisible;
        set
        {
            if (_state.IsVisible == value) return;
            _state = new MapDatasetSubLayer(Key, _state.Name, value, Opacity);
            OnPropertyChanged();
            OnPropertyChanged(nameof(State));
        }
    }

    public double Opacity
    {
        get => _state.Opacity;
        set
        {
            var clamped = value < 0 ? 0 : value > 1 ? 1 : value;
            if (_state.Opacity == clamped) return;
            _state = new MapDatasetSubLayer(Key, _state.Name, IsVisible, clamped);
            OnPropertyChanged();
            OnPropertyChanged(nameof(State));
        }
    }

    /// <summary>
    /// Flips <see cref="IsVisible"/>. See the rationale on
    /// <see cref="DatasetEntry.ToggleVisibilityCommand"/>.
    /// </summary>
    public ICommand ToggleVisibilityCommand { get; }

    public DatasetSubLayer(string key, string displayName)
    {
        _state = new MapDatasetSubLayer(key, key);
        _displayName = displayName;
        ToggleVisibilityCommand = new RelayCommand(() => IsVisible = !IsVisible);
    }
}

internal sealed partial class DatasetsViewModel : ViewModelBase
{
    private readonly IDatasetLoaderService _loader;

    public BulkObservableCollection<DatasetEntry> Entries { get; } = new();

    /// <summary>
    /// Header rows surfaced above <see cref="Entries"/> in the Datasets
    /// panel — one per currently-loaded exchange set. Populated by
    /// <see cref="EncDotNet.S100.Viewer.Services.IExchangeSetService"/>
    /// via <see cref="RegisterExchangeSetHeader"/> and removed when the
    /// last entry from a set is gone.
    /// </summary>
    public ObservableCollection<ExchangeSetHeader> ExchangeSetHeaders { get; } = new();

    /// <summary>
    /// Top-level nodes for the unified <b>Datasets</b> tab when
    /// <see cref="ShowGroupedView"/> is true: each loaded
    /// <see cref="ExchangeSetHeader"/> (expandable to its member datasets)
    /// followed by any loose <see cref="DatasetEntry"/> items (files or live
    /// feeds not belonging to an exchange set).
    /// </summary>
    public ObservableCollection<object> GroupedNodes { get; } = new();

    private DatasetEntry? _selectedDataset;
    /// <summary>
    /// The dataset row currently highlighted in the flat render-order list.
    /// Bound TwoWay to <c>Datasets.List</c>. When <see cref="ShowFlatView"/>
    /// is true this drives the inspector via <see cref="SelectedEntry"/>.
    /// </summary>
    public DatasetEntry? SelectedDataset
    {
        get => _selectedDataset;
        set
        {
            if (!ReferenceEquals(_selectedDataset, value))
            {
                _selectedDataset = value;
                OnPropertyChanged();
                RecomputeInspection();
            }
        }
    }

    private object? _selectedSourceNode;
    /// <summary>
    /// The node selected in the grouped-by-source tree (<c>Datasets.Sources</c>).
    /// Either an <see cref="ExchangeSetHeader"/> (a source) or a
    /// <see cref="DatasetEntry"/> (nested in an exchange set or a top-level
    /// loose dataset). Bound TwoWay to the tree's selection.
    /// </summary>
    public object? SelectedSourceNode
    {
        get => _selectedSourceNode;
        set
        {
            if (!ReferenceEquals(_selectedSourceNode, value))
            {
                _selectedSourceNode = value;
                if (value is ExchangeSetHeader && !_groupBySource)
                {
                    _groupBySource = true;
                    OnPropertyChanged(nameof(GroupBySource));
                    OnPropertyChanged(nameof(ShowGroupedView));
                    OnPropertyChanged(nameof(ShowFlatView));
                }
                OnPropertyChanged();
                RecomputeInspection();
            }
        }
    }

    /// <summary>Tab index constant for the unified Datasets tab.</summary>
    public const int DatasetsTabIndex = 0;

    /// <summary>Tab index constant for the Layers (S-98 display plane stack) tab.</summary>
    public const int LayersTabIndex = 1;

    private bool _groupBySource = true;
    /// <summary>
    /// When <c>true</c> (the default) and at least one exchange set is loaded,
    /// the Datasets tab groups exchange-set members under collapsible source
    /// headers; when <c>false</c>, shows the flat render-order list.
    /// </summary>
    public bool GroupBySource
    {
        get => _groupBySource;
        set
        {
            if (_groupBySource == value) return;
            var currentDataset = _inspectedDataset;
            _groupBySource = value;
            if (_groupBySource)
            {
                if (currentDataset is not null && !ReferenceEquals(_selectedSourceNode, currentDataset))
                {
                    _selectedSourceNode = currentDataset;
                    OnPropertyChanged(nameof(SelectedSourceNode));
                }
            }
            else
            {
                if (currentDataset is not null && !ReferenceEquals(_selectedDataset, currentDataset))
                {
                    _selectedDataset = currentDataset;
                    OnPropertyChanged(nameof(SelectedDataset));
                }
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowGroupedView));
            OnPropertyChanged(nameof(ShowFlatView));
            RecomputeInspection();
        }
    }

    /// <summary>True when the toolbar's <b>By source</b> toggle should appear (only when exchange sets exist).</summary>
    public bool ShowGroupBySourceToggle => HasExchangeSets;

    /// <summary>True when the Datasets tab renders the grouped-by-source tree.</summary>
    public bool ShowGroupedView => _groupBySource && HasExchangeSets;

    /// <summary>True when the Datasets tab renders the flat render-order list.</summary>
    public bool ShowFlatView => !ShowGroupedView;

    private int _activeTabIndex = DatasetsTabIndex;
    /// <summary>
    /// Active tab in the panel: <see cref="DatasetsTabIndex"/> (0) or
    /// <see cref="LayersTabIndex"/> (1). Bound TwoWay to the
    /// <c>TabControl.SelectedIndex</c>.
    /// </summary>
    public int ActiveTabIndex
    {
        get => _activeTabIndex;
        set
        {
            if (_activeTabIndex == value) return;
            _activeTabIndex = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsLayersTabSelected));
            OnPropertyChanged(nameof(IsInspectorVisible));
        }
    }

    /// <summary>True while the Layers (S-98 plane stack) tab is active.</summary>
    public bool IsLayersTabSelected => _activeTabIndex == LayersTabIndex;

    /// <summary>
    /// True while the bottom inspector should be shown: on the Datasets tab
    /// whenever a dataset or exchange set is selected. Auto-collapses to 0 px
    /// when nothing is selected or on the Layers tab.
    /// </summary>
    public bool IsInspectorVisible => !IsLayersTabSelected && !HasNoInspectorSelection;

    private LayerStackViewModel? _layerStack;

    /// <summary>The S-98 layer stack shown in the Layers tab, or <see langword="null"/> when not attached.</summary>
    public LayerStackViewModel? LayerStack => _layerStack;

    /// <summary>True when <see cref="LayerStack"/> has been attached so the Layers tab is shown.</summary>
    public bool HasLayerStack => _layerStack is not null;

    /// <summary>Attaches the S-98 layer stack view model hosted by the Layers tab.</summary>
    internal void AttachLayerStack(LayerStackViewModel layerStack)
    {
        ArgumentNullException.ThrowIfNull(layerStack);
        if (ReferenceEquals(_layerStack, layerStack)) return;
        _layerStack = layerStack;
        OnPropertyChanged(nameof(LayerStack));
        OnPropertyChanged(nameof(HasLayerStack));
    }

    private DatasetEntry? _inspectedDataset;
    private ExchangeSetHeader? _inspectedExchangeSet;

    /// <summary>
    /// The dataset reflected in the inspector. Normally derived from the active
    /// list's selection via <see cref="RecomputeInspection"/>, but also directly
    /// settable so hosts/tests can drive the inspector (and the on-map
    /// validation overlay that <see cref="Services.ValidationOverlayService"/>
    /// keys off it) without going through a selection control.
    /// </summary>
    public DatasetEntry? SelectedEntry
    {
        get => _inspectedDataset;
        set
        {
            if (!ReferenceEquals(_inspectedDataset, value))
            {
                _inspectedDataset = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(HasNoInspectorSelection));
                OnPropertyChanged(nameof(IsInspectorVisible));
            }
        }
    }

    private DatasetInspectorTab _inspectorTab = DatasetInspectorTab.Dataset;
    /// <summary>
    /// Which section of the flat dataset inspector is emphasized
    /// (<see cref="DatasetInspectorTab.Layers"/> expands the inline
    /// Sub-layers section). Kept across selection changes so hosts (e.g. the
    /// MCP <c>select_dataset</c> tool) continue to work seamlessly.
    /// </summary>
    public DatasetInspectorTab InspectorTab
    {
        get => _inspectorTab;
        set
        {
            if (!Enum.IsDefined(value) || _inspectorTab == value) return;
            _inspectorTab = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(InspectorTabIndex));
            OnPropertyChanged(nameof(IsSubLayersExpanded));
        }
    }

    /// <summary>
    /// <see cref="InspectorTab"/> as a numeric index. Out-of-range values are
    /// ignored.
    /// </summary>
    public int InspectorTabIndex
    {
        get => (int)_inspectorTab;
        set => InspectorTab = (DatasetInspectorTab)value;
    }

    /// <summary>
    /// Whether the inline <b>Sub-layers</b> expander in the dataset inspector
    /// is open. Collapsed by default; mirrors
    /// <see cref="InspectorTab"/> == <see cref="DatasetInspectorTab.Layers"/>.
    /// </summary>
    public bool IsSubLayersExpanded
    {
        get => _inspectorTab == DatasetInspectorTab.Layers;
        set => InspectorTab = value ? DatasetInspectorTab.Layers : DatasetInspectorTab.Dataset;
    }

    /// <summary>
    /// Selects <paramref name="entry"/> on the <b>Datasets</b> tab in both
    /// grouped and flat views, so <see cref="SelectedEntry"/>, the inspector
    /// and the validation overlay follow.
    /// </summary>
    /// <param name="entry">An entry of <see cref="Entries"/>.</param>
    public void SelectDataset(DatasetEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ActiveTabIndex = DatasetsTabIndex;
        if (!ReferenceEquals(_selectedDataset, entry))
        {
            _selectedDataset = entry;
            OnPropertyChanged(nameof(SelectedDataset));
        }
        if (!ReferenceEquals(_selectedSourceNode, entry))
        {
            _selectedSourceNode = entry;
            OnPropertyChanged(nameof(SelectedSourceNode));
        }
        RecomputeInspection();
    }

    /// <summary>Clears the active selection and collapses the bottom inspector.</summary>
    public void ClearSelection()
    {
        var datasetListChanged = _selectedDataset is not null;
        var sourceNodeChanged = _selectedSourceNode is not null;
        var inspectedDatasetChanged = _inspectedDataset is not null;
        var inspectedSetChanged = _inspectedExchangeSet is not null;

        _selectedDataset = null;
        _selectedSourceNode = null;
        _inspectedDataset = null;
        _inspectedExchangeSet = null;

        if (datasetListChanged) OnPropertyChanged(nameof(SelectedDataset));
        if (sourceNodeChanged) OnPropertyChanged(nameof(SelectedSourceNode));
        if (inspectedDatasetChanged) OnPropertyChanged(nameof(SelectedEntry));
        if (inspectedSetChanged) OnPropertyChanged(nameof(InspectedExchangeSet));
        if (inspectedDatasetChanged || inspectedSetChanged)
        {
            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(HasExchangeSetSelection));
            OnPropertyChanged(nameof(HasNoInspectorSelection));
            OnPropertyChanged(nameof(IsInspectorVisible));
        }
    }

    /// <summary>The exchange set reflected in the inspector when a
    /// source node (not a dataset) is selected in grouped view.</summary>
    public ExchangeSetHeader? InspectedExchangeSet => _inspectedExchangeSet;

    /// <summary>True when the inspector targets a dataset; controls
    /// visibility of the dataset inspector variant.</summary>
    public bool HasSelection => _inspectedDataset is not null;

    /// <summary>True when the inspector targets an exchange set; controls
    /// visibility of the exchange-set inspector variant.</summary>
    public bool HasExchangeSetSelection => _inspectedExchangeSet is not null;

    /// <summary>True when nothing is selected; collapses the bottom inspector.</summary>
    public bool HasNoInspectorSelection =>
        _inspectedDataset is null && _inspectedExchangeSet is null;

    /// <summary>True when at least one exchange set is loaded.</summary>
    public bool HasExchangeSets => ExchangeSetHeaders.Count > 0;

    private void RecomputeInspection()
    {
        DatasetEntry? dataset;
        ExchangeSetHeader? exchangeSet = null;

        if (ShowFlatView)
        {
            dataset = _selectedDataset;
        }
        else
        {
            switch (_selectedSourceNode)
            {
                case ExchangeSetHeader header:
                    exchangeSet = header;
                    dataset = null;
                    break;
                case DatasetEntry entry:
                    dataset = entry;
                    break;
                default:
                    dataset = null;
                    break;
            }
        }

        var datasetChanged = !ReferenceEquals(_inspectedDataset, dataset);
        var exchangeSetChanged = !ReferenceEquals(_inspectedExchangeSet, exchangeSet);
        if (!datasetChanged && !exchangeSetChanged) return;

        _inspectedDataset = dataset;
        _inspectedExchangeSet = exchangeSet;

        if (datasetChanged) OnPropertyChanged(nameof(SelectedEntry));
        if (exchangeSetChanged) OnPropertyChanged(nameof(InspectedExchangeSet));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(HasExchangeSetSelection));
        OnPropertyChanged(nameof(HasNoInspectorSelection));
        OnPropertyChanged(nameof(IsInspectorVisible));
    }

    /// <summary>
    /// True when no datasets are loaded. Drives the Datasets panel's
    /// empty-state placeholder and the inline "Open Dataset" prompt,
    /// both of which are hidden once at least one dataset is present.
    /// </summary>
    public bool IsEmpty => Entries.Count == 0;

    private Action<Mapsui.MRect>? _zoomDispatcher;
    /// <summary>
    /// Routes <see cref="ValidationFindingViewModel.ZoomToFindingCommand"/>
    /// activations from individual finding view-models to the live
    /// map's <see cref="Services.IMapViewportController.ZoomToExtent"/>. Set once by
    /// the window after the map host is available; assigned to every
    /// entry currently in <see cref="Entries"/> and to entries added
    /// later.
    /// </summary>
    public Action<Mapsui.MRect>? ZoomDispatcher
    {
        get => _zoomDispatcher;
        set
        {
            _zoomDispatcher = value;
            foreach (var entry in Entries)
            {
                entry.ZoomDispatcher = value;
            }
        }
    }

    /// <summary>
    /// Zooms the map to a Validation tab selection's extent, no closer than
    /// the dataset's compilation scale (validation-findings-ux D21). Falls back
    /// to <see cref="ZoomDispatcher"/> when unset.
    /// </summary>
    internal Action<Mapsui.MRect, DatasetEntry>? FindingZoomDispatcher { get; set; }

    public ICommand AddCommand { get; }
    public ICommand RemoveCommand { get; }

    /// <summary>Moves the supplied entry one slot up in the panel (toward index 0).</summary>
    public ICommand MoveUpCommand { get; }
    /// <summary>Moves the supplied entry one slot down in the panel.</summary>
    public ICommand MoveDownCommand { get; }
    /// <summary>
    /// Moves the supplied entry to the top of the list, which makes its
    /// layers paint last (above every other dataset).
    /// </summary>
    public ICommand BringToFrontCommand { get; }
    /// <summary>
    /// Moves the supplied entry to the bottom of the list, which makes
    /// its layers paint first (below every other dataset).
    /// </summary>
    public ICommand SendToBackCommand { get; }

    // ── Bulk actions ─────────────────────────────────────────────────
    /// <summary>Shows every entry in every map.</summary>
    public ICommand ShowAllCommand { get; }
    /// <summary>Hides every entry in every map.</summary>
    public ICommand HideAllCommand { get; }
    /// <summary>
    /// Hides every dataset except the supplied one. Surfaced from the
    /// per-row context menu so no list-selection state is required.
    /// </summary>
    public ICommand IsolateCommand { get; }
    /// <summary>
    /// Resets <see cref="DatasetEntry.Opacity"/> to 1.0 on every entry
    /// and on every <see cref="DatasetEntry.SubLayers"/> child.
    /// </summary>
    public ICommand ResetOpacityCommand { get; }
    /// <summary>Clears the active selection and collapses the bottom inspector.</summary>
    public ICommand ClearSelectionCommand { get; }

    /// <summary>
    /// Opens the Legend tab at the dataset's section: <b>Show legend</b> in a
    /// row's menu (#1410, legends design note D3). Enabled, and shown, only
    /// for a dataset that draws legend rows; nothing until
    /// <see cref="AttachLegend"/>.
    /// </summary>
    public IRelayCommand<DatasetEntry> ShowLegendCommand { get; }

    private Services.Legends.LegendService? _legend;

    /// <summary>Connects <see cref="ShowLegendCommand"/> to the Legend tab's service.</summary>
    /// <param name="legend">The legend service.</param>
    internal void AttachLegend(Services.Legends.LegendService legend)
    {
        ArgumentNullException.ThrowIfNull(legend);
        if (_legend is not null)
            _legend.Changed -= OnLegendChanged;
        _legend = legend;
        legend.Changed += OnLegendChanged;
        ShowLegendCommand.NotifyCanExecuteChanged();
    }

    private void OnLegendChanged(object? sender, EventArgs e) => ShowLegendCommand.NotifyCanExecuteChanged();

    private string? LegendSectionOf(DatasetEntry? entry) =>
        entry is null ? null : _legend?.SectionIdOfDataset(entry.Id.Value);

    private void ShowLegend(DatasetEntry? entry)
    {
        if (LegendSectionOf(entry) is { } sectionId)
            _legend!.Show(sectionId);
    }

    // ── Catalogues entry points (catalogue-panels D10, §6.4, CR3) ───────

    /// <summary>
    /// Opens the Catalogues activity at a dataset's product: <b>Catalogues…</b>
    /// on a row's version warning, in its menu, and on the inspector's
    /// Drawn with line. Disabled until <see cref="AttachCatalogues"/>.
    /// </summary>
    public IRelayCommand<DatasetEntry> ShowCataloguesCommand { get; }

    private CatalogueRegistry? _catalogueRegistry;
    private Action<string>? _showCatalogueProduct;

    private Action? _openSchemeAdministrators;

    private Action? _showValidation;
    private Func<bool>? _canShowValidation;
    private RelayCommand<DatasetEntry>? _showFindingsCommand;
    private RelayCommand? _showSelectedFindingsCommand;

    /// <summary>
    /// A dataset row's findings badge (validation-findings-ux D15): selects
    /// the dataset and opens the dock's Validation tab. In a window too
    /// narrow for the dock it only selects the dataset (D16).
    /// </summary>
    public IRelayCommand<DatasetEntry> ShowFindingsCommand => _showFindingsCommand ??= new RelayCommand<DatasetEntry>(entry =>
    {
        if (entry is null)
            return;
        if (!ReferenceEquals(SelectedEntry, entry))
            SelectDataset(entry);
        if (_canShowValidation?.Invoke() ?? false)
            _showValidation?.Invoke();
    });

    /// <summary>
    /// The inspector's <b>Show findings</b> (D14): opens the dock's
    /// Validation tab on the selected dataset. Disabled in a window too narrow
    /// for the dock (D16).
    /// </summary>
    public IRelayCommand ShowSelectedFindingsCommand => _showSelectedFindingsCommand ??= new RelayCommand(
        () => _showValidation?.Invoke(),
        () => _showValidation is not null && (_canShowValidation?.Invoke() ?? false));

    /// <summary>Show findings' tooltip: what it does, or why it's disabled (D16).</summary>
    public string ShowFindingsTooltip => _canShowValidation?.Invoke() ?? false
        ? Strings.Tooltip_ValidationShowFindings
        : Strings.Validation_WidenWindow;

    /// <summary>
    /// Connects <see cref="ShowFindingsCommand"/> and
    /// <see cref="ShowSelectedFindingsCommand"/> to the dock's Validation tab.
    /// </summary>
    /// <param name="show">Opens the dock on the Validation tab.</param>
    /// <param name="canShow">Whether the dock can be shown (the window is wide enough).</param>
    /// <summary>
    /// Opens the dock's Validation tab when the window is wide enough (D16),
    /// as a click on a finding's map marker does (D20). False when it can't.
    /// </summary>
    internal bool TryShowValidation()
    {
        if (_showValidation is null || !(_canShowValidation?.Invoke() ?? false))
            return false;
        _showValidation();
        return true;
    }

    internal void AttachValidation(Action show, Func<bool> canShow)
    {
        ArgumentNullException.ThrowIfNull(show);
        ArgumentNullException.ThrowIfNull(canShow);
        _showValidation = show;
        _canShowValidation = canShow;
        RefreshValidationAvailability();
    }

    /// <summary>Re-reads whether the dock can be shown, after the window's width class changes.</summary>
    internal void RefreshValidationAvailability()
    {
        ShowSelectedFindingsCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(ShowFindingsTooltip));
    }

    /// <summary>Opens Settings → Keys &amp; certificates on the Scheme administrators tab (the inspector's link).</summary>
    public ICommand OpenSchemeAdministratorsCommand => _openSchemeAdministratorsCommand ??= new RelayCommand(() => _openSchemeAdministrators?.Invoke());

    private RelayCommand? _openSchemeAdministratorsCommand;

    /// <summary>Opens Settings → Keys &amp; certificates on the Protected data tab (the inspector's Protection line).</summary>
    public ICommand OpenProtectedDataCommand => _openProtectedDataCommand ??= new RelayCommand(() => _openProtectedData?.Invoke());

    private RelayCommand? _openProtectedDataCommand;
    private Action? _openProtectedData;

    /// <summary>Connects <see cref="OpenProtectedDataCommand"/> to Settings.</summary>
    internal void AttachProtectedData(Action open)
    {
        ArgumentNullException.ThrowIfNull(open);
        _openProtectedData = open;
    }

    /// <summary>Connects <see cref="OpenSchemeAdministratorsCommand"/> to Settings.</summary>
    internal void AttachSchemeAdministrators(Action open)
    {
        ArgumentNullException.ThrowIfNull(open);
        _openSchemeAdministrators = open;
    }

    /// <summary>
    /// Connects <see cref="ShowCataloguesCommand"/> and the Drawn with line
    /// to the catalogues in effect.
    /// </summary>
    /// <param name="registry">The catalogues in effect.</param>
    /// <param name="showProduct">Opens Catalogues at a product (<see cref="CataloguesViewModel.ShowProduct"/>).</param>
    internal void AttachCatalogues(CatalogueRegistry registry, Action<string> showProduct)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(showProduct);
        if (_catalogueRegistry is not null)
            _catalogueRegistry.CataloguesChanged -= OnCataloguesChanged;
        _catalogueRegistry = registry;
        _showCatalogueProduct = showProduct;
        registry.CataloguesChanged += OnCataloguesChanged;
        ShowCataloguesCommand.NotifyCanExecuteChanged();
        RaiseDrawnWithChanged();
    }

    /// <summary>
    /// The inspector's Drawn with line for <see cref="SelectedEntry"/>:
    /// "Feature 2.0.0 · Portrayal 2.1.0-draft (custom)", "Feature 1.1.0 ·
    /// Drawn by SoundCharts" for S-104; null before
    /// <see cref="AttachCatalogues"/> or when no product is known.
    /// </summary>
    public string? SelectedDrawnWith =>
        _catalogueRegistry is { } registry && SelectedEntry is { } entry
            ? CatalogueEntryPointText.DrawnWith(registry, entry.ProductSpec, entry.PortrayalSpec, entry.CatalogueEdition?.Edition)
            : null;

    /// <summary>True when <see cref="SelectedDrawnWith"/> has a line to show.</summary>
    public bool HasSelectedDrawnWith => SelectedDrawnWith is not null;

    /// <summary>The Catalogues product a dataset's <b>Catalogues…</b> opens at.</summary>
    internal string? CatalogueProductOf(DatasetEntry? entry) =>
        entry is null || string.IsNullOrEmpty(entry.ProductSpec)
            ? null
            : CatalogueEntryPointText.CatalogueProduct(_catalogueRegistry, entry.ProductSpec, entry.PortrayalSpec);

    private void ShowCatalogues(DatasetEntry? entry)
    {
        if (CatalogueProductOf(entry) is { } spec)
            _showCatalogueProduct?.Invoke(spec);
    }

    private void OnCataloguesChanged(object? sender, CataloguesChangedEventArgs e) => RaiseDrawnWithChanged();

    private void RaiseDrawnWithChanged()
    {
        OnPropertyChanged(nameof(SelectedDrawnWith));
        OnPropertyChanged(nameof(HasSelectedDrawnWith));
    }

    /// <summary>
    /// Raised with the file's path when <see cref="LoadFromPathAsync"/> (or
    /// <see cref="ReportUnrecognizedFile"/>) rejects a file because no product
    /// recognised it. The window shows it as a warning toast, saying why when
    /// the factory can tell (<see cref="Services.UnrecognizedFileMessage"/>).
    /// </summary>
    public event Action<string>? UnrecognizedFileEncountered;

    /// <summary>
    /// Raises <see cref="UnrecognizedFileEncountered"/> for a file another
    /// path (the Datasets panel's Add button) found no product for.
    /// </summary>
    /// <param name="path">The file no product recognised.</param>
    public void ReportUnrecognizedFile(string path) => UnrecognizedFileEncountered?.Invoke(path);

    /// <summary>
    /// Raised when a listed entry's <see cref="DatasetEntry.PortrayalSpec"/>
    /// changes — typically when an S-57 cell loads and turns out to be an inland
    /// ENC portrayed with S-401 — so views keyed on the loaded portrayal specs
    /// can rebuild.
    /// </summary>
    public event EventHandler? EntryPortrayalSpecChanged;

    private readonly HashSet<DatasetEntry> _portrayalSpecSubscriptions = new();

    private void ReconcilePortrayalSpecSubscriptions()
    {
        var current = new HashSet<DatasetEntry>(Entries);
        foreach (var gone in _portrayalSpecSubscriptions.Where(e => !current.Contains(e)).ToList())
        {
            gone.PropertyChanged -= OnEntryPropertyChanged;
            _portrayalSpecSubscriptions.Remove(gone);
        }
        foreach (var added in current)
        {
            if (_portrayalSpecSubscriptions.Add(added))
                added.PropertyChanged += OnEntryPropertyChanged;
        }
    }

    private void OnEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DatasetEntry.PortrayalSpec))
            EntryPortrayalSpecChanged?.Invoke(this, EventArgs.Empty);
        // A redraw with another catalogue edition changes the selected
        // dataset's Drawn with line (catalogue-versions-ux.md D9).
        else if (e.PropertyName == nameof(DatasetEntry.CatalogueEdition) && ReferenceEquals(sender, SelectedEntry))
            RaiseDrawnWithChanged();
    }

    public DatasetsViewModel(IDatasetLoaderService loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        _loader = loader;

        AddCommand = new RelayCommand<string?>(_ => { });
        RemoveCommand = new RelayCommand<DatasetEntry>(Remove);
        MoveUpCommand = new RelayCommand<DatasetEntry>(MoveUp);
        MoveDownCommand = new RelayCommand<DatasetEntry>(MoveDown);
        BringToFrontCommand = new RelayCommand<DatasetEntry>(BringToFront);
        SendToBackCommand = new RelayCommand<DatasetEntry>(SendToBack);
        ShowAllCommand = new RelayCommand(ShowAll);
        HideAllCommand = new RelayCommand(HideAll);
        IsolateCommand = new RelayCommand<DatasetEntry>(Isolate);
        ResetOpacityCommand = new RelayCommand(ResetOpacity);
        ClearSelectionCommand = new RelayCommand(ClearSelection);
        ShowLegendCommand = new RelayCommand<DatasetEntry>(ShowLegend, entry => LegendSectionOf(entry) is not null);
        ShowCataloguesCommand = new RelayCommand<DatasetEntry>(
            ShowCatalogues, entry => _showCatalogueProduct is not null && CatalogueProductOf(entry) is not null);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SelectedEntry))
                RaiseDrawnWithChanged();
        };
        EntryPortrayalSpecChanged += (_, _) => RaiseDrawnWithChanged();

        // Re-apply paint order whenever the entries collection is
        // mutated by reorder commands. Add/remove side-effects flow
        // through the loader's Load/RemoveEntry path; we only need to
        // push order changes here. Coalescing per-event keeps Mapsui
        // mutations cheap (a single removeAll + insertAll round-trip
        // per move). See <see cref="DatasetLoaderService.SetEntryOrder"/>
        // for the host-side reorder logic.
        Entries.CollectionChanged += (_, e) =>
        {
            OnPropertyChanged(nameof(IsEmpty));
            ReconcilePortrayalSpecSubscriptions();

            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Move)
                _loader.SetEntryOrder(Entries.ToArray());

            if (e.NewItems is not null && _zoomDispatcher is not null)
            {
                foreach (var item in e.NewItems)
                {
                    if (item is DatasetEntry entry)
                        entry.ZoomDispatcher = _zoomDispatcher;
                }
            }

            RebuildExchangeSetGrouping();

            // A removed dataset may have been the inspected one; drop the
            // selection so the inspector doesn't dangle on a gone entry.
            if (e.OldItems is not null)
            {
                foreach (var item in e.OldItems)
                {
                    if (ReferenceEquals(item, _selectedDataset)) SelectedDataset = null;
                    if (ReferenceEquals(item, _selectedSourceNode)) SelectedSourceNode = null;
                }
            }
        };

        ExchangeSetHeaders.CollectionChanged += (_, e) =>
        {
            OnPropertyChanged(nameof(HasExchangeSets));
            OnPropertyChanged(nameof(ShowGroupBySourceToggle));
            OnPropertyChanged(nameof(ShowGroupedView));
            OnPropertyChanged(nameof(ShowFlatView));
            RebuildExchangeSetGrouping();

            if (e.OldItems is not null)
            {
                foreach (var item in e.OldItems)
                {
                    if (ReferenceEquals(item, _selectedSourceNode)) SelectedSourceNode = null;
                }
            }

            RecomputeInspection();
        };
    }

    /// <summary>The entry for the data source <paramref name="sourceId"/>, if it's in the list.</summary>
    /// <param name="sourceId">The source's registration id.</param>
    public DatasetEntry? FindSource(string sourceId)
    {
        var id = DatasetEntry.SourceDatasetId(sourceId);
        return Entries.FirstOrDefault(e => e.Id == id);
    }

    /// <summary>
    /// Adds a data source to the top of the list (design note D3), or selects
    /// it when it's already there.
    /// </summary>
    /// <param name="registration">The source.</param>
    /// <param name="options">Its options; <see langword="null"/> for the registration's defaults.</param>
    /// <returns>The new entry, to load; <see langword="null"/> when the source was already in the list.</returns>
    public DatasetEntry? AddSource(SourceRegistration registration, object? options = null)
    {
        ArgumentNullException.ThrowIfNull(registration);
        if (FindSource(registration.Id) is { } existing)
        {
            SelectedDataset = existing;
            return null;
        }
        var entry = DatasetEntry.ForSource(registration, options);
        Entries.Insert(0, entry);
        return entry;
    }

    public DatasetEntry Add(string filePath, string productSpec)
    {
        var entry = new DatasetEntry(filePath, productSpec);
        // Photoshop/QGIS convention: list index 0 is the top of the
        // paint stack (drawn last, on top of every other dataset). New
        // datasets are inserted at the top so they overlay existing
        // ones by default.
        Entries.Insert(0, entry);
        return entry;
    }

    /// <summary>
    /// Adds a dataset entry whose bytes live inside an exchange set
    /// (folder or ZIP) rather than at a plain filesystem path.
    /// <paramref name="source"/> must remain alive for as long as
    /// the returned entry is loaded; the caller (typically
    /// <see cref="IExchangeSetService"/>) is responsible for that
    /// lifetime.
    /// </summary>
    public DatasetEntry AddFromExchangeSet(
        IAssetSource source,
        string relativePath,
        string productSpec,
        string? displayName = null,
        IReadOnlyList<string>? updateRelativePaths = null,
        int? minimumDisplayScale = null,
        int? maximumDisplayScale = null,
        ExchangeSets.BoundingBox? geographicBounds = null,
        bool notForNavigation = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrEmpty(relativePath);
        ArgumentException.ThrowIfNullOrEmpty(productSpec);

        // FilePath is set to the relative path so logging and the
        // Properties panel have something useful to show even when
        // there is no real on-disk file (the entry is sourced from
        // a ZIP archive).
        var entry = new DatasetEntry(
            filePath: relativePath,
            productSpec: productSpec,
            source: source,
            relativePath: relativePath,
            displayName: displayName,
            updateRelativePaths: updateRelativePaths,
            minimumDisplayScale: minimumDisplayScale,
            maximumDisplayScale: maximumDisplayScale,
            geographicBounds: geographicBounds,
            notForNavigation: notForNavigation);
        Entries.Insert(0, entry);
        return entry;
    }

    /// <summary>
    /// Registers many exchange-set cells in a single batch, raising one
    /// collection-changed notification for the whole set rather than one per
    /// cell. Used by the lazy-loading path (issue #458) so opening a very large
    /// exchange set does not incur O(N²) rebuild work in the grouping / extent
    /// overlay subscribers and freeze the UI. Each entry is created deferred
    /// (bytes unloaded) with its catalogue footprint; the returned list is in
    /// the same order as <paramref name="registrations"/>.
    /// </summary>
    /// <param name="registrations">The per-cell registration descriptors.</param>
    /// <returns>The created (registered, not-yet-loaded) entries.</returns>
    public IReadOnlyList<DatasetEntry> AddRangeFromExchangeSet(
        IReadOnlyList<ExchangeSetCellRegistration> registrations)
    {
        ArgumentNullException.ThrowIfNull(registrations);

        var created = new List<DatasetEntry>(registrations.Count);
        foreach (var reg in registrations)
        {
            // Validate each registration up front for parity with
            // AddFromExchangeSet, so a caller that accidentally supplies a null
            // source or empty RelativePath/ProductSpec fails fast here rather
            // than creating a DatasetEntry in an invalid state that surfaces as
            // a harder-to-diagnose failure later. See issue #458.
            ArgumentNullException.ThrowIfNull(reg);
            ArgumentNullException.ThrowIfNull(reg.Source);
            ArgumentException.ThrowIfNullOrEmpty(reg.RelativePath);
            ArgumentException.ThrowIfNullOrEmpty(reg.ProductSpec);

            var entry = new DatasetEntry(
                filePath: reg.RelativePath,
                productSpec: reg.ProductSpec,
                source: reg.Source,
                relativePath: reg.RelativePath,
                displayName: reg.DisplayName,
                updateRelativePaths: reg.UpdateRelativePaths,
                minimumDisplayScale: reg.MinimumDisplayScale,
                maximumDisplayScale: reg.MaximumDisplayScale,
                geographicBounds: reg.GeographicBounds,
                notForNavigation: reg.NotForNavigation,
                compilationScale: reg.CompilationScale,
                catalogueCoverage: reg.CatalogueCoverage);

            // Mark the entry deferred *before* it is inserted (and therefore
            // before the extent-overlay / grouping subscribers attach to it).
            // The coordinator's later Register call sets IsDeferred = true again,
            // but because the value is unchanged that set is a no-op and raises
            // no PropertyChanged — avoiding an O(N²) rebuild storm when a very
            // large set (thousands of cells) is registered. See issue #458.
            entry.IsDeferred = true;

            // The bulk insert raises a Reset (no NewItems), so wire the zoom
            // dispatcher here rather than relying on the collection handler.
            if (_zoomDispatcher is not null)
                entry.ZoomDispatcher = _zoomDispatcher;

            created.Add(entry);
        }

        // Newest datasets sit at the top of the paint stack (index 0), matching
        // AddFromExchangeSet's single-item semantics.
        Entries.InsertRange(0, created);
        return created;
    }

    /// <summary>
    /// Removes entries from the panel and the map. Deferred cells go in one
    /// batch, with one collection-changed notification, as
    /// <see cref="AddRangeFromExchangeSet"/> added them: a large exchange set
    /// has thousands, and rebuilding the panel for each would freeze the UI.
    /// </summary>
    /// <param name="entries">The entries to remove.</param>
    public void RemoveEntries(IReadOnlyCollection<DatasetEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var deferred = entries.Where(e => e.IsDeferred).ToList();
        if (deferred.Count > 0)
        {
            Entries.RemoveRange(deferred);
            // A Reset doesn't name what went, so do here what the listeners
            // to a single removal do: drop the selection and the map's state.
            if (_selectedDataset is { } selected && deferred.Contains(selected))
                SelectedDataset = null;
            if (_selectedSourceNode is DatasetEntry node && deferred.Contains(node))
                SelectedSourceNode = null;
            _loader.RemoveEntries(deferred);
        }

        // One at a time: the loader releases a dataset on its Remove event.
        foreach (var entry in entries.Where(e => !e.IsDeferred).ToList())
            Entries.Remove(entry);
    }

    /// <summary>
    /// Registers a header for an opened exchange set. The
    /// supplied <paramref name="closeAction"/> is invoked when the user
    /// clicks the header's Close button and is responsible for removing
    /// every <see cref="DatasetEntry"/> that came from this set
    /// (typically by enumerating <see cref="Entries"/> with
    /// <c>e.Source == source</c> and removing them); the service's
    /// <c>OnEntriesChanged</c> listener will then dispose the set and
    /// remove this header via <see cref="RemoveExchangeSetHeader"/>.
    /// </summary>
    internal ExchangeSetHeader RegisterExchangeSetHeader(
        IAssetSource source,
        string sourcePath,
        string? producer,
        string? issueDate,
        int datasetCount,
        Action<ExchangeSetHeader> closeAction,
        EncDotNet.S100.Collections.Library.LibrarySourceLabel? librarySource = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrEmpty(sourcePath);
        ArgumentNullException.ThrowIfNull(closeAction);

        // A Library source's sets share one header (#809).
        var groupKey = librarySource?.SourceId.ToString("N");
        if (groupKey is not null && ExchangeSetHeaders.FirstOrDefault(h => h.GroupKey == groupKey) is { } shared)
        {
            shared.AddSource(source, sourcePath);
            RebuildExchangeSetGrouping();
            return shared;
        }

        var header = new ExchangeSetHeader(
            source, sourcePath, producer, issueDate, datasetCount, closeAction, librarySource?.Name, groupKey);
        ExchangeSetHeaders.Add(header);
        return header;
    }

    /// <summary>
    /// Releases one exchange set from <paramref name="header"/>, removing the
    /// header once it holds none (for a single-set header, at once). Idempotent.
    /// </summary>
    internal void ReleaseExchangeSetHeader(ExchangeSetHeader header, IAssetSource source)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(source);
        if (header.RemoveSource(source))
            ExchangeSetHeaders.Remove(header);
        else
            RebuildExchangeSetGrouping();
    }

    /// <summary>Removes a header registered via
    /// <see cref="RegisterExchangeSetHeader"/>. Idempotent.</summary>
    internal void RemoveExchangeSetHeader(ExchangeSetHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        ExchangeSetHeaders.Remove(header);
    }

    /// <summary>
    /// Reconciles each <see cref="ExchangeSetHeader.Datasets"/> child
    /// collection so it contains exactly the <see cref="Entries"/> whose
    /// <see cref="DatasetEntry.Source"/> matches that header, in the same
    /// relative order they occupy in <see cref="Entries"/>. Loose entries
    /// (no backing source) are not nested anywhere — they appear only in
    /// the Datasets tab. Called whenever <see cref="Entries"/> or
    /// <see cref="ExchangeSetHeaders"/> change.
    /// </summary>
    private void RebuildExchangeSetGrouping()
    {
        foreach (var header in ExchangeSetHeaders)
        {
            var members = Entries.Where(e => header.Contains(e.Source)).ToList();

            // Fast path: already in sync (same items, same order).
            if (header.Datasets.Count == members.Count)
            {
                var same = true;
                for (var i = 0; i < members.Count; i++)
                {
                    if (!ReferenceEquals(header.Datasets[i], members[i])) { same = false; break; }
                }
                if (same) continue;
            }

            header.Datasets.Clear();
            foreach (var member in members)
            {
                header.Datasets.Add(member);
            }
        }

        // Keep the unified grouped tree in sync: exchange set headers first,
        // followed by loose entries (files or live feeds not in any set).
        var desired = new List<object>(ExchangeSetHeaders.Count + Entries.Count);
        foreach (var header in ExchangeSetHeaders)
            desired.Add(header);
        foreach (var entry in Entries)
        {
            if (!ExchangeSetHeaders.Any(h => h.Contains(entry.Source)))
                desired.Add(entry);
        }

        if (GroupedNodes.Count == desired.Count)
        {
            var same = true;
            for (var i = 0; i < desired.Count; i++)
            {
                if (!ReferenceEquals(GroupedNodes[i], desired[i])) { same = false; break; }
            }
            if (same) return;
        }

        GroupedNodes.Clear();
        foreach (var node in desired)
            GroupedNodes.Add(node);
    }

    /// <summary>
    /// Loads the supplied entry through the dataset loader. Fire-and-forget;
    /// errors are surfaced via the toast notification service.
    /// </summary>
    public void RequestLoad(DatasetEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _ = _loader.LoadAsync(entry);
    }

    /// <summary>
    /// Loads the supplied entry through the dataset loader and returns the
    /// load task so callers (e.g. the exchange-set open flow) can await the
    /// completion of a batch of dispatched loads before declaring success.
    /// Like <see cref="RequestLoad"/>, the loader surfaces any per-entry
    /// failure via its own notification and does not throw, so the returned
    /// task completes successfully even when the underlying load fails.
    /// </summary>
    /// <param name="entry">The dataset entry to load.</param>
    /// <returns>A task that completes when the entry has finished loading.</returns>
    public Task RequestLoadAsync(DatasetEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return _loader.LoadAsync(entry, cancellationToken);
    }

    /// <summary>
    /// "Reveals" a dataset in response to an explicit user gesture
    /// (double-clicking its row): ensures the dataset is loaded, then frames
    /// the map on its extent via <see cref="ZoomDispatcher"/>. Unlike a plain
    /// <see cref="RequestLoad"/>, this also re-centres an <em>already-loaded</em>
    /// dataset — including exchange-set members, which opt out of the loader's
    /// per-dataset auto-zoom — so the user can jump to a far-away cell that has
    /// zoomed out of view. Load failures are surfaced by the loader's own
    /// notifications rather than thrown to the caller; callers may await the
    /// returned task to observe completion. No-op framing when the dataset
    /// produced no geometry (e.g. an out-of-range time-gated entry). See issue #446.
    /// </summary>
    /// <param name="entry">The dataset entry to reveal.</param>
    /// <returns>A task that completes once the reveal (load + zoom) is done.</returns>
    public async Task RevealDatasetAsync(DatasetEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (!entry.IsLoaded)
            await RequestLoadAsync(entry).ConfigureAwait(true);

        if (entry.MercatorExtent is { } extent)
            _zoomDispatcher?.Invoke(extent);
    }

    /// <summary>
    /// Detects the product spec for <paramref name="path"/>, adds an entry,
    /// and asks the loader to render it. If no product recognises the file,
    /// raises <see cref="UnrecognizedFileEncountered"/> with its path and
    /// returns <c>null</c>.
    /// </summary>
    public async Task<DatasetEntry?> LoadFromPathAsync(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var spec = Datasets.Pipelines.DatasetPipelineFactory.DetectProductSpec(path);
        if (spec is null)
        {
            UnrecognizedFileEncountered?.Invoke(path);
            return null;
        }

        var entry = Add(path, spec);
        await _loader.LoadAsync(entry);
        return entry;
    }

    private void Remove(DatasetEntry? entry)
    {
        if (entry is null) return;
        Entries.Remove(entry);
    }

    private void MoveUp(DatasetEntry? entry)
    {
        // A live feed's place comes from the layer order, not the list (data source design D8).
        if (entry is { IsSource: true })
            return;
        if (entry is null) return;
        var i = Entries.IndexOf(entry);
        if (i > 0) Entries.Move(i, i - 1);
    }

    private void MoveDown(DatasetEntry? entry)
    {
        // A live feed's place comes from the layer order, not the list (data source design D8).
        if (entry is { IsSource: true })
            return;
        if (entry is null) return;
        var i = Entries.IndexOf(entry);
        if (i >= 0 && i < Entries.Count - 1) Entries.Move(i, i + 1);
    }

    private void BringToFront(DatasetEntry? entry)
    {
        // A live feed's place comes from the layer order, not the list (data source design D8).
        if (entry is { IsSource: true })
            return;
        if (entry is null) return;
        var i = Entries.IndexOf(entry);
        if (i >= 0 && i != 0) Entries.Move(i, 0);
    }

    private void SendToBack(DatasetEntry? entry)
    {
        // A live feed's place comes from the layer order, not the list (data source design D8).
        if (entry is { IsSource: true })
            return;
        if (entry is null) return;
        var i = Entries.IndexOf(entry);
        var last = Entries.Count - 1;
        if (i >= 0 && i != last) Entries.Move(i, last);
    }

    private void ShowAll()
    {
        foreach (var e in Entries) e.SetVisible(true);
    }

    private void HideAll()
    {
        foreach (var e in Entries) e.SetVisible(false);
    }

    private void Isolate(DatasetEntry? entry)
    {
        if (entry is null) return;
        foreach (var e in Entries) e.SetVisible(ReferenceEquals(e, entry));
    }

    private void ResetOpacity()
    {
        foreach (var e in Entries)
        {
            e.Opacity = 1.0;
            foreach (var sub in e.SubLayers) sub.Opacity = 1.0;
        }
    }
}
