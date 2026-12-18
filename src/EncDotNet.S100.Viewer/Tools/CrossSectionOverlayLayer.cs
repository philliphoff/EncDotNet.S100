using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Viewer.Geodesy;
using EncDotNet.S100.Viewer.Services.CrossSections;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Nts;
using Mapsui.Projections;
using Mapsui.Styles;
using NetTopologySuite.Geometries;
using MapsuiColor = Mapsui.Styles.Color;

namespace EncDotNet.S100.Viewer.Tools;

/// <summary>
/// Builds the Mapsui overlay for the cross section (design note D2, D3, D7):
/// the dashed line from A to B, the navigable stretches drawn over it with the
/// width on the widest, and a dot at the point the section's cursor marks.
/// </summary>
internal static class CrossSectionOverlayLayer
{
    /// <summary>Stable layer name.</summary>
    public const string LayerName = "Cross Section Overlay";

    private const double MaxMercatorLatitude = 89.5;
    private const int LineSegments = 32;

    /// <summary>Creates a fresh, empty overlay layer.</summary>
    public static MemoryLayer Create() => new()
    {
        Name = LayerName,
        Style = null,
        Features = new List<IFeature>(),
    };

    /// <summary>The overlay's features.</summary>
    /// <param name="state">The line and its cursor.</param>
    /// <param name="section">The line's section, or <c>null</c> while it isn't worked out: only the line is drawn.</param>
    /// <param name="evaluation">The section at the map's own time, or <c>null</c>.</param>
    /// <param name="appearance">Accent, theme and chart palette.</param>
    internal static List<IFeature> Build(CrossSectionState state, CrossSection? section, CrossSectionEvaluation? evaluation, MeasureOverlayAppearance appearance)
    {
        var features = new List<IFeature>();
        if (state.A is not { } a)
            return features;

        var accent = new MapsuiColor(appearance.Accent.R, appearance.Accent.G, appearance.Accent.B);
        var colors = RouteCheckColors.For(appearance.Palette);
        var casing = From(colors.Casing);
        var ink = From(colors.Ink);
        var fill = From(colors.PillFill);
        if (state.Line is { } line)
        {
            var points = Wgs84Geodesy.GeodesicPoints(line.A, line.B, LineSegments);
            AddLine(features, points, casing, 5, dashed: false, 0.7f);
            AddLine(features, points, accent, 2, dashed: true, 1);
            if (section is not null && evaluation is not null)
            {
                var navigable = From(colors.Meets);
                var widest = CrossSectionText.Widest(evaluation);
                foreach (var stretch in CrossSectionText.Shown(evaluation))
                {
                    var along = new[]
                    {
                        section.Samples[stretch.FirstSample].Position,
                        section.Samples[stretch.LastSample].Position,
                    };
                    var width = ReferenceEquals(stretch, widest) ? 6 : 3.5;
                    AddLine(features, along, casing, width + 3, dashed: false, 1);
                    AddLine(features, along, navigable, width, dashed: false, 1);
                }

                if (CrossSectionText.Width(evaluation) is { } text)
                {
                    var at = widest is null
                        ? Wgs84Geodesy.GeodesicInterpolate(line.A, line.B, 0.5)
                        : section.Samples[(widest.FirstSample + widest.LastSample) / 2].Position;
                    AddLabel(features, at, text, fill, widest is null ? ink : navigable, offsetY: -20);
                }
            }

            AddEnd(features, line.B, "B", fill, accent, ink);
        }

        AddEnd(features, a, "A", fill, accent, ink);
        if (section is not null && state.Cursor is { } cursor)
            AddDisc(features, CrossSectionText.SampleAt(section, cursor).Position, 0.45, fill, ink);
        return features;
    }

    private static void AddEnd(List<IFeature> features, GeoPosition at, string letter, MapsuiColor fill, MapsuiColor outline, MapsuiColor ink)
    {
        AddDisc(features, at, 0.65, fill, outline);
        AddLabel(features, at, letter, null, ink, offsetY: 0);
    }

    private static void AddLine(List<IFeature> features, IReadOnlyList<GeoPosition> points, MapsuiColor color, double width, bool dashed, float opacity)
    {
        foreach (var part in MarineGeodesy.SplitAtAntimeridian(points))
        {
            if (part.Count < 2)
                continue;
            var feature = new GeometryFeature(new LineString([.. part.Select(Project)]));
            feature.Styles.Add(new VectorStyle
            {
                Line = new Pen { Color = color, Width = width, PenStyle = dashed ? PenStyle.Dash : PenStyle.Solid },
                Opacity = opacity,
            });
            features.Add(feature);
        }
    }

    private static void AddDisc(List<IFeature> features, GeoPosition at, double scale, MapsuiColor fill, MapsuiColor outline)
    {
        var feature = new GeometryFeature(new Point(Project(at)));
        feature.Styles.Add(new SymbolStyle
        {
            SymbolType = SymbolType.Ellipse,
            SymbolScale = scale,
            Fill = new Brush { Color = fill },
            Outline = new Pen { Color = outline, Width = 2.0 },
        });
        features.Add(feature);
    }

    private static void AddLabel(List<IFeature> features, GeoPosition at, string text, MapsuiColor? background, MapsuiColor foreground, double offsetY)
    {
        var feature = new GeometryFeature(new Point(Project(at)));
        feature.Styles.Add(new LabelStyle
        {
            Text = text,
            Font = new Font { FontFamily = "Menlo,Consolas,Courier New,monospace", Size = 12, Bold = true },
            ForeColor = foreground,
            BackColor = background is { } b ? new Brush(b) : null,
            BorderThickness = background is null ? 0 : 1,
            BorderColor = foreground,
            CornerRounding = 3,
            HorizontalAlignment = LabelStyle.HorizontalAlignmentEnum.Center,
            VerticalAlignment = LabelStyle.VerticalAlignmentEnum.Center,
            Offset = new Offset(0, offsetY),
        });
        features.Add(feature);
    }

    private static Coordinate Project(GeoPosition p)
    {
        var (x, y) = SphericalMercator.FromLonLat(p.Longitude, Math.Clamp(p.Latitude, -MaxMercatorLatitude, MaxMercatorLatitude));
        return new Coordinate(x, y);
    }

    private static MapsuiColor From(SkiaSharp.SKColor c) => new(c.Red, c.Green, c.Blue, c.Alpha);
}
