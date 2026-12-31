using System.Buffers;
using System.Numerics;

namespace EncDotNet.S100.Rendering.Scene;

/// <summary>
/// A uniform-grid spatial index over a bound base scene's area/line/pattern ops
/// (EPSG:3857 metres), built <b>once</b> when a scene is bound so the off-thread
/// tile walk (the viewer's <c>S100VectorTileRenderer.RasterizeTile</c>, and the
/// headless <c>VectorCompositeLayer</c>) can be scoped to the ops intersecting a
/// tile (+ gutter) instead of the whole cell. This implements
/// the long-specified but never-built base-plane index from the render-subsystem
/// design §3.3 ("query VectorScene ops intersecting tile+gutter — spatial index
/// over the scene") — the overlay plane already got its own index in #351
/// (<c>OverlaySpatialIndex</c>); this is the base-plane counterpart
/// (#332 cold tile-gen perf line under #347).
/// </summary>
/// <remarks>
/// <para>
/// Unlike the overlay index (each op is anchored at a single world point), base
/// ops are <i>extents</i> — polylines and polygons — so each op occupies a world
/// AABB and is inserted into <b>every</b> grid cell its bounds cover.
/// <see cref="Query"/> therefore de-duplicates and returns each matching op once,
/// in <b>ascending original op index</b> (S-100 Part 9 ascending drawing
/// priority), so a scoped tile rasterises with the identical z-order the
/// whole-cell scene would.
/// </para>
/// <para>
/// The query is a deliberate <i>conservative superset</i>: it intersects op world
/// bounding boxes against the tile AABB (no precise polygon test), and the
/// downstream <c>SkiaDisplayListRenderer</c> still applies the exact per-op
/// <c>ScaleVisibility</c> cull and pixel clip — so scoping never drops an op that
/// would otherwise be drawn (pixel-identical / fidelity neutral); it only bounds
/// the per-tile walk. Any base op whose geometry this index does not recognise is
/// treated as an always-candidate so it can never be missed.
/// </para>
/// <para>
/// The index holds no mutable state after construction, so it is safe to
/// <see cref="Query"/> concurrently from the multiple worker threads that
/// rasterise tiles. It touches no Skia or GPU objects — it is a pure-CPU
/// transform over the immutable paint-op IR — so it is independent of the render
/// thread's GPU-context lifetime rules (design §3.7 / Appendix F).
/// </para>
/// </remarks>
internal sealed class BaseSpatialIndex
{
    private readonly IReadOnlyList<PaintOp> _ops;
    private readonly double[] _minXs;
    private readonly double[] _minYs;
    private readonly double[] _maxXs;
    private readonly double[] _maxYs;

    // Ops whose geometry was not recognised (no world bbox): always candidates.
    private readonly List<int> _alwaysCandidates;

    private readonly double _minX;
    private readonly double _minY;
    private readonly double _maxX;
    private readonly double _maxY;
    private readonly double _invCellW;
    private readonly double _invCellH;
    private readonly int _cols;
    private readonly int _rows;
    private readonly List<int>[] _cells;

    /// <summary>The base ops, in original draw order.</summary>
    public IReadOnlyList<PaintOp> Ops => _ops;

    /// <summary>
    /// The west and east world X of every bounded op together, or
    /// <see langword="null"/> when no op has bounds.
    /// </summary>
    public (double MinX, double MaxX)? XSpan => _maxX >= _minX ? (_minX, _maxX) : null;

    /// <summary>
    /// The world bounds of every bounded op together, or <see langword="null"/>
    /// when no op has bounds.
    /// </summary>
    public (double MinX, double MinY, double MaxX, double MaxY)? Bounds =>
        _maxX >= _minX ? (_minX, _minY, _maxX, _maxY) : null;

    /// <summary>Whether some ops have no bounds and so meet every query.</summary>
    public bool HasUnboundedOps => _alwaysCandidates.Count > 0;

    /// <summary>Builds the index over <paramref name="baseScene"/>'s area/line ops.</summary>
    /// <param name="baseScene">The scene to index.</param>
    /// <param name="indexAnchors">
    /// Whether point and text ops are indexed by their anchor too. By default
    /// they are always candidates, which suits a tile walk with a fixed gutter
    /// (a symbol anchored past it can still reach into the tile). A caller whose
    /// query reaches as far as the renderer's anchor cull margin
    /// (<c>SkiaDisplayListRenderer.PointCullMarginPx</c>) can index them, since
    /// any anchor beyond the query is culled anyway.
    /// </param>
    public BaseSpatialIndex(VectorScene baseScene, bool indexAnchors = false)
    {
        ArgumentNullException.ThrowIfNull(baseScene);
        _ops = baseScene.Ops;
        int count = _ops.Count;

        _minXs = new double[count];
        _minYs = new double[count];
        _maxXs = new double[count];
        _maxYs = new double[count];
        _alwaysCandidates = new List<int>();

        // World bounds across all recognised op bboxes.
        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;
        int bounded = 0;
        for (int i = 0; i < count; i++)
        {
            if (TryBounds(_ops[i], indexAnchors, out var x0, out var y0, out var x1, out var y1))
            {
                _minXs[i] = x0; _minYs[i] = y0; _maxXs[i] = x1; _maxYs[i] = y1;
                if (x0 < minX) minX = x0;
                if (y0 < minY) minY = y0;
                if (x1 > maxX) maxX = x1;
                if (y1 > maxY) maxY = y1;
                bounded++;
            }
            else
            {
                // Sentinel that never intersects any finite query; the op is
                // served from _alwaysCandidates instead so it is never dropped.
                _minXs[i] = double.NaN;
                _alwaysCandidates.Add(i);
            }
        }

        if (bounded == 0)
        {
            // No bounded ops: a 1×1 grid that matches nothing. Always-candidates
            // (if any) are still served by Query.
            _cols = _rows = 1;
            _cells = new List<int>[1] { new() };
            _minX = _minY = 0;
            _maxX = _maxY = -1;
            _invCellW = _invCellH = 0;
            return;
        }

        // Aim for ~1 op per cell on average, capped so a pathological cluster
        // can't build a huge grid. A zero-width/height extent collapses that axis.
        int target = Math.Clamp((int)Math.Ceiling(Math.Sqrt(bounded)), 1, 256);
        _cols = (maxX > minX) ? target : 1;
        _rows = (maxY > minY) ? target : 1;
        _minX = minX;
        _minY = minY;
        _maxX = maxX;
        _maxY = maxY;
        double width = Math.Max(maxX - minX, double.Epsilon);
        double height = Math.Max(maxY - minY, double.Epsilon);
        // Nudge the divisor so the max coordinate maps to the last cell, not one past.
        _invCellW = _cols / (width * (1 + 1e-9));
        _invCellH = _rows / (height * (1 + 1e-9));

        _cells = new List<int>[_cols * _rows];
        for (int i = 0; i < count; i++)
        {
            if (double.IsNaN(_minXs[i]))
                continue;
            int c0 = ColOf(_minXs[i]), c1 = ColOf(_maxXs[i]);
            int r0 = RowOf(_minYs[i]), r1 = RowOf(_maxYs[i]);
            for (int r = r0; r <= r1; r++)
            {
                int rowBase = r * _cols;
                for (int c = c0; c <= c1; c++)
                    (_cells[rowBase + c] ??= new List<int>()).Add(i);
            }
        }
    }

    /// <summary>
    /// Returns the base ops whose world bounding box intersects the world AABB
    /// (<paramref name="minX"/>..<paramref name="maxY"/>), de-duplicated and in
    /// ascending original op order. A fresh list is allocated per call so the
    /// query is safe to run concurrently from worker threads.
    /// </summary>
    public List<PaintOp> Query(double minX, double minY, double maxX, double maxY) =>
        QueryAny([(minX, minY, maxX, maxY)]);

    /// <summary>
    /// Returns the deduplicated ops intersecting any of <paramref name="boxes"/>,
    /// in ascending original draw order. Used to redraw the local base patch
    /// behind multiple contour labels without drawing any shared area polygon
    /// more than once.
    /// </summary>
    public List<PaintOp> QueryAny(ReadOnlySpan<(double MinX, double MinY, double MaxX, double MaxY)> boxes)
    {
        if (boxes.IsEmpty)
            return [];

        int opCount = _ops.Count;
        if (opCount == 0)
            return [];

        bool anyValid = false;
        bool anyHitsGrid = false;
        for (int i = 0; i < boxes.Length; i++)
        {
            var box = boxes[i];
            if (box.MaxX < box.MinX || box.MaxY < box.MinY)
                continue;
            anyValid = true;
            if (!(box.MaxX < _minX || box.MinX > _maxX || box.MaxY < _minY || box.MinY > _maxY))
                anyHitsGrid = true;
        }

        if (!anyValid || (!anyHitsGrid && _alwaysCandidates.Count == 0))
            return [];

        int wordCount = (opCount + 63) >> 6;
        var bits = ArrayPool<ulong>.Shared.Rent(wordCount);
        bits.AsSpan(0, wordCount).Clear();
        try
        {
            foreach (var idx in _alwaysCandidates)
                bits[idx >> 6] |= 1UL << (idx & 63);

            if (anyHitsGrid)
            {
                for (int i = 0; i < boxes.Length; i++)
                {
                    var (minX, minY, maxX, maxY) = boxes[i];
                    if (maxX < minX || maxY < minY ||
                        maxX < _minX || minX > _maxX || maxY < _minY || minY > _maxY)
                    {
                        continue;
                    }

                    int c0 = ColOf(minX), c1 = ColOf(maxX);
                    int r0 = RowOf(minY), r1 = RowOf(maxY);
                    for (int r = r0; r <= r1; r++)
                    {
                        int rowBase = r * _cols;
                        for (int c = c0; c <= c1; c++)
                        {
                            var bucket = _cells[rowBase + c];
                            if (bucket is null)
                                continue;
                            // An op straddles multiple cells, so re-test its precise bbox to
                            // keep the candidate set tight (and naturally de-duplicate via the bitset).
                            for (int b = 0; b < bucket.Count; b++)
                            {
                                int idx = bucket[b];
                                if (_maxXs[idx] < minX || _minXs[idx] > maxX ||
                                    _maxYs[idx] < minY || _minYs[idx] > maxY)
                                {
                                    continue;
                                }

                                bits[idx >> 6] |= 1UL << (idx & 63);
                            }
                        }
                    }
                }
            }

            int matchCount = 0;
            for (int w = 0; w < wordCount; w++)
            {
                ulong word = bits[w];
                if (word != 0)
                    matchCount += BitOperations.PopCount(word);
            }

            if (matchCount == 0)
                return [];

            var results = new List<PaintOp>(matchCount);
            for (int w = 0; w < wordCount; w++)
            {
                ulong word = bits[w];
                if (word == 0)
                    continue;
                int baseIdx = w << 6;
                while (word != 0)
                {
                    int bit = BitOperations.TrailingZeroCount(word);
                    results.Add(_ops[baseIdx + bit]);
                    word &= word - 1;
                }
            }

            return results;
        }
        finally
        {
            ArrayPool<ulong>.Shared.Return(bits);
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> when <see cref="Query"/> over the same world
    /// AABB would return at least one op, without allocating. A tile whose bounds
    /// (+ gutter) intersect no base op rasterises to pure transparency, so the
    /// compositor uses this to skip such tiles entirely — no raster, no cache
    /// entry, no disk write and no per-frame blit — which keeps a cell's tile
    /// work proportional to the part of the viewport it actually covers rather
    /// than the whole viewport.
    /// </summary>
    public bool Intersects(double minX, double minY, double maxX, double maxY)
    {
        if (maxX < minX || maxY < minY)
            return false;
        if (_alwaysCandidates.Count > 0)
            return true;
        if (maxX < _minX || minX > _maxX || maxY < _minY || minY > _maxY)
            return false;

        int c0 = ColOf(minX), c1 = ColOf(maxX);
        int r0 = RowOf(minY), r1 = RowOf(maxY);
        for (int r = r0; r <= r1; r++)
        {
            int rowBase = r * _cols;
            for (int c = c0; c <= c1; c++)
            {
                var bucket = _cells[rowBase + c];
                if (bucket is null)
                    continue;
                foreach (var idx in bucket)
                {
                    if (_maxXs[idx] < minX || _minXs[idx] > maxX ||
                        _maxYs[idx] < minY || _minYs[idx] > maxY)
                        continue;
                    return true;
                }
            }
        }

        return false;
    }

    private int ColOf(double x)
    {
        int c = (int)((x - _minX) * _invCellW);
        return c < 0 ? 0 : (c >= _cols ? _cols - 1 : c);
    }

    private int RowOf(double y)
    {
        int r = (int)((y - _minY) * _invCellH);
        return r < 0 ? 0 : (r >= _rows ? _rows - 1 : r);
    }

    /// <summary>
    /// Computes the world AABB of a base op's geometry. Area/pattern ops use the
    /// exterior ring (holes are inside the shell); lines use the polyline; with
    /// <paramref name="indexAnchors"/>, points and text use their anchor.
    /// Returns <see langword="false"/> for op types this index does not model
    /// (those become always-candidates so they are never dropped).
    /// </summary>
    private static bool TryBounds(
        PaintOp op, bool indexAnchors, out double minX, out double minY, out double maxX, out double maxY)
    {
        switch (op)
        {
            case PointPaintOp point when indexAnchors:
                return AnchorBounds(point.World, point.PlacementArea, out minX, out minY, out maxX, out maxY);
            case TextPaintOp text when indexAnchors:
                return AnchorBounds(text.World, text.PlacementArea, out minX, out minY, out maxX, out maxY);
            case AreaPaintOp a:
                return TryRingBounds(a.WorldShell, out minX, out minY, out maxX, out maxY);
            case PatternAreaPaintOp p:
                return TryRingBounds(p.WorldShell, out minX, out minY, out maxX, out maxY);
            case LinePaintOp l:
                return TryRingBounds(l.World, out minX, out minY, out maxX, out maxY);
            default:
                minX = minY = maxX = maxY = 0;
                return false;
        }
    }

    // An anchor, widened to its surface when it is kept in the visible part
    // of it (it can then be drawn anywhere in the surface).
    private static bool AnchorBounds(
        (double X, double Y) anchor, PlacementArea? area,
        out double minX, out double minY, out double maxX, out double maxY)
    {
        (minX, minY) = anchor;
        (maxX, maxY) = anchor;
        if (area is not null)
        {
            minX = Math.Min(minX, area.MinX);
            minY = Math.Min(minY, area.MinY);
            maxX = Math.Max(maxX, area.MaxX);
            maxY = Math.Max(maxY, area.MaxY);
        }
        return true;
    }

    private static bool TryRingBounds(
        IReadOnlyList<(double X, double Y)> ring,
        out double minX, out double minY, out double maxX, out double maxY)
    {
        minX = minY = double.MaxValue;
        maxX = maxY = double.MinValue;
        if (ring is null || ring.Count == 0)
            return false;
        foreach (var (x, y) in ring)
        {
            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
        }
        return true;
    }
}
