using EncDotNet.S100.DataModel;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Nts;
using Mapsui.Projections;
using Mapsui.Styles;
using NetTopologySuite.Geometries;
using MapsuiColor = Mapsui.Styles.Color;

namespace EncDotNet.S100.Viewer.Tools;

/// <summary>
/// Draws the selected own ship's handles (own-ship UX design P3, P8): a ring
/// round it, the move handle on the hull, the ordered course vector with its
/// handle at the tip, a small SIM tag beside the hull and, while the vector
/// is dragged, the course and speed beside the pointer. Nothing is drawn
/// while own ship isn't selected, so the chart stays clean.
/// </summary>
internal static class OwnShipSelectionOverlayLayer
{
    /// <summary>Stable layer name.</summary>
    public const string LayerName = "Own Ship Selection Overlay";

    /// <summary>Creates a fresh, empty overlay layer.</summary>
    public static MemoryLayer Create() => new()
    {
        Name = LayerName,
        Style = null,
        Features = new List<IFeature>(),
    };

    /// <summary>Replaces <paramref name="layer"/>'s features with a drawing of <paramref name="editor"/>.</summary>
    /// <param name="layer">The overlay layer.</param>
    /// <param name="editor">The own-ship editor.</param>
    /// <param name="metresPerPixel">Ground metres per pixel at own ship on this map.</param>
    /// <param name="appearance">Accent and theme.</param>
    public static void Update(MemoryLayer layer, OwnShipMapEditor editor, double metresPerPixel, MeasureOverlayAppearance appearance)
    {
        layer.Features = Build(editor, metresPerPixel, appearance);
        layer.DataHasChanged();
    }

    /// <summary>The overlay's features; exposed for tests.</summary>
    internal static List<IFeature> Build(OwnShipMapEditor editor, double metresPerPixel, MeasureOverlayAppearance appearance)
    {
        var features = new List<IFeature>();
        if (!editor.IsSelected || editor.Position is not { } position)
            return features;

        var accent = new MapsuiColor(appearance.Accent.R, appearance.Accent.G, appearance.Accent.B);
        var (labelBg, labelFg) = appearance.IsDarkTheme
            ? (new MapsuiColor(38, 38, 42, 235), new MapsuiColor(245, 245, 245))
            : (new MapsuiColor(248, 248, 250, 235), new MapsuiColor(20, 20, 24));

        if (editor.VectorTip(metresPerPixel) is { } tip)
        {
            var (x0, y0) = Project(position);
            var (x1, y1) = Project(tip);
            var line = new GeometryFeature(new LineString([new Coordinate(x0, y0), new Coordinate(x1, y1)]));
            line.Styles.Add(new VectorStyle
            {
                Line = new Pen { Color = accent, Width = 2.0, PenStyle = PenStyle.Dash },
                Opacity = 0.9f,
            });
            features.Add(line);
            features.Add(Symbol(tip, SymbolType.Ellipse, 0.42, new MapsuiColor(255, 255, 255), accent));
        }

        // The ring, then the move handle on the hull (omitted when locked).
        features.Add(Symbol(position, SymbolType.Ellipse, 1.25, null, accent));
        if (!editor.IsShadowing && !editor.IsPositionInput)
            features.Add(Symbol(position, SymbolType.Rectangle, 0.28, new MapsuiColor(255, 255, 255), accent));
        var tag = editor.IsPositionInput
            ? editor.SourceController?.LastLiveFix is null
                ? Strings.OwnShipStatus_TagNoFix
                : editor.SourceController.IsLiveFixStale
                    ? Strings.OwnShipStatus_TagStale
                    : Strings.OwnShipStatus_TagGps
            : Strings.OwnShipMap_SimTag;
        features.Add(Label(position, tag, labelBg, labelFg, accent, offsetX: 30, offsetY: -18, size: 10));

        if (editor.DragLabel is { } text && editor.DragLabelAt is { } at)
            features.Add(Label(at, text, labelBg, labelFg, accent, offsetX: 0, offsetY: -24, size: 12));
        return features;
    }

    private static GeometryFeature Symbol(GeoPosition at, SymbolType type, double scale, MapsuiColor? fill, MapsuiColor outline)
    {
        var (x, y) = Project(at);
        var feature = new GeometryFeature(new NetTopologySuite.Geometries.Point(x, y));
        feature.Styles.Add(new SymbolStyle
        {
            SymbolType = type,
            SymbolScale = scale,
            Fill = fill is { } f ? new Brush { Color = f } : new Brush { Color = MapsuiColor.Transparent },
            Outline = new Pen { Color = outline, Width = 2.0 },
        });
        return feature;
    }

    private static GeometryFeature Label(GeoPosition at, string text, MapsuiColor background, MapsuiColor foreground, MapsuiColor border, double offsetX, double offsetY, double size)
    {
        var (x, y) = Project(at);
        var feature = new GeometryFeature(new NetTopologySuite.Geometries.Point(x, y));
        feature.Styles.Add(new LabelStyle
        {
            Text = text,
            Font = new Font { FontFamily = "Menlo,Consolas,Courier New,monospace", Size = size, Bold = true },
            ForeColor = foreground,
            BackColor = new Brush(background),
            Halo = new Pen { Color = border, Width = 1.0 },
            HorizontalAlignment = LabelStyle.HorizontalAlignmentEnum.Center,
            VerticalAlignment = LabelStyle.VerticalAlignmentEnum.Center,
            Offset = new Offset(offsetX, offsetY),
        });
        return feature;
    }

    private static (double X, double Y) Project(GeoPosition p) =>
        SphericalMercator.FromLonLat(p.Longitude, Math.Clamp(p.Latitude, -85.0, 85.0));
}
