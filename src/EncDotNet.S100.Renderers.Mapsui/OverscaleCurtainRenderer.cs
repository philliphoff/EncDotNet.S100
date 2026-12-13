using EncDotNet.S100.Renderers.Skia;
using Mapsui;
using Mapsui.Extensions;
using Mapsui.Layers;
using Mapsui.Nts;
using Mapsui.Rendering;
using Mapsui.Rendering.Skia.Extensions;
using Mapsui.Rendering.Skia.Functions;
using Mapsui.Rendering.Skia.SkiaStyles;
using Mapsui.Styles;
using NetTopologySuite.Geometries;
using SkiaSharp;

namespace EncDotNet.S100.Renderers.Mapsui;

/// <summary>
/// Renders <see cref="OverscaleCurtainStyle"/> by drawing evenly spaced vertical
/// lines, anchored to a fixed world origin, cut to the styled polygons — the
/// S-52 / S-101 overscale "curtain" (issue #441, <c>AP(OVERSC01)</c> Form A).
/// </summary>
/// <remarks>
/// <para>
/// The lines are drawn directly as stroked segments rather than by stamping a
/// repeating <see cref="SKPicture"/> tile. Direct strokes keep the pattern crisp
/// at any zoom and on HiDPI surfaces, cost only a few hundred draw operations per
/// frame (one per visible line, not one per lattice cell), and — crucially — do
/// not nest a picture inside the offscreen picture-recording canvas used when the
/// host captures a full-window screenshot, which a per-tile
/// <c>DrawPicture</c> loop can drive into a deep, crashing recursion in Skia.
/// </para>
/// <para>
/// Each line is cut to the polygons on the CPU (<see cref="CurtainSegments"/>)
/// and the segments are stroked as one path, without a clip. Clipping to the
/// regions' path made Skia rasterise a clip mask of the whole view every frame,
/// which over the stacked coverage of a hundred-odd S-57 cells cost 25–80 ms
/// a frame against about 1 ms for the cut lines (issue #694).
/// </para>
/// <para>
/// The styled geometry may be a <see cref="MultiPolygon"/> whose members
/// overlap: a line is drawn where the non-zero winding rule puts it inside,
/// so the polygons union, and a hole must wind opposite to its shell (as
/// <see cref="Geometry.Normalized"/> leaves it) to stay clear.
/// <see cref="S100OverscaleCurtainLayer"/> sends every region as one such
/// feature.
/// </para>
/// <para>
/// The line lattice is anchored to world origin (0,0) projected to screen space
/// so the curtain moves seamlessly with the chart during panning and stays
/// phase-consistent across adjacent overscaled cells.
/// </para>
/// </remarks>
public sealed class OverscaleCurtainRenderer : ISkiaStyleRenderer
{
    /// <summary>Singleton instance for registration.</summary>
    public static OverscaleCurtainRenderer Instance { get; } = new();

    /// <summary>
    /// Ensures the renderer is registered with
    /// <see cref="global::Mapsui.Rendering.Skia.MapRenderer"/>. Safe to call repeatedly.
    /// </summary>
    internal static void Register()
    {
        global::Mapsui.Rendering.Skia.MapRenderer.RegisterStyleRenderer(
            typeof(OverscaleCurtainStyle), Instance);
    }

    /// <inheritdoc/>
    public bool Draw(SKCanvas canvas, Viewport viewport, ILayer layer,
                     IFeature feature, IStyle style, RenderService renderService, long iteration)
    {
        if (feature is not GeometryFeature gf ||
            style is not OverscaleCurtainStyle curtainStyle)
        {
            return false;
        }

        IEnumerable<Polygon> polygons = gf.Geometry switch
        {
            Polygon p => [p],
            MultiPolygon mp => mp.Geometries.OfType<Polygon>(),
            _ => []
        };

        var clipRect = viewport.ToSkiaRect();
        var extent = viewport.ToExtent();

        var rings = new List<IReadOnlyList<SKPoint>>();
        foreach (var polygon in polygons)
        {
            // Off-screen polygons cost a projection of every vertex and add
            // nothing to the curtain.
            var envelope = polygon.EnvelopeInternal;
            if (envelope.MaxX < extent.MinX || envelope.MinX > extent.MaxX
                || envelope.MaxY < extent.MinY || envelope.MinY > extent.MaxY)
            {
                continue;
            }

            AddRing(rings, polygon.ExteriorRing, viewport, clipRect);
            foreach (var hole in polygon.InteriorRings)
                AddRing(rings, hole, viewport, clipRect);
        }

        if (rings.Count == 0)
            return false;

        const float onScreenPxPerMm = (float)SkiaSvgRasterizer.DefaultPixelsPerMm;

        // Snap the line spacing to whole pixels so the world-anchored lattice
        // lands on a consistent pixel phase at every step (avoids shimmer).
        float stepPx = MathF.Max(1f, MathF.Round((float)curtainStyle.LineSpacingMm * onScreenPxPerMm));
        float strokePx = MathF.Max(0.5f, (float)curtainStyle.LineWidthMm * onScreenPxPerMm);

        float opacity = (float)(layer.Opacity * curtainStyle.Opacity);
        var color = curtainStyle.LineColor
            .WithAlpha((byte)(curtainStyle.LineColor.Alpha * Math.Clamp(opacity, 0f, 1f)));

        var (anchorScreenX, _) = viewport.WorldToScreenXY(0, 0);

        using var paint = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = strokePx,
            StrokeCap = SKStrokeCap.Butt,
            Color = color,
        };

        using var segments = CurtainSegments(rings, (float)anchorScreenX, stepPx);
        if (segments.IsEmpty)
            return false;

        canvas.DrawPath(segments, paint);
        return true;
    }

    /// <summary>
    /// The curtain's line segments: each world-anchored vertical line cut to
    /// where it lies inside <paramref name="rings"/> under the non-zero
    /// winding rule, so overlapping polygons union and holes wound against
    /// their shell stay clear.
    /// </summary>
    internal static SKPath CurtainSegments(IReadOnlyList<IReadOnlyList<SKPoint>> rings, float anchorX, float stepPx)
    {
        // Each line x = anchorX + col * stepPx gets the y of every edge it
        // crosses and the edge's direction. An edge counts for the columns in
        // [min(x0, x1), max(x0, x1)), so a line through a vertex counts each
        // ring crossing once and a vertical edge never.
        var crossings = new Dictionary<int, List<(float Y, int Winding)>>();
        foreach (var ring in rings)
        {
            var count = ring.Count;
            for (var i = 0; i < count; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % count];
                if (a.X == b.X)
                    continue;

                var winding = b.X > a.X ? 1 : -1;
                var (left, right) = a.X < b.X ? (a, b) : (b, a);
                var firstCol = (int)MathF.Ceiling((left.X - anchorX) / stepPx);
                for (var col = firstCol; ; col++)
                {
                    var x = anchorX + col * stepPx;
                    if (x >= right.X)
                        break;
                    if (x < left.X)
                        continue;

                    var t = (x - left.X) / (right.X - left.X);
                    var y = left.Y + t * (right.Y - left.Y);
                    if (!crossings.TryGetValue(col, out var list))
                        crossings[col] = list = [];
                    list.Add((y, winding));
                }
            }
        }

        var path = new SKPath();
        foreach (var (col, list) in crossings)
        {
            list.Sort(static (p, q) => p.Y.CompareTo(q.Y));
            var x = anchorX + col * stepPx;
            var winding = 0;
            var start = 0f;
            foreach (var (y, w) in list)
            {
                var was = winding;
                winding += w;
                if (was == 0 && winding != 0)
                {
                    start = y;
                }
                else if (was != 0 && winding == 0 && y > start)
                {
                    path.MoveTo(x, start);
                    path.LineTo(x, y);
                }
            }
        }

        return path;
    }

    private static void AddRing(List<IReadOnlyList<SKPoint>> rings, LineString ring, Viewport viewport, SKRect clipRect)
    {
        var screenPoints = ClippingFunctions.ReducePointsToClipRect(
            ring.Coordinates, viewport, clipRect);

        if (screenPoints.Count >= 3)
            rings.Add(screenPoints);
    }
}
