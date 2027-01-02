using System.Collections.ObjectModel;
using Avalonia.Threading;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Renderers.Mapsui.DynamicSources;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Legends;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// View model for the Layer Stack panel (PR-L3). Subscribes to
/// <see cref="IDatasetLoaderService.LayerStackChanged"/> and reflects
/// the rich <see cref="LayerStackEntry"/> snapshot from
/// <see cref="IDatasetLoaderService.CurrentStackEntries"/> as a list
/// of <see cref="LayerStackPlaneViewModel"/> groups — one per
/// <see cref="S98DisplayPlane"/> — ordered top-of-stack first
/// (S-98 §A-3.2.1.1 + MSC.530(106)/Rev.1 §Appendix 2).
/// </summary>
/// <remarks>
/// <para>
/// Empty planes (those with no entries) are hidden by default. The
/// user can flip the <see cref="ShowEmptyPlanes"/> toggle to see
/// every canonical S-98 plane regardless.
/// </para>
/// <para>
/// Per-plane expansion state is preserved across rebuilds keyed by
/// the plane enum value so a load/remove/active-toggle doesn't
/// collapse the user's previously expanded planes.
/// </para>
/// </remarks>
internal sealed class LayerStackViewModel : ViewModelBase
{
    private readonly IDatasetLoaderService _loader;
    private readonly IS100DynamicSourceRegistry? _dynamicSources;
    private readonly ITimeFormatProvider? _timeFormat;
    // PR-L4 reserve: kept on the field so the constructor still
    // captures it. _ = is enough to suppress unused-field warnings.
    // The plan reserves ITimeFormatProvider for time-aware status
    // text on per-entry rows.

    /// <summary>Plane group order: top-of-paint-stack first.</summary>
    private static readonly S98DisplayPlane[] PlanesTopFirst =
    {
        S98DisplayPlane.EcdisAlerts,
        S98DisplayPlane.Vessels,
        S98DisplayPlane.MarinerOverlay,
        S98DisplayPlane.DynamicArrows,
        S98DisplayPlane.CautionsAndWarnings,
        S98DisplayPlane.AdditionalMilitaryLayers,
        S98DisplayPlane.OtherChartOverlays,
        S98DisplayPlane.BaseChartOver,
        S98DisplayPlane.OnDemandSurface,
        S98DisplayPlane.Bathymetry,
        S98DisplayPlane.BaseChartUnder,
    };

    public ObservableCollection<LayerStackPlaneViewModel> Planes { get; } = new();

    private readonly Dictionary<S98DisplayPlane, bool> _planeExpansion = new();

    private bool _showEmptyPlanes;
    /// <summary>
    /// When true the panel shows every canonical S-98 display plane
    /// even if no loaded dataset contributes layers to it. Default
    /// false to keep the tree compact for typical single-product
    /// sessions.
    /// </summary>
    public bool ShowEmptyPlanes
    {
        get => _showEmptyPlanes;
        set
        {
            if (SetProperty(ref _showEmptyPlanes, value))
            {
                Rebuild();
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
    }

    /// <summary>True when no plane row is currently displayed.</summary>
    public bool IsEmpty => Planes.Count == 0;

    /// <summary>"Active vs. Visibility" help text for the panel footer.</summary>
    public string ActiveVsVisibilityHelp => Strings.LayerStack_VisibilityVsActive_HelpText;

    private readonly Func<string, string?>? _inactiveReason;
    private readonly Action<string>? _showLegend;
    private readonly Func<string, string?>? _dynamicLegend;
    private readonly DatasetsViewModel? _datasets;
    private readonly IReadOnlyList<ILayerStackOverlay> _overlays;

    public LayerStackViewModel(
        IDatasetLoaderService loader,
        IS100DynamicSourceRegistry? dynamicSources,
        ITimeFormatProvider? timeFormat,
        Services.DisplayCombinations.DisplayCombinationService? displayCombinations,
        DatasetsViewModel? datasets,
        LegendService? legend,
        IEnumerable<ILayerStackOverlay>? overlays = null)
    {
        ArgumentNullException.ThrowIfNull(loader);
        _loader = loader;
        _overlays = overlays?.ToArray() ?? [];
        foreach (var overlay in _overlays)
            overlay.Changed += (_, _) => OnLayerStackChanged();
        _datasets = datasets;
        if (displayCombinations is not null && datasets is not null)
        {
            // "Not in Pilotage" on the Active toggle of a dataset the active
            // display combination left out (#1192).
            _inactiveReason = id => datasets.Entries.FirstOrDefault(e => e.Id.Value == id) is { } entry
                ? displayCombinations.InactiveReason(entry)
                : null;
        }
        _dynamicSources = dynamicSources;
        _timeFormat = timeFormat;
        if (legend is not null)
        {
            _showLegend = id => legend.Show(id);
            _dynamicLegend = legend.SectionIdOfDynamicSource;
        }
        _ = _timeFormat; // reserved for PR-L4 per-entry timestamp display
        _loader.LayerStackChanged += OnLayerStackChanged;
        if (_dynamicSources is not null)
            _dynamicSources.SourcesChanged += OnLayerStackChanged;
        Rebuild();
    }

    private void OnLayerStackChanged()
    {
        if (Dispatcher.UIThread.CheckAccess())
            Rebuild();
        else
            Dispatcher.UIThread.Post(Rebuild);
    }

    /// <summary>
    /// Rebuilds the plane tree from the loader's current
    /// <see cref="LayerStackEntry"/> snapshot plus any registered
    /// dynamic feature sources (PR-D2.1). Preserves
    /// <see cref="LayerStackPlaneViewModel.IsExpanded"/> per plane
    /// across rebuilds via <see cref="_planeExpansion"/>.
    /// </summary>
    public void Rebuild()
    {
        // Snapshot expansion state from existing plane VMs so it
        // survives the collection reset.
        foreach (var existing in Planes)
            _planeExpansion[existing.Plane] = existing.IsExpanded;

        Planes.Clear();

        var entries = _loader.CurrentStackEntries;
        // Group by plane preserving entry order (bottom-of-paint-stack
        // first → within-plane priority asc, which is the order the
        // authority hands them back).
        var byPlane = new Dictionary<S98DisplayPlane, List<LayerStackEntry>>();
        foreach (var e in entries)
        {
            if (!byPlane.TryGetValue(e.Plane, out var list))
            {
                list = new List<LayerStackEntry>();
                byPlane[e.Plane] = list;
            }
            list.Add(e);
        }

        // PR-D2.1: dynamic feature sources land in their metadata's
        // plane (#1070). Snapshot once here so the
        // bucket sees a stable view even if the registry mutates
        // mid-rebuild.
        var dynamicSources = _dynamicSources?.Sources ?? Array.Empty<DynamicSourceRegistrationInfo>();

        foreach (var plane in PlanesTopFirst)
        {
            byPlane.TryGetValue(plane, out var planeEntries);
            var planeEntriesList = planeEntries ?? new List<LayerStackEntry>();
            // Each source sits in the plane its metadata names (DynamicArrows
            // by default; NDBC observations on OtherChartOverlays), highest
            // within-plane priority first, then registration order.
            var dynamicForPlane = dynamicSources
                .Where(info => info.Plane == plane)
                .OrderByDescending(info => info.WithinPlanePriority)
                .ToList();

            // The viewer's own overlays (watch areas) in their plane, while they have something to draw.
            var overlaysForPlane = _overlays.Where(o => o.Plane == plane && o.IsAvailable).ToList();

            if (planeEntriesList.Count == 0 && dynamicForPlane.Count == 0 && overlaysForPlane.Count == 0 && !_showEmptyPlanes)
                continue;

            // Dataset rows: highest WithinPlanePriority first so the
            // tree reads like the paint stack — top wins. Each carries its
            // dataset's pane chips while split (split map step 2 §2.4, D18).
            var datasetChildren = planeEntriesList
                .OrderByDescending(e => e.WithinPlanePriority)
                .ThenBy(e => e.SourceDatasetId, StringComparer.Ordinal)
                .Select(e => (ViewModelBase)new LayerStackEntryViewModel(_loader, e, _inactiveReason, _showLegend)
                {
                    Dataset = _datasets?.Entries.FirstOrDefault(d => d.Id.Value == e.SourceDatasetId),
                });

            // Dynamic rows: placed below the dataset rows in the panel.
            var dynamicChildren = dynamicForPlane
                .Select(info => (ViewModelBase)new LayerStackDynamicEntryViewModel(_dynamicSources!, info, _dynamicLegend?.Invoke(info.Id), _showLegend));

            var overlayChildren = overlaysForPlane
                .Select(o => (ViewModelBase)new LayerStackOverlayEntryViewModel(o));

            var children = datasetChildren.Concat(dynamicChildren).Concat(overlayChildren).ToList();

            var isExpanded = !_planeExpansion.TryGetValue(plane, out var prev) || prev;
            var vm = new LayerStackPlaneViewModel(plane, children, isExpanded);
            Planes.Add(vm);
        }

        OnPropertyChanged(nameof(IsEmpty));
    }
}

/// <summary>
/// One <see cref="S98DisplayPlane"/> group row in the Layer Stack
/// panel — its title, contributing entries, expansion state, and
/// child count.
/// </summary>
internal sealed class LayerStackPlaneViewModel : ViewModelBase
{
    public S98DisplayPlane Plane { get; }
    public IReadOnlyList<ViewModelBase> Children { get; }

    public string Title => Plane switch
    {
        S98DisplayPlane.BaseChartUnder => Strings.LayerStack_Plane_BaseChartUnder,
        S98DisplayPlane.Bathymetry => Strings.LayerStack_Plane_Bathymetry,
        S98DisplayPlane.OnDemandSurface => Strings.LayerStack_Plane_OnDemandSurface,
        S98DisplayPlane.BaseChartOver => Strings.LayerStack_Plane_BaseChartOver,
        S98DisplayPlane.OtherChartOverlays => Strings.LayerStack_Plane_OtherChartOverlays,
        S98DisplayPlane.AdditionalMilitaryLayers => Strings.LayerStack_Plane_AdditionalMilitaryLayers,
        S98DisplayPlane.CautionsAndWarnings => Strings.LayerStack_Plane_CautionsAndWarnings,
        S98DisplayPlane.DynamicArrows => Strings.LayerStack_Plane_DynamicArrows,
        S98DisplayPlane.MarinerOverlay => Strings.LayerStack_Plane_MarinerOverlay,
        S98DisplayPlane.Vessels => Strings.LayerStack_Plane_Vessels,
        S98DisplayPlane.EcdisAlerts => Strings.LayerStack_Plane_EcdisAlerts,
        _ => Plane.ToString(),
    };

    public int ChildCount => Children.Count;

    public string ChildCountText => string.Format(
        System.Globalization.CultureInfo.CurrentCulture,
        Strings.LayerStack_ChildCountFormat, ChildCount);

    public bool IsEmpty => Children.Count == 0;

    private bool _isExpanded;
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    public LayerStackPlaneViewModel(
        S98DisplayPlane plane,
        IReadOnlyList<ViewModelBase> children,
        bool isExpanded)
    {
        Plane = plane;
        Children = children;
        _isExpanded = isExpanded;
    }
}

/// <summary>
/// One dynamic-feature-source child row in the Layer Stack panel
/// (PR-D2.1) — its source id, display name, optional description,
/// and a two-way bound <see cref="IsActive"/> checkbox routed
/// through <see cref="IS100DynamicSourceRegistry.SetVisible"/>.
/// </summary>
/// <remarks>
/// A sibling of <see cref="LayerStackEntryViewModel"/>: both inherit
/// <see cref="ViewModelBase"/> so the plane VM can hold a mixed
/// collection. XAML picks the appropriate template by runtime type
/// via <c>ItemsControl.DataTemplates</c>.
/// </remarks>
internal sealed class LayerStackDynamicEntryViewModel : ViewModelBase
{
    private readonly IS100DynamicSourceRegistry _registry;

    public string SourceId { get; }
    public string DisplayName { get; }
    public string? Description { get; }
    public bool HasDescription => !string.IsNullOrEmpty(Description);

    /// <summary>
    /// The visibility checkbox's automation id,
    /// <c>LayerStack.DynamicEntry.{SourceId}.Active</c>, unique per source.
    /// </summary>
    public string AutomationId => $"LayerStack.DynamicEntry.{SourceId}.Active";

    /// <summary>
    /// Whether the source's overlay layer is currently visible.
    /// Routes through
    /// <see cref="IS100DynamicSourceRegistry.SetVisible"/>; the
    /// registry's resulting <c>SourcesChanged</c> event triggers a
    /// VM rebuild so the new state surfaces immediately.
    /// </summary>
    public bool IsActive
    {
        get => _registry.GetVisible(SourceId);
        set
        {
            if (_registry.GetVisible(SourceId) == value) return;
            _registry.SetVisible(SourceId, value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasLegend));
            ShowLegendCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>Creates the row of one dynamic source.</summary>
    /// <param name="registry">Reads and sets the source's visibility.</param>
    /// <param name="info">The source.</param>
    /// <param name="legendSectionId">The Legend section the row links to while on; null for none.</param>
    /// <param name="showLegend">Opens the Legend tab at a section id; null where there is no Legend tab.</param>
    public LayerStackDynamicEntryViewModel(
        IS100DynamicSourceRegistry registry,
        DynamicSourceRegistrationInfo info,
        string? legendSectionId,
        Action<string>? showLegend)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(info);
        _registry = registry;
        SourceId = info.Id;
        DisplayName = info.DisplayName;
        Description = info.Description;
        LegendSectionId = legendSectionId;
        _showLegend = showLegend;
        ShowLegendCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(
            () => _showLegend!(LegendSectionId!),
            () => HasLegend);
    }

    private readonly Action<string>? _showLegend;

    /// <summary>The Legend section the row's <b>Legend</b> link opens (legends D8), or null.</summary>
    public string? LegendSectionId { get; }

    /// <summary>Whether the row shows the <b>Legend</b> link: it has a section and is on.</summary>
    public bool HasLegend => LegendSectionId is not null && _showLegend is not null && IsActive;

    /// <summary>The link's accessible name, "Show the legend of Tide stations · predicted".</summary>
    public string LegendLinkName => string.Format(
        System.Globalization.CultureInfo.CurrentCulture, Strings.LayerStack_LegendLinkNameFormat, DisplayName);

    /// <summary>The link's automation id, <c>LayerStack.DynamicEntry.{SourceId}.Legend</c>.</summary>
    public string LegendAutomationId => $"LayerStack.DynamicEntry.{SourceId}.Legend";

    /// <summary>Opens the Legend tab at this source's section.</summary>
    public CommunityToolkit.Mvvm.Input.IRelayCommand ShowLegendCommand { get; }
}

/// <summary>
/// One <see cref="LayerStackEntry"/> child row — its source
/// dataset id, optional source feature type, within-plane priority,
/// and a two-way bound <see cref="IsActive"/> checkbox routed
/// through <see cref="IDatasetLoaderService.SetActive"/>.
/// </summary>
internal sealed class LayerStackEntryViewModel : ViewModelBase
{
    private readonly IDatasetLoaderService _loader;
    public LayerStackEntry Entry { get; }

    public string DatasetId => Entry.SourceDatasetId;

    public string DatasetLabel
    {
        get
        {
            // Show just the file name for typical file paths to keep
            // the tree narrow; tooltip carries the full id.
            try { return System.IO.Path.GetFileName(Entry.SourceDatasetId) is { Length: > 0 } n ? LocalizedText.OfSource(n) : Entry.SourceDatasetId; }
            catch { return Entry.SourceDatasetId; }
        }
    }

    public string? SourceFeatureType => Entry.SourceFeatureType;

    public bool HasSourceFeatureType => !string.IsNullOrEmpty(Entry.SourceFeatureType);

    /// <summary>
    /// The row's dataset in Datasets, whose pane chips the row shows while the
    /// map is split (split map step 2 §2.4, D18); null when Datasets doesn't
    /// list it.
    /// </summary>
    public DatasetEntry? Dataset { get; init; }

    public int WithinPlanePriority => Entry.WithinPlanePriority;

    public string PriorityText => string.Format(
        System.Globalization.CultureInfo.CurrentCulture,
        Strings.LayerStack_PriorityFormat, Entry.WithinPlanePriority);

    public bool IsActive
    {
        get => _loader.GetActive(Entry.SourceDatasetId);
        set
        {
            if (_loader.GetActive(Entry.SourceDatasetId) == value) return;
            _loader.SetActive(Entry.SourceDatasetId, value);
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// The id of the Legend tab section that holds this entry's legend
    /// (<see cref="LegendSection.Id"/>), or null when its sub-layer carries
    /// none. The entry shows a one-line <b>Legend</b> link in place of the
    /// rows (legends design note D8).
    /// </summary>
    public string? LegendSectionId { get; }

    /// <summary>Whether the entry shows the <b>Legend</b> link.</summary>
    public bool HasLegend => LegendSectionId is not null && _showLegend is not null;

    /// <summary>The link's accessible name, "Show the legend of Wave height: gfswave.grib2".</summary>
    public string LegendLinkName => string.Format(
        System.Globalization.CultureInfo.CurrentCulture,
        Strings.LayerStack_LegendLinkNameFormat,
        Entry.Item.Payload switch
        {
            CoverageStackPayload coverage => NameOf(coverage.SubLayer.LayerName, coverage.SubLayer.LegendTitleText),
            VectorStackPayload vector => NameOf(vector.SubLayer.LayerName, vector.SubLayer.LegendTitleText),
            _ => DatasetLabel,
        });

    // "Wave height: gfswave.grib2", with what the layer shows in the UI language.
    private static string NameOf(string layerName, LocalizableText? title) =>
        title is null ? layerName : LocalizedText.Of(title) + layerName[ProductLegends.GroupTitle(layerName).Length..];

    /// <summary>Opens the Legend tab at this entry's section.</summary>
    public CommunityToolkit.Mvvm.Input.IRelayCommand ShowLegendCommand { get; }

    private readonly Action<string>? _showLegend;

    /// <summary>Creates the row of one layer stack entry.</summary>
    /// <param name="loader">Reads and sets the entry's Active state.</param>
    /// <param name="entry">The entry.</param>
    /// <param name="inactiveReason">Why a dataset is inactive ("Not in Pilotage"); null for none.</param>
    /// <param name="showLegend">Opens the Legend tab at a section id; null where there is no Legend tab.</param>
    public LayerStackEntryViewModel(
        IDatasetLoaderService loader,
        LayerStackEntry entry,
        Func<string, string?>? inactiveReason,
        Action<string>? showLegend)
    {
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(entry);
        _loader = loader;
        Entry = entry;
        LegendSectionId = LegendService.SectionIdOf(entry);
        _inactiveReason = inactiveReason;
        _showLegend = showLegend;
        ShowLegendCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(
            () => _showLegend!(LegendSectionId!),
            () => HasLegend);
    }

    private readonly Func<string, string?>? _inactiveReason;

    /// <summary>
    /// The Active toggle's tooltip: why the dataset is inactive when a display
    /// combination left it out ("Not in Pilotage"), else what Active means.
    /// </summary>
    public string ActiveTooltip =>
        _inactiveReason?.Invoke(Entry.SourceDatasetId) ?? Strings.LayerStack_ActiveTooltip;
}

/// <summary>
/// One row of a viewer-drawn overlay (<see cref="ILayerStackOverlay"/>), such
/// as the watch areas: its name, a line about it, and a checkbox that shows
/// or hides it.
/// </summary>
internal sealed class LayerStackOverlayEntryViewModel : ViewModelBase
{
    private readonly ILayerStackOverlay _overlay;

    /// <summary>Creates the row.</summary>
    /// <param name="overlay">The overlay.</param>
    public LayerStackOverlayEntryViewModel(ILayerStackOverlay overlay)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        _overlay = overlay;
    }

    /// <summary>The row's name.</summary>
    public string DisplayName => _overlay.DisplayName;

    /// <summary>The line under the name.</summary>
    public string? Description => _overlay.Description;

    /// <summary>Whether there's a line under the name.</summary>
    public bool HasDescription => !string.IsNullOrEmpty(Description);

    /// <summary>The checkbox's automation id, <c>LayerStack.Overlay.{Id}.Active</c>.</summary>
    public string AutomationId => $"LayerStack.Overlay.{_overlay.Id}.Active";

    /// <summary>Whether the overlay is drawn.</summary>
    public bool IsActive
    {
        get => _overlay.IsVisible;
        set
        {
            if (_overlay.IsVisible == value)
                return;
            _overlay.IsVisible = value;
            OnPropertyChanged();
        }
    }
}
