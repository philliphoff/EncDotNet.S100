using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using EncDotNet.S100.Collections;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.Legends;

/// <summary>
/// The one home of the viewer's legend rows (legends design note D1): gathers
/// the legends the drawn sub-layers carry (<see cref="CoverageSubLayerBase.Legend"/>,
/// <see cref="VectorSubLayer.Legend"/>) into one <see cref="LegendSection"/> per
/// product or overlay, in draw order, top first (D5).
/// </summary>
/// <remarks>
/// <para>
/// A section is in view when one of its datasets' footprints meets the map
/// view, by the test the Datasets panel and Timeline use
/// (<see cref="TimelineMapScope.FootprintOf"/>). The view is taken on pan
/// end, once the viewport has been still for <see cref="PanSettleDelay"/>, so
/// the list never changes under the pointer.
/// </para>
/// <para>
/// Rows come in the palette the sub-layers were last drawn in, so they're
/// rebuilt when the stack is redrawn, and on <see cref="SetPalette"/> (D10).
/// Rebuilds are coalesced onto the next UI frame.
/// </para>
/// </remarks>
internal sealed class LegendService : IDisposable
{
    /// <summary>How long the viewport must be still before the in-view state follows it.</summary>
    public static readonly TimeSpan PanSettleDelay = DebouncedMapViewportNotifier.DefaultDelay;

    private readonly IDatasetLoaderService _loader;
    private readonly DatasetsViewModel _datasets;
    private readonly ISettledMapViewportNotifier? _viewport;
    private readonly IActiveMap _activeMap;
    private readonly Action<Action> _post;
    private readonly HashSet<DatasetEntry> _subscribed = [];
    private readonly Dictionary<string, bool> _expanded = new(StringComparer.Ordinal);
    private readonly List<ILegendSectionSource> _sources = [];
    private readonly Dictionary<string, string> _dynamicSourceSections = new(StringComparer.Ordinal);
    private GeoBounds? _view;
    private bool _isTabShown;
    private bool _pending;
    private bool _disposed;

    /// <summary>Creates the service, subscribes to its inputs and builds the sections.</summary>
    /// <param name="loader">The drawn layer stack.</param>
    /// <param name="datasets">The loaded datasets: names, footprints and layer times.</param>
    /// <param name="viewport">The settled map view; null in hosts without a map, where every section is in view.</param>
    /// <param name="activeMap">
    /// The map the user is working in: the sections list what it shows (split
    /// map step 2 §2.6), and are rebuilt when another map becomes active.
    /// </param>
    /// <param name="palette">The palette the map is drawn in now.</param>
    /// <param name="post">Schedules a coalesced rebuild on the UI thread (the app passes <see cref="UiThread.PostBackground"/>).</param>
    public LegendService(
        IDatasetLoaderService loader,
        DatasetsViewModel datasets,
        ISettledMapViewportNotifier? viewport,
        IActiveMap activeMap,
        PaletteType palette,
        Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(datasets);
        ArgumentNullException.ThrowIfNull(activeMap);
        ArgumentNullException.ThrowIfNull(post);
        _loader = loader;
        _datasets = datasets;
        _viewport = viewport;
        _activeMap = activeMap;
        _post = post;
        Palette = palette;
        _view = TimelineMapScope.ViewOf(_viewport?.Current);

        _loader.LayerStackChanged += Invalidate;
        _datasets.Entries.CollectionChanged += OnEntriesChanged;
        foreach (var entry in _datasets.Entries)
            Subscribe(entry);
        if (_viewport is not null)
            _viewport.ViewportChanged += OnViewportChanged;
        _activeMap.ActiveChanged += OnActiveMapChanged;

        Refresh(takeView: false);
    }

    /// <summary>
    /// Every product with a legend that's loaded, in draw order, top first,
    /// in view or not (the Legend tab's All loaded).
    /// </summary>
    public IReadOnlyList<LegendSection> Sections { get; private set; } = [];

    /// <summary>The sections in the map view (the Legend tab's default, In view).</summary>
    public IReadOnlyList<LegendSection> InViewSections => [.. Sections.Where(s => s.IsInView)];

    /// <summary>The palette the rows are drawn in; swatches sit on its chart background (D10).</summary>
    public PaletteType Palette { get; private set; }

    /// <summary>
    /// Whether the Legend tab is showing. Set by the right dock once the tab
    /// exists (#1404); false until then.
    /// </summary>
    public bool IsTabShown
    {
        get => _isTabShown;
        set
        {
            if (_isTabShown == value)
                return;
            _isTabShown = value;
            // Catalogue keys (D7) are counted only while the tab shows, so
            // showing it rebuilds, which raises Changed.
            if (value && !_pending)
                Invalidate();
            else
                Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Raised on the UI thread after the sections, the palette or <see cref="IsTabShown"/> change.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised by <see cref="Show"/>: the Legend tab opens, at the section and
    /// row the request names (D3, D8, D16). Hosts without the tab ignore it.
    /// </summary>
    public event EventHandler<LegendShowRequest>? ShowRequested;

    /// <summary>
    /// Opens the Legend tab, optionally at a section and a row in it: the Layer
    /// stack's <b>Legend</b> link (D8), View › Legend, and later the pick's
    /// <b>In legend</b> and the Datasets row's <b>Show legend</b> (D3).
    /// </summary>
    /// <param name="sectionId">The <see cref="LegendSection.Id"/> to scroll to and expand, or null for the tab as it was.</param>
    /// <param name="rowLabel">The label of the row to ring in that section, or null for none.</param>
    public void Show(string? sectionId = null, string? rowLabel = null) =>
        ShowRequested?.Invoke(this, new LegendShowRequest(sectionId, rowLabel));

    /// <summary>
    /// Adds sections that don't come from the layer stack, such as the route
    /// check or the Library coverage outlines (D5): they go above the product
    /// sections, in the order the sources were added, while the source lists
    /// them. Their expanded state is remembered like any other section's.
    /// </summary>
    /// <param name="source">The source; its <see cref="ILegendSectionSource.Changed"/> rebuilds the sections.</param>
    public void AddSource(ILegendSectionSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (_sources.Contains(source))
            return;
        _sources.Add(source);
        source.Changed += OnSourceChanged;
        Invalidate();
    }

    /// <summary>
    /// Names the Legend section a dynamic source's Layer stack row links to
    /// (legends D8), such as the predicted tide stations' section.
    /// </summary>
    /// <param name="sourceId">The dynamic source's id.</param>
    /// <param name="sectionId">The section its legend source lists while it's on.</param>
    public void SetDynamicSourceSection(string sourceId, string sectionId)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourceId);
        ArgumentException.ThrowIfNullOrEmpty(sectionId);
        _dynamicSourceSections[sourceId] = sectionId;
    }

    /// <summary>The Legend section of a dynamic source's row, or null when it has none.</summary>
    /// <param name="sourceId">The dynamic source's id.</param>
    internal string? SectionIdOfDynamicSource(string sourceId) =>
        _dynamicSourceSections.TryGetValue(sourceId, out var id) ? id : null;

    /// <summary>Removes a source added with <see cref="AddSource"/>.</summary>
    /// <param name="source">The source.</param>
    public void RemoveSource(ILegendSectionSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!_sources.Remove(source))
            return;
        source.Changed -= OnSourceChanged;
        Invalidate();
    }

    private void OnSourceChanged(object? sender, EventArgs e) => Invalidate();

    /// <summary>Rebuilds the rows for a new palette (D10).</summary>
    /// <param name="palette">The palette the map is now drawn in.</param>
    public void SetPalette(PaletteType palette)
    {
        Palette = palette;
        Invalidate();
    }

    /// <summary>Expands or collapses a section, remembered by its id.</summary>
    /// <param name="sectionId">The <see cref="LegendSection.Id"/>.</param>
    /// <param name="expanded">True to show its rows.</param>
    public void SetExpanded(string sectionId, bool expanded)
    {
        ArgumentException.ThrowIfNullOrEmpty(sectionId);
        _expanded[sectionId] = expanded;
        Invalidate();
    }

    /// <summary>Schedules a rebuild on the next UI frame; calls before it runs collapse into one.</summary>
    public void Invalidate()
    {
        if (_disposed || _pending)
            return;
        _pending = true;
        _post(() =>
        {
            _pending = false;
            if (!_disposed)
                Refresh(takeView: false);
        });
    }

    /// <summary>
    /// Takes the current map view and rebuilds the sections now; MCP
    /// <c>get_legend</c> calls it so its answer matches the view it set. Call on
    /// the UI thread.
    /// </summary>
    public void Refresh() => Refresh(takeView: true);

    private void Refresh(bool takeView)
    {
        if (takeView)
            _view = TimelineMapScope.ViewOf(_viewport?.Current);
        // Counting a catalogue product's drawn symbols (D7) walks its display
        // list, so it's done while the tab shows, and when MCP asks.
        var catalogueKeys = takeView || _isTabShown;
        // The Legend follows the active map (split map step 2 §2.6).
        Sections =
        [
            .. FromSources(),
            .. Build(_loader.CurrentStackEntries, catalogueKeys, _activeMap.Shows, _view, catalogueKeys ? ViewScale() : double.NaN),
        ];
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Builds the sections the map <paramref name="map"/> draws, as MCP
    /// <c>get_legend</c> with a map asks (split map step 2 §2.7): from that
    /// map's layer stack, the datasets visible there and its view, with the
    /// catalogue keys counted. <see cref="Sections"/> doesn't change. Call on
    /// the UI thread.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <param name="stack">That map's layer stack, bottom first.</param>
    /// <param name="viewport">That map's view, or null before it's laid out.</param>
    /// <returns>Every loaded product with a legend, in draw order, top first.</returns>
    public IReadOnlyList<LegendSection> SectionsFor(MapViewId map, IReadOnlyList<LayerStackEntry> stack, MapViewportSnapshot? viewport)
    {
        ArgumentNullException.ThrowIfNull(stack);
        return
        [
            .. FromSources(),
            .. Build(stack, catalogueKeys: true, entry => entry.IsVisibleIn(map), TimelineMapScope.ViewOf(viewport), ScaleOf(viewport)),
        ];
    }

    /// <summary>
    /// <see cref="Sections"/>, built again from the same view and datasets, for
    /// the MCP tools inside <see cref="Strings.InEnglish"/>. Call on the UI thread.
    /// </summary>
    internal IReadOnlyList<LegendSection> ReadSections() =>
    [
        .. FromSources(),
        .. Build(_loader.CurrentStackEntries, catalogueKeys: true, _activeMap.Shows, _view, ViewScale()),
    ];

    private IEnumerable<LegendSection> FromSources()
    {
        foreach (var source in _sources)
        {
            foreach (var section in source.Sections)
            {
                yield return _expanded.TryGetValue(section.Id, out var expanded) && expanded != section.IsExpanded
                    ? section with { IsExpanded = expanded }
                    : section;
            }
        }
    }

    private IReadOnlyList<LegendSection> Build(
        IReadOnlyList<LayerStackEntry> stack, bool catalogueKeys, Func<DatasetEntry, bool> shows, GeoBounds? view, double scale)
    {
        var byId = new Dictionary<string, DatasetEntry>(StringComparer.Ordinal);
        foreach (var entry in _datasets.Entries)
            byId.TryAdd(entry.Id.Value, entry);

        // The stack is bottom first: walk it top first, so each section, group
        // and dataset list is in draw order and a group's rows come from its
        // topmost sub-layer (seven tiles share one legend).
        var sections = new Dictionary<string, SectionBuilder>(StringComparer.Ordinal);
        var order = new List<SectionBuilder>();
        for (var i = stack.Count - 1; i >= 0; i--)
        {
            var item = stack[i];
            byId.TryGetValue(item.SourceDatasetId, out var dataset);
            if (dataset is not null && !shows(dataset))
                continue; // hidden there by the user, so not drawn
            if (LegendOf(item) is not { } sub)
            {
                if (catalogueKeys && item.Item.Payload is VectorStackPayload vector && IsCatalogueProduct(vector))
                    AddCatalogueKey(item, vector, dataset, view, scale, sections, order);
                continue;
            }

            var spec = sub.Spec ?? dataset?.ProductSpec ?? string.Empty;
            var id = ProductLegends.SectionId(spec, sub.Key);
            if (!sections.TryGetValue(id, out var section))
            {
                section = new SectionBuilder(id, spec, SectionTitle(spec, sub), item.Plane);
                sections.Add(id, section);
                order.Add(section);
            }
            section.Add(item.SourceDatasetId, dataset, sub);
        }

        return [.. order.Select(section => Finish(section, view)).OfType<LegendSection>()];
    }

    private void AddCatalogueKey(
        LayerStackEntry item, VectorStackPayload vector, DatasetEntry? dataset, GeoBounds? view, double scale,
        Dictionary<string, SectionBuilder> sections, List<SectionBuilder> order)
    {
        var spec = vector.Result.Spec.Name ?? dataset?.ProductSpec ?? string.Empty;
        if (!sections.TryGetValue(spec, out var section))
        {
            section = new SectionBuilder(spec, spec, ProductTitle(spec) ?? spec, item.Plane) { Key = new CatalogueSymbolKey() };
            sections.Add(spec, section);
            order.Add(section);
        }
        else if (section.Key is null)
        {
            return; // the product's sub-layers carry their own legend
        }

        section.AddDataset(item.SourceDatasetId, dataset);
        section.Key.Add(vector, item.SuppressedFeatures, view, scale);
    }

    /// <summary>
    /// True for a product drawn from a portrayal catalogue's symbols with no
    /// legend of its own (S-101, S-57 through the S-101 catalogue, S-131…):
    /// its section lists the symbols drawn in view (D7).
    /// </summary>
    internal static bool IsCatalogueProduct(VectorStackPayload vector) =>
        vector.Result.SymbolProvider is not null && vector.Result.SymbolTitleProvider is not null;

    /// <summary>The display scale (1:N) at the view's centre, or NaN before the first view.</summary>
    private double ViewScale() => ScaleOf(_viewport?.Current);

    /// <summary>The display scale (1:N) at the centre of <paramref name="view"/>, or NaN for none.</summary>
    private static double ScaleOf(MapViewportSnapshot? view) =>
        view is not null
            ? LazyLoading.LazyCellGate.ScaleDenominator(view.MercatorResolution, (view.MinLatitude + view.MaxLatitude) / 2)
            : double.NaN;

    private LegendSection? Finish(SectionBuilder section, GeoBounds? view)
    {
        if (section.Key is { } key)
        {
            if (key.Count == 0)
                return null; // nothing of it drawn in view
            var (caption, group) = CatalogueGroup(section, key);
            section.SetCatalogue(caption, group);
            // "Show all in Chart reference" (D7, symbol dictionary R5): at the
            // product the datasets are portrayed with, so S-57 opens S-101.
            section.CatalogueSpec = section.Datasets.Select(d => d.Entry?.PortrayalSpec).FirstOrDefault(s => s is not null) ?? section.Spec;
            if (key.Count > group.Rows.Count)
                section.ChartReferenceSpec = section.CatalogueSpec;
        }
        else if (section.Groups.Any(g => g.Rows.Any(NamesCatalogueItem)))
        {
            // A catalogue product's own legend (symbol dictionary R9b, #1681):
            // rows that name a feature type, symbol, line style or fill are
            // terms in the product's Chart reference.
            section.CatalogueSpec = section.Datasets.Select(d => d.Entry?.PortrayalSpec).FirstOrDefault(s => s is not null) ?? section.Spec;
        }

        var datasets = section.Datasets;
        var source = datasets.Count == 1
            ? datasets[0].Entry?.DisplayName ?? datasets[0].Id
            : Strings.Legend_SourceCount.Format(datasets.Count);

        // A time-aware product draws when any dataset has data at the view
        // time; its summary is the topmost such dataset's, else the topmost's.
        var timed = datasets.Where(d => d.Entry?.LayerTime is not null).Select(d => d.Entry!.LayerTime!).ToArray();
        var drawing = timed.FirstOrDefault(t => !t.IsHidden);
        var timeState = timed.Length == 0 ? LegendTimeState.None
            : drawing is not null ? LegendTimeState.Data
            : LegendTimeState.NoData;
        // How its values were produced (#1505): the drawing dataset's, else the topmost that says.
        var kindOf = datasets.FirstOrDefault(d => drawing is not null && ReferenceEquals(d.Entry?.LayerTime, drawing) && d.Entry!.DataDynamicity is not null)?.Entry
            ?? datasets.FirstOrDefault(d => d.Entry?.DataDynamicity is not null)?.Entry;

        return new LegendSection
        {
            Id = section.Id,
            Spec = section.Spec,
            Title = section.Title,
            Source = source,
            DatasetIds = [.. datasets.Select(d => d.Id)],
            TimeSummary = (drawing ?? timed.FirstOrDefault()) is { } shown
                ? Strings.IsReadingEnglish ? shown.EnglishText ?? shown.Text : shown.Text
                : null,
            TimeState = timeState,
            DataDynamicity = kindOf?.DataDynamicity,
            IssueTime = kindOf?.IssueTime,
            IsInView = datasets.Any(d => IsInView(d.Entry, view)),
            IsExpanded = !_expanded.TryGetValue(section.Id, out var expanded) || expanded,
            Plane = section.Plane,
            Caption = section.Caption,
            ChartReferenceSpec = section.ChartReferenceSpec,
            CatalogueSpec = section.CatalogueSpec,
            Groups = [.. section.Groups],
        };
    }

    /// <summary>Whether a sub-layer legend row names a catalogue item, so it can be a Chart reference term.</summary>
    private static bool NamesCatalogueItem(LegendEntry row) => row switch
    {
        { FeatureType: { Length: > 0 } } => true,
        SymbolLegendEntry { SymbolName: { Length: > 0 } } => true,
        LineLegendEntry { LineStyleName: { Length: > 0 } } => true,
        FillLegendEntry { AreaFillName: { Length: > 0 } } => true,
        _ => false,
    };

    /// <summary>A catalogue product's key (D7): its most drawn symbols, and how many it draws in all.</summary>
    private static (string Caption, LegendGroup Group) CatalogueGroup(SectionBuilder section, CatalogueSymbolKey key)
    {
        var rows = key.Rows();
        var caption = key.Count > rows.Count
            ? Strings.Legend_CatalogueSome.Format(key.Count, rows.Count)
            : Strings.Legend_CatalogueAll;
        return (caption, new LegendGroup(CatalogueGroupKey, section.Title, rows));
    }

    /// <summary>The group key of a catalogue product's drawn symbols.</summary>
    internal const string CatalogueGroupKey = "catalogue.symbols";

    /// <summary>True when the dataset meets the view, or when the view or its footprint isn't known.</summary>
    private static bool IsInView(DatasetEntry? entry, GeoBounds? view) =>
        view is not { } bounds
        || entry is null
        || TimelineMapScope.FootprintOf(entry) is not { } footprint
        || footprint.Intersects(bounds);

    /// <summary>
    /// The section a sub-layer belongs to: its product, or for a weather grid
    /// (one spec for every field) the field (<see cref="ProductLegends.SectionId"/>).
    /// </summary>
    /// <param name="spec">The spec the dataset loads under.</param>
    /// <param name="layerKey">The sub-layer's key.</param>
    internal static string SectionId(string spec, string layerKey) => ProductLegends.SectionId(spec, layerKey);

    /// <summary>The section's name, localized: the product's ("Surface currents"), or a weather field's ("Wave height").</summary>
    /// <param name="spec">The spec the dataset loads under.</param>
    /// <param name="sub">The sub-layer's legend.</param>
    private static string SectionTitle(string spec, SubLayerLegend sub) =>
        ProductLegends.IsWeatherGrid(spec, sub.Key)
            ? LocalizedText.Of(sub.TitleText)
            : ProductTitle(spec) ?? spec;

    private static string? ProductTitle(string spec) => spec.ToUpperInvariant() switch
    {
        "S-101" => Strings.Legend_ProductS101,
        "S-57" => Strings.Legend_ProductS101,
        "S-102" => Strings.Legend_ProductS102,
        "S-104" => Strings.TimelinePanel_ProductS104,
        "S-111" => Strings.TimelinePanel_ProductS111,
        "S-122" => Strings.Legend_ProductS122,
        "S-124" => Strings.Legend_ProductS124,
        "S-129" => Strings.Legend_ProductS129,
        "S-411" => Strings.TimelinePanel_ProductS411,
        "S-412" => Strings.TimelinePanel_ProductS412,
        "S-413" => Strings.TimelinePanel_ProductS413,
        "TC" => Strings.TimelinePanel_GroupTropicalCyclones,
        "CODSUS" => Strings.TimelinePanel_GroupSurfaceAnalysis,
        "AML" => Strings.Legend_ProductAml,
        _ => null,
    };

    /// <summary>
    /// The id of the section a layer stack entry's legend is in, for the Layer
    /// stack's <b>Legend</b> link (D8); null when the entry carries no legend.
    /// </summary>
    /// <param name="item">The layer stack entry.</param>
    internal static string? SectionIdOf(LayerStackEntry item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return LegendOf(item) is { } sub ? ProductLegends.SectionId(sub.Spec ?? string.Empty, sub.Key) : null;
    }

    /// <summary>
    /// The id of the topmost section a loaded dataset draws in, for the
    /// Datasets row's <b>Show legend</b> (#1410, D3); null when the dataset
    /// draws no legend rows.
    /// </summary>
    /// <param name="datasetId">The dataset's session id (<see cref="DatasetEntry.Id"/>).</param>
    internal string? SectionIdOfDataset(string datasetId)
    {
        ArgumentException.ThrowIfNullOrEmpty(datasetId);
        foreach (var section in Sections)
        {
            if (section.DatasetIds.Contains(datasetId, StringComparer.Ordinal))
                return section.Id;
        }
        return null;
    }

    /// <summary>
    /// The section and row a picked feature is drawn with, for its key line in
    /// Object information and its <b>In legend</b> link (#1410, D3, D16); null
    /// when no row of the drawn legend matches it. Found from what the pick
    /// already has: its dataset, its feature reference and its values, against
    /// the sub-layers that dataset draws now.
    /// </summary>
    /// <remarks>
    /// A colour fill (S-102, a weather field) matches the band its value falls
    /// in, an arrow layer (S-111, currents) its speed band, and a vector layer
    /// that draws the feature its one row, or the row named by the feature's
    /// class or one of its values (a front's "Cold front").
    /// </remarks>
    /// <param name="hit">The picked feature.</param>
    /// <param name="latitude">Where it was picked, which selects an arrow layer's southern bands; null when unknown.</param>
    internal LegendRowMatch? FindRow(PickHit hit, double? latitude)
    {
        ArgumentNullException.ThrowIfNull(hit);
        if (hit.DatasetId is not { } datasetId)
            return null;
        var stack = _loader.CurrentStackEntries;
        for (var i = stack.Count - 1; i >= 0; i--)
        {
            var item = stack[i];
            if (!string.Equals(item.SourceDatasetId, datasetId, StringComparison.Ordinal)
                || LegendOf(item) is not { } sub)
            {
                continue;
            }

            var id = ProductLegends.SectionId(sub.Spec ?? hit.ProductSpec ?? string.Empty, sub.Key);
            if (Sections.FirstOrDefault(s => s.Id == id) is not { } section)
                continue;
            var rows = section.Groups
                .Where(g => g.Key == sub.Key)
                .SelectMany(g => g.Rows)
                .ToList();
            if (RowOf(item.Item.Payload, rows, hit, latitude) is { } row)
                return new LegendRowMatch(section, row);
        }
        return null;
    }

    /// <summary>
    /// What the renderer drew for a picked feature of a catalogue-portrayed
    /// product (S-101, an S-57 cell drawn with S-101's catalogue…): its point
    /// symbols, line styles, fills and text, read from the display lists of
    /// the stack entries its dataset draws now (symbol dictionary R10,
    /// #1679). Null when the feature's product isn't catalogue-portrayed, so
    /// its key line (<see cref="FindRow"/>) stands instead, or when nothing
    /// of it is drawn.
    /// </summary>
    /// <param name="hit">The picked feature.</param>
    internal PickDrawing? DrawnParts(PickHit hit)
    {
        ArgumentNullException.ThrowIfNull(hit);
        if (hit.DatasetId is not { } datasetId || string.IsNullOrEmpty(hit.FeatureRef))
            return null;
        var dataset = _datasets.Entries.FirstOrDefault(e => string.Equals(e.Id.Value, datasetId, StringComparison.Ordinal));
        if (dataset is not null && !_activeMap.Shows(dataset))
            return null;

        var scale = ViewScale();
        var parts = new List<PickDrawnPart>();
        SpecRef? spec = null;
        foreach (var item in _loader.CurrentStackEntries)
        {
            if (!string.Equals(item.SourceDatasetId, datasetId, StringComparison.Ordinal)
                || item.Item.Payload is not VectorStackPayload vector
                || !IsCatalogueProduct(vector))
            {
                continue;
            }

            var portrayedWith = dataset?.PortrayalSpec ?? vector.Result.Spec.Name;
            if (spec is null)
            {
                if (portrayedWith is null || !SpecName.TryNormalize(portrayedWith, out var name))
                    continue;
                spec = new SpecRef(name, default);
            }

            PickDrawnParts.Add(vector, spec.Value, hit.FeatureRef, item.SuppressedFeatures, scale, parts);
        }

        return spec is { } s && parts.Count > 0 ? new PickDrawing(s, PickDrawnParts.Ordered(parts)) : null;
    }

    // Transforms WGS-84 into a grid's CRS for a band row's tint (#1433).
    private static readonly ICrsTransformFactory CrsTransforms = new EncDotNet.S100.Crs.ProjNet.ProjNetCrsTransformFactory();

    /// <summary>
    /// The features a legend row describes that are drawn in the current map
    /// view (#1412, D19): what hovering the row rings, or for a ramp band the
    /// area it tints (#1433). Read from the stack's display lists and grids;
    /// nothing is portrayed again.
    /// </summary>
    /// <param name="sectionId">The row's section.</param>
    /// <param name="rowLabel">The row's label.</param>
    /// <param name="groupKey">The row's sub-layer key, or null for the first group with the label.</param>
    /// <param name="maxRings">The most features to ring.</param>
    /// <returns>Null when no section has that id.</returns>
    internal LegendFeatureFind? FindFeatures(string sectionId, string rowLabel, string? groupKey = null, int maxRings = LegendFeatureFinder.MaxRings)
    {
        ArgumentException.ThrowIfNullOrEmpty(sectionId);
        ArgumentNullException.ThrowIfNull(rowLabel);
        if (Sections.FirstOrDefault(s => string.Equals(s.Id, sectionId, StringComparison.Ordinal)) is not { } section)
            return null;

        var entries = new Dictionary<string, DatasetEntry>(StringComparer.Ordinal);
        foreach (var entry in _datasets.Entries)
            entries.TryAdd(entry.Id.Value, entry);
        // The snapshot leases the processors while their feature lists are read.
        using var snapshot = _loader.AcquireProcessors();
        var processors = new Dictionary<string, IDatasetProcessor>(StringComparer.Ordinal);
        foreach (var (entry, processor) in snapshot)
            processors.TryAdd(entry.Id.Value, processor);

        return LegendFeatureFinder.Find(
            section,
            rowLabel,
            groupKey,
            _loader.CurrentStackEntries,
            id => !entries.TryGetValue(id, out var e) || _activeMap.Shows(e),
            id => processors.GetValueOrDefault(id),
            TimelineMapScope.ViewOf(_viewport?.Current),
            ViewScale(),
            LegendTintView.Of(_viewport?.Current),
            CrsTransforms,
            maxRings);
    }

    /// <summary>
    /// What <paramref name="spec"/> draws in the view the sections were last
    /// built for (Chart reference's <b>In view</b>, symbol dictionary R5,
    /// #1638): the point symbols, as the catalogue key counts them (D7), the
    /// line styles and area fills by the same tests (#1653), and the feature
    /// classes. The view is taken on pan end, like the sections'
    /// (D5), so read it after <see cref="Changed"/>. Call on the UI thread.
    /// </summary>
    /// <param name="spec">The portrayal spec name (<c>S-101</c>), which an S-57 cell is drawn with too.</param>
    internal ChartReferenceDrawn DrawnInView(string spec)
    {
        ArgumentException.ThrowIfNullOrEmpty(spec);
        var symbols = new HashSet<string>(StringComparer.Ordinal);
        var lineStyles = new HashSet<string>(StringComparer.Ordinal);
        var areaFills = new HashSet<string>(StringComparer.Ordinal);
        var featureTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var scale = ViewScale();
        using var snapshot = _loader.AcquireProcessors();
        foreach (var (payload, suppressed, processor) in CatalogueLayers(spec, snapshot))
            LegendFeatureFinder.AddDrawn(payload, suppressed, processor, _view, scale, symbols, lineStyles, areaFills, featureTypes);
        return new ChartReferenceDrawn(symbols, lineStyles, areaFills, featureTypes);
    }

    /// <summary>
    /// The features a Chart reference row describes that are drawn in the
    /// current map view (hover to find, D19): read like
    /// <see cref="FindFeatures"/>, from the stack's display lists.
    /// </summary>
    /// <param name="target">The row.</param>
    /// <param name="maxRings">The most features to ring.</param>
    internal LegendFeatureFind FindReferenceFeatures(ChartReferenceTarget target, int maxRings = LegendFeatureFinder.MaxRings)
    {
        ArgumentNullException.ThrowIfNull(target);
        using var snapshot = _loader.AcquireProcessors();
        return LegendFeatureFinder.FindReference(
            target,
            [.. CatalogueLayers(target.Spec, snapshot)],
            TimelineMapScope.ViewOf(_viewport?.Current),
            ViewScale(),
            maxRings);
    }

    // A product's catalogue sub-layers that are drawn, top of the stack
    // first, with their processors. A dataset belongs to the product it is
    // portrayed with, so a maritime S-57 cell counts as S-101.
    private IEnumerable<(VectorStackPayload Payload, IReadOnlySet<string>? Suppressed, IDatasetProcessor? Processor)> CatalogueLayers(
        string spec, IEnumerable<KeyValuePair<DatasetEntry, IDatasetProcessor>> processors)
    {
        var entries = new Dictionary<string, DatasetEntry>(StringComparer.Ordinal);
        foreach (var entry in _datasets.Entries)
            entries.TryAdd(entry.Id.Value, entry);
        var byId = new Dictionary<string, IDatasetProcessor>(StringComparer.Ordinal);
        foreach (var (entry, processor) in processors)
            byId.TryAdd(entry.Id.Value, processor);

        var stack = _loader.CurrentStackEntries;
        for (var i = stack.Count - 1; i >= 0; i--)
        {
            var item = stack[i];
            if (item.Item.Payload is not VectorStackPayload vector || !IsCatalogueProduct(vector))
                continue;
            entries.TryGetValue(item.SourceDatasetId, out var dataset);
            if (dataset is not null && !_activeMap.Shows(dataset))
                continue;
            var portrayedWith = dataset?.PortrayalSpec ?? vector.Result.Spec.Name;
            if (!string.Equals(portrayedWith, spec, StringComparison.OrdinalIgnoreCase))
                continue;
            yield return (vector, item.SuppressedFeatures, byId.GetValueOrDefault(item.SourceDatasetId));
        }
    }

    // The row of a section group a picked feature is drawn with. A ramp's
    // band is matched by its index (LegendEntry.Band), not its text: the
    // legend may label a band with its range too, as S-102's depth legend
    // does ("Shallow water, 0–30 m"), where the scheme has the bare name
    // (#1697). A row without an index is matched by the band's label.
    private static LegendEntry? RowOf(object payload, IReadOnlyList<LegendEntry> rows, PickHit hit, double? latitude) => payload switch
    {
        CoverageStackPayload { SubLayer: GridCoverageSubLayer { Coverage.ColorScheme: { } scheme } } =>
            BandRow(rows, ValueOf(hit, scheme.FieldName), scheme.Bands, b => (b.MinValue, b.MaxValue, b.Label)),
        // South of the equator the arrows come from the southern list, at the
        // same indices as the legend's northern bands.
        CoverageStackPayload { SubLayer: ArrowCoverageSubLayer { Coverage.SymbolScheme: { } symbols } } =>
            BandRow(
                rows,
                ValueOf(hit, symbols.ValueFieldName),
                latitude < 0 && symbols.SouthernHemisphereBands is { } southern ? southern : symbols.Bands,
                b => (b.MinValue, b.MaxValue, b.Label)),
        VectorStackPayload vector => VectorRowLabel(vector.SubLayer, hit) is { } label
            ? rows.FirstOrDefault(r => string.Equals(r.Label, label, StringComparison.Ordinal))
            : null,
        _ => null,
    };

    // The row of the band a picked value falls in.
    private static LegendEntry? BandRow<TBand>(
        IReadOnlyList<LegendEntry> rows, float? value, IReadOnlyList<TBand> bands, Func<TBand, (float Min, float Max, string? Label)> range)
    {
        if (value is not { } v)
            return null;
        for (var i = 0; i < bands.Count; i++)
        {
            var (min, max, label) = range(bands[i]);
            if (v >= min && v < max)
                return RowOfBand(rows, i, label);
        }
        return null;
    }

    /// <summary>
    /// The legend row of a ramp's band: the row with the band's index
    /// (<see cref="LegendEntry.Band"/>), or for rows without one the row
    /// labelled as the band. Shared by a pick's key line (#1697) and the
    /// band a hovered row tints (<see cref="LegendBandTinter.BandIndex"/>, its inverse).
    /// </summary>
    /// <param name="rows">The sub-layer group's legend rows.</param>
    /// <param name="band">The band's index in its scheme, lowest first.</param>
    /// <param name="bandLabel">The band's label in its scheme.</param>
    internal static LegendEntry? RowOfBand(IReadOnlyList<LegendEntry> rows, int band, string? bandLabel)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.FirstOrDefault(r => r.Band == band)
            ?? (bandLabel is null ? null : rows.FirstOrDefault(r => r.Band is null && string.Equals(r.Label, bandLabel, StringComparison.Ordinal)));
    }

    // A vector layer's row for a feature it draws.
    private static string? VectorRowLabel(VectorSubLayer subLayer, PickHit hit)
    {
        if (subLayer.Legend is not { Count: > 0 } rows)
            return null;
        var drawn = subLayer.Instructions
            .Where(d => string.Equals(d.FeatureReference, hit.FeatureRef, StringComparison.Ordinal))
            .ToList();
        if (drawn.Count == 0)
            return null;
        // Products that don't report the geometry (the GML ones) show it by
        // what they draw: a fill is a surface, a lone line a curve.
        var geometry = hit.Geometry != Features.S100GeometryType.None ? hit.Geometry : DrawnShape.Of(drawn).Geometry;
        return VectorRowLabel(rows, new LegendFeatureFacts(geometry, hit.FeatureType, hit.FeatureTypeName));
    }

    /// <summary>
    /// A vector layer's row for a feature it draws, when the feature's
    /// geometry fits the row (a point a symbol, a curve a line, a surface a
    /// swatch, area or fill): the layer's only row, or the line or area row named
    /// like the feature's class ("Cold front"). A symbol row needs more than a
    /// name: a tropical cyclone names every part after the storm's class, so
    /// its forecast points would ring the wrong symbol. Shared by a pick's
    /// <b>In legend</b> row (#1410) and the features a hovered row rings (#1412).
    /// </summary>
    /// <param name="rows">The layer's legend rows.</param>
    /// <param name="feature">The feature's geometry and class.</param>
    internal static string? VectorRowLabel(IReadOnlyList<LegendEntry> rows, LegendFeatureFacts feature)
    {
        var fitting = rows.Where(r => Fits(LegendRows.KindOf(r), feature.Geometry)).ToList();
        if (rows.Count == 1)
            return fitting.Count == 1 ? fitting[0].Label : null;
        var named = fitting
            .Where(r => LegendRows.KindOf(r) != LegendRowKind.Symbol
                && (string.Equals(r.Label, feature.FeatureTypeName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(r.Label, feature.FeatureType, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        return named.Count == 1 ? named[0].Label : null;
    }

    private static bool Fits(LegendRowKind kind, Features.S100GeometryType geometry) => geometry switch
    {
        Features.S100GeometryType.Point => kind == LegendRowKind.Symbol,
        Features.S100GeometryType.Curve => kind == LegendRowKind.Line,
        Features.S100GeometryType.Surface => kind is LegendRowKind.Swatch or LegendRowKind.Area or LegendRowKind.Fill,
        _ => false,
    };

    // The picked value of a coverage field: the attribute named after it.
    private static float? ValueOf(PickHit hit, string fieldName)
    {
        foreach (var attribute in hit.Attributes)
        {
            if (string.Equals(attribute.Code, fieldName, StringComparison.Ordinal)
                && float.TryParse(attribute.RawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                && float.IsFinite(value))
            {
                return value;
            }
        }
        return null;
    }

    internal static SubLayerLegend? LegendOf(LayerStackEntry item) => item.Item.Payload switch
    {
        // Every coverage kind can carry rows (#1406): S-102 grids, S-104
        // isolines and stations, S-111 arrows and stations, weather fills.
        CoverageStackPayload coverage => SubLayerLegend.Of(coverage.SubLayer, coverage.Result.Spec.Name),
        VectorStackPayload vector => SubLayerLegend.Of(vector.SubLayer, vector.Result.Spec.Name),
        _ => null,
    };

    private void OnViewportChanged(object? sender, MapViewportSnapshot snapshot)
    {
        if (!_disposed)
            _post(OnPanEnded);
    }

    // Another map became active: list what it shows, in its view. The view
    // isn't a pan, so it's taken at once rather than after the pan-end wait.
    private void OnActiveMapChanged(object? sender, EventArgs e)
    {
        if (_disposed)
            return;
        _post(() =>
        {
            if (_disposed)
                return;
            _view = TimelineMapScope.ViewOf(_viewport?.Current);
            Invalidate();
        });
    }

    private void OnPanEnded()
    {
        if (_disposed)
            return;
        var view = TimelineMapScope.ViewOf(_viewport?.Current);
        if (view == _view)
            return;
        _view = view;
        Invalidate();
    }

    private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var entry in _subscribed)
                entry.PropertyChanged -= OnEntryChanged;
            _subscribed.Clear();
            foreach (var entry in _datasets.Entries)
                Subscribe(entry);
        }
        else
        {
            foreach (DatasetEntry entry in e.OldItems ?? Array.Empty<DatasetEntry>())
            {
                if (_subscribed.Remove(entry))
                    entry.PropertyChanged -= OnEntryChanged;
            }
            foreach (DatasetEntry entry in e.NewItems ?? Array.Empty<DatasetEntry>())
                Subscribe(entry);
        }
        Invalidate();
    }

    private void Subscribe(DatasetEntry entry)
    {
        if (_subscribed.Add(entry))
            entry.PropertyChanged += OnEntryChanged;
    }

    private void OnEntryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DatasetEntry.LayerTime)
            or nameof(DatasetEntry.MercatorExtent)
            or nameof(DatasetEntry.IsVisibleAnywhere))
        {
            Invalidate();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        foreach (var source in _sources)
            source.Changed -= OnSourceChanged;
        _sources.Clear();
        _loader.LayerStackChanged -= Invalidate;
        _datasets.Entries.CollectionChanged -= OnEntriesChanged;
        foreach (var entry in _subscribed)
            entry.PropertyChanged -= OnEntryChanged;
        _subscribed.Clear();
        if (_viewport is not null)
            _viewport.ViewportChanged -= OnViewportChanged;
        _activeMap.ActiveChanged -= OnActiveMapChanged;
    }

    private sealed record SectionDataset(string Id, DatasetEntry? Entry);

    private sealed class SectionBuilder(string id, string spec, string title, Interoperability.S98DisplayPlane plane)
    {
        private readonly LegendGroupSet _groups = new();
        private readonly HashSet<string> _datasetIds = new(StringComparer.Ordinal);

        public string Id { get; } = id;

        public string Spec { get; } = spec;

        public string Title { get; } = title;

        public Interoperability.S98DisplayPlane Plane { get; } = plane;

        // A catalogue product's key (D7) replaces the sub-layer groups.
        private LegendGroup? _catalogue;
        private string? _catalogueCaption;

        public IReadOnlyList<LegendGroup> Groups => _catalogue is { } catalogue ? [catalogue] : _groups.Groups;

        public string? Caption => _catalogue is not null ? _catalogueCaption
            : _groups.CaptionText is { } caption ? LocalizedText.Of(caption) : null;

        public List<SectionDataset> Datasets { get; } = [];

        /// <summary>The spec a catalogue key's Show all link opens Chart reference at, or null.</summary>
        public string? ChartReferenceSpec { get; set; }

        public string? CatalogueSpec { get; set; }

        /// <summary>A catalogue product's drawn-symbol counter (D7), or null for a product with its own legend.</summary>
        public CatalogueSymbolKey? Key { get; init; }

        public void AddDataset(string datasetId, DatasetEntry? entry)
        {
            if (_datasetIds.Add(datasetId))
                Datasets.Add(new SectionDataset(datasetId, entry));
        }

        public void SetCatalogue(string caption, LegendGroup group)
        {
            _catalogueCaption = caption;
            _catalogue = group;
        }

        public void Add(string datasetId, DatasetEntry? entry, SubLayerLegend sub)
        {
            AddDataset(datasetId, entry);
            _groups.Add(sub);
        }
    }
}
