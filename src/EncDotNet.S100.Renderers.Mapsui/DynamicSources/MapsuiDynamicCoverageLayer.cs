using System.Runtime.InteropServices;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;
using EncDotNet.S100.Rendering.Scene;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Nts;
using Mapsui.Styles;
using NetTopologySuite.Geometries;
using SkiaSharp;
using MapsuiColor = Mapsui.Styles.Color;

namespace EncDotNet.S100.Renderers.Mapsui.DynamicSources;

/// <summary>
/// Incremental dirty-tile Mapsui layer rendering an
/// <see cref="IDynamicCoverageSource"/> directly via cached Skia
/// <see cref="SKImage"/> tiles (<see cref="SmoothRasterStyle"/>), avoiding
/// full-viewport reprojection and PNG round trips on high-rate sensor updates.
/// </summary>
public sealed class MapsuiDynamicCoverageLayer : MemoryLayer, IDisposable
{
    private readonly IDynamicCoverageSource _source;
    private readonly Dictionary<DynamicCoverageTileKey, CachedTile> _cache = [];
    private readonly Lock _gate = new();
    private DynamicCoverageRenderOptions _options;
    private bool _disposed;

    static MapsuiDynamicCoverageLayer()
    {
        SmoothRasterRenderer.Register();
    }

    /// <summary>
    /// Creates a dynamic coverage layer bound to <paramref name="source"/>.
    /// </summary>
    /// <param name="source">The live coverage source to render.</param>
    /// <param name="options">Initial render options (palette, mode, relief, boundary, contours).</param>
    public MapsuiDynamicCoverageLayer(
        IDynamicCoverageSource source,
        DynamicCoverageRenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
        _options = options ?? new DynamicCoverageRenderOptions();
        Name = $"Dynamic Coverage: {source.Metadata.DisplayName}";
        Style = null;
        Features = [];
        Opacity = 0.9;
    }

    /// <summary>The bound dynamic coverage source.</summary>
    public IDynamicCoverageSource Source => _source;

    /// <summary>Current rendering options.</summary>
    public DynamicCoverageRenderOptions RenderOptions
    {
        get
        {
            lock (_gate)
            {
                return _options;
            }
        }
    }

    /// <summary>Total number of individual tile repaints performed since creation (telemetry / test seam).</summary>
    public long TileRepaintCount { get; private set; }

    /// <summary>Number of tiles repainted in the most recent update batch (telemetry / test seam).</summary>
    public int LastRepaintedTileCount { get; private set; }

    /// <summary>Number of tiles currently cached in this layer.</summary>
    public int CachedTileCount
    {
        get
        {
            lock (_gate)
            {
                return _cache.Count;
            }
        }
    }

    /// <summary>
    /// Replaces rendering options (for example palette, display mode, relief
    /// shading, or safety contour) and repaints all currently resident tiles
    /// from the source's snapshots without re-ingesting pings.
    /// </summary>
    /// <param name="options">The new render options.</param>
    public void UpdateRenderOptions(DynamicCoverageRenderOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _options = options;
        }

        InvalidateAllTiles();
    }

    /// <summary>
    /// Repaints only <paramref name="dirtyTiles"/> and removes
    /// <paramref name="evictedTiles"/> from the tile cache, publishing the
    /// updated feature list to Mapsui.
    /// </summary>
    /// <param name="dirtyTiles">Tiles whose cell values changed.</param>
    /// <param name="evictedTiles">Tiles evicted or cleared from the source.</param>
    /// <returns>Number of tiles actually repainted.</returns>
    public int ApplyUpdates(
        IReadOnlyList<DynamicCoverageTileKey> dirtyTiles,
        IReadOnlyList<DynamicCoverageTileKey> evictedTiles)
    {
        ArgumentNullException.ThrowIfNull(dirtyTiles);
        ArgumentNullException.ThrowIfNull(evictedTiles);

        List<IFeature>? published = null;
        var repainted = 0;

        lock (_gate)
        {
            if (_disposed)
            {
                return 0;
            }

            var changed = false;
            for (var i = 0; i < evictedTiles.Count; i++)
            {
                if (_cache.Remove(evictedTiles[i], out var evicted))
                {
                    evicted.Dispose();
                    changed = true;
                }
            }

            var options = _options;
            var nowUtc = options.Clock?.Invoke() ?? DateTimeOffset.UtcNow;

            for (var i = 0; i < dirtyTiles.Count; i++)
            {
                var key = dirtyTiles[i];
                var snapshot = _source.GetTileSnapshot(key);
                if (snapshot is null || snapshot.PopulatedCellCount == 0)
                {
                    if (_cache.Remove(key, out var removed))
                    {
                        removed.Dispose();
                        changed = true;
                    }

                    continue;
                }

                if (_cache.TryGetValue(key, out var existing) && existing.Revision == snapshot.Revision)
                {
                    continue;
                }

                var rebuilt = RenderTile(snapshot, options, nowUtc);
                existing?.Dispose();
                _cache[key] = rebuilt;
                repainted++;
                changed = true;
            }

            LastRepaintedTileCount = repainted;
            TileRepaintCount += repainted;

            if (changed)
            {
                published = BuildFeatureListLocked();
            }
        }

        if (published is not null)
        {
            Features = published;
            DataHasChanged();
        }

        return repainted;
    }

    /// <summary>
    /// Forces all active tiles from the source to repaint under the current
    /// <see cref="RenderOptions"/> (used after palette, mode, or mariner
    /// contour changes).
    /// </summary>
    /// <returns>Number of tiles repainted.</returns>
    public int InvalidateAllTiles()
    {
        List<IFeature> published;
        var repainted = 0;

        lock (_gate)
        {
            if (_disposed)
            {
                return 0;
            }

            foreach (var entry in _cache.Values)
            {
                entry.Dispose();
            }

            _cache.Clear();

            var options = _options;
            var nowUtc = options.Clock?.Invoke() ?? DateTimeOffset.UtcNow;
            var activeKeys = _source.ActiveTileKeys;

            for (var i = 0; i < activeKeys.Count; i++)
            {
                var key = activeKeys[i];
                var snapshot = _source.GetTileSnapshot(key);
                if (snapshot is null || snapshot.PopulatedCellCount == 0)
                {
                    continue;
                }

                _cache[key] = RenderTile(snapshot, options, nowUtc);
                repainted++;
            }

            LastRepaintedTileCount = repainted;
            TileRepaintCount += repainted;
            published = BuildFeatureListLocked();
        }

        Features = published;
        DataHasChanged();
        return repainted;
    }

    /// <inheritdoc />
    public new void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var entry in _cache.Values)
            {
                entry.Dispose();
            }

            _cache.Clear();
        }

        Features = [];
        base.Dispose();
    }

    private List<IFeature> BuildFeatureListLocked()
    {
        var list = new List<IFeature>(_cache.Count * 2);
        // Raster tiles first, then traced safety contours on top.
        foreach (var tile in _cache.Values)
        {
            list.Add(tile.Raster);
        }

        foreach (var tile in _cache.Values)
        {
            for (var i = 0; i < tile.Contours.Count; i++)
            {
                list.Add(tile.Contours[i]);
            }
        }

        return list;
    }

    private static unsafe CachedTile RenderTile(
        DynamicCoverageTileSnapshot snapshot,
        DynamicCoverageRenderOptions options,
        DateTimeOffset nowUtc)
    {
        var size = snapshot.TileSize;
        var depth = snapshot.DepthSpan;
        var ticks = snapshot.LastObservedUtcTicksSpan;
        var pixelCount = size * size;
        var pixels = new uint[pixelCount];

        // Pre-resolve bathymetry colour bands.
        var bands = BuildBands(options.ColorScheme);
        var reliefFactors = options.Mode == DynamicCoverageRenderMode.Bathymetry
            && options.ReliefShading is { } relief
            ? ComputeRelief(snapshot, relief)
            : null;

        var maxAgeSeconds = options.MaxObservationAge is { } age && age > TimeSpan.Zero
            ? age.TotalSeconds
            : 0.0;
        var minAgeOpacity = Math.Clamp(options.MinAgeOpacity, 0f, 1f);
        var nowTicks = nowUtc.UtcTicks;
        var boundaryColor = options.SwathBoundaryColor;
        var drawBoundary = options.DrawSwathBoundary;
        var anomalyThreshold = Math.Max(0.05f, options.AnomalyThresholdMetres);

        for (var r = 0; r < size; r++)
        {
            var py = size - 1 - r;
            var rowOffset = r * size;
            var pyOffset = py * size;

            for (var c = 0; c < size; c++)
            {
                var idx = rowOffset + c;
                var d = depth[idx];
                if (float.IsNaN(d))
                {
                    continue;
                }

                // Determine cell base RGBA by active visualization mode.
                byte cr, cg, cb, ca;
                if (options.Mode == DynamicCoverageRenderMode.ChartDifference)
                {
                    var cellX = snapshot.OriginX + c * snapshot.CellSize;
                    var cellY = snapshot.OriginY + r * snapshot.CellSize;
                    var (lon, lat) = WebMercator.ToLonLat(cellX, cellY);
                    var refDepth = options.ReferenceDepthProvider?.Invoke(new GeoPosition(lat, lon));
                    (cr, cg, cb, ca) = ResolveAnomalyColor(d, refDepth, anomalyThreshold, options.Palette, c, py);
                }
                else
                {
                    (cr, cg, cb, ca) = ResolveBandColor(d, bands);
                    if (reliefFactors is not null)
                    {
                        var factor = reliefFactors[idx];
                        (cr, cg, cb) = ApplyReliefFactor(cr, cg, cb, factor);
                    }
                }

                // Swath perimeter accent on cells bordering unobserved space.
                if (drawBoundary && IsBoundaryCell(depth, size, r, c))
                {
                    (cr, cg, cb, ca) = BlendOver(cr, cg, cb, ca, boundaryColor.R, boundaryColor.G, boundaryColor.B, boundaryColor.A);
                }

                // Age fade for trailing history.
                if (maxAgeSeconds > 0.0 && ticks[idx] > 0)
                {
                    var elapsedSec = Math.Max(0.0, (nowTicks - ticks[idx]) / (double)TimeSpan.TicksPerSecond);
                    var frac = Math.Clamp(elapsedSec / maxAgeSeconds, 0.0, 1.0);
                    var ageAlpha = (float)(1.0 - frac * (1.0 - minAgeOpacity));
                    ca = (byte)Math.Clamp((int)Math.Round(ca * ageAlpha), 0, 255);
                }

                pixels[pyOffset + c] = PackPremulRgba(cr, cg, cb, ca);
            }
        }

        using var bmp = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        MemoryMarshal.AsBytes(pixels.AsSpan()).CopyTo(new Span<byte>((void*)bmp.GetPixels(), pixelCount * 4));
        var image = SKImage.FromBitmap(bmp);

        var extent = new MRect(snapshot.MinX, snapshot.MinY, snapshot.MaxX, snapshot.MaxY);
        var raster = new RasterFeature(new MRaster([], extent))
        {
            Styles = { new SmoothRasterStyle { Image = image } },
        };

        var contours = TraceSafetyContours(snapshot, options);
        return new CachedTile(snapshot.Revision, image, raster, contours);
    }

    private static float[]? ComputeRelief(DynamicCoverageTileSnapshot snapshot, ReliefShading relief)
    {
        if (snapshot.TileSize < 2)
        {
            return null;
        }

        // Convert Mercator cell spacing at tile centre latitude back to ground metres.
        var midY = (snapshot.MinY + snapshot.MaxY) * 0.5;
        var (_, midLat) = WebMercator.ToLonLat(snapshot.OriginX, midY);
        var groundSpacing = Math.Max(0.01, snapshot.CellSize * Math.Cos(midLat * Math.PI / 180.0));
        return relief.Compute(snapshot.DepthSpan, snapshot.TileSize, snapshot.TileSize, float.NaN, groundSpacing, groundSpacing);
    }

    private static IReadOnlyList<GeometryFeature> TraceSafetyContours(
        DynamicCoverageTileSnapshot snapshot,
        DynamicCoverageRenderOptions options)
    {
        if (options.Mode != DynamicCoverageRenderMode.Bathymetry
            || options.SafetyContourMetres is not { } safetyContour
            || !double.IsFinite(safetyContour)
            || snapshot.TileSize < 2)
        {
            return [];
        }

        var traced = IsolineTracer.Trace(
            snapshot.CopyDepthArray(),
            snapshot.TileSize,
            snapshot.TileSize,
            float.NaN,
            [safetyContour]);

        if (traced.Count == 0)
        {
            return [];
        }

        var color = options.SafetyContourColor;
        var style = new VectorStyle
        {
            Line = new Pen
            {
                Color = new MapsuiColor(color.R, color.G, color.B, color.A),
                Width = 2.0,
            },
        };

        var features = new List<GeometryFeature>(traced.Count);
        for (var i = 0; i < traced.Count; i++)
        {
            var pts = traced[i].Points;
            var vertexCount = pts.Length / 2;
            if (vertexCount < 2)
            {
                continue;
            }

            var coords = new Coordinate[vertexCount];
            for (var v = 0; v < vertexCount; v++)
            {
                var col = pts[v * 2];
                var row = pts[v * 2 + 1];
                var mx = snapshot.OriginX + col * snapshot.CellSize;
                var my = snapshot.OriginY + row * snapshot.CellSize;
                coords[v] = new Coordinate(mx, my);
            }

            var lineFeature = new GeometryFeature(new LineString(coords));
            lineFeature.Styles.Add(style);
            features.Add(lineFeature);
        }

        return features;
    }

    private static bool IsBoundaryCell(ReadOnlySpan<float> depth, int size, int r, int c)
    {
        if (r == 0 || r == size - 1 || c == 0 || c == size - 1)
        {
            return false;
        }

        return float.IsNaN(depth[(r - 1) * size + c])
            || float.IsNaN(depth[(r + 1) * size + c])
            || float.IsNaN(depth[r * size + (c - 1)])
            || float.IsNaN(depth[r * size + (c + 1)]);
    }

    private static (float Min, float Max, RgbaColor Color)[] BuildBands(CoverageColorScheme scheme)
    {
        var result = new (float Min, float Max, RgbaColor Color)[scheme.Bands.Count];
        for (var i = 0; i < scheme.Bands.Count; i++)
        {
            var band = scheme.Bands[i];
            result[i] = (band.MinValue, band.MaxValue, RgbaColor.FromHex(band.Color));
        }

        return result;
    }

    private static (byte R, byte G, byte B, byte A) ResolveBandColor(
        float depth,
        (float Min, float Max, RgbaColor Color)[] bands)
    {
        for (var i = 0; i < bands.Length; i++)
        {
            var b = bands[i];
            if (depth >= b.Min && depth < b.Max)
            {
                return (b.Color.R, b.Color.G, b.Color.B, b.Color.A);
            }
        }

        return bands.Length > 0
            ? (bands[^1].Color.R, bands[^1].Color.G, bands[^1].Color.B, bands[^1].Color.A)
            : ((byte)0x80, (byte)0xB8, (byte)0xE6, (byte)0xFF);
    }

    private static (byte R, byte G, byte B, byte A) ResolveAnomalyColor(
        float observedDepth,
        float? referenceDepth,
        float threshold,
        PaletteType palette,
        int px,
        int py)
    {
        if (referenceDepth is not { } refD || !float.IsFinite(refD))
        {
            // No chart reference available: neutral slate.
            return palette == PaletteType.Night
                ? ((byte)0x38, (byte)0x42, (byte)0x4A, (byte)0xB0)
                : ((byte)0x90, (byte)0xA4, (byte)0xAE, (byte)0xC0);
        }

        var delta = observedDepth - refD;
        var severeThreshold = Math.Max(1.5f, threshold * 2f);

        if (delta <= -severeThreshold)
        {
            // Significantly shoaler than charted: crimson + tight diagonal hatch (non-colour cue).
            var isHatch = ((px + py) & 3) == 0;
            if (isHatch)
            {
                return ((byte)0x3A, (byte)0x08, (byte)0x08, (byte)0xF0);
            }

            return palette == PaletteType.Night
                ? ((byte)0x9E, (byte)0x1F, (byte)0x1F, (byte)0xE8)
                : ((byte)0xE5, (byte)0x39, (byte)0x35, (byte)0xE8);
        }

        if (delta <= -threshold)
        {
            // Moderately shoaler than charted: amber + diagonal hatch.
            var isHatch = (px + py) % 6 == 0;
            if (isHatch)
            {
                return ((byte)0x4A, (byte)0x26, (byte)0x00, (byte)0xE0);
            }

            return palette == PaletteType.Night
                ? ((byte)0xA8, (byte)0x5C, (byte)0x00, (byte)0xE0)
                : ((byte)0xFB, (byte)0x8C, (byte)0x00, (byte)0xE0);
        }

        if (delta >= threshold)
        {
            // Deeper than charted: cool blue/teal.
            return palette == PaletteType.Night
                ? ((byte)0x14, (byte)0x4E, (byte)0x63, (byte)0xC8)
                : ((byte)0x26, (byte)0xA6, (byte)0x9A, (byte)0xCC);
        }

        // Within tolerance of chart: muted neutral green.
        return palette == PaletteType.Night
            ? ((byte)0x1F, (byte)0x42, (byte)0x2D, (byte)0xB0)
            : ((byte)0x81, (byte)0xC7, (byte)0x84, (byte)0xB8);
    }

    private static (byte R, byte G, byte B) ApplyReliefFactor(byte r, byte g, byte b, float factor)
    {
        if (factor == 1f)
        {
            return (r, g, b);
        }

        if (factor < 1f)
        {
            return (
                (byte)Math.Clamp((int)Math.Round(r * factor), 0, 255),
                (byte)Math.Clamp((int)Math.Round(g * factor), 0, 255),
                (byte)Math.Clamp((int)Math.Round(b * factor), 0, 255));
        }

        var lift = Math.Clamp(factor - 1f, 0f, 1f);
        return (
            (byte)Math.Clamp((int)Math.Round(r + (255 - r) * lift), 0, 255),
            (byte)Math.Clamp((int)Math.Round(g + (255 - g) * lift), 0, 255),
            (byte)Math.Clamp((int)Math.Round(b + (255 - b) * lift), 0, 255));
    }

    private static (byte R, byte G, byte B, byte A) BlendOver(
        byte dstR, byte dstG, byte dstB, byte dstA,
        byte srcR, byte srcG, byte srcB, byte srcA)
    {
        var a = srcA / 255f;
        var inv = 1f - a;
        return (
            (byte)Math.Clamp((int)Math.Round(srcR * a + dstR * inv), 0, 255),
            (byte)Math.Clamp((int)Math.Round(srcG * a + dstG * inv), 0, 255),
            (byte)Math.Clamp((int)Math.Round(srcB * a + dstB * inv), 0, 255),
            Math.Max(dstA, srcA));
    }

    private static uint PackPremulRgba(byte r, byte g, byte b, byte a)
    {
        if (a == 0)
        {
            return 0u;
        }

        if (a < 255)
        {
            r = (byte)((r * a + 127) / 255);
            g = (byte)((g * a + 127) / 255);
            b = (byte)((b * a + 127) / 255);
        }

        return (uint)(r | (g << 8) | (b << 16) | (a << 24));
    }

    private sealed class CachedTile : IDisposable
    {
        public CachedTile(
            long revision,
            SKImage image,
            RasterFeature raster,
            IReadOnlyList<GeometryFeature> contours)
        {
            Revision = revision;
            Image = image;
            Raster = raster;
            Contours = contours;
        }

        public long Revision { get; }

        public SKImage Image { get; }

        public RasterFeature Raster { get; }

        public IReadOnlyList<GeometryFeature> Contours { get; }

        public void Dispose() => Image.Dispose();
    }
}
