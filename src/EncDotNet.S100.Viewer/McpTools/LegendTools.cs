using System.ComponentModel;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Depth;
using EncDotNet.S100.Viewer.Services.Legends;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Viewer.McpTools;

// Viewer-only tool that reads the legend service (#1403, docs/design/legends.md D12).

/// <summary>One row of a legend section.</summary>
[Description("One legend row: a glyph and its label.")]
internal sealed record LegendRowDto(
    [property: Description("What the glyph shows: 'swatch' (a colour band), 'area' (a swatch in an outline), 'symbol', 'line' or 'fill' (an area fill pattern).")] string Kind,
    [property: Description("The row's label, also its accessible name, e.g. \"0.5–1 m\" or \"Cold front\".")] string Label,
    [property: Description("A swatch or area row's colour as #RRGGBB in the current palette; null for a symbol or line row.")] string? Color);

/// <summary>The rows of one kind of sub-layer in a legend section.</summary>
[Description("The rows of one kind of sub-layer in a section, such as a tropical cyclone's track or an AML family.")]
internal sealed record LegendGroupDto(
    [property: Description("The sub-layer key, e.g. \"weather.tc.track\".")] string Key,
    [property: Description("The sub-layer's name, e.g. \"Tropical cyclone track\".")] string Title,
    [property: Description("The rows, in order.")] IReadOnlyList<LegendRowDto> Rows);

/// <summary>One product's legend.</summary>
[Description("The legend of one product or overlay. Several datasets of a product (seven S-102 tiles) make one section.")]
internal sealed record LegendSectionDto(
    [property: Description("The section id: the product spec (\"S-111\", \"AML\", \"TC\"), or for a weather grid field its sub-layer key (\"weather.wave.height\").")] string Id,
    [property: Description("The product chip: the spec the datasets load under (\"S-111\", \"GRIB2\").")] string Spec,
    [property: Description("The product's name, e.g. \"Surface currents\" or \"Wave height\".")] string Title,
    [property: Description("Where the rows come from: the dataset's name, or \"7 datasets\".")] string Source,
    [property: Description("The session ids of the datasets behind the section, top of the stack first.")] IReadOnlyList<string> Datasets,
    [property: Description("'none' for a product that doesn't vary with time, 'data' when it draws data at the view time, 'no_data' when none of its datasets has data then.")] string TimeState,
    [property: Description("What a time-aware product draws at the view time, as its Datasets row says it (\"08:00Z · T+20 h\", \"no data · last 18:00Z, 6 h earlier\"); null otherwise.")] string? Time,
    [property: Description("A one-line caption on the unit or rule; null for none.")] string? Caption,
    [property: Description("The Mariner settings the rows follow; null for none.")] string? MarinerSettings,
    [property: Description("Whether one of its datasets meets the map view (updated on pan end).")] bool InView,
    [property: Description("Whether the section shows its rows.")] bool Expanded,
    [property: Description("The rows, one group per kind of sub-layer, top of the stack first.")] IReadOnlyList<LegendGroupDto> Groups);

/// <summary>The chart cell at the view centre.</summary>
[Description("The chart cell at the view centre: the finest drawn cell whose coverage contains it, the topmost of peers.")]
internal sealed record PositionLegendCellDto(
    [property: Description("The dataset's session id.")] string DatasetId,
    [property: Description("The cell's name, as the Datasets panel shows it.")] string Name,
    [property: Description("The product it loads under, e.g. \"S-101\" or \"S-57\".")] string Spec,
    [property: Description("The edition number; null when the cell declares none.")] int? Edition,
    [property: Description("The last update applied (0 for none); null with no edition.")] int? Update,
    [property: Description("The issue date (S-57 ISDT, S-101 reference date) as yyyy-MM-dd; null when not declared.")] string? IssueDate,
    [property: Description("The compilation scale denominator: S-57 DSPM CSCL, or for S-101 the DataCoverage maximumDisplayScale; null when not declared.")] int? CompilationScale);

/// <summary>The S-98 position legend: the Legend tab's fixed first row (D17).</summary>
[Description("The S-98 position legend at the view centre (Legend tab's first row): units, datum, safety contour, then the cell there.")]
internal sealed record PositionLegendDto(
    [property: Description("The view centre latitude; null before the map has a view.")] double? Latitude,
    [property: Description("The view centre longitude (-180..180); null before the map has a view.")] double? Longitude,
    [property: Description("The display scale denominator at the centre, as the status bar computes it, rounded; null before the map has a view.")] double? DisplayScale,
    [property: Description("The Mariner depth unit: Metres, Feet, FathomsFeet or Fathoms.")] string DepthUnit,
    [property: Description("The Mariner safety contour in metres.")] double SafetyContourMetres,
    [property: Description("The S-100 vertical datum code at the centre: the cell's SoundingDatum, or with no cell the one datum every depth source in view shares; null when not declared or not known.")] int? DatumCode,
    [property: Description("The datum's name as the row shows it, \"Datum not declared\", or null when the row shows no datum.")] string? Datum,
    [property: Description("The cell at the view centre; omitted over no chart (the row says \"No chart at the view centre\").")] PositionLegendCellDto? Cell,
    [property: Description("How many times finer the display is than the cell's compilation scale; null when not overscaled.")] double? OverscaleFactor,
    [property: Description("The row's two lines as drawn.")] IReadOnlyList<string> Lines);

/// <summary>What the legend shows.</summary>
[Description("The viewer's legends: one section per product drawn, in draw order, top first.")]
internal sealed record LegendDto(
    [property: Description("Whether the right dock's Legend tab is showing.")] bool TabShown,
    [property: Description("The palette the rows are in: Day, Dusk or Night.")] string Palette,
    [property: Description("The S-98 position legend at the view centre, the tab's fixed first row (updated on pan end).")] PositionLegendDto Position,
    [property: Description("The sections, in draw order, top first: only those in the map view unless all was asked for.")] IReadOnlyList<LegendSectionDto> Sections,
    [property: Description("How many loaded products with a legend are not in the map view.")] int NotInViewCount);

/// <summary>Reads the legend (MCP <c>get_legend</c>); headless, it reads the service, not the view.</summary>
internal sealed class GetLegendTool
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "get_legend";

    private readonly LegendService _service;
    private readonly PositionLegendService _position;
    private readonly DepthBasisService _depthBasis;
    private readonly MapViews _maps;
    private readonly IRouteEditInvoker _invoker;

    /// <summary>Creates the tool.</summary>
    /// <param name="service">The Legend, which follows the active map.</param>
    /// <param name="position">The position row (DEPTHS), which follows the active map.</param>
    /// <param name="depthBasis">The depth basis, for another map's datum when no cell is at its centre.</param>
    /// <param name="maps">The window's maps, for the map argument.</param>
    /// <param name="invoker">Runs work on the UI thread.</param>
    public GetLegendTool(LegendService service, PositionLegendService position, DepthBasisService depthBasis, MapViews maps, IRouteEditInvoker invoker)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(position);
        ArgumentNullException.ThrowIfNull(depthBasis);
        ArgumentNullException.ThrowIfNull(maps);
        ArgumentNullException.ThrowIfNull(invoker);
        _service = service;
        _position = position;
        _depthBasis = depthBasis;
        _maps = maps;
        _invoker = invoker;
    }

    /// <summary>Takes the current view, rebuilds the sections and the position row on the UI thread and returns them.</summary>
    /// <param name="all">True for every loaded product with a legend; false (default) for those in view.</param>
    /// <param name="map">
    /// The map to read, an id from <c>list_maps</c>; null for the active map,
    /// which the Legend tab follows (split map step 2 §2.7).
    /// </param>
    /// <param name="ct">Cancels the call.</param>
    public async Task<ToolResult<LegendDto>> InvokeAsync(bool all = false, string? map = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (ViewerMapTargets.TryResolve(_maps, map, out var other) is { } error)
            return ToolResult<LegendDto>.Err(error);
        if (other is not null)
            return ToolResult<LegendDto>.Ok(await ReadAsync(other, all, ct).ConfigureAwait(false));

        var position = await _invoker.InvokeAsync(() =>
        {
            _service.Refresh();
            return _position.RefreshAsync();
        }).ConfigureAwait(false);
        await position.WaitAsync(ct).ConfigureAwait(false);
        var dto = await _invoker.InvokeAsync(() => ReadDto(_service, _position.Current, all)).ConfigureAwait(false);
        return ToolResult<LegendDto>.Ok(dto);
    }

    /// <summary>Builds the legend of a map that isn't active, from its own view and datasets.</summary>
    private async Task<LegendDto> ReadAsync(IMapViewCapabilities view, bool all, CancellationToken ct)
    {
        var read = await _invoker.InvokeAsync(() =>
        {
            var viewport = view.Viewport.Current;
            var sections = Strings.InEnglish(() => _service.SectionsFor(view.Id, view.DatasetSession.GetLayerStackEntries(), viewport));
            var position = _position.ReadAsync(view.Id, viewport, _depthBasis.EvaluateFor(view.Id, viewport));
            return (sections, position);
        }).ConfigureAwait(false);
        var legend = await read.position.WaitAsync(ct).ConfigureAwait(false);
        return await _invoker.InvokeAsync(() => ToDto(_service, read.sections, legend, all)).ConfigureAwait(false);
    }

    /// <summary>The wire shape of the service's state, in English.</summary>
    internal static LegendDto ReadDto(LegendService service, PositionLegend position, bool all)
    {
        ArgumentNullException.ThrowIfNull(service);
        return ToDto(service, Strings.InEnglish(service.ReadSections), position, all);
    }

    /// <summary>The wire shape of the service's state over <paramref name="sections"/>.</summary>
    internal static LegendDto ToDto(LegendService service, IReadOnlyList<LegendSection> sections, PositionLegend position, bool all)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(position);
        return new LegendDto(
            service.IsTabShown,
            service.Palette.ToString(),
            Strings.InEnglish(() => Position(position)),
            [.. sections.Where(s => all || s.IsInView).Select(Section)],
            sections.Count(s => !s.IsInView));
    }

    /// <summary>The wire shape of the position row.</summary>
    internal static PositionLegendDto Position(PositionLegend legend)
    {
        ArgumentNullException.ThrowIfNull(legend);
        return new PositionLegendDto(
            legend.Latitude is double lat ? Math.Round(lat, 6) : null,
            legend.Longitude is double lon ? Math.Round(lon, 6) : null,
            legend.DisplayScale is double scale ? Math.Round(scale) : null,
            legend.DepthUnit.ToString(),
            legend.SafetyContourMetres,
            legend.DatumCode,
            legend.HasDatum ? PositionLegendText.Datum(legend.DatumCode) : null,
            legend.Cell is { } cell
                ? new PositionLegendCellDto(
                    cell.DatasetId,
                    cell.Name,
                    cell.Spec,
                    cell.Edition?.Number,
                    cell.Edition?.Update,
                    cell.Edition?.IssueDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    cell.CompilationScale)
                : null,
            legend.OverscaleFactor is double factor ? Math.Round(factor, 2) : null,
            [PositionLegendText.SettingsLine(legend), PositionLegendText.CellLine(legend)]);
    }

    private static LegendSectionDto Section(LegendSection section) => new(
        section.Id,
        section.Spec,
        section.Title,
        section.Source,
        section.DatasetIds,
        section.TimeState switch
        {
            LegendTimeState.Data => "data",
            LegendTimeState.NoData => "no_data",
            _ => "none",
        },
        section.TimeSummary,
        section.Caption,
        section.MarinerSettings,
        section.IsInView,
        section.IsExpanded,
        [.. section.Groups.Select(g => new LegendGroupDto(g.Key, g.Title, [.. g.Rows.Select(Row)]))]);

    private static LegendRowDto Row(LegendEntry entry) => new(
        LegendRows.KindOf(entry) switch
        {
            LegendRowKind.Swatch => "swatch",
            LegendRowKind.Area => "area",
            LegendRowKind.Symbol => "symbol",
            LegendRowKind.Fill => "fill",
            _ => "line",
        },
        entry.Label,
        entry is SwatchLegendEntry swatch ? swatch.Color : null);
}

/// <summary>Request payload for <see cref="SetLegendTool"/>.</summary>
/// <param name="Open">True shows the Legend tab, false closes it; null leaves it.</param>
/// <param name="InView">True for the tab's In view scope, false for All loaded; null leaves it.</param>
/// <param name="Section">The section id to expand or collapse (and, with <paramref name="Open"/> true, scroll to).</param>
/// <param name="Expanded">True expands <paramref name="Section"/>, false collapses it; null leaves it.</param>
/// <param name="FindRow">The label of a row in <paramref name="Section"/> to ring on the map now, "" to clear the rings; null leaves them.</param>
[Description("What set_legend changes; omitted fields are left as they are.")]
internal sealed record SetLegendRequest(
    [property: Description("True shows the Legend tab, false closes it.")] bool? Open = null,
    [property: Description("True for the tab's In view scope, false for All loaded.")] bool? InView = null,
    [property: Description("The section id to expand or collapse, and with open: true to scroll to.")] string? Section = null,
    [property: Description("True expands the section, false collapses it.")] bool? Expanded = null,
    [property: Description("A row label in the section to ring its features in the map view, as hovering the row does; \"\" clears the rings.")] string? FindRow = null);

/// <summary>One feature ringed by hover to find.</summary>
[Description("One ringed feature: its geometry kind and the centre of its bounds.")]
internal sealed record LegendFindRingDto(
    [property: Description("'point', 'curve' or 'area'.")] string Geometry,
    [property: Description("Latitude of the centre of the ring's bounds.")] double Latitude,
    [property: Description("Longitude of the centre of the ring's bounds.")] double Longitude);

/// <summary>The area a band row tints (#1433).</summary>
[Description("The area of a colour or arrow ramp band tinted in the map view: the cells of the drawn grids whose value is in the band.")]
internal sealed record LegendFindTintDto(
    [property: Description("The share of the map view tinted, in percent.")] double ViewPercent,
    [property: Description("The tinted area on the ground, in square kilometres (to the tint mask's resolution).")] double AreaSquareKilometres,
    [property: Description("South edge of the tinted area; null when nothing is tinted.")] double? South,
    [property: Description("West edge of the tinted area; null when nothing is tinted.")] double? West,
    [property: Description("North edge of the tinted area; null when nothing is tinted.")] double? North,
    [property: Description("East edge of the tinted area (less than west across the antimeridian); null when nothing is tinted.")] double? East,
    [property: Description("Tint mask columns over the view (a cell is a few screen pixels).")] int MaskWidth,
    [property: Description("Tint mask rows over the view.")] int MaskHeight)
{
    /// <summary>The DTO of a tint.</summary>
    public static LegendFindTintDto From(LegendBandTint tint)
    {
        ArgumentNullException.ThrowIfNull(tint);
        var b = tint.Bounds;
        return new LegendFindTintDto(
            Math.Round(tint.ViewFraction * 100, 2),
            Math.Round(tint.AreaSquareKilometres, 3),
            b?.South, b?.West, b?.North, b?.East,
            tint.Width, tint.Height);
    }
}

/// <summary>What hover to find rings now (D19, #1412).</summary>
[Description("The features a hovered (or set_legend findRow) Legend row rings on the map.")]
internal sealed record LegendFindDto(
    [property: Description("The row's section id.")] string Section,
    [property: Description("The row's label.")] string Row,
    [property: Description("'features' when the row's drawn features are ringed; 'band' for a band of a colour or arrow ramp (S-102 depths, a weather field, S-111 speeds), whose area in view is tinted ('tint'); 'none' when no drawn sub-layer has the row.")] string Kind,
    [property: Description("How many drawn features in the map view match the row; for a band, how many coverage layers tint part of the view.")] int Matched,
    [property: Description("How many are ringed: at most 100, top of the stack first; 0 for a band.")] int Ringed,
    [property: Description("The rings (an area of several parts gives one per part).")] IReadOnlyList<LegendFindRingDto> Rings,
    [property: Description("For a band, the area tinted in the map view; null otherwise.")] LegendFindTintDto? Tint = null)
{
    /// <summary>The DTO of a find.</summary>
    public static LegendFindDto From(LegendFeatureFind find)
    {
        ArgumentNullException.ThrowIfNull(find);
        return new LegendFindDto(
            find.SectionId,
            find.RowLabel,
            find.Kind switch
            {
                LegendFindKind.Features => "features",
                LegendFindKind.Band => "band",
                _ => "none",
            },
            find.MatchCount,
            find.RingedCount,
            [.. find.Rings.Select(Ring)],
            find.Tint is { } tint ? LegendFindTintDto.From(tint) : null);
    }

    private static LegendFindRingDto Ring(Tools.PickHighlightGeometry ring)
    {
        var (kind, positions) =
            ring.ExteriorRing.Count > 0 ? ("area", ring.ExteriorRing)
            : ring.Curves.Count > 0 ? ("curve", ring.Curves.SelectMany(c => c).ToList())
            : ("point", (IReadOnlyList<EncDotNet.S100.DataModel.GeoPosition>)ring.Points);
        var bounds = EncDotNet.S100.Collections.GeoBounds.FromPositions(positions);
        return bounds is { } b
            ? new LegendFindRingDto(kind, (b.South + b.North) / 2, b.CrossesAntimeridian ? EncDotNet.S100.Collections.GeoBounds.NormalizeLongitude(b.West + (b.LongitudeSpan / 2)) : (b.West + b.East) / 2)
            : new LegendFindRingDto(kind, double.NaN, double.NaN);
    }
}

/// <summary>What <see cref="SetLegendTool"/> leaves.</summary>
[Description("The legend after set_legend: the tab's scope and what get_legend returns for it.")]
internal sealed record SetLegendResult(
    [property: Description("The Legend tab's scope: 'in_view' or 'all_loaded'.")] string Scope,
    [property: Description("The legend as get_legend returns it, listing the sections the tab's scope shows.")] LegendDto Legend,
    [property: Description("What hover to find rings on the map now (a hovered row's, or findRow's); null when nothing is ringed. Call set_legend with no arguments to read it.")] LegendFindDto? Find);

/// <summary>
/// Changes the Legend tab (MCP <c>set_legend</c>, legends design note D12):
/// opens or closes it, sets In view or All loaded, expands or collapses a
/// section, and rings a row's features as hovering it does (#1412). Replaces
/// <c>set_map_legend</c> (#1408).
/// </summary>
internal sealed class SetLegendTool
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "set_legend";

    private readonly LegendService _service;
    private readonly PositionLegendService _position;
    private readonly ViewModels.Legends.LegendViewModel _tab;
    private readonly Services.IViewerUiControllerAccessor _ui;
    private readonly IRouteEditInvoker _invoker;
    private readonly LegendFindService _find;

    public SetLegendTool(LegendService service, PositionLegendService position, ViewModels.Legends.LegendViewModel tab, Services.IViewerUiControllerAccessor ui, IRouteEditInvoker invoker, LegendFindService find)
    {
        ArgumentNullException.ThrowIfNull(find);
        _find = find;
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(position);
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(invoker);
        _service = service;
        _position = position;
        _tab = tab;
        _ui = ui;
        _invoker = invoker;
    }

    /// <summary>
    /// Applies the request: the section's expanded state and the scope first,
    /// then the tab (opening at the section when one is named and not
    /// collapsed).
    /// </summary>
    public async Task<ToolResult<SetLegendResult>> InvokeAsync(SetLegendRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        var section = request.Section?.Trim();
        if (section is { Length: 0 })
            section = null;
        if (request.Expanded is not null && section is null)
            return ToolResult<SetLegendResult>.Err(new InvalidArgument("section", "expanded needs the section id to expand or collapse"));
        if (request.FindRow is { Length: > 0 } && section is null)
            return ToolResult<SetLegendResult>.Err(new InvalidArgument("section", "findRow needs the section id the row is in"));

        var known = await _invoker.InvokeAsync(() =>
        {
            _service.Refresh();
            if (section is not null && !_service.Sections.Any(s => string.Equals(s.Id, section, StringComparison.Ordinal)))
                return false;
            if (section is not null && request.Expanded is { } expanded)
            {
                _service.SetExpanded(section, expanded);
                _service.Refresh();
            }

            if (request.InView is { } inView)
                _tab.IsAllLoaded = !inView;
            if (request.FindRow is { Length: 0 })
                _find.Leave();
            return true;
        }).ConfigureAwait(false);
        if (!known)
        {
            return ToolResult<SetLegendResult>.Err(new InvalidArgument(
                "section", $"no legend section '{section}' is loaded; call get_legend with all: true for the ids"));
        }

        if (request.Open is { } open)
        {
            if (_ui.Current is not { } controller)
                return ToolResult<SetLegendResult>.Err(new UiNotReady("the viewer's UI controller has not been initialised yet"));
            var outcome = await controller.SetPanelVisibilityAsync(ViewModels.ShellLayoutViewModel.LegendTabId, open, ct).ConfigureAwait(false);
            if (open && !outcome.Available)
                return ToolResult<SetLegendResult>.Err(new PanelUnavailable(ViewModels.ShellLayoutViewModel.LegendTabId));
        }

        var position = await _invoker.InvokeAsync(() =>
        {
            if (request.Open == true && section is not null && request.Expanded != false)
                _tab.ShowSection(section);
            _service.Refresh();
            return _position.RefreshAsync();
        }).ConfigureAwait(false);
        await position.WaitAsync(ct).ConfigureAwait(false);
        if (request.FindRow is { Length: > 0 } row)
        {
            var rowKnown = await _invoker.InvokeAsync(() =>
                ShownLabel(section!, row) is { } shown && _find.FindNow(section!, shown) is not null).ConfigureAwait(false);
            if (!rowKnown)
            {
                return ToolResult<SetLegendResult>.Err(new InvalidArgument(
                    "findRow", $"section '{section}' has no row '{row}'; call get_legend for its rows"));
            }
        }
        var result = await _invoker.InvokeAsync(() => new SetLegendResult(
            _tab.IsAllLoaded ? "all_loaded" : "in_view",
            GetLegendTool.ReadDto(_service, _position.Current, _tab.IsAllLoaded),
            _find.Current is { } found ? LegendFindDto.From(found) with { Row = EnglishLabel(found.SectionId, found.RowLabel) } : null)).ConfigureAwait(false);
        return ToolResult<SetLegendResult>.Ok(result);
    }

    /// <summary>The label a section shows for a row named in English (as the tools list it) or as shown; null without such a row.</summary>
    private string? ShownLabel(string sectionId, string label)
    {
        var (shown, english) = Labels(sectionId);
        var index = Array.IndexOf(english, label);
        return index >= 0 && index < shown.Length ? shown[index]
            : Array.IndexOf(shown, label) >= 0 ? label : null;
    }

    private string EnglishLabel(string sectionId, string shownLabel)
    {
        var (shown, english) = Labels(sectionId);
        var index = Array.IndexOf(shown, shownLabel);
        return index >= 0 && index < english.Length ? english[index] : shownLabel;
    }

    // The same rows in the same order, as shown and in English.
    private (string[] Shown, string[] English) Labels(string sectionId)
    {
        return (Of(_service.Sections), Strings.InEnglish(() => Of(_service.ReadSections())));

        string[] Of(IReadOnlyList<LegendSection> sections) =>
            [.. sections.Where(s => string.Equals(s.Id, sectionId, StringComparison.Ordinal)).SelectMany(s => s.Rows).Select(r => r.Label)];
    }
}

/// <summary>Wraps the legend tools as MCP server tools.</summary>
internal static class LegendMcpAdapter
{
    /// <summary>Creates <c>get_legend</c>.</summary>
    public static McpServerTool Create(GetLegendTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("True to list every loaded product with a legend, in view or not (the Legend tab's All loaded); false or omitted for those in the map view.")] bool all = false,
            [Description("The map to read, an id from list_maps such as 'map-2'; omit for the active map, which the Legend tab follows.")] string? map = null,
            CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(all, map, ct));
        return McpServerTool.Create(del, new McpServerToolCreateOptions
        {
            Name = GetLegendTool.Name,
            Description =
                "Reads the live viewer's legends: one section per product or overlay drawn (several datasets of a product, "
                + "such as seven S-102 tiles, make one section; each weather grid field is its own section), in draw order, "
                + "top first. Each section gives its id, spec, title, source, datasets, whether it is in the map view, whether "
                + "it is expanded, its time state at the view time ('none', 'data' or 'no_data') with the Datasets row's time "
                + "text, and its rows (kind, label, colour) in groups per sub-layer, in the current palette. By default only "
                + "sections in view; all: true lists every loaded one. Also returns whether the Legend tab is shown and how "
                + "many loaded products are out of view, and the S-98 position legend at the view centre (the tab's fixed first "
                + "row): depth unit, datum, safety contour, and the finest chart cell covering the centre with its edition, "
                + "compilation scale, the display scale and any overscale; cell is omitted over no chart. The Legend follows "
                + "the active map: what it draws and its view. With the map split, 'map' reads another map's legend, from "
                + "the datasets it draws and its view, without making it active; an unknown map fails with map_not_found. "
                + "Read-only; viewer-injected tool.",
            SerializerOptions = McpAdapterShared.Options,
        });
    }

    /// <summary>Creates <c>set_legend</c>.</summary>
    public static McpServerTool Create(SetLegendTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("True to show the right dock's Legend tab (opening the dock), false to close it (the dock goes back to the tab it showed before, or closes); omit to leave it.")] bool? open = null,
            [Description("True for the tab's In view scope (products in the map view), false for All loaded; omit to leave it.")] bool? inView = null,
            [Description("A section id from get_legend (\"RouteCheck\", \"S-111\", \"weather.wave.height\") to expand or collapse; with open: true the tab also scrolls to it, switching to All loaded or clearing the filter if they hide it.")] string? section = null,
            [Description("True to expand the section, false to collapse it (remembered per section); needs section.")] bool? expanded = null,
            [Description("A row label in the section (from get_legend) to ring its features drawn in the map view now, as hovering the row in the Legend tab does; \"\" clears the rings. Needs section.")] string? findRow = null,
            CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(new SetLegendRequest(open, inView, section, expanded, findRow), ct));
        return McpServerTool.Create(del, new McpServerToolCreateOptions
        {
            Name = SetLegendTool.Name,
            Description =
                "Changes the live viewer's Legend tab: opens or closes it, sets In view or All loaded, expands or "
                + "collapses a section, and rings a row's features on the map (findRow, as hovering the row does: up to 100 "
                + "features drawn in the map view; a band of a colour or arrow ramp reports kind 'band' and tints the band's area in "
                + "view instead, reported in find.tint; "
                + "the rings and tint clear when the map moves). Every argument is optional; omitted ones are left as they are; with "
                + "none it just reads the state, including what is ringed now. While the tab is "
                + "shown the Check route map card hides (and the map's legend reserve drops to 0); the card shows the "
                + "same 'RouteCheck' section while Check route is on. Returns the tab's scope and what get_legend returns "
                + "for it, and what is ringed ('find'). Replaces set_map_legend. Viewer-injected tool — mutates live state.",
            SerializerOptions = McpAdapterShared.Options,
        });
    }
}
