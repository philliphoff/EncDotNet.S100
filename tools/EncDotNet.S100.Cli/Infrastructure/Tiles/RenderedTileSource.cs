using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using EncDotNet.S100.Core.Scheduling;
using EncDotNet.S100.Rendering.Engine;
using EncDotNet.S100.Rendering.Scene;
using SkiaSharp;

namespace EncDotNet.S100.Cli.Infrastructure.Tiles;

/// <summary>
/// Renders tiles from datasets when they are first asked for (issue #865), in
/// any of the day, dusk and night palettes, and keeps them in a memory cache.
/// </summary>
/// <remarks>
/// <para>
/// A tile that isn't cached is rendered with the rest of its block — the
/// <c>--metatile</c> × <c>--metatile</c> tiles around it, aligned as
/// <c>tiles export</c> aligns them and clipped to the tiled area — and every
/// tile of the block is cached. A web map asks for neighbouring tiles together,
/// so they are mostly served from that one render, and labels stay consistent
/// across their edges. Requests for a block already being rendered wait for
/// that render rather than starting another.
/// </para>
/// <para>
/// With <c>--cache-dir</c>, tiles are also kept on disk across runs
/// (<see cref="DiskTileCache"/>) and read from there before rendering.
/// At most <c>--parallel</c> blocks render at once. Each palette, and each
/// time asked for with a <c>t</c> query parameter (each dataset picking its
/// own step by its time semantics, <see cref="TileRenderSession.SelectStep"/>;
/// with <c>--strict-time</c>, only within its validity, or left out), is portrayed the first time it is asked for
/// (<see cref="SceneCache"/>). Tiles outside the tiled area or its zoom
/// range, and tiles on which nothing was drawn, read as <see langword="null"/>.
/// </para>
/// <para>
/// Mariner settings registered with <see cref="MarinerStyles"/> are served as
/// the styles <c>{palette}-{hash}</c> (issue #1493), each portrayed with the
/// registered values over the start-up ones. Tiles are cached under a key of
/// the settings' values rather than the client's hash, so they are shared by
/// hashes with the same values and never reused for other values.
/// </para>
/// <para>
/// Datasets grouped into WMTS layers (issue #1495, <see cref="TileLayers"/>)
/// are also served as each layer's own tiles (<see cref="Layer"/>), drawn
/// from a scene of the layer's datasets alone. Vector datasets' portrayals
/// are shared with the scene of every dataset, so a layer costs little more
/// than compositing its datasets again. Its tiles are cached under the
/// style and the layer.
/// </para>
/// </remarks>
internal sealed class RenderedTileSource : ITileSource, IDisposable
{
    /// <summary>The palettes tiles can be rendered in.</summary>
    public static readonly IReadOnlyList<string> AllPalettes = ["day", "dusk", "night"];

    private readonly TileRenderSession _session;
    private readonly TileLayout _layout;
    private readonly string _defaultPalette;
    private readonly int _blockSize;
    private readonly SemaphoreSlim _renderSlots;
    private readonly TileCache _cache;
    private readonly DiskTileCache? _diskCache;
    private readonly SceneCache _scenes;
    private readonly MarinerStyleRegistry _styles;
    private readonly DatasetTileKeys? _contentKeys;
    private readonly IReadOnlyList<string?> _datasetLayers;
    private readonly IReadOnlyDictionary<string, LayerSource> _layers;
    private StyleList _palettes = new(0, AllPalettes);
    private readonly ConcurrentDictionary<(string Style, DateTime? Time, string? Variant, TileBlock Block, int PixelRatio), Lazy<Task<IReadOnlyDictionary<(int X, int Y), byte[]>>>> _rendering = new();
    private long _blocksRendered;

    // With --verbose: a line per block rendered, and the requests waiting on each block render.
    private readonly Action<string>? _blockLog;
    private readonly ConcurrentDictionary<(string Style, DateTime? Time, string? Variant, TileBlock Block, int PixelRatio), int> _waiting = new();

    /// <param name="session">The opened datasets. The source disposes it.</param>
    /// <param name="scene">The datasets prepared in <paramref name="defaultPalette"/>.</param>
    /// <param name="layout">The area and zoom range to serve.</param>
    /// <param name="defaultPalette">The palette of the unprefixed tile URLs.</param>
    /// <param name="blockSize">The edge length of a rendered block, in tiles.</param>
    /// <param name="parallel">The most blocks rendered at once.</param>
    /// <param name="cacheBytes">The most encoded tile bytes kept in memory.</param>
    /// <param name="diskCache">Tiles kept on disk across runs, behind the memory cache; <see langword="null"/> for none.</param>
    /// <param name="featureQuery">Finds the features at a point in the same datasets, for WMS GetFeatureInfo; <see langword="null"/> for none. The source disposes it.</param>
    /// <param name="marinerStyles">The mariner settings sets clients register; <see langword="null"/> for a new, empty one.</param>
    /// <param name="strictTime">
    /// Whether a time-varying dataset draws nothing at a time outside its
    /// validity (<c>--strict-time</c>), instead of holding its step however
    /// far away (<see cref="TileRenderSession.SelectStep"/>).
    /// </param>
    /// <param name="memoryCache">
    /// The memory cache, shared with the sources the datasets are reopened as;
    /// <see langword="null"/> for one of its own of <paramref name="cacheBytes"/>.
    /// </param>
    /// <param name="contentKeys">
    /// Keys tiles by the datasets that reach them (<c>--manage-datasets</c>,
    /// issue #1494), so a shared <paramref name="memoryCache"/> and the
    /// <paramref name="diskCache"/> reuse them for other sets of datasets;
    /// <see langword="null"/> to key them by every dataset served.
    /// </param>
    /// <param name="layers">
    /// The WMTS layer of each dataset besides the layer of every dataset
    /// (issue #1495), by input index, <see langword="null"/> for one in no
    /// other layer (<see cref="TileLayers.Assign"/>); <see langword="null"/> for none.
    /// </param>
    public RenderedTileSource(
        TileRenderSession session,
        TileScene scene,
        TileLayout layout,
        string defaultPalette,
        int blockSize,
        int parallel,
        long cacheBytes,
        DiskTileCache? diskCache = null,
        DatasetFeatureQuery? featureQuery = null,
        MarinerStyleRegistry? marinerStyles = null,
        bool strictTime = false,
        TileCache? memoryCache = null,
        DatasetTileKeys? contentKeys = null,
        IReadOnlyList<string?>? layers = null,
        Action<string>? blockLog = null)
    {
        _blockLog = blockLog;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(blockSize);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(parallel);

        _session = session;
        _layout = layout;
        _defaultPalette = defaultPalette.Trim().ToLowerInvariant();
        _blockSize = blockSize;
        _renderSlots = new SemaphoreSlim(parallel, parallel);
        _cache = memoryCache ?? new TileCache(cacheBytes);
        _contentKeys = contentKeys;
        _diskCache = diskCache;
        FeatureQuery = featureQuery;
        _styles = marinerStyles ?? new MarinerStyleRegistry();
        StrictTime = strictTime;
        _scenes = new SceneCache(session);
        _scenes.Seed(_defaultPalette, null, scene);
        Revision = diskCache?.Fingerprint ?? session.Fingerprint();
        _datasetLayers = layers ?? new string?[session.Paths.Count];
        _layers = OpenLayers();
        Legend = new TileLegend(requested => TryResolveStyle(requested, out var palette, out var mariner, out var key)
            ? new TileLegend.Resolved(key, palette, () => _scenes.Get(key, palette, mariner, new TimeChoice(null)))
            : null);
    }

    /// <summary>The layers the datasets are grouped into, in the order their first dataset comes.</summary>
    private Dictionary<string, LayerSource> OpenLayers()
    {
        var layers = new Dictionary<string, LayerSource>(StringComparer.Ordinal);
        var members = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        var order = new List<string>();
        for (int i = 0; i < _datasetLayers.Count; i++)
        {
            if (_datasetLayers[i] is not { } id)
                continue;
            if (!members.TryGetValue(id, out var set))
            {
                members[id] = set = [];
                order.Add(id);
            }

            set.Add(i);
        }

        foreach (var id in order)
            layers[id] = new LayerSource(this, id, members[id], _session.TimesOf(members[id]), LayerBounds(members[id]));
        return layers;
    }

    /// <summary>
    /// The bounds of a layer's datasets, within the area served: the union of
    /// their extents, or the area's bounds when one isn't known or crosses the
    /// antimeridian.
    /// </summary>
    private (double West, double South, double East, double North) LayerBounds(IReadOnlySet<int> datasets)
    {
        var all = _layout.Bounds;
        double west = double.PositiveInfinity, south = double.PositiveInfinity, east = double.NegativeInfinity, north = double.NegativeInfinity;
        foreach (int i in datasets)
        {
            var extent = _session.Datasets[i].Extent;
            if (extent is null || extent.WestLongitude > extent.EastLongitude
                || !double.IsFinite(extent.SouthLatitude) || !double.IsFinite(extent.NorthLatitude))
            {
                return all;
            }

            west = Math.Min(west, extent.WestLongitude);
            south = Math.Min(south, extent.SouthLatitude);
            east = Math.Max(east, extent.EastLongitude);
            north = Math.Max(north, extent.NorthLatitude);
        }

        // An area kept in a 0…360° frame or across the antimeridian is left whole.
        if (all.West > all.East || all.West < -180 || all.East > 180)
            return all;

        var bounds = (Math.Max(west, all.West), Math.Max(south, all.South), Math.Min(east, all.East), Math.Min(north, all.North));
        return bounds.Item1 < bounds.Item3 && bounds.Item2 < bounds.Item4 ? bounds : all;
    }

    /// <summary>The WMTS layers besides the layer of every dataset (issue #1495), in order.</summary>
    public IReadOnlyList<string> Layers => [.. _layers.Keys];

    /// <summary>The tiles of the layer <paramref name="id"/>, or <see langword="null"/> when there is none.</summary>
    public ITileSource? Layer(string id) => _layers.GetValueOrDefault(id);

    /// <summary>The layer of each dataset besides the layer of every dataset, by input index; <see langword="null"/> for none.</summary>
    public IReadOnlyList<string?> DatasetLayers => _datasetLayers;

    public string Path => $"{_session.Specs.Count} dataset(s) ({string.Join(", ", _session.Specs.Distinct())})";

    public TileImageFormat Format => _session.Format;

    /// <summary>The palettes, then each registered mariner settings set in each palette (<c>{palette}-{hash}</c>).</summary>
    public IReadOnlyList<string> Palettes
    {
        get
        {
            // Read at every tile request: rebuilt only when a set is registered.
            int sets = _styles.Count;
            var cached = Volatile.Read(ref _palettes);
            if (cached.Sets == sets)
                return cached.Styles;

            var styles = new StyleList(sets, [.. AllPalettes, .. _styles.Styles(AllPalettes)]);
            Volatile.Write(ref _palettes, styles);
            return styles.Styles;
        }
    }

    public MarinerStyleRegistry MarinerStyles => _styles;

    public bool HasDatasets => true;

    /// <summary>The legend graphics of the styles (issue #1501).</summary>
    public TileLegend Legend { get; }

    public bool HasLegend => Legend.HasRows;

    public (int Width, int Height)? LegendSize(string? style) => Legend.SizeOf(style);

    // Building a style's legend may portray, so it runs off the request thread.
    public async ValueTask<byte[]?> ReadLegendAsync(string? style, TileLegend.Options options, CancellationToken cancellationToken) =>
        await Task.Run(() => Legend.Render(style, options), cancellationToken).ConfigureAwait(false);

    // Coverage polygons come from the default scene's portrayal, which is
    // cached (and prepared at start-up).
    public JsonObject ToDatasetsJson() => DatasetsDocument.Build(_session, _scenes.Get(_defaultPalette, null), _layers.Count > 0 ? _datasetLayers : null);

    public IReadOnlyList<DateTime> Times => _session.Times;

    public DatasetFeatureQuery? FeatureQuery { get; }

    /// <summary>
    /// The fingerprint of the datasets and settings these tiles are drawn from
    /// (<see cref="TileRenderSession.Fingerprint()"/>), taken when the source
    /// was opened: the same one the disk cache keeps them under.
    /// </summary>
    public string Revision { get; }

    /// <summary>Whether times outside a dataset's validity draw nothing for it (<c>--strict-time</c>).</summary>
    public bool StrictTime { get; }

    /// <summary>The area and zoom range served.</summary>
    public TileLayout Layout => _layout;

    /// <summary>The datasets rendered.</summary>
    internal TileRenderSession Session => _session;

    /// <summary>The number of prepared scenes (palette and time step) held.</summary>
    internal int ScenesHeld => _scenes.Count;

    /// <summary>The number of blocks rendered so far.</summary>
    public long BlocksRendered => Interlocked.Read(ref _blocksRendered);

    /// <summary>The pixel ratios tiles can be drawn at: 256- and 512-pixel tiles.</summary>
    internal static bool IsPixelRatio(int pixelRatio) => pixelRatio is 1 or 2;

    public ValueTask<byte[]?> ReadAsync(int zoom, int x, int y, string? palette, DateTime? time, CancellationToken cancellationToken) =>
        ReadAsync(zoom, x, y, palette, time, layer: null, _layout.TileOptions.PixelRatio, cancellationToken);

    public bool CanReadPixelRatio(int pixelRatio) => IsPixelRatio(pixelRatio);

    public ValueTask<byte[]?> ReadAsync(int zoom, int x, int y, string? palette, DateTime? time, int pixelRatio, CancellationToken cancellationToken) =>
        ReadAsync(zoom, x, y, palette, time, layer: null, pixelRatio, cancellationToken);

    /// <summary>A tile of every dataset, or of <paramref name="layer"/>'s alone, at <paramref name="pixelRatio"/>.</summary>
    private async ValueTask<byte[]?> ReadAsync(int zoom, int x, int y, string? palette, DateTime? time, LayerSource? layer, int pixelRatio, CancellationToken cancellationToken)
    {
        if (!IsPixelRatio(pixelRatio))
            return null;

        var choice = time is { } requested ? _session.ChooseTime(requested, StrictTime, layer?.Members) : new TimeChoice(null);
        if (choice.Empty
            || !TryResolveStyle(palette, out var paletteName, out var mariner, out var style)
            || zoom < _layout.MinZoom || zoom > _layout.MaxZoom
            || !TileSource.IsValid(zoom, x, y)
            || BlockFor(_layout.Area, _blockSize, zoom, x, y) is not { } block)
        {
            return null;
        }

        var content = layer is null ? _contentKeys?.For(block) : _contentKeys?.For(block, layer.Id, layer.Members);
        var key = new TileKey(style, zoom, x, y, choice.Time, choice.Variant, content, layer?.Id, PixelRatioKey(pixelRatio));
        if (_cache.TryGet(key, out var data))
            return data.Length == 0 ? null : data;

        if (_diskCache?.TryGet(key, out data) == true)
        {
            _cache.Add(key, data);
        }
        else
        {
            var renderKey = (SceneStyle(style, layer), choice.Time, choice.Variant, block, pixelRatio);
            var render = _rendering.GetOrAdd(
                renderKey,
                k => new Lazy<Task<IReadOnlyDictionary<(int X, int Y), byte[]>>>(() => RenderBlockAsync(style, paletteName, mariner, choice, k.Block, layer, k.PixelRatio)));
            if (_blockLog is not null)
                _waiting.AddOrUpdate(renderKey, 1, (_, n) => n + 1);
            var tiles = await render.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
            data = tiles[(x, y)];
        }

        return data.Length == 0 ? null : data;
    }

    public bool CanRenderViews => true;

    public async ValueTask<SKBitmap?> RenderViewAsync(
        int zoom, double minX, double minY, double maxX, double maxY, int width, int height,
        string? palette, DateTime? time, CancellationToken cancellationToken)
    {
        palette = palette?.Trim().ToLowerInvariant() ?? _defaultPalette;
        var choice = time is { } requested ? _session.ChooseTime(requested, StrictTime) : new TimeChoice(null);
        if (choice.Empty || !AllPalettes.Contains(palette) || zoom < _layout.MinZoom || zoom > _layout.MaxZoom)
            return null;

        await _renderSlots.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // As for a block: the scene and the zoom level's renderer are
            // prepared off the request thread, outside a job.
            using var renderer = await Task.Run(() => _scenes.Get(palette, palette, null, choice).RendererFor(zoom, _layout, (minX, minY, maxX, maxY)), cancellationToken).ConfigureAwait(false);
            return await WorkScheduler.Shared.RunAsync(
                WorkStage.Raster,
                _ => ClipToTiles(renderer.Renderer.RenderView(zoom, minX, minY, maxX, maxY, width, height), zoom, minX, maxY, (maxX - minX) / width, (maxY - minY) / height),
                cancellationToken,
                WorkPriority.Visible()).ConfigureAwait(false);
        }
        finally
        {
            _renderSlots.Release();
        }
    }

    /// <summary>
    /// Clears what <paramref name="view"/> shows outside the tiles served at
    /// <paramref name="zoom"/> (those that cover the tiled area), as the tiles
    /// themselves would leave it.
    /// </summary>
    private SKBitmap ClipToTiles(SKBitmap view, int zoom, double originX, double originY, double pixelX, double pixelY)
    {
        // A box past ±180° shows the world's copies; leave it whole.
        if (originX < -XyzTileGrid.Extent || originX + (view.Width * pixelX) > XyzTileGrid.Extent)
            return view;

        var area = _layout.Area;
        double size = XyzTileGrid.TileWorldSize(zoom);
        var (firstRow, lastRow) = XyzTileGrid.Rows(zoom, area.MinY, area.MaxY);
        double top = XyzTileGrid.Extent - (firstRow * size), bottom = XyzTileGrid.Extent - ((lastRow + 1) * size);

        // An area across the antimeridian or round the world is left whole
        // east to west; its tiles wrap.
        double west = double.NegativeInfinity, east = double.PositiveInfinity;
        if (area.MinX >= -XyzTileGrid.Extent && area.MaxX <= XyzTileGrid.Extent)
        {
            west = (Math.Floor((area.MinX + XyzTileGrid.Extent) / size) * size) - XyzTileGrid.Extent;
            east = (Math.Ceiling((area.MaxX + XyzTileGrid.Extent) / size) * size) - XyzTileGrid.Extent;
        }

        float Px(double x) => (float)Math.Clamp((x - originX) / pixelX, -1, view.Width + 1);
        float Py(double y) => (float)Math.Clamp((originY - y) / pixelY, -1, view.Height + 1);
        var inside = new SKRect(Px(west), Py(top), Px(east), Py(bottom));
        if (inside.Left <= 0 && inside.Top <= 0 && inside.Right >= view.Width && inside.Bottom >= view.Height)
            return view;

        using var canvas = new SKCanvas(view);
        canvas.ClipRect(inside, SKClipOperation.Difference);
        canvas.Clear(SKColors.Transparent);
        return view;
    }

    public JsonObject ToTileJson(string? palette, DateTime? time = null) => ToTileJson(palette, time, layer: null);

    /// <summary>The TileJSON of every dataset, or of <paramref name="layer"/>'s alone.</summary>
    private JsonObject ToTileJson(string? palette, DateTime? time, LayerSource? layer)
    {
        if (!TryResolveStyle(palette, out var paletteName, out var mariner, out _))
            (paletteName, mariner) = (_defaultPalette, null);
        var choice = time is { } requested ? _session.ChooseTime(requested, StrictTime, layer?.Members) : new TimeChoice(null);
        var specs = layer is null ? _session.Specs : [.. layer.Members.Order().Select(i => _session.Specs[i])];
        var times = layer?.Times ?? Times;
        var json = new TileSetMetadata
        {
            Name = layer is null ? "s100 tiles" : "s100 tiles: " + layer.Id,
            Description = $"S-100 portrayal of {string.Join(", ", specs.Distinct())} rendered on demand by s100 tiles serve.",
            Format = Format,
            MinZoom = _layout.MinZoom,
            MaxZoom = _layout.MaxZoom,
            Bounds = layer?.Bounds ?? _layout.Bounds,
            TilePixelSize = _layout.TileOptions.PixelRatio * XyzTileGrid.TileSize,
            // With --strict-time, a time at which datasets draw other than at
            // their steps nearest a listed time is echoed as asked, so tile
            // URLs built from it draw the same.
            Settings = _session.DescribeSettings(_layout.ReferenceLatitude, paletteName, choice.Variant is null ? choice.Time : time, mariner),
        }.ToTileJson(tilesUrl: null);
        json["s100"]!["revision"] = Revision;
        json["s100"]!["palettes"] = new JsonArray(AllPalettes.Select(p => (JsonNode?)p).ToArray());
        if (mariner is not null)
            json["s100"]!["style"] = palette!.Trim().ToLowerInvariant();
        if (layer is not null)
            json["s100"]!["layer"] = layer.Id;
        if (times.Count > 0)
            json["s100"]!["times"] = new JsonArray(times.Select(t => (JsonNode?)TileRenderSession.FormatTime(t)).ToArray());
        if (StrictTime && times.Count > 0)
            json["s100"]!["strictTime"] = true;
        if (times.Count > 0)
        {
            // Each time-varying dataset, how it picks its step (issue #1676)
            // and, at a time asked for, the step it draws: null when it has
            // no data then.
            json["s100"]!["datasets"] = new JsonArray([.. _session.DescribeTime(choice, layer?.Members).Select(d =>
            {
                var entry = new JsonObject
                {
                    ["name"] = d.Name,
                    ["spec"] = d.Spec,
                    ["timeSelection"] = TileRenderSession.SelectionName(d.Selection),
                };
                if (choice.Time is not null)
                    entry["time"] = d.Step is { } step ? TileRenderSession.FormatTime(step) : null;
                return (JsonNode?)entry;
            })]);
        }

        return json;
    }

    /// <summary>
    /// Completes when no block is being rendered. Call once nothing reads from
    /// the source any more, before disposing it: a render that a cancelled
    /// request started carries on without it.
    /// </summary>
    public async Task DrainAsync()
    {
        while (!_rendering.IsEmpty)
        {
            try
            {
                await Task.WhenAll(_rendering.Values.Where(r => r.IsValueCreated).Select(r => r.Value)).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // A failed render has already answered its requests.
            }

            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Waits until every tile queued for the disk cache has reached the disk.
    /// Disposing waits only briefly, so a caller that reads the cache folder
    /// next (a test, say) waits here first.
    /// </summary>
    /// <param name="timeout">The longest time to wait.</param>
    /// <returns><see langword="true"/> when there is no disk cache or its queue drained within <paramref name="timeout"/>.</returns>
    internal bool WaitForDiskWrites(TimeSpan timeout) => _diskCache?.WaitForWrites(timeout) ?? true;

    public void Dispose()
    {
        _renderSlots.Dispose();
        _diskCache?.Dispose();
        FeatureQuery?.Dispose();
        _session.Dispose();
    }

    /// <summary>
    /// The block holding XYZ <paramref name="x"/>/<paramref name="y"/>: aligned
    /// to multiples of <paramref name="blockSize"/> and clipped to
    /// <paramref name="area"/>, as <c>tiles export</c> plans its blocks, or
    /// <see langword="null"/> when the tile lies outside the area.
    /// </summary>
    internal static TileBlock? BlockFor(TileArea area, int blockSize, int zoom, int x, int y)
    {
        int n = XyzTileGrid.TilesPerAxis(zoom);
        var (firstRow, lastRow) = XyzTileGrid.Rows(zoom, area.MinY, area.MaxY);
        if (y < firstRow || y > lastRow)
            return null;

        int rowStart = Math.Max(y - Mod(y, blockSize), firstRow);
        int rowEnd = Math.Min(y - Mod(y, blockSize) + blockSize - 1, lastRow);

        // Columns are worked out unwrapped, so an area kept in a 0…360° frame
        // or crossing the antimeridian (past ±180°) is matched on either side.
        double size = XyzTileGrid.TileWorldSize(zoom);
        long first = (long)Math.Floor((area.MinX + XyzTileGrid.Extent) / size);
        long last = Math.Max(first, (long)Math.Ceiling((area.MaxX + XyzTileGrid.Extent) / size) - 1);
        long columnStart, columnEnd;
        if (last - first + 1 >= n)
        {
            columnStart = Math.Max(x - Mod(x, blockSize), 0);
            columnEnd = Math.Min(x - Mod(x, blockSize) + blockSize - 1, n - 1);
        }
        else
        {
            // The copy of x (x + k·n) inside the unwrapped area, if any.
            long k = (long)Math.Ceiling((first - x) / (double)n);
            long unwrapped = x + (k * n);
            if (unwrapped > last)
                return null;

            long copy = k * n;
            long alignedStart = unwrapped - Mod(x, blockSize);
            columnStart = Math.Max(Math.Max(alignedStart, first), copy) - copy;
            columnEnd = Math.Min(Math.Min(alignedStart + blockSize - 1, last), copy + n - 1) - copy;
        }

        return new TileBlock(zoom, (int)columnStart, rowStart, (int)(columnEnd - columnStart + 1), rowEnd - rowStart + 1);

        static int Mod(int value, int divisor) => ((value % divisor) + divisor) % divisor;
    }

    /// <summary>
    /// Resolves a requested style — a palette, <c>{palette}-{hash}</c> of a
    /// registered settings set, or <see langword="null"/> for the default
    /// palette — to its palette, its mariner settings (<see langword="null"/>
    /// for the start-up ones) and the key its tiles and scenes are cached under.
    /// </summary>
    private bool TryResolveStyle(string? requested, out string palette, out MarinerStyle? mariner, out string key)
    {
        var (name, hash) = MarinerStyleRegistry.Split(requested?.Trim().ToLowerInvariant() ?? _defaultPalette);
        palette = name;
        mariner = null;
        key = name;
        if (!AllPalettes.Contains(name))
            return false;
        if (hash is null)
            return true;
        if (!_styles.TryGet(hash, out var registered))
            return false;

        mariner = registered;
        key = name + "-m" + registered.Key;
        return true;
    }

    /// <summary>
    /// The tiles of one WMTS layer (issue #1495): the datasets in it alone,
    /// with their own time steps and bounds, in the same styles, zoom range
    /// and tile grid as the tiles of every dataset.
    /// </summary>
    private sealed class LayerSource(
        RenderedTileSource owner,
        string id,
        IReadOnlySet<int> members,
        IReadOnlyList<DateTime> times,
        (double West, double South, double East, double North) bounds) : ITileSource
    {
        public string Id => id;

        /// <summary>The layer's datasets, by input index.</summary>
        public IReadOnlySet<int> Members => members;

        public (double West, double South, double East, double North) Bounds => bounds;

        public string Path => $"{owner.Path} layer {id}";

        public TileImageFormat Format => owner.Format;

        public IReadOnlyList<string> Palettes => owner.Palettes;

        public IReadOnlyList<DateTime> Times => times;

        public MarinerStyleRegistry? MarinerStyles => owner.MarinerStyles;

        public string? Revision => owner.Revision;

        // The style's legend, of every dataset (issue #1501).
        public bool HasLegend => owner.HasLegend;

        public (int Width, int Height)? LegendSize(string? style) => owner.LegendSize(style);

        public ValueTask<byte[]?> ReadLegendAsync(string? style, TileLegend.Options options, CancellationToken cancellationToken) =>
            owner.ReadLegendAsync(style, options, cancellationToken);

        // A layer of every dataset (such as --layers-by product over one
        // product) draws what the tiles of every dataset draw, so it shares
        // their scenes, renders and cached tiles rather than rendering its own.
        public ValueTask<byte[]?> ReadAsync(int zoom, int x, int y, string? palette, DateTime? time, CancellationToken cancellationToken) =>
            ReadAsync(zoom, x, y, palette, time, owner._layout.TileOptions.PixelRatio, cancellationToken);

        public bool CanReadPixelRatio(int pixelRatio) => IsPixelRatio(pixelRatio);

        public ValueTask<byte[]?> ReadAsync(int zoom, int x, int y, string? palette, DateTime? time, int pixelRatio, CancellationToken cancellationToken) =>
            owner.ReadAsync(zoom, x, y, palette, time, members.Count == owner._session.Paths.Count ? null : this, pixelRatio, cancellationToken);

        public JsonObject ToTileJson(string? palette, DateTime? time = null) => owner.ToTileJson(palette, time, this);
    }

    /// <summary>The <see cref="Palettes"/> with <see cref="Sets"/> settings sets registered.</summary>
    private sealed record StyleList(int Sets, IReadOnlyList<string> Styles);

    /// <summary>
    /// The key of <paramref name="style"/>'s scenes and block renders for
    /// <paramref name="layer"/>: <c>{style}~{layer}</c>, apart from those of
    /// every dataset. Tiles carry the layer in <see cref="TileKey.Layer"/> instead.
    /// </summary>
    private static string SceneStyle(string style, LayerSource? layer) =>
        layer is null ? style : style + "~" + layer.Id;

    /// <summary>The <see cref="TileKey.PixelRatio"/> of a tile drawn at <paramref name="pixelRatio"/>: <see langword="null"/> at the served tile size.</summary>
    private int? PixelRatioKey(int pixelRatio) => pixelRatio == _layout.TileOptions.PixelRatio ? null : pixelRatio;

    private async Task<IReadOnlyDictionary<(int X, int Y), byte[]>> RenderBlockAsync(string style, string palette, MarinerStyle? mariner, TimeChoice choice, TileBlock block, LayerSource? layer, int pixelRatio)
    {
        var sceneStyle = SceneStyle(style, layer);
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        await _renderSlots.WaitAsync().ConfigureAwait(false);
        try
        {
            long slotted = System.Diagnostics.Stopwatch.GetTimestamp();

            // Preparing the scene and the zoom level's renderer may portray,
            // which runs its own jobs on the work scheduler, so it happens off
            // the request threads but outside a job; the block itself renders
            // and encodes as one Visible job.
            using var renderer = await Task.Run(() => _scenes.Get(sceneStyle, palette, mariner, choice, layer?.Members).RendererFor(block.Zoom, _layout.AtPixelRatio(pixelRatio), BlockBounds(block))).ConfigureAwait(false);
            long prepared = System.Diagnostics.Stopwatch.GetTimestamp();
            TimeSpan drawn = default;
            var tiles = await WorkScheduler.Shared.RunAsync(
                WorkStage.Raster,
                _ => Render(renderer.Renderer, block, out drawn),
                CancellationToken.None,
                WorkPriority.Visible()).ConfigureAwait(false);
            if (_blockLog is not null)
            {
                var total = System.Diagnostics.Stopwatch.GetElapsedTime(prepared);
                _waiting.TryRemove((sceneStyle, choice.Time, choice.Variant, block, pixelRatio), out int waiting);
                _blockLog(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"block {sceneStyle} z{block.Zoom} {block.X},{block.Y} {block.Columns}x{block.Rows}{(pixelRatio == 1 ? string.Empty : $" @{pixelRatio}x")}: " +
                    $"queued {System.Diagnostics.Stopwatch.GetElapsedTime(started, slotted).TotalMilliseconds:F0} ms, " +
                    $"prepared {System.Diagnostics.Stopwatch.GetElapsedTime(slotted, prepared).TotalMilliseconds:F0} ms, " +
                    $"drawn {drawn.TotalMilliseconds:F0} ms, encoded {(total - drawn).TotalMilliseconds:F0} ms, " +
                    $"{renderer.CellPortrayals.Count} chart cell(s) ({_session.Cells.Count} open, {_session.Cells.Size / (1024 * 1024)} MB), " +
                    $"{waiting} request(s) waiting"));
            }
            foreach (var ((x, y), data) in tiles)
            {
                var content = layer is null ? _contentKeys?.For(block) : _contentKeys?.For(block, layer.Id, layer.Members);
                var key = new TileKey(style, block.Zoom, x, y, choice.Time, choice.Variant, content, layer?.Id, PixelRatioKey(pixelRatio));
                _cache.Add(key, data);
                _diskCache?.Add(key, data);
            }

            Interlocked.Increment(ref _blocksRendered);
            return tiles;
        }
        finally
        {
            _renderSlots.Release();

            // Later requests find the tiles in the cache (or render again if
            // they were evicted).
            _rendering.TryRemove((sceneStyle, choice.Time, choice.Variant, block, pixelRatio), out _);
        }
    }

    /// <summary>The EPSG:3857 bounds of <paramref name="block"/>.</summary>
    internal static (double MinX, double MinY, double MaxX, double MaxY) BlockBounds(TileBlock block)
    {
        double size = XyzTileGrid.TileWorldSize(block.Zoom);
        var (minX, _, _, maxY) = XyzTileGrid.TileWorldBounds(block.Zoom, block.X, block.Y);
        return (minX, maxY - (block.Rows * size), minX + (block.Columns * size), maxY);
    }

    private Dictionary<(int X, int Y), byte[]> Render(ChartTileRenderer renderer, TileBlock block, out TimeSpan drawn)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        var rendered = renderer.Render(block);
        drawn = System.Diagnostics.Stopwatch.GetElapsedTime(start);
        try
        {
            return rendered.ToDictionary(t => (t.X, t.Y), t => t.IsEmpty ? [] : _session.Encode(t));
        }
        finally
        {
            foreach (var tile in rendered)
                tile.Dispose();
        }
    }
}

/// <summary>
/// The prepared scenes of a <see cref="RenderedTileSource"/>, one per style
/// (a palette, or a palette with mariner settings) and time step, created on first use. Only the most recently used few are
/// kept, so stepping through a long forecast doesn't hold a scene per step;
/// one evicted is prepared again when next needed. Thread-safe.
/// </summary>
internal sealed class SceneCache(TileRenderSession session)
{
    /// <summary>How many scenes are kept.</summary>
    public const int Capacity = 8;

    private readonly Lock _gate = new();
    private readonly Dictionary<(string Style, DateTime? Time, string? Variant), LinkedListNode<((string Style, DateTime? Time, string? Variant) Key, Lazy<TileScene> Scene)>> _entries = [];
    private readonly LinkedList<((string Style, DateTime? Time, string? Variant) Key, Lazy<TileScene> Scene)> _recency = new();

    /// <summary>The number of scenes held.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
                return _entries.Count;
        }
    }

    /// <summary>Adds a scene already prepared.</summary>
    public void Seed(string palette, DateTime? time, TileScene scene) => Entry(palette, new TimeChoice(time), new Lazy<TileScene>(scene));

    /// <summary>The scene for <paramref name="palette"/> at <paramref name="time"/>, prepared on first use.</summary>
    public TileScene Get(string palette, DateTime? time) => Get(palette, palette, null, new TimeChoice(time));

    /// <summary>
    /// The scene for the style <paramref name="style"/> — <paramref name="palette"/>
    /// with <paramref name="mariner"/> over the start-up settings — drawing
    /// <paramref name="choice"/>, prepared on first use.
    /// </summary>
    /// <remarks>
    /// With <paramref name="datasets"/>, the scene draws only those (a WMTS
    /// layer's, issue #1495), and <paramref name="style"/> must tell it apart.
    /// </remarks>
    public TileScene Get(string style, string palette, MarinerStyle? mariner, TimeChoice choice, IReadOnlySet<int>? datasets = null) =>
        Entry(style, choice, new Lazy<TileScene>(() => session.Prepare(palette, choice.Time, choice.Steps, mariner, choice.HiddenWarnings, datasets))).Value;

    private Lazy<TileScene> Entry(string style, TimeChoice choice, Lazy<TileScene> create)
    {
        lock (_gate)
        {
            var key = (style, choice.Time, choice.Variant);
            if (_entries.TryGetValue(key, out var node))
            {
                _recency.Remove(node);
                _recency.AddFirst(node);
                return node.Value.Scene;
            }

            _entries[key] = _recency.AddFirst((key, create));
            while (_entries.Count > Capacity && _recency.Last is { } oldest)
            {
                _recency.RemoveLast();
                _entries.Remove(oldest.Value.Key);
            }

            return create;
        }
    }
}

/// <summary>
/// One tile in one style — a palette, or <c>{palette}-m{key}</c> with mariner
/// settings (<see cref="MarinerStyle.Key"/>) — at one time step
/// (<see langword="null"/> for <c>--time-step</c>); <paramref name="Variant"/>
/// tells apart the datasets <c>--strict-time</c> draws at that step
/// (<see cref="TimeChoice.Variant"/>). <paramref name="Content"/> is the
/// <see cref="DatasetTileKeys"/> key of the datasets that reach it, when tiles
/// are keyed by those (<c>--manage-datasets</c>); <see langword="null"/> otherwise.
/// <paramref name="Layer"/> is the group layer (issue #1495) the tile draws
/// alone, or <see langword="null"/> for the tile of every dataset.
/// <paramref name="PixelRatio"/> is the pixel ratio of a tile drawn at other
/// than the served tile size (an "@2x" tile, issue #1563), or
/// <see langword="null"/> for one at the served size.
/// </summary>
internal readonly record struct TileKey(string Palette, int Zoom, int X, int Y, DateTime? Time = null, string? Variant = null, string? Content = null, string? Layer = null, int? PixelRatio = null);

/// <summary>
/// Encoded tiles kept in memory up to a byte budget, evicting the least
/// recently used first. Thread-safe.
/// </summary>
internal sealed class TileCache
{
    // An empty tile is cached as an empty array; count it at a nominal size so
    // a flood of them is bounded too.
    private const int EntryOverhead = 64;

    private readonly long _capacity;
    private readonly Lock _gate = new();
    private readonly Dictionary<TileKey, LinkedListNode<(TileKey Key, byte[] Data)>> _entries = [];
    private readonly LinkedList<(TileKey Key, byte[] Data)> _recency = new();
    private long _size;

    public TileCache(long capacityBytes) => _capacity = Math.Max(0, capacityBytes);

    /// <summary>The bytes held.</summary>
    public long Size
    {
        get
        {
            lock (_gate)
                return _size;
        }
    }

    public bool TryGet(TileKey key, out byte[] data)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var node))
            {
                _recency.Remove(node);
                _recency.AddFirst(node);
                data = node.Value.Data;
                return true;
            }
        }

        data = [];
        return false;
    }

    public void Add(TileKey key, byte[] data)
    {
        long cost = data.Length + EntryOverhead;
        if (cost > _capacity)
            return;

        lock (_gate)
        {
            if (_entries.Remove(key, out var existing))
            {
                _recency.Remove(existing);
                _size -= existing.Value.Data.Length + EntryOverhead;
            }

            _entries[key] = _recency.AddFirst((key, data));
            _size += cost;

            while (_size > _capacity && _recency.Last is { } oldest)
            {
                _recency.RemoveLast();
                _entries.Remove(oldest.Value.Key);
                _size -= oldest.Value.Data.Length + EntryOverhead;
            }
        }
    }
}
