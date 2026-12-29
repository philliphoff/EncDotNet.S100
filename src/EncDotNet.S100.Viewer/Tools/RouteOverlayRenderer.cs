using System.Globalization;
using Avalonia;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Renderers.Skia;
using Mapsui;
using Mapsui.Extensions;
using Mapsui.Layers;
using Mapsui.Projections;
using Mapsui.Rendering;
using Mapsui.Rendering.Skia.SkiaStyles;
using Mapsui.Styles;
using SkiaSharp;

namespace EncDotNet.S100.Viewer.Tools;

/// <summary>
/// The Mapsui style that carries a <see cref="RouteOverlayScene"/>; drawn by
/// <see cref="RouteOverlayRenderer"/>.
/// </summary>
internal sealed class RouteOverlayStyle : BaseStyle
{
    /// <summary>The scene to draw. Replaced (not mutated) on every change.</summary>
    public RouteOverlayScene Scene { get; set; } = RouteOverlayScene.Empty;
}

/// <summary>
/// Draws the route overlay in screen space every frame, so leg labels and
/// insert handles follow the zoom: labels turn along their legs and drop out
/// on short legs, and handles show only on legs long enough to grab.
/// </summary>
/// <remarks>
/// <para>
/// Not editing: the active route is a 4 px accent line with numbered waypoint
/// discs; other routes are drawn fainter.
/// </para>
/// <para>
/// Editing (handoff A6): the active route gets a 9 px casing (white, black on
/// Dusk and Night) under a 3.5 px accent line, a 12 px accent halo at 0.25 on
/// the selected leg, an insert handle at each long-enough leg's midpoint, and
/// r 10.5 numbered discs. The other routes are dimmed to the inactive colour at
/// 0.6 opacity.
/// </para>
/// <para>
/// Layout comes from <see cref="RouteOverlayLayout"/>, which the edit tool also
/// uses to hit-test the handles.
/// </para>
/// </remarks>
internal sealed class RouteOverlayRenderer : ISkiaStyleRenderer
{
    /// <summary>Waypoint disc radius while editing.</summary>
    public const float EditDiscRadius = 10.5f;

    private const float ActiveDiscRadius = 8f;
    private const float InactiveDiscRadius = 5f;
    private const float LabelFontSize = 10.5f;

    private static readonly SKTypeface LabelTypeface = Typeface("Inter", "Helvetica Neue", "Segoe UI", SKFontStyle.Normal);
    private static readonly SKTypeface LabelBoldTypeface = Typeface("Inter", "Helvetica Neue", "Segoe UI", SKFontStyle.Bold);
    private static readonly SKTypeface NumberTypeface = Typeface("JetBrains Mono", "Menlo", "Consolas", SKFontStyle.Bold);

    private static int _registered;

    /// <summary>The renderer instance.</summary>
    public static RouteOverlayRenderer Instance { get; } = new();

    /// <summary>Registers the renderer for <see cref="RouteOverlayStyle"/>. Safe to call repeatedly.</summary>
    public static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 0)
            Mapsui.Rendering.Skia.MapRenderer.RegisterStyleRenderer(typeof(RouteOverlayStyle), Instance);
    }

    /// <summary>The on-screen width of a leg label.</summary>
    public static double MeasureLabel(string text, bool bold = false)
    {
        using var font = new SKFont(bold ? LabelBoldTypeface : LabelTypeface, LabelFontSize);
        return font.MeasureText(text);
    }

    /// <inheritdoc />
    public bool Draw(SKCanvas canvas, Viewport viewport, ILayer layer, IFeature feature, IStyle style, RenderService renderService, long iteration)
    {
        if (style is not RouteOverlayStyle { Scene: var scene })
            return false;

        Point? ToScreen(GeoPosition p)
        {
            var (x, y) = SphericalMercator.FromLonLat(p.Longitude, p.Latitude);
            var (sx, sy) = viewport.WorldToScreenXY(x, y);
            return double.IsFinite(sx) && double.IsFinite(sy) ? new Point(sx, sy) : null;
        }

        var opacity = (float)Math.Clamp(layer.Opacity, 0, 1);

        // C1: a 30 % wash over the chart, under the route, so the coloured
        // route reads over busy layers such as S-111 arrows.
        if (scene.Check is { } washed && scene.ActiveRoute is not null)
        {
            using var wash = Fill(washed.Colors.Wash.WithAlpha(Alpha(washed.Colors.Wash.Alpha / 255f * opacity)));
            canvas.DrawRect(0, 0, (float)viewport.Width, (float)viewport.Height, wash);
        }

        // The selected fleet vessel's route (#2151) over the other inactive routes.
        foreach (var route in scene.Routes.OrderBy(r => r.IsHighlighted))
        {
            if (!route.IsActive)
                DrawInactive(canvas, route, scene, ToScreen, opacity);
        }
        if (scene.ActiveRoute is { } active)
        {
            // #959 C1, C3: the corridor under the route casing.
            if (scene.Check is { } corridor)
                DrawCorridor(canvas, corridor.Map, ToScreen, opacity);
            var placement = scene.Check is { } placed ? RouteCheckMapLayout.Place(placed.Map, ToScreen) : RouteCheckMapLayout.Placement.Empty;
            DrawActive(canvas, active, scene, ToScreen, opacity, placement);
            if (scene.Check is { } check)
            {
                if (check.Finding is { IsOutlined: true } outlined)
                    DrawFindingOutline(canvas, outlined, check.Colors, ToScreen, opacity);
                DrawFindingMarkers(canvas, check, placement, opacity);
                DrawCheckMarkers(canvas, check, ToScreen, (float)viewport.Rotation, opacity);
                if (check.Finding is { } finding)
                {
                    // The legend is a control over the map (Map.RouteCheckLegend);
                    // the chip sits above it.
                    var legendTop = (float)viewport.Height - (check.LegendReserve > 0 ? check.LegendReserve : LegendBottomMargin);
                    var scale = MapScaleFormatter.Format(viewport.Resolution, viewport.CenterY);
                    DrawFindingChip(canvas, finding, check.Colors, scale, legendTop, opacity);
                }
            }
        }

        // Also over a received route in Native mode, which its dataset draws.
        if (scene.Traffic is { } traffic)
            DrawTraffic(canvas, traffic, ToScreen, opacity);
        if (scene.Voyages is { } voyages)
            DrawVoyages(canvas, voyages, ToScreen, opacity);
        return true;
    }

    // Fleet vessels off their routes (#2151): a dashed tether to the route, ringed where it meets it, and a label.
    // Screen distance from a vessel to its tether's label: past a vessel symbol.
    private const float TetherLabelGap = 18f;

    private static void DrawVoyages(SKCanvas canvas, VoyageOverlay voyages, Func<GeoPosition, Point?> toScreen, float opacity)
    {
        var colors = voyages.Colors;
        using var casing = Stroke(colors.Casing.WithAlpha(Alpha(0.8f * opacity)), 5f);
        using var dashes = SKPathEffect.CreateDash([7f, 5f], 0);
        using var fill = Fill(colors.PillFill.WithAlpha(Alpha(opacity)));
        foreach (var tether in voyages.Tethers)
        {
            if (toScreen(tether.Vessel) is not { } vessel || toScreen(tether.OnRoute) is not { } onRoute)
                continue;
            var tone = tether.IsDiverted ? colors.Below : colors.Tight;
            using var line = Stroke(tone.WithAlpha(Alpha(opacity)), 2.5f);
            line.PathEffect = dashes;
            using var ring = Stroke(tone.WithAlpha(Alpha(opacity)), 2f);
            DrawPath(canvas, [vessel, onRoute], casing);
            DrawPath(canvas, [vessel, onRoute], line);
            canvas.DrawCircle((float)onRoute.X, (float)onRoute.Y, 4f, fill);
            canvas.DrawCircle((float)onRoute.X, (float)onRoute.Y, 4f, ring);

            // The label sits beyond the vessel, away from the route, so it covers
            // neither the vessel's symbol nor the tether however short it is.
            var dx = vessel.X - onRoute.X;
            var dy = vessel.Y - onRoute.Y;
            var length = Math.Sqrt((dx * dx) + (dy * dy));
            var (ux, uy) = length < 1 ? (1d, 0d) : (dx / length, dy / length);
            var anchorX = (float)(vessel.X + (ux * TetherLabelGap));
            var anchorY = (float)(vessel.Y + (uy * TetherLabelGap));
            DrawPill(canvas, tether.Label, anchorX, anchorY - 10f, tone, colors, opacity, alignRight: ux < 0);
        }
    }

    private static void DrawTraffic(SKCanvas canvas, RouteTrafficOverlay traffic, Func<GeoPosition, Point?> toScreen, float opacity)
    {
        var colors = traffic.Colors;
        using var font = new SKFont(LabelBoldTypeface, LabelFontSize);
        var placed = RouteTrafficLayout.Place(traffic.Marks, toScreen, PillWidth);
        using var casing = Stroke(colors.Casing.WithAlpha(Alpha(0.8f * opacity)), 5f);
        using var link = Stroke(colors.Tight.WithAlpha(Alpha(opacity)), 2.5f);
        using var dashes = SKPathEffect.CreateDash([5f, 5f], 0);
        link.PathEffect = dashes;
        using var course = Stroke(colors.Tight.WithAlpha(Alpha(opacity)), 1.5f);
        using var dots = SKPathEffect.CreateDash([1f, 4f], 0);
        course.PathEffect = dots;
        using var leader = Stroke(colors.Ink.WithAlpha(Alpha(opacity)), 1f);
        using var ring = Stroke(colors.Tight.WithAlpha(Alpha(opacity)), 2.5f);
        using var fill = Fill(colors.PillFill.WithAlpha(Alpha(opacity)));
        foreach (var mark in placed)
        {
            if (mark.VectorEnd is { } start)
                DrawPath(canvas, [start, mark.Vessel], course);
            DrawPath(canvas, [mark.Route, mark.Vessel], casing);
            DrawPath(canvas, [mark.Route, mark.Vessel], link);
            foreach (var end in new[] { mark.Route, mark.Vessel })
            {
                canvas.DrawCircle((float)end.X, (float)end.Y, 4.5f, fill);
                canvas.DrawCircle((float)end.X, (float)end.Y, 4.5f, ring);
            }
        }

        foreach (var mark in placed)
        {
            if (mark.Label is not { } label)
                continue;
            var anchor = new Point(
                Math.Clamp(mark.Middle.X, label.Left, label.Right), Math.Clamp(mark.Middle.Y, label.Top, label.Bottom));
            DrawPath(canvas, [mark.Middle, anchor], leader);
            DrawPill(canvas, mark.Text, (float)label.Left, (float)label.Top, colors.Tight, colors, opacity);
        }

        double PillWidth(string text)
        {
            var runs = FallbackRuns(text, font);
            foreach (var run in runs.Where(r => !ReferenceEquals(r.Font, font)))
                run.Font.Dispose();
            return runs.Sum(r => r.Width) + 18f;
        }
    }

    private static void DrawInactive(SKCanvas canvas, RouteOverlayScene.SceneRoute route, RouteOverlayScene scene, Func<GeoPosition, Point?> toScreen, float opacity)
    {
        var colors = scene.Colors;
        var (color, width, alpha) = route.IsHighlighted
            ? (colors.Edit, 3.5f, 0.9f)
            : scene.IsEditing
                ? (colors.Inactive, 2f, 0.6f)
                : (colors.ActiveFill, 3f, 0.5f);
        if (route.IsHighlighted)
        {
            using var halo = Stroke(colors.Casing.WithAlpha(Alpha(0.8f * opacity)), width + 3f);
            foreach (var leg in route.Legs)
            {
                foreach (var part in Geodesy.MarineGeodesy.SplitAtAntimeridian(leg.Path))
                    DrawPath(canvas, Project(part, toScreen), halo);
            }
        }

        using var line = Stroke(color.WithAlpha(Alpha(alpha * opacity)), width);
        foreach (var leg in route.Legs)
        {
            foreach (var part in Geodesy.MarineGeodesy.SplitAtAntimeridian(leg.Path))
                DrawPath(canvas, Project(part, toScreen), line);
        }

        using var fill = Fill(colors.WaypointFill.WithAlpha(Alpha(0.7f * opacity)));
        using var ring = Stroke(color.WithAlpha(Alpha(0.7f * opacity)), 1.4f);
        foreach (var waypoint in route.Waypoints)
        {
            if (toScreen(waypoint) is not { } p)
                continue;
            canvas.DrawCircle((float)p.X, (float)p.Y, InactiveDiscRadius, fill);
            canvas.DrawCircle((float)p.X, (float)p.Y, InactiveDiscRadius, ring);
        }
    }

    private static void DrawActive(SKCanvas canvas, RouteOverlayScene.SceneRoute route, RouteOverlayScene scene, Func<GeoPosition, Point?> toScreen, float opacity, RouteCheckMapLayout.Placement placement)
    {
        var colors = scene.Colors;
        var editing = scene.IsEditing;
        var layout = RouteOverlayLayout.Layout(
            route, toScreen, text => MeasureLabel(text), scene.SelectedLegIndex, editing);

        if (scene.Check is { } check)
        {
            // C6: state colours at ETA on a 10 px casing.
            using var casing = Stroke(check.Colors.Casing.WithAlpha(Alpha(opacity)), 10f);
            foreach (var leg in layout)
                DrawParts(canvas, leg.Parts, casing);
        }
        else if (editing)
        {
            using var casing = Stroke(colors.Casing.WithAlpha(Alpha(opacity)), 9f);
            foreach (var leg in layout)
                DrawParts(canvas, leg.Parts, casing);
        }

        if (editing)
        {
            if (scene.SelectedLegIndex is { } selected && selected < layout.Count)
            {
                using var halo = Stroke(colors.Edit.WithAlpha(Alpha(0.25f * opacity)), 12f);
                DrawParts(canvas, layout[selected].Parts, halo);
            }
        }

        if (scene.Check is { NoDraft: false } coloured)
        {
            DrawCheckRoute(canvas, coloured, layout, toScreen, opacity);
        }
        else
        {
            using var line = Stroke(colors.Edit.WithAlpha(Alpha((editing ? 1f : 0.85f) * opacity)), editing ? 3.5f : 4f);
            foreach (var leg in layout)
                DrawParts(canvas, leg.Parts, line);
        }

        if (editing)
        {
            using var handleFill = Fill(colors.WaypointFill.WithAlpha(Alpha(opacity)));
            using var handleRing = Stroke(colors.Edit.WithAlpha(Alpha(opacity)), 1.5f);
            using var plus = Stroke(colors.Edit.WithAlpha(Alpha(opacity)), 1.3f);
            plus.StrokeCap = SKStrokeCap.Butt;
            foreach (var leg in layout)
            {
                if (!leg.ShowInsertHandle || leg.Midpoint is not { } m)
                    continue;
                var (x, y) = ((float)m.X, (float)m.Y);
                var r = (float)RouteOverlayLayout.InsertHandleRadiusPx;
                canvas.DrawCircle(x, y, r, handleFill);
                canvas.DrawCircle(x, y, r, handleRing);
                canvas.DrawLine(x - 2.5f, y, x + 2.5f, y, plus);
                canvas.DrawLine(x, y - 2.5f, x, y + 2.5f, plus);
            }
        }

        DrawLabels(canvas, route, layout, scene, opacity, placement);

        // #959 C2: sleeves over the line (and its labels' halos), under the
        // waypoints and markers.
        if (scene.Check is { } sleeved)
        {
            DrawSleeves(canvas, sleeved.Map, toScreen, opacity);
            DrawStorms(canvas, sleeved.Map, sleeved.Colors, toScreen, opacity);
        }
        DrawWaypoints(canvas, route, scene, toScreen, opacity);
    }

    private static void DrawLabels(SKCanvas canvas, RouteOverlayScene.SceneRoute route, IReadOnlyList<LegLayout> layout, RouteOverlayScene scene, float opacity, RouteCheckMapLayout.Placement markers)
    {
        var colors = scene.Colors;
        foreach (var leg in layout)
        {
            if (leg.Label is not { } placement)
                continue;
            var selected = scene.SelectedLegIndex == leg.Index;
            var text = route.Legs[leg.Index].Label;
            // A finding's marker (or cluster) wins over the leg label it would cover (#959 C4).
            if (Covers(markers, placement.Center, placement.AngleDegrees, MeasureLabel(text, selected)))
                continue;
            using var font = new SKFont(selected ? LabelBoldTypeface : LabelTypeface, LabelFontSize);
            using var halo = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 3f,
                StrokeJoin = SKStrokeJoin.Round,
                Color = colors.TextHalo.WithAlpha(Alpha(opacity)),
            };
            using var ink = Fill((selected ? colors.Edit : colors.Text).WithAlpha(Alpha(opacity)));

            canvas.Save();
            canvas.Translate((float)placement.Center.X, (float)placement.Center.Y);
            canvas.RotateDegrees((float)placement.AngleDegrees);
            // Vertically centre the text on the placement point.
            var baseline = -(font.Metrics.Ascent + font.Metrics.Descent) / 2f;
            canvas.DrawText(text, 0, baseline, SKTextAlign.Center, font, halo);
            canvas.DrawText(text, 0, baseline, SKTextAlign.Center, font, ink);
            canvas.Restore();
        }
    }

    // Whether a marker or cluster overlaps a label of `width` centred on `center` and turned by `angle`.
    private static bool Covers(RouteCheckMapLayout.Placement markers, Point center, double angleDegrees, double width)
    {
        if (markers.Markers.Count == 0 && markers.Clusters.Count == 0)
            return false;
        var a = -angleDegrees * Math.PI / 180;
        var (cos, sin) = (Math.Cos(a), Math.Sin(a));
        const double reach = RouteCheckMapLayout.MarkerSize / 2;
        bool Hits(Point p)
        {
            var (dx, dy) = (p.X - center.X, p.Y - center.Y);
            var (x, y) = ((dx * cos) - (dy * sin), (dx * sin) + (dy * cos));
            return Math.Abs(x) < (width / 2) + reach && Math.Abs(y) < (LabelFontSize / 2) + 2 + reach;
        }

        return markers.Markers.Any(m => Hits(m.Center)) || markers.Clusters.Any(c => Hits(c.Center));
    }

    private static void DrawWaypoints(SKCanvas canvas, RouteOverlayScene.SceneRoute route, RouteOverlayScene scene, Func<GeoPosition, Point?> toScreen, float opacity)
    {
        var colors = scene.Colors;
        var editing = scene.IsEditing;
        var radius = editing ? EditDiscRadius : ActiveDiscRadius;
        using var font = new SKFont(NumberTypeface, editing ? 10.5f : 9f);
        var baseline = -(font.Metrics.Ascent + font.Metrics.Descent) / 2f;

        for (var i = 0; i < route.Waypoints.Count; i++)
        {
            if (toScreen(route.Waypoints[i]) is not { } p)
                continue;
            var selected = scene.SelectedWaypointIndex == i;
            var discFill = selected ? colors.Edit : editing ? colors.WaypointFill : colors.ActiveFill;
            var numberColor = selected ? SKColors.White : colors.Edit;
            var (x, y) = ((float)p.X, (float)p.Y);
            var r = selected && !editing ? radius + 2f : radius;

            using var fill = Fill(discFill.WithAlpha(Alpha(opacity)));
            using var ring = Stroke(colors.Edit.WithAlpha(Alpha(opacity)), editing ? 2f : 1.5f);
            canvas.DrawCircle(x, y, r, fill);
            canvas.DrawCircle(x, y, r, ring);

            using var ink = Fill(numberColor.WithAlpha(Alpha(opacity)));
            canvas.DrawText((i + 1).ToString(CultureInfo.InvariantCulture), x, y + baseline, SKTextAlign.Center, font, ink);
        }
    }

    /// <summary>Width of a state's line: below the setting is wider, so it doesn't rely on colour alone (C6).</summary>
    internal static float CheckStrokeWidth(Navigation.UkcState state) => state == Navigation.UkcState.BelowSetting ? 7f : 5f;

    /// <summary>The dash of a lower-confidence run and of the stale route: 6/4 (C6, C10).</summary>
    internal static readonly float[] LowConfidenceDash = [6f, 4f];

    /// <summary>The dots of a no-data run: 1,5/3,5, so it isn't mistaken for a lower-confidence one (#934).</summary>
    internal static readonly float[] NoDataDash = [1.5f, 3.5f];

    /// <summary>
    /// A run's dash intervals, or <c>null</c> for a solid line: no data is
    /// dotted, lower confidence in any band is dashed (C6, with confidence
    /// drawn over the band colour per #939, and the dotted no data per #934).
    /// </summary>
    internal static float[]? CheckDash(Navigation.UkcState state, bool isLowConfidence = false) =>
        state == Navigation.UkcState.NoData ? NoDataDash
        : isLowConfidence ? LowConfidenceDash
        : null;

    private static void DrawCheckRoute(SKCanvas canvas, RouteCheckOverlay check, IReadOnlyList<LegLayout> layout, Func<GeoPosition, Point?> toScreen, float opacity)
    {
        if (check.IsStale || check.Segments.Count == 0)
        {
            // C10: grey and dashed while a result is computing.
            using var stale = Stroke(check.Colors.Stale.WithAlpha(Alpha(opacity)), 5f);
            stale.StrokeCap = SKStrokeCap.Butt;
            stale.PathEffect = SKPathEffect.CreateDash(LowConfidenceDash, 0);
            foreach (var leg in layout)
                DrawParts(canvas, leg.Parts, stale);
            return;
        }

        foreach (var segment in check.Segments)
        {
            using var paint = Stroke(check.Colors.Of(segment.State).WithAlpha(Alpha(opacity)), CheckStrokeWidth(segment.State));
            if (CheckDash(segment.State, segment.IsLowConfidence) is { } dash)
            {
                paint.StrokeCap = SKStrokeCap.Butt;
                paint.PathEffect = SKPathEffect.CreateDash(dash, 0);
            }
            foreach (var part in Geodesy.MarineGeodesy.SplitAtAntimeridian(segment.Path))
                DrawPath(canvas, Project(part, toScreen), paint);
        }
    }

    private static void DrawCorridor(SKCanvas canvas, RouteCheckMap map, Func<GeoPosition, Point?> toScreen, float opacity)
    {
        if (map.Corridor.Count == 0)
            return;

        // C3: the selected finding's leg filled in the accent.
        if (map.FilledLegs.Count > 0)
        {
            using var fill = Fill(map.CorridorFill.WithAlpha(Alpha(map.CorridorFill.Alpha / 255f * opacity)));
            foreach (var index in map.FilledLegs)
            {
                var leg = map.Corridor[index];
                var ring = Project([.. leg.Port, .. leg.Starboard.Reverse()], toScreen);
                if (ring.Count < 3)
                    continue;
                using var path = new SKPath();
                path.MoveTo((float)ring[0].X, (float)ring[0].Y);
                for (var i = 1; i < ring.Count; i++)
                    path.LineTo((float)ring[i].X, (float)ring[i].Y);
                path.Close();
                canvas.DrawPath(path, fill);
            }
        }

        // C1: both cross-track limits of every leg, 1 px dotted 2/3.
        using var edge = Stroke(map.CorridorEdge.WithAlpha(Alpha(map.CorridorEdge.Alpha / 255f * opacity)), 1f);
        edge.StrokeCap = SKStrokeCap.Butt;
        edge.PathEffect = SKPathEffect.CreateDash([2f, 3f], 0);
        foreach (var leg in map.Corridor)
        {
            foreach (var side in new[] { leg.Port, leg.Starboard })
            {
                foreach (var part in Geodesy.MarineGeodesy.SplitAtAntimeridian(side))
                    DrawPath(canvas, Project(part, toScreen), edge);
            }
        }
    }

    /// <summary>A sleeve's width and opacity (C2): 16 px at 24 %, or 20 px at 38 % when selected.</summary>
    internal static (float Width, float Opacity) SleeveStyle(bool selected) => selected ? (20f, 0.38f) : (16f, 0.24f);

    private static void DrawSleeves(SKCanvas canvas, RouteCheckMap map, Func<GeoPosition, Point?> toScreen, float opacity)
    {
        // Unselected first, so the selected sleeve draws on top.
        foreach (var sleeve in map.Sleeves.OrderBy(s => s.IsSelected))
        {
            var (width, alpha) = SleeveStyle(sleeve.IsSelected);
            using var band = Stroke(sleeve.Tone.WithAlpha(Alpha(alpha * opacity)), width);
            band.StrokeCap = SKStrokeCap.Butt;
            foreach (var part in Geodesy.MarineGeodesy.SplitAtAntimeridian(sleeve.Path))
                DrawPath(canvas, Project(part, toScreen), band);
        }
    }

    /// <summary>The storm-at-ETA ghost's ring radius, px.</summary>
    internal const float StormGhostRadius = 11f;

    /// <summary>
    /// #1299 (V38): each storm at the ETA of the closest approach, the class
    /// letter in a dashed ring, joined to the route by a thin dashed CPA line,
    /// with "at ETA … · CPA … NM" beside it, all in ink.
    /// </summary>
    private static void DrawStorms(SKCanvas canvas, RouteCheckMap map, RouteCheckColors colors, Func<GeoPosition, Point?> toScreen, float opacity)
    {
        if (map.Storms.Count == 0)
            return;
        using var line = Stroke(colors.Ink.WithAlpha(Alpha(0.8f * opacity)), 1.2f);
        line.StrokeCap = SKStrokeCap.Butt;
        line.PathEffect = SKPathEffect.CreateDash([4f, 3f], 0);
        using var halo = Stroke(colors.Casing.WithAlpha(Alpha(0.85f * opacity)), 4f);
        using var ring = Stroke(colors.Ink.WithAlpha(Alpha(opacity)), 1.6f);
        ring.PathEffect = SKPathEffect.CreateDash([3f, 2f], 0);
        using var ink = Fill(colors.Ink.WithAlpha(Alpha(opacity)));
        using var letter = new SKFont(LabelBoldTypeface, 11f);
        using var label = new SKFont(LabelBoldTypeface, LabelFontSize);
        using var textHalo = Stroke(colors.Casing.WithAlpha(Alpha(0.9f * opacity)), 3f);
        foreach (var storm in map.Storms)
        {
            if (toScreen(storm.Centre) is not { } c)
                continue;
            var (cx, cy) = ((float)c.X, (float)c.Y);
            if (toScreen(storm.RoutePoint) is { } r)
            {
                // The line stops at the ring.
                var (dx, dy) = ((float)r.X - cx, (float)r.Y - cy);
                var length = MathF.Sqrt((dx * dx) + (dy * dy));
                if (length > StormGhostRadius)
                    canvas.DrawLine(cx + (dx / length * StormGhostRadius), cy + (dy / length * StormGhostRadius), (float)r.X, (float)r.Y, line);
            }

            canvas.DrawCircle(cx, cy, StormGhostRadius, halo);
            canvas.DrawCircle(cx, cy, StormGhostRadius, ring);
            if (storm.ClassLetter.Length > 0)
            {
                var baseline = cy - ((letter.Metrics.Ascent + letter.Metrics.Descent) / 2f);
                canvas.DrawText(storm.ClassLetter, cx, baseline, SKTextAlign.Center, letter, textHalo);
                canvas.DrawText(storm.ClassLetter, cx, baseline, SKTextAlign.Center, letter, ink);
            }

            var y = cy + StormGhostRadius + 14f;
            canvas.DrawText(storm.Label, cx, y, SKTextAlign.Center, label, textHalo);
            canvas.DrawText(storm.Label, cx, y, SKTextAlign.Center, label, ink);
        }
    }

    private static void DrawFindingMarkers(SKCanvas canvas, RouteCheckOverlay check, RouteCheckMapLayout.Placement placement, float opacity)
    {
        var colors = check.Colors;
        using var stem = Stroke(colors.Ink.WithAlpha(Alpha(0.6f * opacity)), 1f);
        stem.StrokeCap = SKStrokeCap.Butt;
        using var leader = Stroke(colors.Ink.WithAlpha(Alpha(0.7f * opacity)), 1f);
        leader.StrokeCap = SKStrokeCap.Butt;
        leader.PathEffect = SKPathEffect.CreateDash([2f, 2f], 0);
        var half = RouteCheckMapLayout.MarkerSize / 2;

        // C6: clusters, glyph = count.
        foreach (var cluster in placement.Clusters)
            DrawMarkerShape(canvas, (float)cluster.Center.X, (float)cluster.Center.Y, cluster.Group, cluster.Tone, colors, cluster.Members.Count.ToString(CultureInfo.CurrentCulture), opacity);

        foreach (var marker in placement.Markers)
        {
            var (ax, ay) = ((float)marker.Anchor.X, (float)marker.Anchor.Y);
            var (cx, cy) = ((float)marker.Center.X, (float)marker.Center.Y);
            // C5: a dotted leader from the stem's foot to a feature off the centreline.
            if (marker.Feature is { } f)
                canvas.DrawLine(ax, ay, (float)f.X, (float)f.Y, leader);
            canvas.DrawLine(ax, ay, cx, cy + half - 1f, stem);
            DrawMarkerShape(canvas, cx, cy, marker.Mark.Group, marker.Mark.Tone, colors, null, opacity);

            if (!marker.Mark.IsSelected)
                continue;
            // C7: a 15 px ring in the tone and the one pill, up and right.
            using var ring = Stroke(marker.Mark.Tone.WithAlpha(Alpha(opacity)), 2f);
            canvas.DrawCircle(cx, cy, RouteCheckMapLayout.SelectedRingRadius, ring);
            if (marker.Mark.Pill is { } text)
                DrawPill(canvas, text, cx + 18f, cy - 34f, marker.Mark.Tone, colors, opacity);
        }
    }

    /// <summary>
    /// A marker's shape (C4): octagon for must review, triangle for check,
    /// circle for info, so the group doesn't rely on colour alone; filled in
    /// the tone with a 1.6 px ring and glyph in the casing colour.
    /// </summary>
    private static void DrawMarkerShape(SKCanvas canvas, float x, float y, Navigation.RouteFindingGroup group, SKColor tone, RouteCheckColors colors, string? count, float opacity)
    {
        var r = RouteCheckMapLayout.MarkerSize / 2;
        using var shape = new SKPath();
        switch (group)
        {
            case Navigation.RouteFindingGroup.MustReview:
                var k = r * 0.414f;
                shape.MoveTo(x - k, y - r);
                shape.LineTo(x + k, y - r);
                shape.LineTo(x + r, y - k);
                shape.LineTo(x + r, y + k);
                shape.LineTo(x + k, y + r);
                shape.LineTo(x - k, y + r);
                shape.LineTo(x - r, y + k);
                shape.LineTo(x - r, y - k);
                shape.Close();
                break;
            case Navigation.RouteFindingGroup.Check:
                shape.MoveTo(x, y - (r * 1.05f));
                shape.LineTo(x + (r * 1.05f), y + (r * 0.8f));
                shape.LineTo(x - (r * 1.05f), y + (r * 0.8f));
                shape.Close();
                break;
            default:
                shape.AddCircle(x, y, r * 0.85f);
                break;
        }

        using var fill = Fill(tone.WithAlpha(Alpha(opacity)));
        using var ring = Stroke(colors.Casing.WithAlpha(Alpha(opacity)), 1.6f);
        canvas.DrawPath(shape, fill);
        canvas.DrawPath(shape, ring);

        var glyph = count ?? (group == Navigation.RouteFindingGroup.Info ? "i" : "!");
        using var font = new SKFont(LabelBoldTypeface, glyph.Length > 1 ? 9f : 10f);
        using var ink = Fill(colors.Casing.WithAlpha(Alpha(opacity)));
        // The triangle's visual centre sits a little low.
        var dy = group == Navigation.RouteFindingGroup.Check ? 2f : 0f;
        var baseline = y + dy - ((font.Metrics.Ascent + font.Metrics.Descent) / 2f);
        canvas.DrawText(glyph, x, baseline, SKTextAlign.Center, font, ink);
    }

    // With alignRight, left is where the pill ends instead.
    private static void DrawPill(SKCanvas canvas, string text, float left, float top, SKColor tone, RouteCheckColors colors, float opacity, bool alignRight = false)
    {
        using var font = new SKFont(LabelBoldTypeface, LabelFontSize);
        var runs = FallbackRuns(text, font);
        var width = runs.Sum(r => r.Width) + 18f;
        var rect = SKRect.Create(alignRight ? left - width : left, top, width, 20f);
        using var pill = Fill(colors.PillFill.WithAlpha(Alpha(opacity)));
        using var edge = Stroke(tone.WithAlpha(Alpha(opacity)), 1.5f);
        canvas.DrawRoundRect(rect, 10f, 10f, pill);
        canvas.DrawRoundRect(rect, 10f, 10f, edge);
        using var ink = Fill(colors.Ink.WithAlpha(Alpha(opacity)));
        var baseline = rect.MidY - ((font.Metrics.Ascent + font.Metrics.Descent) / 2f);
        var x = rect.Left + 9f;
        foreach (var run in runs)
        {
            canvas.DrawText(run.Text, x, baseline, SKTextAlign.Left, run.Font, ink);
            x += run.Width;
            if (!ReferenceEquals(run.Font, font))
                run.Font.Dispose();
        }
    }

    private static void DrawCheckMarkers(SKCanvas canvas, RouteCheckOverlay check, Func<GeoPosition, Point?> toScreen, float rotation, float opacity)
    {
        var colors = check.Colors;
        if (!check.IsStale && check.Minimum is { } min && toScreen(min.Position) is { } m)
        {
            // C8: a ring in the tone colour and the pill "Min UKC 0,4 m · 07:52".
            var (x, y) = ((float)m.X, (float)m.Y);
            var tone = colors.Of(min.State);
            using var halo = Stroke(colors.Casing.WithAlpha(Alpha(opacity)), 5f);
            using var ring = Stroke(tone.WithAlpha(Alpha(opacity)), 2.5f);
            canvas.DrawCircle(x, y, 9f, halo);
            canvas.DrawCircle(x, y, 9f, ring);

            using var font = new SKFont(LabelBoldTypeface, LabelFontSize);
            var width = font.MeasureText(min.Label) + 14f;
            var rect = SKRect.Create(x + 12f, y - 22f, width, 18f);
            using var pill = Fill(colors.PillFill.WithAlpha(Alpha(opacity)));
            using var edge = Stroke(tone.WithAlpha(Alpha(opacity)), 1.2f);
            canvas.DrawRoundRect(rect, 9f, 9f, pill);
            canvas.DrawRoundRect(rect, 9f, 9f, edge);
            using var ink = Fill(colors.Ink.WithAlpha(Alpha(opacity)));
            var baseline = rect.MidY - ((font.Metrics.Ascent + font.Metrics.Descent) / 2f);
            canvas.DrawText(min.Label, rect.Left + 7f, baseline, SKTextAlign.Left, font, ink);
        }

        if (check.Ghost is { } ghost && toScreen(ghost.Position) is { } g)
        {
            // C9: an arrow at the cursor, pointing along the leg.
            canvas.Save();
            canvas.Translate((float)g.X, (float)g.Y);
            canvas.RotateDegrees((float)ghost.BearingDegrees + rotation);
            using var arrow = new SKPath();
            arrow.MoveTo(0, -11);
            arrow.LineTo(7, 8);
            arrow.LineTo(0, 4);
            arrow.LineTo(-7, 8);
            arrow.Close();
            using var casing = Stroke(colors.Casing.WithAlpha(Alpha(opacity)), 3f);
            using var body = Fill(colors.Ink.WithAlpha(Alpha(0.85f * opacity)));
            canvas.DrawPath(arrow, casing);
            canvas.DrawPath(arrow, body);
            canvas.Restore();
        }
    }

    /// <summary>Space below the legend while the Time HUD (36 px tall, 12 px up) is shown; the chip's floor without a legend.</summary>
    internal const float LegendBottomMargin = 60f;

    /// <summary>Half the width of the corridor outlined around a selected finding's span, in pixels.</summary>
    internal const float FindingOutlineHalfWidth = 14f;

    /// <summary>Radius of the circle outlined around a selected point finding, in pixels.</summary>
    internal const float FindingOutlineRadius = 22f;

    private static void DrawFindingOutline(SKCanvas canvas, RouteCheckOverlay.FindingFocus finding, RouteCheckColors colors, Func<GeoPosition, Point?> toScreen, float opacity)
    {
        // F3: the finding's area outlined dashed in its tone, over a casing.
        using var casing = Stroke(colors.Casing.WithAlpha(Alpha(0.8f * opacity)), 4f);
        using var dash = Stroke(finding.Tone.WithAlpha(Alpha(opacity)), 1.6f);
        dash.PathEffect = SKPathEffect.CreateDash([5f, 3f], 0);

        var points = Project(finding.Path, toScreen);
        if (points.Count == 0)
            return;
        var minX = points.Min(p => p.X);
        var maxX = points.Max(p => p.X);
        var minY = points.Min(p => p.Y);
        var maxY = points.Max(p => p.Y);
        if (points.Count == 1 || (maxX - minX < FindingOutlineRadius && maxY - minY < FindingOutlineRadius))
        {
            var (cx, cy) = ((float)((minX + maxX) / 2), (float)((minY + maxY) / 2));
            canvas.DrawCircle(cx, cy, FindingOutlineRadius, casing);
            canvas.DrawCircle(cx, cy, FindingOutlineRadius, dash);
            return;
        }

        // A span: the outline of a corridor along the route.
        using var line = new SKPath();
        line.MoveTo((float)points[0].X, (float)points[0].Y);
        for (var i = 1; i < points.Count; i++)
            line.LineTo((float)points[i].X, (float)points[i].Y);
        using var widen = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = FindingOutlineHalfWidth * 2,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
        };
        using var outline = new SKPath();
        widen.GetFillPath(line, outline);
        using var simple = outline.Simplify() ?? outline;
        canvas.DrawPath(simple, casing);
        canvas.DrawPath(simple, dash);
    }

    private static void DrawFindingChip(SKCanvas canvas, RouteCheckOverlay.FindingFocus finding, RouteCheckColors colors, string scale, float legendTop, float opacity)
    {
        // F3: "Zoomed to finding · leg 6 → 7 · 1:31 300", above the legend.
        var text = string.IsNullOrEmpty(scale) ? finding.ChipText : finding.ChipText + " · " + scale;
        using var font = new SKFont(LabelTypeface, LabelFontSize);
        var runs = FallbackRuns(text, font);
        var rect = SKRect.Create(12f, legendTop - 8f - 26f, runs.Sum(r => r.Width) + 20f, 26f);
        using var fill = Fill(colors.PillFill.WithAlpha(Alpha(0.92f * opacity)));
        using var edge = Stroke(colors.NoData.WithAlpha(Alpha(0.5f * opacity)), 1f);
        canvas.DrawRoundRect(rect, 8f, 8f, fill);
        canvas.DrawRoundRect(rect, 8f, 8f, edge);
        using var ink = Fill(colors.Ink.WithAlpha(Alpha(0.8f * opacity)));
        var baseline = rect.MidY - ((font.Metrics.Ascent + font.Metrics.Descent) / 2f);
        var x = rect.Left + 10f;
        foreach (var run in runs)
        {
            canvas.DrawText(run.Text, x, baseline, SKTextAlign.Left, run.Font, ink);
            x += run.Width;
            if (!ReferenceEquals(run.Font, font))
                run.Font.Dispose();
        }
    }

    /// <summary>
    /// Splits <paramref name="text"/> into runs the label face can draw and
    /// runs in a platform fallback face (the label faces have no "→").
    /// </summary>
    private static List<(string Text, SKFont Font, float Width)> FallbackRuns(string text, SKFont font)
    {
        var runs = new List<(string, SKFont, float)>();
        var start = 0;
        SKTypeface? current = null;
        var style = FontFallback.StyleOf(text);
        void Flush(int end)
        {
            if (end <= start)
                return;
            var part = text[start..end];
            var runFont = current is null ? font : new SKFont(current, font.Size);
            runs.Add((part, runFont, runFont.MeasureText(part)));
        }

        for (var i = 0; i < text.Length; i += char.IsSurrogatePair(text, i) ? 2 : 1)
        {
            var cp = char.ConvertToUtf32(text, i);
            var face = font.Typeface.ContainsGlyph(cp) ? null : FontFallback.Match(cp, style);
            if (!ReferenceEquals(face, current) && (face is null || current is null || face.FamilyName != current.FamilyName))
            {
                Flush(i);
                start = i;
                current = face;
            }
        }

        Flush(text.Length);
        return runs;
    }

    private static List<Point> Project(IReadOnlyList<GeoPosition> path, Func<GeoPosition, Point?> toScreen)
    {
        var points = new List<Point>(path.Count);
        foreach (var p in path)
        {
            if (toScreen(p) is { } s)
                points.Add(s);
        }
        return points;
    }

    private static void DrawParts(SKCanvas canvas, IReadOnlyList<IReadOnlyList<Point>> parts, SKPaint paint)
    {
        foreach (var part in parts)
            DrawPath(canvas, part, paint);
    }

    private static void DrawPath(SKCanvas canvas, IReadOnlyList<Point> points, SKPaint paint)
    {
        if (points.Count < 2)
            return;
        using var path = new SKPath();
        path.MoveTo((float)points[0].X, (float)points[0].Y);
        for (var i = 1; i < points.Count; i++)
            path.LineTo((float)points[i].X, (float)points[i].Y);
        canvas.DrawPath(path, paint);
    }

    private static SKPaint Stroke(SKColor color, float width) => new()
    {
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeWidth = width,
        StrokeJoin = SKStrokeJoin.Round,
        StrokeCap = SKStrokeCap.Round,
        Color = color,
    };

    private static SKPaint Fill(SKColor color) => new()
    {
        IsAntialias = true,
        Style = SKPaintStyle.Fill,
        Color = color,
    };

    private static byte Alpha(float opacity) => (byte)Math.Round(255 * Math.Clamp(opacity, 0f, 1f));

    private static SKTypeface Typeface(string first, string second, string third, SKFontStyle style)
    {
        foreach (var family in new[] { first, second, third })
        {
            var face = SKTypeface.FromFamilyName(family, style);
            if (face is not null && string.Equals(face.FamilyName, family, StringComparison.OrdinalIgnoreCase))
                return face;
        }
        return SKTypeface.FromFamilyName(null, style) ?? SKTypeface.Default;
    }
}
