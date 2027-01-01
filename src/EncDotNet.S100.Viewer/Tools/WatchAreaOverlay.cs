using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.Watch;
using Mapsui;
using Mapsui.Extensions;
using Mapsui.Layers;
using Mapsui.Nts;
using Mapsui.Projections;
using Mapsui.Rendering;
using Mapsui.Rendering.Skia.SkiaStyles;
using Mapsui.Styles;
using NetTopologySuite.Geometries;
using SkiaSharp;
using Point = Avalonia.Point;
using Viewport = Mapsui.Viewport;

namespace EncDotNet.S100.Viewer.Tools;

/// <summary>
/// What the watch overlay draws at one moment (shore watch design note P1):
/// each watch area as a thin outline in its colour with its sectors inside,
/// another operator's sectors in grey, its reporting lines with the chart's
/// calling-in symbol, the anchored vessels' swing circles, and the drawing in progress with its handles. Built from <see cref="WatchAreaState"/> and <see cref="WatchAreaEditor"/>;
/// replaced, never changed.
/// </summary>
/// <param name="Areas">The watch areas, in the Areas tab's order.</param>
/// <param name="Anchors">The anchored vessels, with their swing circles.</param>
/// <param name="Draft">The drawing in progress, or <see langword="null"/>.</param>
/// <param name="Casing">The colour lines are cased in: the chart's water in the palette.</param>
internal sealed record WatchAreaOverlayScene(
    IReadOnlyList<WatchAreaOverlayScene.SceneArea> Areas,
    IReadOnlyList<WatchAreaOverlayScene.SceneAnchor> Anchors,
    WatchAreaOverlayScene.SceneDraft? Draft,
    SKColor Casing,
    IReadOnlyList<WatchAreaOverlayScene.SceneComplianceZone>? ComplianceZones = null,
    IReadOnlyList<WatchAreaOverlayScene.SceneComplianceVessel>? ComplianceVessels = null,
    IReadOnlyList<WatchAreaOverlayScene.SceneComplianceCorridor>? ComplianceCorridors = null)
{
    /// <summary>Nothing to draw.</summary>
    public static WatchAreaOverlayScene Empty { get; } = new([], [], null, SKColors.White, [], [], []);

    /// <summary>A highlighted compliance zone polygon on the map (#2220).</summary>
    /// <param name="Surfaces">The zone's charted surfaces (with holes).</param>
    /// <param name="Colour">Severity colour in the current chart palette.</param>
    /// <param name="IsSelected">Whether this zone belongs to the selected violation.</param>
    /// <param name="Label">Optional zone label.</param>
    internal sealed record SceneComplianceZone(
        IReadOnlyList<SurfacePart> Surfaces, SKColor Colour, bool IsSelected, string? Label);

    /// <summary>A vessel compliance violation ring and callout label on the map (#2220).</summary>
    /// <param name="Position">The vessel's latest WGS-84 position.</param>
    /// <param name="Colour">Severity colour in the current chart palette.</param>
    /// <param name="IsSelected">Whether this violation is currently selected.</param>
    /// <param name="Label">Short callout label, e.g. "14.2 kn / 10 kn".</param>
    internal sealed record SceneComplianceVessel(
        GeoPosition Position, SKColor Colour, bool IsSelected, string? Label);

    /// <summary>A selected UKC/grounding violation's look-ahead corridor and worst hazard point on the map (#2318).</summary>
    /// <param name="Outline">The closed WGS-84 corridor outline.</param>
    /// <param name="HazardPosition">Position of the worst shoal or hazard point inside the corridor, when known.</param>
    /// <param name="Colour">Severity colour in the current chart palette.</param>
    /// <param name="HazardLabel">Optional short callout label at the hazard point.</param>
    internal sealed record SceneComplianceCorridor(
        IReadOnlyList<GeoPosition> Outline, GeoPosition? HazardPosition, SKColor Colour, string? HazardLabel);

    /// <summary>A watch area to draw.</summary>
    /// <param name="Name">Its name, labelled along the inside of its top edge.</param>
    /// <param name="Surfaces">Its surfaces.</param>
    /// <param name="Colour">Its outline colour in the palette.</param>
    /// <param name="Sectors">Its sectors.</param>
    /// <param name="Lines">Its reporting lines.</param>
    internal sealed record SceneArea(
        string Name, IReadOnlyList<SurfacePart> Surfaces, SKColor Colour, IReadOnlyList<SceneSector> Sectors, IReadOnlyList<SceneLine> Lines);

    /// <summary>
    /// A reporting line to draw: grey while nothing is due, amber with a count
    /// when something is, red when a report is overdue.
    /// </summary>
    /// <param name="Name">Its name, labelled beside its symbol.</param>
    /// <param name="Positions">Its points.</param>
    /// <param name="Symbol">Where its calling-in symbol goes.</param>
    /// <param name="IsFromPoint">Whether it was made from a point: dashed, with handles at its ends.</param>
    /// <param name="Arrows">The directions the symbol's arrows point, in degrees from true north; empty when it has none to show.</param>
    /// <param name="Colour">Its colour.</param>
    /// <param name="Status">The reports waiting in the operator's sectors, or <see langword="null"/>.</param>
    internal sealed record SceneLine(
        string Name, IReadOnlyList<GeoPosition> Positions, GeoPosition Symbol, bool IsFromPoint, IReadOnlyList<double> Arrows,
        SKColor Colour, WatchLineStatus? Status);

    /// <summary>A sector to draw.</summary>
    /// <param name="Name">Its name, labelled along the inside of its longest edge.</param>
    /// <param name="Surfaces">Its surfaces.</param>
    /// <param name="Colour">Its area's colour, or grey when it's another operator's.</param>
    /// <param name="IsOperators">Whether it counts as the operator's (My sectors).</param>
    internal sealed record SceneSector(string Name, IReadOnlyList<SurfacePart> Surfaces, SKColor Colour, bool IsOperators);

    /// <summary>An anchored vessel to draw: its anchor, its swing circle and, when it's dragging, a line to it.</summary>
    /// <param name="Circle">The swing circle's points.</param>
    /// <param name="Anchor">Where its anchor is taken to lie.</param>
    /// <param name="Vessel">Where the line to it ends, or <see langword="null"/> when it isn't dragging.</param>
    /// <param name="Colour">Grey, or the alert red.</param>
    /// <param name="Width">The circle's line width, wider for the selected vessel.</param>
    /// <param name="Label">What's written under the circle, or <see langword="null"/>.</param>
    internal sealed record SceneAnchor(
        IReadOnlyList<GeoPosition> Circle, GeoPosition Anchor, GeoPosition? Vessel, SKColor Colour, float Width, string? Label);

    /// <summary>The drawing in progress.</summary>
    /// <param name="Vertices">Its corners.</param>
    /// <param name="Selected">The selected corner.</param>
    /// <param name="Colour">Its colour.</param>
    /// <param name="ShowMidpoints">Whether the midpoints have handles (reshaping).</param>
    /// <param name="IsLine">Whether it's an open line rather than an outline.</param>
    internal sealed record SceneDraft(IReadOnlyList<GeoPosition> Vertices, int? Selected, SKColor Colour, bool ShowMidpoints, bool IsLine);

    /// <summary>Builds the scene.</summary>
    /// <param name="watch">The watch areas.</param>
    /// <param name="editor">The drawing in progress, if any.</param>
    /// <param name="reports">The reports waiting at each line, by area and line id.</param>
    /// <param name="anchors">The anchored vessels to draw.</param>
    /// <param name="palette">The chart palette.</param>
    /// <param name="compliance">Optional compliance zone and vessel highlights.</param>
    public static WatchAreaOverlayScene Build(
        WatchAreaSnapshot watch,
        WatchAreaEditor? editor,
        IReadOnlyDictionary<(string AreaId, string LineId), WatchLineStatus> reports,
        IReadOnlyList<DrawnAnchor> anchors,
        PaletteType palette,
        DrawnCompliance? compliance = null)
    {
        ArgumentNullException.ThrowIfNull(watch);
        ArgumentNullException.ThrowIfNull(reports);
        ArgumentNullException.ThrowIfNull(anchors);
        var reshaping = editor is { Mode: WatchDrawMode.EditArea } ? editor.AreaId : null;
        var areas = new List<SceneArea>();
        if (watch.ShowOnMap || editor is { IsActive: true })
        {
            foreach (var entry in watch.Entries)
            {
                var area = entry.Area;
                var colour = WatchAreaColours.Of(entry.Colour, palette);
                var anyTicked = watch.MySectors.HasTicksIn(area);
                var sectors = area.Sectors
                    .Select(s =>
                    {
                        var mine = !anyTicked || watch.MySectors.IsTicked(area, s);
                        return new SceneSector(s.Name, s.Surfaces, mine ? colour : WatchAreaColours.Other(palette), mine);
                    })
                    .ToList();
                // The area being reshaped is drawn as the draft.
                areas.Add(new SceneArea(
                    area.Name,
                    area.Id == reshaping ? [] : area.Surfaces,
                    colour,
                    sectors,
                    [.. area.ReportingLines
                        .Where(l => editor?.LineId != l.Id || editor.AreaId != area.Id)
                        .Select(l => ToLine(l, reports.GetValueOrDefault((area.Id, l.Id)), palette))]));
            }
        }

        SceneDraft? draft = editor is { IsActive: true }
            ? new SceneDraft([.. editor.Vertices], editor.SelectedVertex, WatchAreaColours.Of(editor.Colour, palette), editor.HasMidpoints, editor.IsLine)
            : null;
        var casing = Tools.MeasureOverlayAppearance.ChartBackgroundFor(palette);
        SceneComplianceZone[] complianceZones = compliance is null
            ? []
            : [.. compliance.Zones.Select(z => new SceneComplianceZone(
                z.Surfaces,
                ComplianceColour(z.Severity, palette),
                z.IsSelected,
                z.Label))];
        SceneComplianceVessel[] complianceVessels = compliance is null
            ? []
            : [.. compliance.Vessels.Select(v => new SceneComplianceVessel(
                v.Position,
                ComplianceColour(v.Severity, palette),
                v.IsSelected,
                v.Label))];
        SceneComplianceCorridor[] complianceCorridors = compliance?.Corridors is not { Count: > 0 } corridors
            ? []
            : [.. corridors.Select(c => new SceneComplianceCorridor(
                c.Outline,
                c.HazardPosition,
                ComplianceColour(c.Severity, palette),
                c.HazardLabel))];
        return new WatchAreaOverlayScene(
            areas,
            [.. anchors.Select(a => ToAnchor(a, palette))],
            draft,
            new SKColor(casing.R, casing.G, casing.B),
            complianceZones,
            complianceVessels,
            complianceCorridors);
    }

    private static SKColor ComplianceColour(ComplianceSeverity severity, PaletteType palette) => severity switch
    {
        ComplianceSeverity.Critical or ComplianceSeverity.Warning => WatchAreaColours.Overdue(palette),
        _ => WatchAreaColours.Due(palette),
    };

    private static SceneAnchor ToAnchor(DrawnAnchor anchor, PaletteType palette) => new(
        [.. Enumerable.Range(0, 73).Select(i =>
            Wgs84Geodesy.GeodesicDestination(anchor.Anchor, i * 5, anchor.Radius.TotalMetres))],
        anchor.Anchor,
        anchor.Label is null ? null : anchor.Vessel,
        anchor.IsDragging ? WatchAreaColours.Overdue(palette) : WatchAreaColours.Other(palette),
        anchor.IsSelected ? 2.25f : 1.5f,
        anchor.Label);

    // RDOCAL02's arrow points the charted way; RDOCAL03's two, both ways along it.
    private static SceneLine ToLine(ReportingLine line, WatchLineStatus? status, PaletteType palette)
    {
        var directions = line.Directions.Select(d => d.Normalized().TotalDegrees);
        return new SceneLine(
            line.Name,
            line.Positions,
            line.Midpoint,
            line.IsFromPoint,
            [.. (line.IsDirectional ? directions : directions.SelectMany(d => new[] { d, (d + 180) % 360 })).Distinct()],
            status is null ? WatchAreaColours.Other(palette)
                : status.OverdueText is null ? WatchAreaColours.Due(palette)
                : WatchAreaColours.Overdue(palette),
            status);
    }
}

/// <summary>The Mapsui style that carries a <see cref="WatchAreaOverlayScene"/>.</summary>
internal sealed class WatchAreaOverlayStyle : BaseStyle
{
    /// <summary>The scene to draw.</summary>
    public WatchAreaOverlayScene Scene { get; set; } = WatchAreaOverlayScene.Empty;
}

/// <summary>Builds and updates each map's watch overlay layer.</summary>
internal static class WatchAreaOverlayLayer
{
    /// <summary>The layer's name.</summary>
    public const string LayerName = "Watch Areas Overlay";

    /// <summary>Creates an empty overlay layer.</summary>
    public static MemoryLayer Create()
    {
        WatchAreaOverlayRenderer.Register();
        // The renderer draws in screen space; the feature only has to meet every viewport.
        var (minX, minY) = SphericalMercator.FromLonLat(-180, -85.06);
        var (maxX, maxY) = SphericalMercator.FromLonLat(180, 85.06);
        var world = new GeometryFeature(new GeometryFactory().ToGeometry(new Envelope(minX * 3, maxX * 3, minY, maxY)));
        world.Styles.Add(new WatchAreaOverlayStyle());
        return new MemoryLayer { Name = LayerName, Style = null, Features = new List<IFeature> { world } };
    }

    /// <summary>The scene a layer draws.</summary>
    /// <param name="layer">The layer.</param>
    public static WatchAreaOverlayScene SceneOf(MemoryLayer layer) => StyleOf(layer)?.Scene ?? WatchAreaOverlayScene.Empty;

    /// <summary>Replaces a layer's scene. The caller redraws the map.</summary>
    /// <param name="layer">The layer.</param>
    /// <param name="scene">The scene.</param>
    public static void Update(MemoryLayer layer, WatchAreaOverlayScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (StyleOf(layer) is not { } style)
            return;
        style.Scene = scene;
        layer.DataHasChanged();
    }

    private static WatchAreaOverlayStyle? StyleOf(MemoryLayer layer) =>
        layer.Features.FirstOrDefault()?.Styles.OfType<WatchAreaOverlayStyle>().FirstOrDefault();
}

/// <summary>
/// Draws the watch overlay in screen space each frame: 2 px outlines cased in
/// the chart's water, dashed sector outlines, names along the inside of an
/// edge (an area's top edge, a sector's longest), reporting lines with the
/// chart's calling-in symbol (S-101 PC <c>RDOCAL02</c>, <c>RDOCAL03</c>), the
/// anchored vessels' swing circles, and while drawing, the outline with square corner handles and round midpoint
/// handles.
/// </summary>
internal sealed class WatchAreaOverlayRenderer : ISkiaStyleRenderer
{
    private const float LabelFontSize = 11f;
    private const float LabelInset = 9f;
    private const float CornerHandle = 9f;
    private const float MidpointRadius = 4.5f;
    private const float EndHandle = 6f;
    private const float GlyphHeight = 15f;

    // The symbol's own sizes (RDOCAL02: radius 2.18 mm, apex at 5.19 mm), at 96 px to the inch.
    private const float SymbolRadius = 8.2f;
    private const float ArrowApex = 19.6f;
    private const float ArrowBase = 6.1f;
    private const float ArrowHalfWidth = 6.4f;

    private static readonly SKTypeface LabelTypeface =
        SKTypeface.FromFamilyName("Inter", SKFontStyle.Bold) ?? SKTypeface.Default;

    private static int _registered;

    /// <summary>The renderer.</summary>
    public static WatchAreaOverlayRenderer Instance { get; } = new();

    /// <summary>Registers the renderer for <see cref="WatchAreaOverlayStyle"/>. Safe to call repeatedly.</summary>
    public static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 0)
            Mapsui.Rendering.Skia.MapRenderer.RegisterStyleRenderer(typeof(WatchAreaOverlayStyle), Instance);
    }

    /// <inheritdoc />
    public bool Draw(SKCanvas canvas, Viewport viewport, ILayer layer, IFeature feature, IStyle style, RenderService renderService, long iteration)
    {
        if (style is not WatchAreaOverlayStyle { Scene: var scene })
            return false;

        Point? ToScreen(GeoPosition p)
        {
            var (x, y) = SphericalMercator.FromLonLat(p.Longitude, p.Latitude);
            var (sx, sy) = viewport.WorldToScreenXY(x, y);
            return double.IsFinite(sx) && double.IsFinite(sy) ? new Point(sx, sy) : null;
        }

        var opacity = (float)Math.Clamp(layer.Opacity, 0, 1);
        using var font = new SKFont(LabelTypeface, LabelFontSize);
        foreach (var area in scene.Areas)
        {
            foreach (var sector in area.Sectors)
            {
                foreach (var surface in sector.Surfaces)
                {
                    Outline(canvas, surface, ToScreen, sector.Colour, scene.Casing, opacity, width: 1.5f, dashed: true);
                }

                Label(canvas, font, sector.Name, sector.Surfaces, ToScreen, sector.Colour, scene.Casing, opacity, top: false);
            }

            foreach (var surface in area.Surfaces)
            {
                Outline(canvas, surface, ToScreen, area.Colour, scene.Casing, opacity, width: 2f, dashed: false);
            }

            Label(canvas, font, area.Name, area.Surfaces, ToScreen, area.Colour, scene.Casing, opacity, top: true);
        }

        // Over every outline, so a line on an area's edge stays visible.
        foreach (var line in scene.Areas.SelectMany(a => a.Lines))
        {
            DrawLine(canvas, font, line, ToScreen, viewport.Rotation, scene.Casing, opacity);
        }

        foreach (var anchor in scene.Anchors)
        {
            DrawAnchor(canvas, font, anchor, ToScreen, scene.Casing, opacity);
        }

        if (scene.ComplianceZones is { Count: > 0 } complianceZones)
        {
            foreach (var zone in complianceZones)
                DrawComplianceZone(canvas, font, zone, ToScreen, scene.Casing, opacity);
        }

        if (scene.ComplianceCorridors is { Count: > 0 } complianceCorridors)
        {
            foreach (var corridor in complianceCorridors)
                DrawComplianceCorridor(canvas, font, corridor, ToScreen, scene.Casing, opacity);
        }

        if (scene.ComplianceVessels is { Count: > 0 } complianceVessels)
        {
            foreach (var vessel in complianceVessels)
                DrawComplianceVessel(canvas, font, vessel, ToScreen, scene.Casing, opacity);
        }

        if (scene.Draft is { } draft)
            DrawDraft(canvas, draft, ToScreen, scene.Casing, opacity);
        return true;
    }

    /// <summary>
    /// Where a name goes along a ring's edge: the midpoint pushed
    /// <see cref="LabelInset"/> pixels inside, and the edge's angle kept
    /// upright; <see langword="null"/> when no edge is long enough.
    /// </summary>
    /// <param name="ring">The ring's corners on screen.</param>
    /// <param name="textWidth">The label's width.</param>
    /// <param name="top">The topmost edge rather than the longest.</param>
    internal static (Point At, double Degrees)? LabelPlace(IReadOnlyList<Point> ring, double textWidth, bool top)
    {
        if (ring.Count < 3)
            return null;
        var best = -1;
        var bestScore = double.NegativeInfinity;
        for (var i = 0; i < ring.Count; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Count];
            var length = Math.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y)));
            if (length < textWidth + 16)
                continue;
            var score = top ? -(a.Y + b.Y) / 2 : length;
            if (score > bestScore)
            {
                bestScore = score;
                best = i;
            }
        }

        if (best < 0)
            return null;
        var p = ring[best];
        var q = ring[(best + 1) % ring.Count];
        var len = Math.Sqrt(((q.X - p.X) * (q.X - p.X)) + ((q.Y - p.Y) * (q.Y - p.Y)));
        var mid = new Point((p.X + q.X) / 2, (p.Y + q.Y) / 2);
        var normal = new Point(-(q.Y - p.Y) / len, (q.X - p.X) / len);
        var inside = new Point(mid.X + (normal.X * LabelInset), mid.Y + (normal.Y * LabelInset));
        if (!ScreenContains(ring, inside))
            inside = new Point(mid.X - (normal.X * LabelInset), mid.Y - (normal.Y * LabelInset));
        var degrees = Math.Atan2(q.Y - p.Y, q.X - p.X) * 180 / Math.PI;
        if (degrees > 90)
            degrees -= 180;
        else if (degrees < -90)
            degrees += 180;
        return (inside, degrees);
    }

    private static void Outline(SKCanvas canvas, SurfacePart surface, Func<GeoPosition, Point?> toScreen, SKColor colour, SKColor casing, float opacity, float width, bool dashed)
    {
        using var path = new SKPath();
        if (!AddRing(path, surface.ExteriorRing, toScreen, close: true))
            return;
        foreach (var hole in surface.InteriorRings)
        {
            AddRing(path, hole, toScreen, close: true);
        }

        using var under = Stroke(casing.WithAlpha(Alpha(0.55f * opacity)), width + 2.5f);
        canvas.DrawPath(path, under);
        using var line = Stroke(colour.WithAlpha(Alpha(opacity)), width);
        if (dashed)
        {
            using var effect = SKPathEffect.CreateDash([6f, 4f], 0);
            line.PathEffect = effect;
            canvas.DrawPath(path, line);
        }
        else
        {
            canvas.DrawPath(path, line);
        }
    }

    private static void Label(SKCanvas canvas, SKFont font, string text, IReadOnlyList<SurfacePart> surfaces, Func<GeoPosition, Point?> toScreen, SKColor colour, SKColor casing, float opacity, bool top)
    {
        if (string.IsNullOrWhiteSpace(text) || surfaces.Count == 0)
            return;
        var ring = surfaces[0].ExteriorRing.Select(toScreen).OfType<Point>().ToList();
        if (ring.Count > 3 && ring[0] == ring[^1])
            ring.RemoveAt(ring.Count - 1);
        var width = OverlayText.Measure(text, font);
        if (LabelPlace(ring, width, top) is not { } place)
            return;

        canvas.Save();
        canvas.Translate((float)place.At.X, (float)place.At.Y);
        canvas.RotateDegrees((float)place.Degrees);
        var x = -width / 2;
        var y = font.Size * 0.35f;
        using var halo = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3f, Color = casing.WithAlpha(Alpha(0.85f * opacity)) };
        OverlayText.Draw(canvas, text, x, y, SKTextAlign.Left, font, halo);
        using var fill = new SKPaint { IsAntialias = true, Color = colour.WithAlpha(Alpha(opacity)) };
        OverlayText.Draw(canvas, text, x, y, SKTextAlign.Left, font, fill);
        canvas.Restore();
    }

    private static void DrawLine(
        SKCanvas canvas, SKFont font, WatchAreaOverlayScene.SceneLine line, Func<GeoPosition, Point?> toScreen, double rotation, SKColor casing, float opacity)
    {
        using var path = new SKPath();
        if (!AddRing(path, line.Positions, toScreen, close: false) || toScreen(line.Symbol) is not { } at)
            return;

        using var under = Stroke(casing.WithAlpha(Alpha(0.7f * opacity)), 5f);
        canvas.DrawPath(path, under);
        using var stroke = Stroke(line.Colour.WithAlpha(Alpha(opacity)), 2f);
        if (line.IsFromPoint)
        {
            using var effect = SKPathEffect.CreateDash([6f, 4f], 0);
            stroke.PathEffect = effect;
            canvas.DrawPath(path, stroke);
            stroke.PathEffect = null;
        }
        else
        {
            canvas.DrawPath(path, stroke);
        }

        using var face = new SKPaint { IsAntialias = true, Color = casing.WithAlpha(Alpha(opacity)) };
        using var ink = new SKPaint { IsAntialias = true, Color = line.Colour.WithAlpha(Alpha(opacity)) };
        if (line.IsFromPoint)
        {
            foreach (var end in new[] { line.Positions[0], line.Positions[^1] })
            {
                if (toScreen(end) is not { } p)
                    continue;
                var rect = SKRect.Create((float)p.X - (EndHandle / 2), (float)p.Y - (EndHandle / 2), EndHandle, EndHandle);
                canvas.DrawRect(rect, face);
                canvas.DrawRect(rect, stroke);
            }
        }

        var (x, y) = ((float)at.X, (float)at.Y);
        canvas.DrawCircle(x, y, SymbolRadius, face);
        foreach (var direction in line.Arrows)
        {
            canvas.Save();
            canvas.Translate(x, y);
            canvas.RotateDegrees((float)(direction + rotation));
            using var arrow = new SKPath();
            arrow.MoveTo(-ArrowHalfWidth, -ArrowBase);
            arrow.LineTo(0, -ArrowApex);
            arrow.LineTo(ArrowHalfWidth, -ArrowBase);
            canvas.DrawPath(arrow, under);
            canvas.DrawPath(arrow, stroke);
            canvas.Restore();
        }

        // Due: filled with the count. Overdue: outlined in red around the count, which also reads without colour.
        var isOverdue = line.Status?.OverdueText is not null;
        if (line.Status is not null && !isOverdue)
            canvas.DrawCircle(x, y, SymbolRadius, ink);
        canvas.DrawCircle(x, y, SymbolRadius, stroke);
        if (isOverdue)
            canvas.DrawCircle(x, y, SymbolRadius + 3.5f, stroke);
        if (line.Status is { } status)
        {
            canvas.DrawText(
                status.Open.ToString(CultureInfo.CurrentCulture), x, y + (font.Size * 0.35f), SKTextAlign.Center, font, isOverdue ? ink : face);
        }

        using var halo = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3f, Color = casing.WithAlpha(Alpha(0.85f * opacity)) };
        var labelY = y + SymbolRadius + (line.Arrows.Count > 0 ? ArrowApex - SymbolRadius : 5f) + font.Size;
        foreach (var text in new[] { line.Name, line.Status?.OverdueText })
        {
            if (string.IsNullOrWhiteSpace(text))
                continue;
            OverlayText.Draw(canvas, text, x, labelY, SKTextAlign.Center, font, halo);
            OverlayText.Draw(canvas, text, x, labelY, SKTextAlign.Center, font, ink);
            labelY += font.Size + 3f;
        }
    }

    private static void DrawAnchor(
        SKCanvas canvas, SKFont font, WatchAreaOverlayScene.SceneAnchor anchor, Func<GeoPosition, Point?> toScreen, SKColor casing, float opacity)
    {
        using var circle = new SKPath();
        if (toScreen(anchor.Anchor) is not { } at || !AddRing(circle, anchor.Circle, toScreen, close: true))
            return;

        // Too small to tell from the glyph: the vessel's own symbol is enough.
        var bounds = circle.Bounds;
        var isSmall = bounds.Width < GlyphHeight * 1.5f;
        if (isSmall && anchor.Label is null)
            return;

        using var under = Stroke(casing.WithAlpha(Alpha(0.55f * opacity)), anchor.Width + 2f);
        using var ink = Stroke(anchor.Colour.WithAlpha(Alpha(opacity)), anchor.Width);
        using var dash = SKPathEffect.CreateDash([4f, 3f], 0);
        canvas.DrawPath(circle, under);
        ink.PathEffect = dash;
        canvas.DrawPath(circle, ink);

        var (x, y) = ((float)at.X, (float)at.Y);
        if (anchor.Vessel is { } position && toScreen(position) is { } vessel)
        {
            canvas.DrawLine(x, y, (float)vessel.X, (float)vessel.Y, under);
            canvas.DrawLine(x, y, (float)vessel.X, (float)vessel.Y, ink);
        }

        ink.PathEffect = null;
        if (!isSmall)
        {
            // An anchor: ring, stock, shank and flukes.
            using var glyph = new SKPath();
            glyph.AddCircle(x, y - 5.5f, 1.8f);
            glyph.MoveTo(x, y - 3.7f);
            glyph.LineTo(x, y + (GlyphHeight / 2));
            glyph.MoveTo(x - 3.5f, y - 1.5f);
            glyph.LineTo(x + 3.5f, y - 1.5f);
            glyph.MoveTo(x - 6f, y + 2.5f);
            glyph.QuadTo(x - 4.5f, y + (GlyphHeight / 2), x, y + (GlyphHeight / 2));
            glyph.QuadTo(x + 4.5f, y + (GlyphHeight / 2), x + 6f, y + 2.5f);
            ink.StrokeWidth = 1.5f;
            canvas.DrawPath(glyph, under);
            canvas.DrawPath(glyph, ink);
        }

        if (anchor.Label is not { } label)
            return;
        using var halo = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3f, Color = casing.WithAlpha(Alpha(0.85f * opacity)) };
        using var fill = new SKPaint { IsAntialias = true, Color = anchor.Colour.WithAlpha(Alpha(opacity)) };
        var labelY = bounds.Bottom + 5f + font.Size;
        OverlayText.Draw(canvas, label, x, labelY, SKTextAlign.Center, font, halo);
        OverlayText.Draw(canvas, label, x, labelY, SKTextAlign.Center, font, fill);
    }

    private static void DrawComplianceZone(
        SKCanvas canvas, SKFont font, WatchAreaOverlayScene.SceneComplianceZone zone, Func<GeoPosition, Point?> toScreen, SKColor casing, float opacity)
    {
        var fillAlpha = zone.IsSelected ? 0.18f : 0.10f;
        var strokeWidth = zone.IsSelected ? 2.5f : 1.75f;
        foreach (var surface in zone.Surfaces)
        {
            using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
            if (!AddRing(path, surface.ExteriorRing, toScreen, close: true))
                continue;
            foreach (var hole in surface.InteriorRings)
                AddRing(path, hole, toScreen, close: true);

            using var fill = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Fill,
                Color = zone.Colour.WithAlpha(Alpha(fillAlpha * opacity)),
            };
            canvas.DrawPath(path, fill);

            using var under = Stroke(casing.WithAlpha(Alpha(0.55f * opacity)), strokeWidth + 2.5f);
            canvas.DrawPath(path, under);
            using var stroke = Stroke(zone.Colour.WithAlpha(Alpha(opacity)), strokeWidth);
            if (!zone.IsSelected)
            {
                using var dash = SKPathEffect.CreateDash([6f, 4f], 0);
                stroke.PathEffect = dash;
                canvas.DrawPath(path, stroke);
            }
            else
            {
                canvas.DrawPath(path, stroke);
            }
        }

        if (!string.IsNullOrWhiteSpace(zone.Label))
            Label(canvas, font, zone.Label, zone.Surfaces, toScreen, zone.Colour, casing, opacity, top: true);
    }

    private static void DrawComplianceCorridor(
        SKCanvas canvas, SKFont font, WatchAreaOverlayScene.SceneComplianceCorridor corridor, Func<GeoPosition, Point?> toScreen, SKColor casing, float opacity)
    {
        using var path = new SKPath();
        if (AddRing(path, corridor.Outline, toScreen, close: true))
        {
            using var fill = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Fill,
                Color = corridor.Colour.WithAlpha(Alpha(0.14f * opacity)),
            };
            canvas.DrawPath(path, fill);

            using var under = Stroke(casing.WithAlpha(Alpha(0.65f * opacity)), 4.5f);
            canvas.DrawPath(path, under);
            using var stroke = Stroke(corridor.Colour.WithAlpha(Alpha(opacity)), 2f);
            using var dash = SKPathEffect.CreateDash([6f, 4f], 0);
            stroke.PathEffect = dash;
            canvas.DrawPath(path, stroke);
        }

        if (corridor.HazardPosition is not { } hazardPos || toScreen(hazardPos) is not { } at)
            return;

        var (hx, hy) = ((float)at.X, (float)at.Y);
        const float r = 7f;
        using var diamond = new SKPath();
        diamond.MoveTo(hx, hy - r);
        diamond.LineTo(hx + r, hy);
        diamond.LineTo(hx, hy + r);
        diamond.LineTo(hx - r, hy);
        diamond.Close();

        using var markerUnder = Stroke(casing.WithAlpha(Alpha(0.85f * opacity)), 4f);
        using var markerFill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = corridor.Colour.WithAlpha(Alpha(0.85f * opacity)) };
        using var markerStroke = Stroke(corridor.Colour.WithAlpha(Alpha(opacity)), 2f);
        canvas.DrawPath(diamond, markerUnder);
        canvas.DrawPath(diamond, markerFill);
        canvas.DrawPath(diamond, markerStroke);

        if (string.IsNullOrWhiteSpace(corridor.HazardLabel))
            return;

        using var halo = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3f, Color = casing.WithAlpha(Alpha(0.85f * opacity)) };
        using var textFill = new SKPaint { IsAntialias = true, Color = corridor.Colour.WithAlpha(Alpha(opacity)) };
        var labelY = hy + r + 5f + font.Size;
        OverlayText.Draw(canvas, corridor.HazardLabel, hx, labelY, SKTextAlign.Center, font, halo);
        OverlayText.Draw(canvas, corridor.HazardLabel, hx, labelY, SKTextAlign.Center, font, textFill);
    }

    private static void DrawComplianceVessel(
        SKCanvas canvas, SKFont font, WatchAreaOverlayScene.SceneComplianceVessel vessel, Func<GeoPosition, Point?> toScreen, SKColor casing, float opacity)
    {
        if (toScreen(vessel.Position) is not { } at)
            return;

        var (x, y) = ((float)at.X, (float)at.Y);
        var radius = vessel.IsSelected ? 17f : 13f;
        var width = vessel.IsSelected ? 2.5f : 2f;

        using var under = Stroke(casing.WithAlpha(Alpha(0.75f * opacity)), width + 2.5f);
        using var ring = Stroke(vessel.Colour.WithAlpha(Alpha(opacity)), width);
        canvas.DrawCircle(x, y, radius, under);
        canvas.DrawCircle(x, y, radius, ring);
        if (vessel.IsSelected)
        {
            using var outer = Stroke(vessel.Colour.WithAlpha(Alpha(0.55f * opacity)), 1.5f);
            canvas.DrawCircle(x, y, radius + 4.5f, outer);
        }

        if (string.IsNullOrWhiteSpace(vessel.Label))
            return;

        using var halo = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3f, Color = casing.WithAlpha(Alpha(0.85f * opacity)) };
        using var fill = new SKPaint { IsAntialias = true, Color = vessel.Colour.WithAlpha(Alpha(opacity)) };
        var labelY = y + radius + (vessel.IsSelected ? 8f : 5f) + font.Size;
        OverlayText.Draw(canvas, vessel.Label, x, labelY, SKTextAlign.Center, font, halo);
        OverlayText.Draw(canvas, vessel.Label, x, labelY, SKTextAlign.Center, font, fill);
    }

    private static void DrawDraft(SKCanvas canvas, WatchAreaOverlayScene.SceneDraft draft, Func<GeoPosition, Point?> toScreen, SKColor casing, float opacity)
    {
        var corners = draft.Vertices.Select(toScreen).ToList();
        if (corners.Count == 0)
            return;

        using var path = new SKPath();
        var started = false;
        foreach (var corner in corners)
        {
            if (corner is not { } c)
                continue;
            if (!started)
                path.MoveTo((float)c.X, (float)c.Y);
            else
                path.LineTo((float)c.X, (float)c.Y);
            started = true;
        }

        if (corners.Count >= 3 && !draft.IsLine)
        {
            path.Close();
            using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = draft.Colour.WithAlpha(Alpha(0.12f * opacity)) };
            canvas.DrawPath(path, fill);
        }

        using var under = Stroke(casing.WithAlpha(Alpha(0.7f * opacity)), 5f);
        canvas.DrawPath(path, under);
        using var line = Stroke(draft.Colour.WithAlpha(Alpha(opacity)), 2.5f);
        canvas.DrawPath(path, line);

        if (draft.ShowMidpoints)
        {
            using var ring = Stroke(draft.Colour.WithAlpha(Alpha(opacity)), 1.5f);
            using var inside = new SKPaint { IsAntialias = true, Color = casing.WithAlpha(Alpha(opacity)) };
            foreach (var midpoint in WatchAreaHandles.Midpoints(corners))
            {
                if (midpoint is not { } m)
                    continue;
                canvas.DrawCircle((float)m.X, (float)m.Y, MidpointRadius, inside);
                canvas.DrawCircle((float)m.X, (float)m.Y, MidpointRadius, ring);
            }
        }

        using var border = Stroke(draft.Colour.WithAlpha(Alpha(opacity)), 1.5f);
        using var face = new SKPaint { IsAntialias = true, Color = casing.WithAlpha(Alpha(opacity)) };
        using var selectedFace = new SKPaint { IsAntialias = true, Color = draft.Colour.WithAlpha(Alpha(opacity)) };
        for (var i = 0; i < corners.Count; i++)
        {
            if (corners[i] is not { } c)
                continue;
            var half = CornerHandle / 2;
            var rect = new SKRect((float)c.X - half, (float)c.Y - half, (float)c.X + half, (float)c.Y + half);
            canvas.DrawRect(rect, i == draft.Selected ? selectedFace : face);
            canvas.DrawRect(rect, border);
        }
    }

    private static bool AddRing(SKPath path, IReadOnlyList<GeoPosition> ring, Func<GeoPosition, Point?> toScreen, bool close)
    {
        var started = false;
        foreach (var position in ring)
        {
            if (toScreen(position) is not { } p)
                continue;
            if (!started)
                path.MoveTo((float)p.X, (float)p.Y);
            else
                path.LineTo((float)p.X, (float)p.Y);
            started = true;
        }

        if (started && close)
            path.Close();
        return started;
    }

    private static bool ScreenContains(IReadOnlyList<Point> ring, Point point)
    {
        var inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var a = ring[i];
            var b = ring[j];
            if ((a.Y > point.Y) != (b.Y > point.Y)
                && point.X < ((b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y)) + a.X)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private static SKPaint Stroke(SKColor colour, float width) => new()
    {
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeWidth = width,
        StrokeJoin = SKStrokeJoin.Round,
        Color = colour,
    };

    private static byte Alpha(float value) => (byte)Math.Round(Math.Clamp(value, 0f, 1f) * 255);
}
