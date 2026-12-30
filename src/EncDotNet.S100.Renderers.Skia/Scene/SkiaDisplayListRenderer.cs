using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Rendering.Scene;
using SkiaSharp;
using Svg.Skia;

namespace EncDotNet.S100.Renderers.Skia.Scene;

/// <summary>
/// A headless, direct-SkiaSharp renderer for the S-100 Part 9 vector
/// intermediate representation produced by <see cref="VectorSceneBuilder"/>.
/// Rasterises a <see cref="VectorScene"/> against a <see cref="Viewport"/> into
/// a standalone <see cref="SKBitmap"/> — the vector analogue of
/// <see cref="SkiaCoverageRenderer"/>, suitable for a tile-serving web API with
/// no Mapsui / GUI dependency.
/// </summary>
/// <remarks>
/// <para>The renderer supplies the second half of the S-100 projection that the
/// Mapsui backend delegates to its navigator: it projects the
/// <see cref="Viewport"/> geographic bounds to EPSG:3857 and maps that
/// rectangle linearly to pixels. Geometry is transformed world→screen, but
/// stroke widths, symbol sizes, and text sizes are realised in display pixels
/// per the IR unit contract (see <see cref="PaintOp"/>).</para>
/// <para><b>Scope.</b> This renders point, line, solid-area, tiled pattern-area,
/// and text ops. The renderer itself does not split geometry at the
/// antimeridian or the Web-Mercator pole limits: <see cref="VectorSceneBuilder"/>
/// already keeps rings within their own longitude frame, closes polar rings
/// along the pole and clips to the latitude limit (issue #760).</para>
/// </remarks>
public sealed class SkiaDisplayListRenderer : IVectorSceneRenderer<SKCanvas>
{
    /// <summary>Background colour cleared before painting. Defaults to transparent.</summary>
    public RgbaColor Background { get; set; } = RgbaColor.Transparent;

    /// <summary>
    /// Whether to apply S-100 Part 9 §11.1 scale-visibility culling using the
    /// viewport's <see cref="Viewport.ScaleDenominator"/>. Defaults to
    /// <see langword="true"/> (an explicit viewport carries a meaningful scale).
    /// Auto-fit / "render the whole dataset" callers set this to
    /// <see langword="false"/>, because the denominator synthesised from a
    /// fitted extent is not the dataset's compilation scale and would otherwise
    /// wrongly cull scale-ranged detail.
    /// </summary>
    public bool HonorScaleVisibility { get; set; } = true;

    /// <summary>
    /// Whether to apply the antimeridian seam-wrap in <see cref="WorldToScreen"/>
    /// (wrapping each op's world-X into the viewport's shifted longitude window
    /// when <c>MaxLongitude &gt; 180</c> or <c>MinLongitude &lt; −180</c>).
    /// Defaults to <see langword="true"/> so the headless single-viewport
    /// auto-fit path (issue #413) can gather geometry across the ±180° seam.
    /// <para>
    /// The <b>tiled</b> subsystem sets this to <see langword="false"/>: it
    /// rasterises each tile from a narrow per-tile viewport over geometry that is
    /// already positioned in a <i>continuous</i> EPSG:3857 X frame (longitudes
    /// may exceed +180° without wrapping). Under a per-tile window whose bounds
    /// both lie east of +180°, the seam-wrap would teleport the far vertices of
    /// large polygons that extend west of the tile back across the world,
    /// smearing them across the tile. Disabling the wrap keeps continuous
    /// geometry continuous; off-tile vertices simply project outside the tile
    /// and are clipped.
    /// </para>
    /// </summary>
    public bool EnableSeamWrap { get; set; } = true;

    /// <summary>
    /// Whether point symbols and text placed in the visible parts of a surface
    /// (S-100 Part 9 <c>AreaPlacement:VisibleParts</c>, see
    /// <see cref="PlacementArea"/>) move into the part of the surface in the
    /// viewport when their anchor is outside it. Defaults to
    /// <see langword="true"/>, for a viewport that is the whole display. A
    /// caller that draws a display in pieces, such as tiles, sets it to
    /// <see langword="false"/>, so each piece doesn't place its own copy.
    /// </summary>
    public bool KeepAreaSymbolsInView { get; set; } = true;

    /// <summary>
    /// Process-wide cache of parsed symbol pictures keyed by the resolved SVG
    /// content (<see cref="ResolvedSymbol.ProcessedSvg"/>). Parsing an SVG into
    /// an <see cref="SKPicture"/> via <see cref="SKSvg.CreateFromSvg(string)"/>
    /// is expensive, and the tiled subsystem's live overlay redraws every point
    /// symbol and sounding glyph on <i>every</i> frame (see
    /// <c>S100VectorTileRenderer.DrawOverlay</c>). The set of distinct symbol
    /// SVGs is small and bounded (symbol catalogue × palette), so caching the
    /// parsed picture across frames and tiles eliminates per-op re-parsing.
    /// </summary>
    /// <remarks>
    /// The cached value is the owning <see cref="SKSvg"/>, not the bare
    /// <see cref="SKPicture"/>: an <see cref="SKSvg"/> owns and disposes its
    /// <see cref="SKSvg.Picture"/>, so keeping a strong reference to the
    /// <see cref="SKSvg"/> keeps the picture's native resources alive (a GC'd
    /// <see cref="SKSvg"/> would finalise the picture out from under us). Entries
    /// are never evicted; the natural bound on distinct symbols keeps the cache
    /// small. <see cref="SKPicture"/> playback (<c>DrawPicture</c>) is
    /// thread-safe, and the cache is a <see cref="ConcurrentDictionary{TKey,TValue}"/>
    /// because tiles rasterise on background threads while the overlay draws on
    /// the render thread.
    /// </remarks>
    private static readonly ConcurrentDictionary<string, SKSvg?> SymbolPictureCache =
        new(StringComparer.Ordinal);

    /// <summary>
    /// Process-wide cache of rasterised symbol <i>sprites</i> for the live
    /// overlay's symbol atlas (#332 lever c2), keyed by
    /// (processed SVG, quantised symbol scale, quantised device scale). Replaying
    /// a vector <see cref="SKPicture"/> per point op per frame is the overlay hot
    /// path's steepest cost on dense "All" cells (~4 µs/op); blitting a
    /// once-rasterised <see cref="SKImage"/> instead removes the per-frame replay.
    /// <para>
    /// The sprite is rasterised at <c>symbolScale × deviceScale</c> device pixels
    /// so the 1:1 blit through the canvas's HiDPI matrix is crisp; a different
    /// device scale (e.g. moving the window to another monitor) keys a fresh
    /// sprite. <see cref="SKImage"/> is immutable and its CPU pixels are safe to
    /// share across threads, so — like <see cref="SymbolPictureCache"/> — this
    /// is a never-evicted <see cref="ConcurrentDictionary{TKey,TValue}"/> bounded
    /// by the small number of distinct symbols in a cell. A <see langword="null"/>
    /// value caches "do not atlas this symbol" (unparseable, or larger than
    /// <see cref="MaxSpriteDimensionPx"/>) so the miss is not re-probed each frame.
    /// </para>
    /// </summary>
    private static readonly ConcurrentDictionary<(string Svg, int ScaleMilli, int DeviceMilli), SymbolSprite?> SymbolSpriteCache = new();

    /// <summary>
    /// Sampling for the atlas blit. The sprite is rasterised at device resolution
    /// and drawn 1:1 in device space, so linear sampling only matters for the
    /// fractional sub-pixel anchor placement; it matches the antialiased vector
    /// edge to within a pixel.
    /// </summary>
    private static readonly SKSamplingOptions SpriteSampling = new(SKFilterMode.Linear, SKMipmapMode.None);

    /// <summary>
    /// Maximum width/height (device px) of a cached symbol sprite. Symbols larger
    /// than this fall back to the vector <c>DrawPicture</c> path rather than
    /// rasterising a large image; normal point symbols are a few tens of pixels.
    /// </summary>
    private const int MaxSpriteDimensionPx = 1024;

    /// <summary>A once-rasterised symbol sprite plus the picture bounds it covers.</summary>
    private sealed class SymbolSprite
    {
        /// <summary>The rasterised symbol, in device pixels at the keyed scale.</summary>
        public required SKImage Image { get; init; }

        /// <summary>The symbol picture's cull rect (display px), for pivot/placement math.</summary>
        public required SKRect Bounds { get; init; }
    }

    /// <summary>
    /// Process-wide cache of how a label splits into runs, keyed by the primary
    /// face and the text. <see langword="null"/> means the primary face has every
    /// glyph, the common case for soundings and most labels. Working this out
    /// probes every codepoint, so it must not be repeated for each label in each
    /// frame. Entries are never evicted; the number of distinct label strings in
    /// the loaded cells keeps it small. Concurrent because tiles and the overlay
    /// draw text from different threads.
    /// </summary>
    private static readonly ConcurrentDictionary<(SKTypeface Face, string Text), TextRun[]?> TextRunCache = new();

    /// <summary>
    /// Process-wide cache of fallback <see cref="SKFont"/>s keyed by their
    /// typeface, pixel size and horizontal skew, so a non-ASCII (or slanted
    /// non-ASCII) label does not allocate and destroy a native font handle
    /// every frame. App-lifetime, like the faces <see cref="FontFallback"/>
    /// returns.
    /// </summary>
    private static readonly ConcurrentDictionary<(SKTypeface Face, float SizePx, float SkewX), SKFont> FallbackFontCache = new();

    /// <summary>Part of a label drawn with one face; a null face is the label's own.</summary>
    private readonly record struct TextRun(string Text, SKTypeface? Face);

    /// <summary>
    /// The runs <paramref name="text"/> is drawn in, or <see langword="null"/>
    /// when <paramref name="primary"/> can draw all of it. Characters it lacks
    /// go to an installed face from <see cref="FontFallback"/>, which avoids
    /// <c>.notdef</c> boxes.
    /// </summary>
    private static TextRun[]? RunsFor(SKTypeface? primary, string text)
    {
        if (primary is null || string.IsNullOrEmpty(text))
            return null;

        return TextRunCache.GetOrAdd((primary, text), static key =>
        {
            var (face, text) = key;
            if (face.ContainsGlyphs(text))
                return null;

            var style = FontFallback.StyleOf(text);
            return
            [
                .. SegmentRuns(text, cp => face.ContainsGlyph(cp) ? null : FontFallback.Match(cp, style))
                    .Select(run => new TextRun(text.Substring(run.Start, run.Length), run.Face as SKTypeface)),
            ];
        });
    }

    /// <summary>
    /// Process-wide cache of decoded raster pattern tiles keyed weakly by the
    /// encoded <see cref="PatternAreaPaintOp.TilePng"/> byte array. Pattern PNG
    /// buffers are interned per pattern/palette by the asset cache and shared
    /// across ops and tiles; decoding once to an immutable raster
    /// <see cref="SKImage"/> eliminates per-tile PNG decoding and lets Skia
    /// reuse mipmaps across tiles while auto-collecting when a palette/scene is
    /// released.
    /// </summary>
    private static readonly ConditionalWeakTable<byte[], DecodedPatternImage> PatternImageCache = new();

    private sealed class DecodedPatternImage(SKImage? image)
    {
        public SKImage? Image { get; } = image;
    }

    private static SKImage? GetPatternImage(byte[] tilePng)
    {
        if (tilePng is null || tilePng.Length == 0)
            return null;

        return PatternImageCache.GetValue(tilePng, static png =>
        {
            using var decoded = SKBitmap.Decode(png);
            if (decoded is null)
                return new DecodedPatternImage(null);
            decoded.SetImmutable();
            return new DecodedPatternImage(SKImage.FromBitmap(decoded));
        }).Image;
    }

    /// <summary>
    /// Half-extent, in display pixels, by which the point/text cull rectangle is
    /// grown beyond the viewport so a symbol or label whose <i>anchor</i> sits
    /// just off-screen but whose body is partly visible is still drawn. Sized to
    /// comfortably exceed the largest compound symbol / point-anchored label.
    /// Exposed so callers that supply an explicit cull rectangle (e.g. the live
    /// overlay under a rotated viewport) inflate by the same margin.
    /// </summary>
    public const float PointCullMarginPx = 256f;

    /// <summary>
    /// Returns the parsed picture for <paramref name="processedSvg"/>, parsing
    /// and caching it on first use. Returns <see langword="null"/> when the SVG
    /// cannot be parsed.
    /// </summary>
    internal static SKPicture? GetSymbolPicture(string processedSvg)
    {
        var svg = SymbolPictureCache.GetOrAdd(processedSvg, static content =>
        {
            try
            {
                return SKSvg.CreateFromSvg(content);
            }
            catch
            {
                return null;
            }
        });
        return svg?.Picture;
    }

    /// <summary>
    /// Renders the scene at the requested viewport, returning a new bitmap of
    /// <see cref="Viewport.WidthPixels"/> × <see cref="Viewport.HeightPixels"/>.
    /// The caller owns the returned bitmap.
    /// </summary>
    public SKBitmap Render(VectorScene scene, Viewport viewport)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(viewport);

        var bitmap = new SKBitmap(
            viewport.WidthPixels, viewport.HeightPixels, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(Background.ToSkia());

        RenderOnto(canvas, scene, viewport);
        canvas.Flush();
        return bitmap;
    }

    /// <summary>
    /// Draws <paramref name="scene"/> onto an existing <paramref name="canvas"/>
    /// using <paramref name="viewport"/>'s world→screen projection, without
    /// allocating or clearing a backing bitmap and without flushing the canvas.
    /// This lets a caller composite a display list directly onto a foreground
    /// surface — e.g. the tiled subsystem's live screen-space symbol/text
    /// overlay, which must be drawn at constant on-screen size (the tiled base
    /// plane is rasterised at a discrete band resolution and then scaled, so any
    /// op baked into it scales with zoom; ops drawn here against the live
    /// viewport do not).
    /// </summary>
    /// <param name="canvas">The destination canvas. Not cleared or flushed.</param>
    /// <param name="scene">The display list to draw.</param>
    /// <param name="viewport">The live viewport whose projection places the ops.</param>
    public void RenderOnto(SKCanvas canvas, VectorScene scene, Viewport viewport)
        => RenderOnto(canvas, scene, viewport, pointCullBounds: null);

    /// <summary>
    /// Draws <paramref name="scene"/> onto <paramref name="surface"/> for the
    /// pluggable <see cref="IVectorSceneRenderer{TSurface}"/> seam. Delegates to
    /// <see cref="RenderOnto(SKCanvas, VectorScene, Viewport)"/>; the canvas is
    /// neither cleared nor flushed.
    /// </summary>
    /// <param name="surface">The destination canvas.</param>
    /// <param name="scene">The display list to draw, in Part 9 draw order.</param>
    /// <param name="viewport">The viewport whose projection places the ops.</param>
    void IVectorSceneRenderer<SKCanvas>.Render(SKCanvas surface, VectorScene scene, Viewport viewport)
        => RenderOnto(surface, scene, viewport);

    /// <summary>
    /// As <see cref="RenderOnto(SKCanvas, VectorScene, Viewport)"/>, but culls
    /// point and point-anchored text ops whose projected anchor falls outside
    /// <paramref name="pointCullBounds"/> (in viewport pixel space) before any
    /// per-op work — avoiding the cost of parsing a symbol SVG or measuring a
    /// label that cannot be visible. When <paramref name="pointCullBounds"/> is
    /// <see langword="null"/>, the cull rectangle is the viewport inflated by
    /// <see cref="PointCullMarginPx"/>. A caller that rotates the canvas (the
    /// live overlay under a rotated viewport) must pass an explicit rectangle
    /// expanded to the rotated viewport's bounding box, since this method draws
    /// in pre-rotation pixel space.
    /// </summary>
    /// <param name="canvas">The destination canvas. Not cleared or flushed.</param>
    /// <param name="scene">The display list to draw.</param>
    /// <param name="viewport">The live viewport whose projection places the ops.</param>
    /// <param name="pointCullBounds">
    /// Pixel-space rectangle outside which point/text ops are skipped, or
    /// <see langword="null"/> to derive it from the viewport plus the symbol
    /// margin.
    /// </param>
    public void RenderOnto(SKCanvas canvas, VectorScene scene, Viewport viewport, SKRect? pointCullBounds)
        => RenderOnto(canvas, scene, viewport, new OverlayDrawOptions { PointCullBounds = pointCullBounds });

    /// <summary>
    /// As <see cref="RenderOnto(SKCanvas, VectorScene, Viewport, SKRect?)"/>, but
    /// driven by <paramref name="options"/> so the tiled subsystem's live label
    /// plane can: suppress decluttered text
    /// (<see cref="OverlayDrawOptions.SuppressedText"/>), keep labels and
    /// screen-relative symbols <b>upright</b> under a rotated viewport by
    /// rotating each point and text <i>anchor</i> about the screen centre while
    /// drawing glyphs unrotated
    /// (<see cref="OverlayDrawOptions.AnchorRotationDegrees"/>), and draw the
    /// point and text passes separately
    /// (<see cref="OverlayDrawOptions.DrawPoints"/> /
    /// <see cref="OverlayDrawOptions.DrawText"/>). The defaults reproduce the
    /// plain overlay behaviour (draw everything, no suppression, no rotation).
    /// </summary>
    /// <param name="canvas">The destination canvas. Not cleared or flushed.</param>
    /// <param name="scene">The display list to draw.</param>
    /// <param name="viewport">The live viewport whose projection places the ops.</param>
    /// <param name="options">Overlay draw controls; see <see cref="OverlayDrawOptions"/>.</param>
    public void RenderOnto(SKCanvas canvas, VectorScene scene, Viewport viewport, OverlayDrawOptions options)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(viewport);
        ArgumentNullException.ThrowIfNull(options);

        var transform = WorldToScreen.Create(viewport, EnableSeamWrap);
        double denom = viewport.ScaleDenominator;
        ViewExtent? view = KeepAreaSymbolsInView ? ViewExtent.Of(viewport) : null;

        var cullBounds = options.PointCullBounds ?? new SKRect(
            -PointCullMarginPx,
            -PointCullMarginPx,
            viewport.WidthPixels + PointCullMarginPx,
            viewport.HeightPixels + PointCullMarginPx);

        var suppressed = options.SuppressedText;
        double anchorRotationDeg = options.AnchorRotationDegrees;
        float centerX = options.ScreenCenterX;
        float centerY = options.ScreenCenterY;

        // Base clip rectangle in viewport pixel space for polygon fill culling
        // and shading. When the caller supplies FillClipBounds (e.g. a tile's
        // stored core+apron crop inside a larger guttered raster), fills are
        // restricted to that sub-rectangle while strokes keep the full canvas.
        var areaClipBase = options.FillClipBounds ?? (canvas.GetLocalClipBounds(out var localClip)
            && localClip.Width > 0 && localClip.Height > 0
            && float.IsFinite(localClip.Left) && float.IsFinite(localClip.Right)
            && float.IsFinite(localClip.Top) && float.IsFinite(localClip.Bottom)
            ? localClip
            : new SKRect(0, 0, viewport.WidthPixels, viewport.HeightPixels));

        // Per-render reusable area/pattern resources (SKPath, SKPaints, clip
        // buffers, and per-render SKShader cache). Lazily created because
        // overlay passes draw only points and text.
        AreaDrawScratch? areaScratch = null;

        // Per-render reusable text resources. The live overlay redraws every
        // sounding/label per frame; allocating an SKFont + SKPaint per text op
        // (S-100 "All" scenes have thousands) churns native handles. A single
        // scratch reuses one paint and caches fonts by pixel size (soundings
        // share a size), disposed once when the render completes.
        TextDrawScratch? textScratch = null;

        // Per-render reusable line resources; see LineDrawScratch. Lazily
        // created because text/point-only overlay passes draw no lines.
        LineDrawScratch? lineScratch = null;

        // Regions punched out of matching feature line strokes behind inline
        // contour labels (TextPaintOp.KnockoutLine). Supplied explicitly when
        // lines and text are drawn in separate passes (rotated composites and
        // tiled live overlays), or collected directly from scene.Ops for a
        // single-pass render.
        Dictionary<string, List<LineKnockout>>? lineKnockouts = null;

        try
        {
            if (options.DrawAreasAndLines)
            {
                if (options.LineKnockouts is { Count: > 0 } suppliedKnockouts)
                {
                    lineKnockouts = IndexLineKnockouts(suppliedKnockouts);
                }
                else if (options.DrawText)
                {
                    var collected = CollectLineKnockouts(
                        scene, transform, view, denom, cullBounds, suppressed,
                        anchorRotationDeg, centerX, centerY,
                        inverseRotateToNorthUp: false, ref textScratch);
                    if (collected is { Count: > 0 })
                        lineKnockouts = IndexLineKnockouts(collected);
                }
            }

            foreach (var op in scene.Ops)
            {
                if (HonorScaleVisibility && !ScaleVisibility.IsVisibleAtScale(op, denom))
                    continue;

                switch (op)
                {
                    case AreaPaintOp area when options.DrawAreasAndLines:
                        areaScratch ??= new AreaDrawScratch();
                        DrawArea(canvas, area, transform, areaClipBase, areaScratch);
                        break;
                    case PatternAreaPaintOp pattern when options.DrawAreasAndLines:
                        areaScratch ??= new AreaDrawScratch();
                        DrawPatternArea(canvas, pattern, transform, areaClipBase, areaScratch);
                        break;
                    case LinePaintOp line when options.DrawAreasAndLines:
                        lineScratch ??= new LineDrawScratch();
                        DrawLine(canvas, line, transform, cullBounds, lineScratch, lineKnockouts);
                        break;
                    case PointPaintOp point when options.DrawPoints:
                        DrawPoint(canvas, point, view?.Anchor(point) ?? point.World, transform, cullBounds,
                            options.UseSymbolAtlas, options.DeviceScale,
                            anchorRotationDeg, centerX, centerY);
                        break;
                    case TextPaintOp text when options.DrawText:
                        if (suppressed is not null && suppressed.Contains(text))
                            break;
                        textScratch ??= new TextDrawScratch();
                        DrawText(canvas, text, view?.Anchor(text) ?? text.World, transform, cullBounds, textScratch,
                            anchorRotationDeg, centerX, centerY);
                        break;
                }
            }
        }
        finally
        {
            areaScratch?.Dispose();
            textScratch?.Dispose();
            lineScratch?.Dispose();
        }
    }

    private static void DrawArea(
        SKCanvas canvas,
        AreaPaintOp op,
        WorldToScreen t,
        SKRect clipBase,
        AreaDrawScratch scratch)
    {
        if (op.WorldShell.Count < 3)
            return;

        bool hasFill = op.Fill.A > 0;
        bool hasOutline = op.OutlineWidthPx > 0 && op.OutlineColor.A > 0;
        if (!hasFill && !hasOutline)
            return;

        // Inflate past the visible clip so antialiased edges and outline miter
        // joins outside the viewport never leak artificial clip edges inward.
        float margin = hasOutline ? MathF.Max(4f, (float)op.OutlineWidthPx * 2.5f + 4f) : 4f;
        var clip = new SKRect(
            clipBase.Left - margin,
            clipBase.Top - margin,
            clipBase.Right + margin,
            clipBase.Bottom + margin);

        var path = scratch.Path;
        path.Rewind();
        path.FillType = SKPathFillType.EvenOdd;
        if (!AddRing(path, op.WorldShell, t, clip, scratch))
            return;

        foreach (var hole in op.WorldHoles)
            AddRing(path, hole, t, clip, scratch);

        if (hasFill)
        {
            var fill = scratch.FillPaint;
            fill.Color = op.Fill.ToSkia();
            canvas.DrawPath(path, fill);
        }

        if (hasOutline)
        {
            var outline = scratch.OutlinePaint;
            outline.Color = op.OutlineColor.ToSkia();
            outline.StrokeWidth = (float)op.OutlineWidthPx;
            canvas.DrawPath(path, outline);
        }
    }

    /// <summary>
    /// Fills the polygon with the op's tiled pattern. The repeat anchor is the
    /// world (0, 0) point projected to screen space, matching the Mapsui
    /// <c>AnchoredPatternFillStyle</c> contract so the pattern grid is global
    /// (overlapping polygons sharing a pattern align seamlessly across their
    /// boundary, avoiding moiré).
    /// </summary>
    private static void DrawPatternArea(
        SKCanvas canvas,
        PatternAreaPaintOp op,
        WorldToScreen t,
        SKRect clipBase,
        AreaDrawScratch scratch)
    {
        if (op.WorldShell.Count < 3)
            return;

        var tileImage = GetPatternImage(op.TilePng);
        if (tileImage is null)
            return;

        const float margin = 4f;
        var clip = new SKRect(
            clipBase.Left - margin,
            clipBase.Top - margin,
            clipBase.Right + margin,
            clipBase.Bottom + margin);

        var path = scratch.Path;
        path.Rewind();
        path.FillType = SKPathFillType.EvenOdd;
        if (!AddRing(path, op.WorldShell, t, clip, scratch))
            return;

        foreach (var hole in op.WorldHoles)
            AddRing(path, hole, t, clip, scratch);

        var drawBounds = path.Bounds;
        drawBounds.Intersect(clipBase);
        if (drawBounds.IsEmpty)
            return;

        var shader = scratch.GetPatternShader(canvas, tileImage, t);
        var paint = scratch.PatternPaint;
        paint.Shader = shader;

        canvas.Save();
        canvas.ClipPath(path, antialias: true);
        canvas.DrawRect(drawBounds, paint);
        canvas.Restore();
    }

    /// <summary>
    /// A screen-space footprint punched out of <see cref="LinePaintOp"/>
    /// strokes matching <paramref name="FeatureReference"/>. When
    /// <paramref name="Quad"/> is <see langword="null"/>, the knockout is the
    /// axis-aligned rectangle <paramref name="Bounds"/>; otherwise
    /// <paramref name="Quad"/> holds the inverse-rotated shape in north-up
    /// pixel space and <paramref name="Bounds"/> is its bounding box.
    /// </summary>
    internal readonly record struct LineKnockout(string FeatureReference, SKRect Bounds, SKPath? Quad);

    /// <summary>
    /// Whether <paramref name="scene"/> contains any text op that opts into
    /// line knockout (<see cref="TextPaintOp.KnockoutLine"/>).
    /// </summary>
    internal static bool HasKnockoutLabels(VectorScene scene)
    {
        foreach (var op in scene.Ops)
        {
            if (op is TextPaintOp { KnockoutLine: true } text && !string.IsNullOrEmpty(text.Text))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Collects knockout regions for visible, non-suppressed
    /// <see cref="TextPaintOp"/>s with <see cref="TextPaintOp.KnockoutLine"/>
    /// set. Returns <see langword="null"/> when none apply. When
    /// <paramref name="inverseRotateToNorthUp"/> is <see langword="true"/> and
    /// <paramref name="anchorRotationDegrees"/> is non-zero, each upright label
    /// rectangle is inverse-rotated back into north-up space as a closed
    /// <see cref="SKPath"/> quad owned by the caller.
    /// </summary>
    internal static List<LineKnockout>? CollectLineKnockouts(
        VectorScene scene,
        Viewport viewport,
        SKRect cullBounds,
        bool honorScaleVisibility,
        bool enableSeamWrap,
        bool keepAreaSymbolsInView,
        IReadOnlySet<TextPaintOp>? suppressed,
        double anchorRotationDegrees,
        float centerX,
        float centerY,
        bool inverseRotateToNorthUp)
    {
        var transform = WorldToScreen.Create(viewport, enableSeamWrap);
        ViewExtent? view = keepAreaSymbolsInView ? ViewExtent.Of(viewport) : null;
        using var textScratch = new TextDrawScratch();
        var scratch = textScratch;
        return CollectLineKnockoutsCore(
            scene, transform, view, honorScaleVisibility, viewport.ScaleDenominator,
            cullBounds, suppressed, anchorRotationDegrees, centerX, centerY,
            inverseRotateToNorthUp, ref scratch);
    }

    private List<LineKnockout>? CollectLineKnockouts(
        VectorScene scene,
        WorldToScreen transform,
        ViewExtent? view,
        double denom,
        SKRect cullBounds,
        IReadOnlySet<TextPaintOp>? suppressed,
        double anchorRotationDeg,
        float centerX,
        float centerY,
        bool inverseRotateToNorthUp,
        ref TextDrawScratch? textScratch) =>
        CollectLineKnockoutsCore(
            scene, transform, view, HonorScaleVisibility, denom,
            cullBounds, suppressed, anchorRotationDeg, centerX, centerY,
            inverseRotateToNorthUp, ref textScratch);

    private static List<LineKnockout>? CollectLineKnockoutsCore(
        VectorScene scene,
        WorldToScreen transform,
        ViewExtent? view,
        bool honorScaleVisibility,
        double denom,
        SKRect cullBounds,
        IReadOnlySet<TextPaintOp>? suppressed,
        double anchorRotationDeg,
        float centerX,
        float centerY,
        bool inverseRotateToNorthUp,
        ref TextDrawScratch? textScratch)
    {
        List<LineKnockout>? result = null;
        foreach (var op in scene.Ops)
        {
            if (op is not TextPaintOp { KnockoutLine: true } text || string.IsNullOrEmpty(text.Text))
                continue;
            if (honorScaleVisibility && !ScaleVisibility.IsVisibleAtScale(text, denom))
                continue;
            if (suppressed is not null && suppressed.Contains(text))
                continue;

            var (ax, ay) = transform.Project(view?.Anchor(text) ?? text.World);
            (ax, ay) = RotateAbout(ax, ay, centerX, centerY, anchorRotationDeg);
            if (!cullBounds.Contains(ax + (float)text.OffsetXpx, ay + (float)text.OffsetYpx))
                continue;

            textScratch ??= new TextDrawScratch();
            var rect = LayoutText(text, ax, ay, textScratch).Background;
            if (rect.Width <= 0 || rect.Height <= 0)
                continue;

            if (inverseRotateToNorthUp && anchorRotationDeg != 0)
            {
                var quad = CreateRotatedQuad(rect, centerX, centerY, -anchorRotationDeg);
                (result ??= []).Add(new LineKnockout(text.FeatureReference, quad.Bounds, quad));
            }
            else
            {
                (result ??= []).Add(new LineKnockout(text.FeatureReference, rect, Quad: null));
            }
        }

        return result;
    }

    private static Dictionary<string, List<LineKnockout>> IndexLineKnockouts(IReadOnlyList<LineKnockout> knockouts)
    {
        var map = new Dictionary<string, List<LineKnockout>>(StringComparer.Ordinal);
        foreach (var knockout in knockouts)
        {
            if (!map.TryGetValue(knockout.FeatureReference, out var list))
                map[knockout.FeatureReference] = list = new List<LineKnockout>(1);
            list.Add(knockout);
        }

        return map;
    }

    /// <summary>
    /// Returns the closed 4-corner polygon of <paramref name="rect"/> rotated
    /// about (<paramref name="cx"/>, <paramref name="cy"/>) by
    /// <paramref name="degrees"/> (same convention as <see cref="RotateAbout"/>).
    /// </summary>
    internal static SKPath CreateRotatedQuad(SKRect rect, float cx, float cy, double degrees)
    {
        var (x0, y0) = RotateAbout(rect.Left, rect.Top, cx, cy, degrees);
        var (x1, y1) = RotateAbout(rect.Right, rect.Top, cx, cy, degrees);
        var (x2, y2) = RotateAbout(rect.Right, rect.Bottom, cx, cy, degrees);
        var (x3, y3) = RotateAbout(rect.Left, rect.Bottom, cx, cy, degrees);
        var path = new SKPath();
        path.MoveTo(x0, y0);
        path.LineTo(x1, y1);
        path.LineTo(x2, y2);
        path.LineTo(x3, y3);
        path.Close();
        return path;
    }

    /// <summary>
    /// Returns the axis-aligned bounding box of <paramref name="rect"/> rotated
    /// about (<paramref name="cx"/>, <paramref name="cy"/>) by
    /// <paramref name="degrees"/>.
    /// </summary>
    internal static SKRect RotateRectBounds(SKRect rect, float cx, float cy, double degrees)
    {
        if (degrees == 0)
            return rect;

        var (x0, y0) = RotateAbout(rect.Left, rect.Top, cx, cy, degrees);
        var (x1, y1) = RotateAbout(rect.Right, rect.Top, cx, cy, degrees);
        var (x2, y2) = RotateAbout(rect.Right, rect.Bottom, cx, cy, degrees);
        var (x3, y3) = RotateAbout(rect.Left, rect.Bottom, cx, cy, degrees);
        return new SKRect(
            Math.Min(Math.Min(x0, x1), Math.Min(x2, x3)),
            Math.Min(Math.Min(y0, y1), Math.Min(y2, y3)),
            Math.Max(Math.Max(x0, x1), Math.Max(x2, x3)),
            Math.Max(Math.Max(y0, y1), Math.Max(y2, y3)));
    }

    private static void DrawLine(
        SKCanvas canvas,
        LinePaintOp op,
        WorldToScreen t,
        SKRect cullBounds,
        LineDrawScratch scratch,
        Dictionary<string, List<LineKnockout>>? lineKnockouts)
    {
        int count = op.World.Count;
        if (count < 2)
            return;

        // Project every vertex once, into the scratch buffer, tracking the
        // polyline's screen-space bounding box so an off-view line can be culled
        // before the (native) DrawPath — matching DrawPoint's cull discipline.
        var points = scratch.RentPoints(count);
        ProjectPoints(op.World, points, t, out float minX, out float minY, out float maxX, out float maxY);

        float width = (float)op.WidthPx;

        // Pad the bbox by half the stroke width so a wide line whose centreline
        // sits just outside the cull rectangle (but whose stroke would still
        // paint inside it) is not wrongly culled. Round joins/caps stay within
        // half the stroke width of the geometry. Symbols along the line reach
        // further, by up to their own size.
        float pad = op.Symbols.Count > 0 ? Math.Max(width * 0.5f, LineSymbolMarginPx) : width * 0.5f;
        if (maxX + pad < cullBounds.Left || minX - pad > cullBounds.Right ||
            maxY + pad < cullBounds.Top || minY - pad > cullBounds.Bottom)
        {
            return;
        }

        List<LineKnockout>? matchingKnockouts = null;
        if (lineKnockouts is not null && lineKnockouts.TryGetValue(op.FeatureReference, out var candidates))
        {
            var lineBounds = new SKRect(minX - pad, minY - pad, maxX + pad, maxY + pad);
            foreach (var knockout in candidates)
            {
                if (knockout.Bounds.IntersectsWith(lineBounds))
                    (matchingKnockouts ??= []).Add(knockout);
            }
        }

        bool clipped = matchingKnockouts is not null;
        if (clipped)
        {
            canvas.Save();
            foreach (var knockout in matchingKnockouts!)
            {
                if (knockout.Quad is { } quad)
                    canvas.ClipPath(quad, SKClipOperation.Difference, antialias: true);
                else
                    canvas.ClipRect(knockout.Bounds, SKClipOperation.Difference, antialias: true);
            }
        }

        try
        {
            if (!op.Stroke)
            {
                DrawLineSymbols(canvas, op, points.AsSpan(0, count), cullBounds);
                return;
            }

            var paint = scratch.Paint;
            paint.Color = op.Color.ToSkia();
            paint.StrokeWidth = width;

            float[]? dashPattern = null;
            if (op.DashArrayPx is { Count: > 0 } dashArray)
            {
                if (dashArray is float[] arr)
                {
                    dashPattern = arr;
                }
                else
                {
                    dashPattern = scratch.CopyDashPattern(dashArray);
                }
            }
            else if (op.DefaultDash)
            {
                float d = (float)Math.Max(op.WidthPx * 3.0, 3.0);
                dashPattern = scratch.DefaultDashPattern(d);
            }

            var path = scratch.Path;

            // A line that stays near the cull rectangle is stroked whole. One that
            // reaches far past it (a long route leg when zoomed in) is clipped to
            // the rectangle first: a dash effect walks the whole path, so stroking
            // it unclipped costs its full projected length, nearly all off screen.
            // The clip margin keeps caps and joins at the cut off screen.
            float margin = width + LineClipMarginPx;
            var clip = new SKRect(
                cullBounds.Left - margin, cullBounds.Top - margin,
                cullBounds.Right + margin, cullBounds.Bottom + margin);
            if (minX >= clip.Left && maxX <= clip.Right && minY >= clip.Top && maxY <= clip.Bottom)
            {
                path.Rewind();
                path.AddPoly(points.AsSpan(0, count), close: false);
                paint.PathEffect = dashPattern is null ? null : scratch.DashFor(dashPattern, (float)op.DashPhasePx);
                canvas.DrawPath(path, paint);
            }
            else
            {
                DrawClippedLine(canvas, points.AsSpan(0, count), clip, dashPattern, paint, scratch, op.DashPhasePx);
            }

            // Symbols sit on top of the stroke.
            DrawLineSymbols(canvas, op, points.AsSpan(0, count), cullBounds);
        }
        finally
        {
            if (clipped)
                canvas.Restore();
        }
    }

    /// <summary>
    /// How far, in pixels, a line's symbols may reach past its centreline:
    /// the cull pad for lines that carry them.
    /// </summary>
    private const float LineSymbolMarginPx = 24f;

    /// <summary>
    /// Draws the symbols a line style repeats along the projected polyline
    /// <paramref name="points"/>: each at its position within every interval,
    /// pivot on the line and rotated to the segment's direction (S-100 Part 9).
    /// Only segments near <paramref name="cullBounds"/> are walked, so a long
    /// line zoomed in costs only its visible part.
    /// </summary>
    private static void DrawLineSymbols(SKCanvas canvas, LinePaintOp op, ReadOnlySpan<SKPoint> points, SKRect cullBounds)
    {
        var interval = op.SymbolIntervalPx;
        if (interval <= 0.5)
            return;

        var near = new SKRect(
            cullBounds.Left - LineSymbolMarginPx, cullBounds.Top - LineSymbolMarginPx,
            cullBounds.Right + LineSymbolMarginPx, cullBounds.Bottom + LineSymbolMarginPx);

        double along = 0;
        for (int i = 0; i + 1 < points.Length; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length <= 0)
                continue;

            var segmentEnd = along + length;
            if (Math.Max(a.X, b.X) >= near.Left && Math.Min(a.X, b.X) <= near.Right
                && Math.Max(a.Y, b.Y) >= near.Top && Math.Min(a.Y, b.Y) <= near.Bottom)
            {
                float angle = (float)(Math.Atan2(dy, dx) * 180.0 / Math.PI);
                foreach (var placed in op.Symbols)
                {
                    // Every k with along ≤ k·interval + position < segmentEnd.
                    var first = Math.Ceiling((along - placed.PositionPx) / interval);
                    for (var k = Math.Max(first, 0); k * interval + placed.PositionPx < segmentEnd; k++)
                    {
                        var t = (k * interval + placed.PositionPx - along) / length;
                        float x = (float)(a.X + dx * t);
                        float y = (float)(a.Y + dy * t);
                        if (near.Contains(x, y))
                            DrawLineSymbol(canvas, placed.Symbol, x, y, angle + (float)placed.RotationDegrees);
                    }
                }
            }

            along = segmentEnd;
        }
    }

    private static void DrawLineSymbol(SKCanvas canvas, ResolvedSymbol symbol, float x, float y, float angle)
    {
        var picture = GetSymbolPicture(symbol.ProcessedSvg);
        if (picture is null)
            return;

        // The same pivot placement as a point symbol (see DrawPoint), rotated
        // to the line.
        var bounds = picture.CullRect;
        float scale = (float)symbol.Scale;
        float pivotPicX = bounds.Left + bounds.Width / 2f - (float)(symbol.PivotRelativeX * bounds.Width);
        float pivotPicY = bounds.Top + bounds.Height / 2f - (float)(symbol.PivotRelativeY * bounds.Height);

        canvas.Save();
        canvas.Translate(x, y);
        canvas.RotateDegrees(angle);
        canvas.Scale(scale);
        canvas.Translate(-pivotPicX, -pivotPicY);
        canvas.DrawPicture(picture);
        canvas.Restore();
    }

    /// <summary>
    /// Margin, in pixels beyond the stroke width, around the cull rectangle a
    /// long line is clipped to, so its caps and joins at the cut fall off screen.
    /// </summary>
    private const float LineClipMarginPx = 8f;

    /// <summary>
    /// Strokes the parts of the polyline <paramref name="points"/> inside
    /// <paramref name="clip"/>. Each run starts its dash pattern at its distance
    /// along the whole line, so dashes sit where the unclipped line puts them
    /// and stay put as the view pans.
    /// </summary>
    private static void DrawClippedLine(
        SKCanvas canvas, ReadOnlySpan<SKPoint> points, SKRect clip, float[]? dashPattern,
        SKPaint paint, LineDrawScratch scratch, double dashPhase = 0)
    {
        double patternLength = 0;
        if (dashPattern is not null)
        {
            foreach (var interval in dashPattern)
                patternLength += interval;
        }

        var path = scratch.Path;
        path.Rewind();
        var runOpen = false;
        double runStart = 0;
        double along = dashPhase;

        for (int i = 0; i + 1 < points.Length; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);

            if (ClipSegment(a, dx, dy, clip, out var t0, out var t1))
            {
                if (!runOpen || t0 > 0)
                {
                    // A dashed run is stroked alone, with its own phase; a
                    // solid line collects every run into one path.
                    if (runOpen && dashPattern is not null)
                        StrokeRun(canvas, path, dashPattern, patternLength, runStart, paint, scratch);

                    path.MoveTo((float)(a.X + dx * t0), (float)(a.Y + dy * t0));
                    runStart = along + length * t0;
                    runOpen = true;
                }

                path.LineTo((float)(a.X + dx * t1), (float)(a.Y + dy * t1));
                if (t1 < 1)
                {
                    if (dashPattern is not null)
                        StrokeRun(canvas, path, dashPattern, patternLength, runStart, paint, scratch);
                    runOpen = false;
                }
            }
            else if (runOpen)
            {
                if (dashPattern is not null)
                    StrokeRun(canvas, path, dashPattern, patternLength, runStart, paint, scratch);
                runOpen = false;
            }

            along += length;
        }

        if (dashPattern is null)
        {
            paint.PathEffect = null;
            if (!path.IsEmpty)
                canvas.DrawPath(path, paint);
        }
        else if (runOpen)
        {
            StrokeRun(canvas, path, dashPattern, patternLength, runStart, paint, scratch);
        }
    }

    /// <summary>Strokes the dashed run in <paramref name="path"/>, phased to <paramref name="runStart"/>, then empties the path.</summary>
    private static void StrokeRun(
        SKCanvas canvas, SKPath path, float[] dashPattern, double patternLength, double runStart,
        SKPaint paint, LineDrawScratch scratch)
    {
        var phase = patternLength > 0 ? (float)(runStart % patternLength) : 0f;
        paint.PathEffect = scratch.DashFor(dashPattern, phase);
        canvas.DrawPath(path, paint);
        path.Rewind();
    }

    /// <summary>
    /// Clips the segment from <paramref name="start"/> along
    /// (<paramref name="dx"/>, <paramref name="dy"/>) to <paramref name="clip"/>
    /// (Liang–Barsky), returning the kept parameter range [<paramref name="t0"/>,
    /// <paramref name="t1"/>] within 0…1, or <see langword="false"/> when no part
    /// lies inside.
    /// </summary>
    internal static bool ClipSegment(SKPoint start, double dx, double dy, SKRect clip, out double t0, out double t1)
    {
        t0 = 0;
        t1 = 1;
        return ClipEdge(-dx, start.X - clip.Left, ref t0, ref t1)
            && ClipEdge(dx, clip.Right - start.X, ref t0, ref t1)
            && ClipEdge(-dy, start.Y - clip.Top, ref t0, ref t1)
            && ClipEdge(dy, clip.Bottom - start.Y, ref t0, ref t1);
    }

    private static bool ClipEdge(double p, double q, ref double t0, ref double t1)
    {
        if (p == 0)
            return q >= 0;

        var r = q / p;
        if (p < 0)
        {
            if (r > t1)
                return false;
            if (r > t0)
                t0 = r;
        }
        else
        {
            if (r < t0)
                return false;
            if (r < t1)
                t1 = r;
        }

        return true;
    }

    private static void DrawPoint(SKCanvas canvas, PointPaintOp op, (double X, double Y) world, WorldToScreen t, SKRect cullBounds,
        bool useAtlas, float deviceScale, double anchorRotationDeg, float centerX, float centerY)
    {
        // Under a rotated viewport the anchor turns about the screen centre with
        // the chart, while the offset and the glyph stay in screen space: a
        // screen-relative (PortrayalCRS) symbol keeps its angle, and only a
        // north-relative (GeographicCRS) one turns by the display rotation
        // (issue #652). North-up (deg == 0) is a no-op.
        var (px, py) = t.Project(world);
        var (cx, cy) = RotateAbout(px, py, centerX, centerY, anchorRotationDeg);
        double? rotation = ScreenRotation(op, anchorRotationDeg);
        cx += (float)op.OffsetXpx;
        cy += (float)op.OffsetYpx;

        if (!cullBounds.Contains(cx, cy))
            return;

        if (op.Symbol is { } symbol)
        {
            var picture = GetSymbolPicture(symbol.ProcessedSvg);
            if (picture is not null)
            {
                var bounds = picture.CullRect;
                // Svg.Skia already rasterises the SVG's millimetre dimensions to
                // pixels at 96 DPI, so CullRect is in display pixels (e.g. a
                // 3.98 mm symbol → 15 px). The symbol is therefore drawn at its
                // natural pixel size times the global symbol scale — matching the
                // Mapsui ImageStyle convention (SymbolScale applied to the same
                // CullRect). Applying a further mm→px factor here would oversize
                // every symbol by ~3.78×.
                float scale = (float)symbol.Scale;

                // The symbol's pivot point (S-100 Part 9 §11.5) must coincide
                // with the feature anchor, and any rotation/scale must be about
                // that pivot — not the bounding-box centre. Working entirely in
                // picture coordinates, the pivot is the bbox centre shifted by
                // the pivot fraction (PivotRelative = (centre − pivot) / size):
                //   pivot = bboxCentre − PivotRelative × bounds
                // Composing translate(anchor) → rotate → scale → translate(−pivot)
                // rotates and scales the glyph about its pivot while keeping the
                // pivot pinned to the anchor for *every* rotation. (Pre-rotation
                // pivot shifts in screen space only land correctly at 0°, which
                // left oriented secondary symbols — e.g. a buoy's light flare or
                // an offset colour symbol — drifting off the anchor; see #335.)
                float pivotPicX = bounds.Left + bounds.Width / 2f
                    - (float)(symbol.PivotRelativeX * bounds.Width);
                float pivotPicY = bounds.Top + bounds.Height / 2f
                    - (float)(symbol.PivotRelativeY * bounds.Height);

                // #332 lever c2 — atlas the common upright case as a cached sprite
                // blit. The sprite is rasterised at scale×deviceScale device px,
                // so placing it in a logical-size dest rect blits 1:1 through the
                // HiDPI matrix — identical pixels to replaying the picture, minus
                // the per-frame vector replay. Per-op-rotated symbols (oriented
                // lights/secondary symbols) keep the vector path for exact parity.
                if (useAtlas && rotation is null)
                {
                    var sprite = GetSymbolSprite(symbol.ProcessedSvg, scale, deviceScale, picture, bounds);
                    if (sprite is not null)
                    {
                        float destLeft = cx + (bounds.Left - pivotPicX) * scale;
                        float destTop = cy + (bounds.Top - pivotPicY) * scale;
                        var dest = new SKRect(
                            destLeft, destTop,
                            destLeft + bounds.Width * scale,
                            destTop + bounds.Height * scale);
                        canvas.DrawImage(sprite.Image, dest, SpriteSampling);
                        return;
                    }
                }

                canvas.Save();
                canvas.Translate(cx, cy);
                if (rotation is { } rot)
                    canvas.RotateDegrees((float)rot);
                canvas.Scale(scale);
                canvas.Translate(-pivotPicX, -pivotPicY);
                canvas.DrawPicture(picture);
                canvas.Restore();
                return;
            }
        }

        // Fallback: a small filled dot, sized like the legacy SymbolStyle dot.
        float radius = (float)Math.Max(op.FallbackScale * 12.0, 1.0);
        using var dot = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Fill,
            Color = op.FallbackColor.ToSkia(),
        };
        canvas.DrawCircle(cx, cy, radius, dot);
    }

    /// <summary>
    /// The on-screen clockwise rotation of <paramref name="op"/>'s glyph on a
    /// display rotated by <paramref name="displayRotationDeg"/>, or
    /// <see langword="null"/> for upright. A screen-relative symbol keeps its
    /// own rotation; a north-relative one adds the display rotation.
    /// </summary>
    internal static double? ScreenRotation(PointPaintOp op, double displayRotationDeg)
    {
        if (op.RotationCrs != SymbolRotationCrs.Geographic || displayRotationDeg == 0)
            return op.Rotation;
        return (op.Rotation ?? 0) + displayRotationDeg;
    }

    /// <summary>
    /// Returns the cached device-resolution sprite for an upright symbol at the
    /// given symbol/device scale, rasterising it once on first use. Returns
    /// <see langword="null"/> (cached) when the symbol should not be atlased
    /// (degenerate bounds, or larger than <see cref="MaxSpriteDimensionPx"/>),
    /// signalling the caller to use the vector path.
    /// </summary>
    private static SymbolSprite? GetSymbolSprite(
        string processedSvg, float scale, float deviceScale, SKPicture picture, SKRect bounds)
    {
        var key = (processedSvg,
            (int)MathF.Round(scale * 1000f),
            (int)MathF.Round(deviceScale * 1000f));

        return SymbolSpriteCache.GetOrAdd(key, _ =>
        {
            float r = scale * deviceScale;
            if (!(r > 0) || bounds.Width <= 0 || bounds.Height <= 0)
                return null;

            int widthPx = (int)MathF.Ceiling(bounds.Width * r);
            int heightPx = (int)MathF.Ceiling(bounds.Height * r);
            if (widthPx < 1 || heightPx < 1 ||
                widthPx > MaxSpriteDimensionPx || heightPx > MaxSpriteDimensionPx)
            {
                return null;
            }

            var info = new SKImageInfo(widthPx, heightPx, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info);
            if (surface is null)
                return null;

            var c = surface.Canvas;
            c.Clear(SKColors.Transparent);
            c.Scale(r);
            c.Translate(-bounds.Left, -bounds.Top);
            c.DrawPicture(picture);
            c.Flush();

            return new SymbolSprite { Image = surface.Snapshot(), Bounds = bounds };
        });
    }

    private static void DrawText(
        SKCanvas canvas, TextPaintOp op, (double X, double Y) world, WorldToScreen t, SKRect cullBounds, TextDrawScratch scratch,
        double anchorRotationDeg, float centerX, float centerY)
    {
        var (ax, ay) = t.Project(world);

        // Upright-under-rotation: rotate the label *anchor* about the screen
        // centre to match where the rotated base/point passes place the feature,
        // but draw the glyphs axis-aligned (this method never rotates the
        // canvas), so the text stays horizontal. North-up (deg == 0) is a no-op.
        (ax, ay) = RotateAbout(ax, ay, centerX, centerY, anchorRotationDeg);

        if (!cullBounds.Contains(ax + (float)op.OffsetXpx, ay + (float)op.OffsetYpx))
            return;

        var font = scratch.FontFor(op);
        var paint = scratch.Paint;

        var layout = LayoutText(op, ax, ay, scratch);

        if (op.BackColor is { } back)
        {
            paint.Color = back.ToSkia();
            canvas.DrawRect(layout.Background, paint);
        }

        if (op.HaloColor is { } halo && op.HaloWidthPx > 0)
        {
            // The halo is stroked under the fill, as SVG paint-order="stroke" does.
            var haloPaint = scratch.HaloPaint;
            haloPaint.Color = halo.ToSkia();
            haloPaint.StrokeWidth = (float)op.HaloWidthPx;
            DrawRunsWithFallback(canvas, op.Text, layout.X, layout.Baseline, font, haloPaint, scratch);
        }

        paint.Color = op.ForeColor.ToSkia();
        DrawRunsWithFallback(canvas, op.Text, layout.X, layout.Baseline, font, paint, scratch);
    }

    /// <summary>
    /// Rotates the screen point (<paramref name="x"/>, <paramref name="y"/>)
    /// about (<paramref name="cx"/>, <paramref name="cy"/>) by
    /// <paramref name="degrees"/>, in the same sense as
    /// <see cref="SKCanvas.RotateDegrees(float, float, float)"/> (screen +Y down).
    /// A zero angle returns the point unchanged. Used to keep label anchors
    /// aligned with a rotated viewport while glyphs stay upright.
    /// </summary>
    internal static (float X, float Y) RotateAbout(float x, float y, float cx, float cy, double degrees)
    {
        if (degrees == 0)
            return (x, y);

        double rad = degrees * Math.PI / 180.0;
        double cos = Math.Cos(rad);
        double sin = Math.Sin(rad);
        double dx = x - cx;
        double dy = y - cy;
        return ((float)(cx + dx * cos - dy * sin), (float)(cy + dx * sin + dy * cos));
    }

    /// <summary>
    /// Computes the draw origin and the ink/background rectangle for a label,
    /// given an already-rotated screen anchor (<paramref name="ax"/>,
    /// <paramref name="ay"/>). Shared by <see cref="DrawText"/> (which draws at
    /// the returned origin) and <see cref="LabelDeclutterer"/> (which uses the
    /// returned rectangle as the label's collision footprint), so both agree on
    /// exactly where a label lands. The rectangle includes the same small pad as
    /// the optional background box.
    /// </summary>
    internal static (float X, float Baseline, SKRect Background) LayoutText(
        TextPaintOp op, float ax, float ay, TextDrawScratch scratch)
    {
        var textBounds = MeasureInk(op.Text, scratch.FontFor(op), scratch);
        float textWidth = textBounds.Width;
        float textHeight = textBounds.Height;

        // Resolve the anchor according to alignment (screen +Y = down).
        float x = op.HorizontalAlignment switch
        {
            TextHorizontalAlignment.Start => ax,
            TextHorizontalAlignment.End => ax - textWidth,
            _ => ax - textWidth / 2f,
        };
        float baseline = op.VerticalAlignment switch
        {
            TextVerticalAlignment.Top => ay - textBounds.Top,
            TextVerticalAlignment.Bottom => ay - textBounds.Bottom,
            _ => ay - textBounds.MidY,
        };

        x += (float)op.OffsetXpx;
        baseline += (float)op.OffsetYpx;

        float pad = 1.5f + (op.HaloColor is null ? 0f : (float)op.HaloWidthPx / 2f);
        var background = new SKRect(
            x + textBounds.Left - pad,
            baseline + textBounds.Top - pad,
            x + textBounds.Left + textWidth + pad,
            baseline + textBounds.Top + textHeight + pad);

        return (x, baseline, background);
    }

    /// <summary>
    /// The ink bounds of <paramref name="text"/> about its draw origin, measured
    /// with the faces <see cref="DrawRunsWithFallback"/> draws it with.
    /// </summary>
    private static SKRect MeasureInk(string text, SKFont primary, TextDrawScratch scratch)
    {
        SKRect ink;
        if (RunsFor(primary.Typeface, text) is not { } runs)
        {
            primary.MeasureText(text, out ink, scratch.Paint);
            return ink;
        }

        ink = SKRect.Empty;
        float penX = 0f;
        foreach (var run in runs)
        {
            float advance = scratch.FontFor(run.Face, primary).MeasureText(run.Text, out var runInk, scratch.Paint);
            if (!runInk.IsEmpty)
            {
                runInk.Offset(penX, 0f);
                ink = ink.IsEmpty ? runInk : SKRect.Union(ink, runInk);
            }
            penX += advance;
        }

        return ink;
    }

    /// <summary>
    /// Draws <paramref name="text"/> in the runs <see cref="RunsFor"/> gives,
    /// advancing the pen by each run's width.
    /// </summary>
    private static void DrawRunsWithFallback(
        SKCanvas canvas, string text, float x, float baseline,
        SKFont primary, SKPaint paint, TextDrawScratch scratch)
    {
        if (RunsFor(primary.Typeface, text) is not { } runs)
        {
            canvas.DrawText(text, x, baseline, SKTextAlign.Left, primary, paint);
            return;
        }

        float penX = x;
        foreach (var run in runs)
        {
            var font = scratch.FontFor(run.Face, primary);
            canvas.DrawText(run.Text, penX, baseline, SKTextAlign.Left, font, paint);
            penX += font.MeasureText(run.Text, paint);
        }
    }

    /// <summary>
    /// Splits <paramref name="text"/> into maximal runs of consecutive
    /// codepoints served by the same face, where <paramref name="resolveFace"/>
    /// returns the face to use for a Unicode codepoint (<see langword="null"/>
    /// meaning "use the primary face" — either it has the glyph or no fallback
    /// exists). Runs are compared by reference identity so a shared fallback face
    /// is drawn in one call. Pure and codepoint-aware (handles surrogate pairs),
    /// exposed for deterministic testing of the run segmentation independent of
    /// the platform font manager.
    /// </summary>
    internal static List<(int Start, int Length, object? Face)> SegmentRuns(
        string text, Func<int, object?> resolveFace)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(resolveFace);

        var runs = new List<(int, int, object?)>();
        if (text.Length == 0)
            return runs;

        int runStart = 0;
        object? runFace = resolveFace(char.ConvertToUtf32(text, 0));
        int i = char.IsSurrogatePair(text, 0) ? 2 : 1;

        while (i < text.Length)
        {
            object? face = resolveFace(char.ConvertToUtf32(text, i));
            if (!ReferenceEquals(face, runFace))
            {
                runs.Add((runStart, i - runStart, runFace));
                runStart = i;
                runFace = face;
            }
            i += char.IsSurrogatePair(text, i) ? 2 : 1;
        }

        runs.Add((runStart, text.Length - runStart, runFace));
        return runs;
    }

    /// <summary>
    /// Computes the on-screen bounding rectangle of a point symbol (or fallback
    /// dot), centred on its already-rotated screen anchor. Used by
    /// <see cref="LabelDeclutterer"/> so labels avoid colliding with symbols
    /// (S-100 Part 9 draw order keeps symbols on top of yielding text). The box
    /// is centred on the anchor; the small pivot asymmetry is immaterial for a
    /// collision obstacle.
    /// </summary>
    internal static SKRect PointScreenBounds(PointPaintOp op, float cx, float cy)
    {
        float halfW, halfH;
        if (op.Symbol is { } symbol && GetSymbolPicture(symbol.ProcessedSvg) is { } picture)
        {
            var bounds = picture.CullRect;
            float scale = (float)symbol.Scale;
            halfW = Math.Max(bounds.Width * scale / 2f, 1f);
            halfH = Math.Max(bounds.Height * scale / 2f, 1f);
        }
        else
        {
            float radius = (float)Math.Max(op.FallbackScale * 12.0, 1.0);
            halfW = halfH = radius;
        }

        return new SKRect(cx - halfW, cy - halfH, cx + halfW, cy + halfH);
    }

    /// <summary>
    /// Per-render scratch for text drawing: a single reusable
    /// <see cref="SKPaint"/> (its colour is reset per op) and a cache of
    /// <see cref="SKFont"/> keyed by pixel size. Avoids
    /// allocating native font and paint handles per text op, which matters for
    /// the live overlay that redraws thousands of soundings/labels every frame.
    /// Not thread-safe; one instance per
    /// <see cref="RenderOnto(SKCanvas, VectorScene, Viewport, OverlayDrawOptions)"/>
    /// call. The paint defaults to <see cref="SKPaintStyle.Fill"/>, which is
    /// correct for both the glyph fill and the optional label background rect.
    /// </summary>
    internal sealed class TextDrawScratch : IDisposable
    {
        private readonly Dictionary<(float, TextFontWeight, TextFontProportion, TextFontSlant), SKFont> _fonts = new();

        // Synthetic oblique fallback used only when no true italic typeface is
        // available (for example, a host family without an italic face, a
        // no-fontconfig host using embedded OpenSans-Regular.ttf, or an upright
        // fallback run paired with an italic primary font).
        internal const float ItalicSkewX = -0.2f;

        /// <summary>The shared antialiased fill paint; set its colour per op.</summary>
        public SKPaint Paint { get; } = new() { IsAntialias = true };

        /// <summary>The shared halo stroke paint; set its colour and width per op.</summary>
        public SKPaint HaloPaint { get; } = new()
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeJoin = SKStrokeJoin.Round,
        };

        /// <summary>Returns a cached regular font for <paramref name="sizePx"/>, creating it on first use.</summary>
        public SKFont FontFor(float sizePx) =>
            FontFor(sizePx, TextFontWeight.Medium, TextFontProportion.Proportional, TextFontSlant.Upright);

        /// <summary>Returns the cached font a text op is drawn and measured with.</summary>
        public SKFont FontFor(TextPaintOp op) =>
            FontFor((float)op.FontSizePx, op.FontWeight, op.FontProportion, op.FontSlant);

        private SKFont FontFor(float sizePx, TextFontWeight weight, TextFontProportion proportion, TextFontSlant slant)
        {
            if (!_fonts.TryGetValue((sizePx, weight, proportion, slant), out var font))
            {
                var typeface = RendererFonts.For(weight, proportion, slant);
                font = new SKFont(typeface, sizePx)
                {
                    SkewX = slant == TextFontSlant.Italics && !RendererFonts.IsSlanted(typeface)
                        ? ItalicSkewX
                        : 0f,
                };
                _fonts[(sizePx, weight, proportion, slant)] = font;
            }
            return font;
        }

        /// <summary>
        /// Returns the font a run is drawn with: <paramref name="primary"/>, or a
        /// cached font of its size (and slant, via synthetic oblique when the
        /// fallback face is upright) for a fallback <paramref name="face"/>.
        /// </summary>
        public SKFont FontFor(SKTypeface? face, SKFont primary)
        {
            if (face is null)
                return primary;

            var skewX = FallbackSkewX(face, primary);
            return FallbackFontCache.GetOrAdd(
                (face, primary.Size, skewX),
                static key => new SKFont(key.Face, key.SizePx) { SkewX = key.SkewX });
        }

        /// <summary>
        /// Computes the <see cref="SKFont.SkewX"/> to apply to a fallback
        /// <paramref name="fallbackFace"/> so missing-glyph runs stay slanted
        /// when <paramref name="primary"/> is italic (true italic or synthetic
        /// oblique), without double-slanting a fallback face that is already
        /// slanted.
        /// </summary>
        internal static float FallbackSkewX(SKTypeface fallbackFace, SKFont primary)
        {
            if (RendererFonts.IsSlanted(fallbackFace))
                return 0f;
            if (primary.SkewX != 0f)
                return primary.SkewX;
            return RendererFonts.IsSlanted(primary.Typeface) ? ItalicSkewX : 0f;
        }

        public void Dispose()
        {
            Paint.Dispose();
            HaloPaint.Dispose();
            foreach (var font in _fonts.Values)
                font.Dispose();
            _fonts.Clear();
        }
    }

    /// <summary>
    /// Per-render reusable resources for <see cref="DrawLine"/>. A full S-57
    /// exchange set emits thousands of line ops per tile; allocating a fresh
    /// <see cref="SKPath"/>, <see cref="SKPaint"/>, and dash
    /// <see cref="SKPathEffect"/> per op (the previous implementation) churned
    /// native handles and dominated pan/zoom CPU (finalizer/GC pressure plus the
    /// per-op interop). This scratch reuses one path (reset via
    /// <see cref="SKPath.Rewind"/>), one stroke paint (only colour/width/effect
    /// mutated per op), a growable projection buffer fed to
    /// <see cref="SKPath.AddPoly(ReadOnlySpan{SKPoint}, bool)"/> in a single
    /// interop call, and caches dash effects by pattern so shared dashes are
    /// created once.
    /// </summary>
    /// <remarks>
    /// Instances are per-<c>RenderOnto</c> locals (like
    /// <see cref="TextDrawScratch"/>), never shared statics or instance fields:
    /// the tiled subsystem's overlay renderer is a shared instance, and tile
    /// base-plane workers each rasterise on their own thread, so per-invocation
    /// scoping keeps the mutable scratch confined to a single thread.
    /// </remarks>
    private sealed class LineDrawScratch : IDisposable
    {
        private readonly Dictionary<DashKey, SKPathEffect> _dashEffects = new();
        private SKPoint[] _points = ArrayPool<SKPoint>.Shared.Rent(64);
        private readonly float[] _defaultDashBuf = new float[2];
        private float[]? _dashScratch;

        public float[] DefaultDashPattern(float interval)
        {
            _defaultDashBuf[0] = interval;
            _defaultDashBuf[1] = interval;
            return _defaultDashBuf;
        }

        public float[] CopyDashPattern(IReadOnlyList<float> dashArray)
        {
            if (_dashScratch is null || _dashScratch.Length != dashArray.Count)
                _dashScratch = new float[dashArray.Count];
            for (int i = 0; i < dashArray.Count; i++)
                _dashScratch[i] = dashArray[i];
            return _dashScratch;
        }

        /// <summary>The reusable stroke path; call <see cref="SKPath.Rewind"/> before reuse.</summary>
        public SKPath Path { get; } = new();

        /// <summary>
        /// The reusable stroke paint. Round cap/join and antialiasing are fixed;
        /// only <see cref="SKPaint.Color"/>, <see cref="SKPaint.StrokeWidth"/>,
        /// and <see cref="SKPaint.PathEffect"/> are mutated per op.
        /// </summary>
        public SKPaint Paint { get; } = new()
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
        };

        /// <summary>Returns a projection buffer with capacity for at least <paramref name="count"/> points.</summary>
        public SKPoint[] RentPoints(int count)
        {
            if (_points.Length < count)
            {
                ArrayPool<SKPoint>.Shared.Return(_points);
                _points = ArrayPool<SKPoint>.Shared.Rent(count);
            }
            return _points;
        }

        /// <summary>
        /// Returns a cached dash effect for <paramref name="intervals"/> and
        /// <paramref name="phase"/>, creating it on first use. The returned
        /// effect is owned by the scratch and must not be disposed by the caller.
        /// </summary>
        public SKPathEffect DashFor(float[] intervals, float phase)
        {
            // Probe with the caller's (possibly scratch) array first so cache
            // hits allocate zero bytes; clone only when inserting a new entry.
            var lookupKey = new DashKey(intervals, phase);
            if (!_dashEffects.TryGetValue(lookupKey, out var effect))
            {
                float[] owned = intervals.ToArray();
                effect = SKPathEffect.CreateDash(owned, phase);
                _dashEffects[new DashKey(owned, phase)] = effect;
            }
            return effect;
        }

        public void Dispose()
        {
            Path.Dispose();
            Paint.Dispose();
            foreach (var effect in _dashEffects.Values)
                effect.Dispose();
            _dashEffects.Clear();
            ArrayPool<SKPoint>.Shared.Return(_points);
            _points = [];
        }

        /// <summary>Value-equal key over a dash interval pattern and phase, so distinct op instances sharing a pattern reuse one effect.</summary>
        private readonly struct DashKey : IEquatable<DashKey>
        {
            private readonly float[] _intervals;
            private readonly float _phase;
            private readonly int _hash;

            public DashKey(float[] intervals, float phase)
            {
                _intervals = intervals;
                _phase = phase;
                var hash = new HashCode();
                foreach (var value in intervals)
                    hash.Add(value);
                hash.Add(phase);
                _hash = hash.ToHashCode();
            }

            public bool Equals(DashKey other)
            {
                if (_phase != other._phase || _intervals.Length != other._intervals.Length)
                    return false;
                for (int i = 0; i < _intervals.Length; i++)
                {
                    if (_intervals[i] != other._intervals[i])
                        return false;
                }
                return true;
            }

            public override bool Equals(object? obj) => obj is DashKey other && Equals(other);

            public override int GetHashCode() => _hash;
        }
    }

    /// <summary>
    /// Per-render reusable resources for <see cref="DrawArea"/> and
    /// <see cref="DrawPatternArea"/>: one <see cref="SKPath"/> (reset via
    /// <see cref="SKPath.Rewind"/>), reusable fill/outline/pattern paints,
    /// per-render <see cref="SKShader"/> cache for pattern tiles (with an
    /// exact-period 1:1 pre-baked tile fast path when the canvas matrix is a
    /// pure translation), and a pooled projection buffer fed to
    /// <see cref="SKPath.AddPoly(ReadOnlySpan{SKPoint}, bool)"/> in a single
    /// interop call per ring.
    /// </summary>
    private sealed class AreaDrawScratch : IDisposable
    {
        private static readonly SKSamplingOptions PatternSampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);
        private static readonly SKSamplingOptions BakedPatternSampling = new(SKFilterMode.Nearest, SKMipmapMode.None);
        private const int MaxBakedPeriodPx = 256;
        private Dictionary<SKImage, (SKShader Shader, SKImage? BakedImage)>? _patternShaders;
        private SKPoint[] _points = ArrayPool<SKPoint>.Shared.Rent(128);

        public SKPath Path { get; } = new() { FillType = SKPathFillType.EvenOdd };

        public SKPaint FillPaint { get; } = new()
        {
            IsAntialias = true,
            Style = SKPaintStyle.Fill,
        };

        public SKPaint OutlinePaint { get; } = new()
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
        };

        public SKPaint PatternPaint { get; } = new()
        {
            IsAntialias = true,
            Style = SKPaintStyle.Fill,
        };

        public SKPoint[] RentPoints(int count)
        {
            if (_points.Length < count)
            {
                ArrayPool<SKPoint>.Shared.Return(_points);
                _points = ArrayPool<SKPoint>.Shared.Rent(count);
            }
            return _points;
        }

        public SKShader GetPatternShader(SKCanvas canvas, SKImage tileImage, WorldToScreen t)
        {
            _patternShaders ??= new Dictionary<SKImage, (SKShader, SKImage?)>(ReferenceEqualityComparer.Instance);
            if (!_patternShaders.TryGetValue(tileImage, out var entry))
            {
                // Tiles are rasterized supersampled (PatternTileRenderPixelsPerMm); scale
                // the shader back down by PatternTileShaderScale so they draw at their
                // intended on-screen size.
                const double tileScaleD = SkiaSvgRasterizer.PatternTileShaderScale;
                const float tileScale = (float)tileScaleD;
                const int supersample = (int)SkiaSvgRasterizer.PatternTileSupersample;

                // Project the global world (0,0) anchor in double precision so
                // high-zoom viewports (where (0,0) is millions of pixels away)
                // keep exact sub-pixel alignment across adjacent tiles/metatiles.
                var (anchorXD, anchorYD) = t.ProjectDouble((0, 0));

                // When the canvas transform is pure translation, the 1/4-scaled
                // repeating pattern is exactly periodic in device pixels with
                // integer period (W / gcd(W, 4), H / gcd(H, 4)). Pre-baking one
                // period tile with the exact Linear+MipLinear shader at this
                // render's fractional phase lets every polygon sample 1:1 via
                // Nearest+MipNone (~15x faster in CPU Skia than evaluating the
                // trilinear mipmap pipeline per pixel).
                var total = canvas.TotalMatrix;
                bool isPureTranslation =
                    total.ScaleX == 1f && total.ScaleY == 1f
                    && total.SkewX == 0f && total.SkewY == 0f
                    && total.Persp0 == 0f && total.Persp1 == 0f && total.Persp2 == 1f
                    && MathF.Abs(total.TransX) <= 65536f && MathF.Abs(total.TransY) <= 65536f;

                int tileW = tileImage.Width;
                int tileH = tileImage.Height;
                int periodW = tileW / Gcd(tileW, supersample);
                int periodH = tileH / Gcd(tileH, supersample);

                if (isPureTranslation
                    && periodW >= 1 && periodH >= 1
                    && periodW <= MaxBakedPeriodPx && periodH <= MaxBakedPeriodPx)
                {
                    double devAnchorX = anchorXD + total.TransX;
                    double devAnchorY = anchorYD + total.TransY;
                    double modX = devAnchorX - Math.Floor(devAnchorX / periodW) * periodW;
                    double modY = devAnchorY - Math.Floor(devAnchorY / periodH) * periodH;
                    int intX = (int)Math.Floor(modX);
                    int intY = (int)Math.Floor(modY);
                    float fracX = (float)(modX - intX);
                    float fracY = (float)(modY - intY);

                    using var bakedBitmap = new SKBitmap(periodW, periodH, SKColorType.Rgba8888, SKAlphaType.Premul);
                    using (var bakeCanvas = new SKCanvas(bakedBitmap))
                    {
                        bakeCanvas.Clear(SKColors.Transparent);
                        var bakeMatrix = SKMatrix.Concat(
                            SKMatrix.CreateTranslation(fracX, fracY),
                            SKMatrix.CreateScale(tileScale, tileScale));
                        using var bakeShader = tileImage.ToShader(
                            SKShaderTileMode.Repeat, SKShaderTileMode.Repeat, PatternSampling, bakeMatrix);
                        using var bakePaint = new SKPaint
                        {
                            IsAntialias = false,
                            Style = SKPaintStyle.Fill,
                            Shader = bakeShader,
                        };
                        bakeCanvas.DrawRect(new SKRect(0, 0, periodW, periodH), bakePaint);
                        bakeCanvas.Flush();
                    }

                    bakedBitmap.SetImmutable();
                    var bakedImage = SKImage.FromBitmap(bakedBitmap);
                    var fastMatrix = SKMatrix.CreateTranslation(intX - total.TransX, intY - total.TransY);
                    var fastShader = bakedImage.ToShader(
                        SKShaderTileMode.Repeat, SKShaderTileMode.Repeat, BakedPatternSampling, fastMatrix);
                    entry = (fastShader, bakedImage);
                }
                else
                {
                    double repeatW = tileW * tileScaleD;
                    double repeatH = tileH * tileScaleD;
                    float reducedX = (float)(anchorXD - Math.Floor(anchorXD / repeatW) * repeatW);
                    float reducedY = (float)(anchorYD - Math.Floor(anchorYD / repeatH) * repeatH);
                    var localMatrix = SKMatrix.Concat(
                        SKMatrix.CreateTranslation(reducedX, reducedY),
                        SKMatrix.CreateScale(tileScale, tileScale));
                    var shader = tileImage.ToShader(
                        SKShaderTileMode.Repeat, SKShaderTileMode.Repeat, PatternSampling, localMatrix);
                    entry = (shader, null);
                }

                _patternShaders[tileImage] = entry;
            }
            return entry.Shader;
        }

        private static int Gcd(int a, int b)
        {
            while (b != 0)
            {
                int r = a % b;
                a = b;
                b = r;
            }
            return a;
        }

        public void Dispose()
        {
            Path.Dispose();
            FillPaint.Dispose();
            OutlinePaint.Dispose();
            PatternPaint.Dispose();
            if (_patternShaders is not null)
            {
                foreach (var (shader, bakedImage) in _patternShaders.Values)
                {
                    shader.Dispose();
                    bakedImage?.Dispose();
                }
                _patternShaders.Clear();
            }
            if (_points.Length > 0)
            {
                ArrayPool<SKPoint>.Shared.Return(_points);
                _points = [];
            }
        }
    }

    /// <summary>
    /// Projects <paramref name="ring"/> to screen space into a pooled buffer,
    /// rejects rings whose bounding box misses <paramref name="clip"/>, and
    /// appends the closed ring to <paramref name="path"/> via a single
    /// <see cref="SKPath.AddPoly(ReadOnlySpan{SKPoint}, bool)"/> call.
    /// Returns <see langword="true"/> when the ring was added.
    /// </summary>
    private static bool AddRing(
        SKPath path,
        IReadOnlyList<(double X, double Y)> ring,
        WorldToScreen t,
        SKRect clip,
        AreaDrawScratch scratch)
    {
        int count = ring.Count;
        if (count < 3)
            return false;

        var src = scratch.RentPoints(count);
        ProjectPoints(ring, src, t, out float minX, out float minY, out float maxX, out float maxY);

        // Trivial reject: bounding box completely outside clip rectangle.
        if (maxX < clip.Left || minX > clip.Right || maxY < clip.Top || minY > clip.Bottom)
            return false;

        path.AddPoly(src.AsSpan(0, count), close: true);
        return true;
    }

    /// <summary>
    /// Projects <paramref name="world"/> into <paramref name="dst"/> and
    /// computes its screen-space bounding box. Avoids virtual interface
    /// dispatch and per-vertex seam-wrap branching on the common array and
    /// <see cref="List{T}"/> backing types.
    /// </summary>
    private static void ProjectPoints(
        IReadOnlyList<(double X, double Y)> world,
        SKPoint[] dst,
        WorldToScreen t,
        out float minX,
        out float minY,
        out float maxX,
        out float maxY)
    {
        if (!t.WrapX)
        {
            if (world is (double X, double Y)[] array)
            {
                ProjectSpanUnwrapped(array, dst, t.MinX, t.MaxY, t.ScaleX, t.ScaleY,
                    out minX, out minY, out maxX, out maxY);
                return;
            }
            if (world is List<(double X, double Y)> list)
            {
                ProjectSpanUnwrapped(CollectionsMarshal.AsSpan(list), dst, t.MinX, t.MaxY, t.ScaleX, t.ScaleY,
                    out minX, out minY, out maxX, out maxY);
                return;
            }
        }

        minX = float.MaxValue;
        minY = float.MaxValue;
        maxX = float.MinValue;
        maxY = float.MinValue;
        int count = world.Count;
        for (int i = 0; i < count; i++)
        {
            var (px, py) = t.Project(world[i]);
            dst[i] = new SKPoint(px, py);
            if (px < minX) minX = px;
            if (px > maxX) maxX = px;
            if (py < minY) minY = py;
            if (py > maxY) maxY = py;
        }
    }

    private static void ProjectSpanUnwrapped(
        ReadOnlySpan<(double X, double Y)> src,
        SKPoint[] dst,
        double worldMinX,
        double worldMaxY,
        double scaleX,
        double scaleY,
        out float minX,
        out float minY,
        out float maxX,
        out float maxY)
    {
        minX = float.MaxValue;
        minY = float.MaxValue;
        maxX = float.MinValue;
        maxY = float.MinValue;
        var outSpan = dst.AsSpan(0, src.Length);
        for (int i = 0; i < src.Length; i++)
        {
            ref readonly var w = ref src[i];
            float px = (float)((w.X - worldMinX) * scaleX);
            float py = (float)((worldMaxY - w.Y) * scaleY);
            outSpan[i] = new SKPoint(px, py);
            if (px < minX) minX = px;
            if (px > maxX) maxX = px;
            if (py < minY) minY = py;
            if (py > maxY) maxY = py;
        }
    }
}

