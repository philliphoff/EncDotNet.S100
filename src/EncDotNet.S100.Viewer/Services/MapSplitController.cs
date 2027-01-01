using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>One map of the window, as <c>list_maps</c> reports it (split map D28).</summary>
/// <param name="Id">The map's opaque, stable id, such as <c>map-2</c>.</param>
/// <param name="Label">Its label from the layout: "Map 1", "Map 2" in reading order.</param>
/// <param name="Name">The name the user gave it (D19), or <see langword="null"/>.</param>
/// <param name="Active">Whether it's the active map (D4).</param>
/// <param name="Folded">Whether its pane is folded to a strip (D17).</param>
/// <param name="Viewport">What it shows, or <see langword="null"/> before it's laid out.</param>
/// <param name="Datasets">What of the Datasets list it draws (split map step 2 §2.7).</param>
/// <param name="Time">The time it draws at (UTC), or <see langword="null"/> without a view time (split map step 3 §2.10).</param>
/// <param name="Live">Whether its time follows now.</param>
/// <param name="LiveOffset">While <paramref name="Live"/>, how far from now it is; zero while pinned.</param>
internal sealed record MapPaneState(
    string Id,
    string Label,
    string? Name,
    bool Active,
    bool Folded,
    MapViewportSnapshot? Viewport,
    MapDatasetsState Datasets,
    DateTime? Time,
    bool Live,
    TimeSpan LiveOffset);

/// <summary>What of the Datasets list a map draws (split map step 2 §2.7, D28).</summary>
/// <param name="Shown">How many datasets are visible in it, as its header's count says.</param>
/// <param name="Total">How many datasets the Datasets list holds.</param>
/// <param name="Hidden">The ids of the datasets hidden in it, in Datasets-list order.</param>
internal sealed record MapDatasetsState(int Shown, int Total, IReadOnlyList<string> Hidden);

/// <summary>The window's maps (split map D28).</summary>
/// <param name="Split">Whether the map is split into more than one pane.</param>
/// <param name="Linked">Whether the panes' views are linked (D13).</param>
/// <param name="Active">The active map's id, or <see langword="null"/> before the first map opens.</param>
/// <param name="Maps">The maps, in reading order (left to right).</param>
/// <param name="TimeLinked">Whether the maps' times are linked (split map step 3 §2.3).</param>
internal sealed record MapSplitState(
    bool Split,
    bool Linked,
    string? Active,
    IReadOnlyList<MapPaneState> Maps,
    bool TimeLinked);

/// <summary>Whether a map shows a picked feature, and why not (split map D10, D28).</summary>
/// <param name="Map">The map's id.</param>
/// <param name="Shown">Whether the map shows the feature at the pick now.</param>
/// <param name="Reason">
/// Why it doesn't: <c>dataset_hidden</c> (the map doesn't draw the feature's
/// dataset), <c>not_at_time</c> (the feature doesn't exist at the map's time;
/// step 3) or <c>out_of_view</c> (the point is outside the map's view, or the
/// pane is folded). <see langword="null"/> when shown.
/// </param>
internal sealed record MapShownIn(string Map, bool Shown, string? Reason);

/// <summary>
/// The maps a move of one map moves (#1762): the map itself and, while the
/// views are linked (D13), the others, which follow it through the viewport
/// link.
/// </summary>
/// <param name="Map">The id of the map the move acts on.</param>
/// <param name="Linked">The ids of the other maps that move with it, in the order the maps were added; empty when unlinked.</param>
internal sealed record MapMoveTargets(string Map, IReadOnlyList<string> Linked);

/// <summary>
/// Drives the window's split for MCP (split map D28, #1735): lists the maps,
/// opens and closes the split, makes a map active, links the views and names
/// a pane, and says which maps draw a dataset (step 2 §2.7, #1773). The
/// async calls run on the UI thread through the invoker it was given; the
/// others are for callers already on it.
/// </summary>
internal sealed class MapSplitController
{
    /// <summary>The reason a map doesn't draw the feature's dataset.</summary>
    public const string DatasetHidden = "dataset_hidden";

    /// <summary>
    /// The reason the feature isn't drawn at the map's time (step 3 §2.8): an
    /// S-124 part not in force then, or a dataset with no sample then.
    /// </summary>
    public const string NotAtTime = "not_at_time";

    /// <summary>The reason the pick is outside the map's view, or its pane is folded.</summary>
    public const string OutOfView = "out_of_view";

    private readonly MapSplitViewModel _split;
    private readonly MapViews _views;
    private readonly DatasetsViewModel _datasets;
    private readonly MapTimes _times;
    private readonly Func<Action, Task> _invoke;

    /// <summary>Creates the controller.</summary>
    /// <param name="split">The window's split.</param>
    /// <param name="views">The window's maps.</param>
    /// <param name="datasets">The Datasets list, whose rows say which maps draw them.</param>
    /// <param name="times">Each map's time (split map step 3).</param>
    /// <param name="invoke">Runs an action on the UI thread.</param>
    public MapSplitController(MapSplitViewModel split, MapViews views, DatasetsViewModel datasets, MapTimes times, Func<Action, Task> invoke)
    {
        ArgumentNullException.ThrowIfNull(split);
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(datasets);
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(invoke);
        _split = split;
        _views = views;
        _datasets = datasets;
        _times = times;
        _invoke = invoke;
    }

    /// <summary>Reads the maps.</summary>
    /// <returns>The window's maps.</returns>
    public Task<MapSplitState> GetStateAsync() => RunAsync(State);

    /// <summary>
    /// Opens the split (a new pane at the active map's view, which becomes
    /// active; D2) or closes it (keeping the active map; D3). Opening an
    /// already split map, or closing one that isn't, changes nothing.
    /// </summary>
    /// <param name="open">True to open the split, false to close it.</param>
    /// <returns>The window's maps afterwards.</returns>
    public Task<MapSplitState> SetSplitAsync(bool open) => RunAsync(() =>
    {
        if (open && !_split.IsSplit)
            _split.OpenSplit();
        else if (!open && _split.IsSplit)
            _split.CloseSplit();
        return State();
    });

    /// <summary>Makes a map active, as a click in it does (D4).</summary>
    /// <param name="map">The map's id.</param>
    /// <returns>The window's maps afterwards, or <see cref="MapNotFound"/>.</returns>
    public Task<ToolResult<MapSplitState>> SetActiveAsync(string map) => RunAsync(() =>
    {
        if (FindPane(map) is not { } pane)
            return ToolResult<MapSplitState>.Err(NotFound(map));
        _split.Activate(pane.Id);
        return ToolResult<MapSplitState>.Ok(State());
    });

    /// <summary>Links or unlinks the panes' views (D13, D14). Linking needs a split.</summary>
    /// <param name="linked">True to link.</param>
    /// <returns>The window's maps afterwards, or <see cref="InvalidArgument"/> when linking one map.</returns>
    public Task<ToolResult<MapSplitState>> SetLinkedAsync(bool linked) => RunAsync(() =>
    {
        if (linked && !_split.IsSplit)
        {
            return ToolResult<MapSplitState>.Err(new InvalidArgument(
                "linked", "there is one map, so nothing to link; open the split with set_split_map first"));
        }

        _split.IsLinked = linked;
        return ToolResult<MapSplitState>.Ok(State());
    });

    /// <summary>Names a pane (D19); a blank name goes back to its number.</summary>
    /// <param name="map">The map's id.</param>
    /// <param name="name">The name, or <see langword="null"/> or blank for none.</param>
    /// <returns>The window's maps afterwards, or <see cref="MapNotFound"/>.</returns>
    public Task<ToolResult<MapSplitState>> SetNameAsync(string map, string? name) => RunAsync(() =>
    {
        if (FindPane(map) is not { } pane)
            return ToolResult<MapSplitState>.Err(NotFound(map));
        _split.SetName(pane.Id, name);
        return ToolResult<MapSplitState>.Ok(State());
    });

    /// <summary>
    /// Which maps show a picked feature at a point (D10, D28): a map shows it
    /// when it draws the feature's dataset, draws the feature at its own time
    /// (step 3 §2.8, <see cref="PickPresence.Judge(IMapViewCapabilities, string?, string?)"/>)
    /// and the point is in its view.
    /// </summary>
    /// <param name="datasetId">The feature's dataset, or <see langword="null"/> for an overlay feature every map draws.</param>
    /// <param name="featureRef">The feature's id in its dataset, or <see langword="null"/>.</param>
    /// <param name="latitude">The pick's latitude.</param>
    /// <param name="longitude">The pick's longitude, in any world copy.</param>
    /// <returns>One entry per map, in reading order.</returns>
    public Task<IReadOnlyList<MapShownIn>> ShownInAsync(string? datasetId, string? featureRef, double latitude, double longitude) =>
        RunAsync<IReadOnlyList<MapShownIn>>(() =>
        [
            .. _split.Panes.Select(pane =>
            {
                var reason = PickPresence.Judge(pane.View, datasetId, featureRef) switch
                {
                    PickPresenceKind.DatasetHidden => DatasetHidden,
                    PickPresenceKind.NotInForce or PickPresenceKind.NoData => NotAtTime,
                    _ => null,
                };
                reason ??= pane.IsFolded || !InView(pane.View.Viewport.Current, latitude, longitude) ? OutOfView
                    : null;
                return new MapShownIn(pane.Id.Value, reason is null, reason);
            }),
        ]);

    /// <summary>
    /// The ids of the maps that show <paramref name="entry"/>, in reading
    /// order (split map step 2 §2.7): it's visible there, as the row's number
    /// chips and the pane header's count say. Call on the UI thread.
    /// </summary>
    /// <param name="entry">A row of the Datasets list.</param>
    /// <returns>The map ids; empty when no map draws it.</returns>
    public IReadOnlyList<string> ShownIn(DatasetEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return [.. _split.Panes.Where(pane => Draws(entry, pane.Id)).Select(pane => pane.Id.Value)];
    }

    /// <summary>
    /// The maps that draw each dataset, by the ids <c>list_datasets</c>
    /// reports (split map step 2 §2.7).
    /// </summary>
    /// <param name="datasetIds">Dataset ids.</param>
    /// <returns>
    /// One entry per id, in the same order: the ids of the maps that draw it,
    /// in reading order, or <see langword="null"/> for an id the Datasets
    /// list doesn't hold.
    /// </returns>
    public Task<IReadOnlyList<IReadOnlyList<string>?>> ShownInAsync(IReadOnlyList<string> datasetIds)
    {
        ArgumentNullException.ThrowIfNull(datasetIds);
        return RunAsync<IReadOnlyList<IReadOnlyList<string>?>>(() =>
        {
            var byId = new Dictionary<string, DatasetEntry>(StringComparer.Ordinal);
            foreach (var entry in _datasets.Entries)
                byId.TryAdd(entry.DisplayName, entry);
            return [.. datasetIds.Select(id => byId.TryGetValue(id, out var entry) ? ShownIn(entry) : null)];
        });
    }

    /// <summary>
    /// The maps a move of <paramref name="map"/> (or of the active map) moves:
    /// the map and, while the views are linked, every other map (#1762). Safe
    /// to call off the UI thread.
    /// </summary>
    /// <param name="map">A map id from <c>list_maps</c>, or <see langword="null"/> for the active map.</param>
    /// <returns>The maps, or <see langword="null"/> when no map is open yet.</returns>
    public MapMoveTargets? MoveTargets(string? map)
    {
        var id = string.IsNullOrWhiteSpace(map) ? _views.ActiveId?.Value : map;
        if (id is null)
            return null;

        IReadOnlyList<string> linked = _split.IsLinked
            ? [.. _views.MapIds().Where(other => !string.Equals(other, id, StringComparison.Ordinal))]
            : [];
        return new MapMoveTargets(id, linked);
    }

    /// <summary>The map with id <paramref name="map"/>, or <see langword="null"/>. Call on the UI thread.</summary>
    /// <param name="map">A map id from <c>list_maps</c>.</param>
    /// <returns>The map's id, or <see langword="null"/> when there's none.</returns>
    public MapViewId? FindMap(string map) => FindPane(map)?.Id;

    /// <summary>The error for an unknown map id, listing the maps there are. Call on the UI thread.</summary>
    /// <param name="map">The unknown id.</param>
    /// <returns>The error.</returns>
    public MapNotFound NotFound(string map) => new(map, [.. _split.Panes.Select(p => p.Id.Value)]);

    /// <summary>
    /// Whether the map shows the dataset: visible there, as the pane header's
    /// "n of m datasets" counts it (D18). The display settings can still hide it.
    /// </summary>
    private static bool Draws(DatasetEntry entry, MapViewId map) => entry.IsVisibleIn(map);

    private MapDatasetsState DatasetsOf(MapViewId map)
    {
        var hidden = new List<string>();
        var total = 0;
        foreach (var entry in _datasets.Entries)
        {
            total++;
            if (!Draws(entry, map))
                hidden.Add(entry.DisplayName);
        }

        return new MapDatasetsState(total - hidden.Count, total, hidden);
    }

    private static bool InView(MapViewportSnapshot? viewport, double latitude, double longitude)
    {
        if (viewport is null || latitude < viewport.MinLatitude || latitude > viewport.MaxLatitude)
            return false;

        // The view may be on a world copy (#773): try the point one world either side.
        for (var shift = -360.0; shift <= 360.0; shift += 360.0)
        {
            var lon = longitude + shift;
            if (lon >= viewport.MinLongitude && lon <= viewport.MaxLongitude)
                return true;
        }

        return false;
    }

    private MapPaneViewModel? FindPane(string map) =>
        _split.Panes.FirstOrDefault(p => string.Equals(p.Id.Value, map, StringComparison.Ordinal));

    // For the MCP tools, so its labels are in English.
    private MapSplitState State() => Strings.InEnglish(() => new MapSplitState(
        _split.IsSplit,
        _split.IsLinked,
        _views.Active?.Id.Value,
        [
            .. _split.Panes.Select(p => new MapPaneState(
                p.Id.Value,
                p.Label,
                p.Name,
                p.IsActive,
                p.IsFolded,
                p.View.Viewport.Current,
                DatasetsOf(p.Id),
                _times.TimeOf(p.Id),
                _times.ModeOf(p.Id) == TimeMode.Live,
                _times.LiveOffsetOf(p.Id))),
        ],
        _times.IsLinked));

    private async Task<T> RunAsync<T>(Func<T> work)
    {
        T result = default!;
        await _invoke(() => result = work()).ConfigureAwait(false);
        return result;
    }
}

/// <summary>
/// The window's <see cref="MapSplitController"/> for the MCP tools, set once
/// the window builds its split and cleared when it closes.
/// </summary>
internal sealed class MapSplitControllerAccessor : ICapabilityAccessor<MapSplitController>
{
    /// <inheritdoc />
    public MapSplitController? Current { get; set; }
}
