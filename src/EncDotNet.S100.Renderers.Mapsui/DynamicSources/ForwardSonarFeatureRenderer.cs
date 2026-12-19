using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Pipelines.Vector;
using Mapsui;
using Mapsui.Nts;
using Mapsui.Projections;
using Mapsui.Styles;
using NetTopologySuite.Geometries;
using MapsuiColor = Mapsui.Styles.Color;

namespace EncDotNet.S100.Renderers.Mapsui.DynamicSources;

/// <summary>
/// <see cref="IDynamicFeatureRenderer"/> for live forward-looking sonar vector
/// overlays: draws the ahead-of-bow sonar fan sector (<c>Kind = "sonar.fan"</c>)
/// and protruding in-water or shoal hazard markers (<c>Kind = "sonar.hazard"</c>)
/// in the overlay band via <see cref="S100DynamicSourceHost"/>.
/// </summary>
public sealed class ForwardSonarFeatureRenderer : IDynamicFeatureRenderer
{
    /// <summary>Conventional <see cref="DynamicSourceMetadata.RendererKey"/> for forward-looking sonar overlays.</summary>
    public const string RendererKey = "sonar.forward";

    /// <summary>Feature <see cref="DynamicFeature.Kind"/> for the active sonar sector polygon.</summary>
    public const string FanKind = "sonar.fan";

    /// <summary>Feature <see cref="DynamicFeature.Kind"/> for protruding or shoal hazard detections.</summary>
    public const string HazardKind = "sonar.hazard";

    private static readonly MapsuiColor FanStrokeColor = new(0x00, 0xB8, 0xD4, 0xCC);
    private static readonly MapsuiColor FanFillColor = new(0x00, 0xB8, 0xD4, 0x22);
    private static readonly MapsuiColor HazardCriticalFill = new(0xE5, 0x39, 0x35, 0xE6);
    private static readonly MapsuiColor HazardWarningFill = new(0xFB, 0x8C, 0x00, 0xE6);
    private static readonly MapsuiColor HazardOutline = new(0x11, 0x11, 0x11, 0xFF);

    /// <inheritdoc />
    public bool CanRender(DynamicFeature feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        return string.Equals(feature.Kind, FanKind, StringComparison.Ordinal)
            || string.Equals(feature.Kind, HazardKind, StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public IEnumerable<IFeature> Render(DynamicFeature feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        if (feature.Coordinates.Count == 0)
        {
            yield break;
        }

        if (string.Equals(feature.Kind, FanKind, StringComparison.Ordinal)
            && feature.GeometryType == GeometryType.Surface)
        {
            if (RenderFan(feature) is { } fan)
            {
                yield return fan;
            }

            yield break;
        }

        if (string.Equals(feature.Kind, HazardKind, StringComparison.Ordinal)
            && feature.GeometryType == GeometryType.Point)
        {
            foreach (var f in RenderHazard(feature))
            {
                yield return f;
            }
        }
    }

    private static IFeature? RenderFan(DynamicFeature feature)
    {
        if (feature.Coordinates.Count < 4)
        {
            return null;
        }

        var coords = new Coordinate[feature.Coordinates.Count];
        for (var i = 0; i < feature.Coordinates.Count; i++)
        {
            var (lat, lon) = feature.Coordinates[i];
            var (mx, my) = SphericalMercator.FromLonLat(lon, lat);
            coords[i] = new Coordinate(mx, my);
        }

        if (!coords[0].Equals2D(coords[^1]))
        {
            var closed = new Coordinate[coords.Length + 1];
            Array.Copy(coords, closed, coords.Length);
            closed[^1] = coords[0];
            coords = closed;
        }

        var polygon = new GeometryFeature(new Polygon(new LinearRing(coords)));
        polygon.Styles.Add(new VectorStyle
        {
            Fill = new Brush(FanFillColor),
            Outline = new Pen
            {
                Color = FanStrokeColor,
                Width = 1.75,
                PenStyle = PenStyle.Dash,
            },
        });
        return polygon;
    }

    private static IEnumerable<IFeature> RenderHazard(DynamicFeature feature)
    {
        var (lat, lon) = feature.Coordinates[0];
        var (mx, my) = SphericalMercator.FromLonLat(lon, lat);

        var isInWater = feature.Attributes.TryGetValue("isInWaterTarget", out var rawFlag)
            && rawFlag is true;

        // Distinct shape + colour so critical in-water targets and shallow seabed
        // peaks are distinguishable without relying on colour alone.
        var marker = new GeometryFeature(new Point(mx, my));
        marker.Styles.Add(new SymbolStyle
        {
            SymbolType = isInWater ? SymbolType.Triangle : SymbolType.Ellipse,
            SymbolScale = isInWater ? 0.42 : 0.34,
            Fill = new Brush(isInWater ? HazardCriticalFill : HazardWarningFill),
            Outline = new Pen { Color = HazardOutline, Width = 1.5 },
        });
        yield return marker;
    }
}
