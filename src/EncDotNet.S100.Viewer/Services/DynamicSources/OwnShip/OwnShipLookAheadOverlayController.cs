using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Viewer.Services.Sonar;
using EncDotNet.S100.Viewer.Tools;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Nts;
using Mapsui.Projections;
using Mapsui.Styles;
using NetTopologySuite.Geometries;
using SkiaSharp;
using MapsuiColor = Mapsui.Styles.Color;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Draws own ship's chart look-ahead corridor and worst grounding or hazard
/// finding on a map, adapting to Day/Dusk/Night palettes and complementing
/// <see cref="SonarOverlayController"/> without duplicating a neutral corridor
/// when forward sonar is already active (#2317).
/// </summary>
internal sealed class OwnShipLookAheadOverlayController : IDisposable
{
    /// <summary>Overlay layer name.</summary>
    public const string LayerName = "Own Ship Look-Ahead";

    private readonly IMapLayerCollection _layers;
    private readonly IOwnShipLookAhead _lookAhead;
    private readonly SonarService? _sonar;
    private readonly IMeasureOverlayAppearanceProvider _appearance;
    private readonly IMarinerSettingsProvider _mariner;
    private readonly Action<Action> _marshal;
    private readonly Action _requestRedraw;
    private readonly MemoryLayer _layer = new() { Name = LayerName, Style = null, Features = [] };
    private bool _hasDrawn;
    private bool _disposed;

    /// <param name="layers">The map's layers.</param>
    /// <param name="lookAhead">Own-ship live UKC and look-ahead service.</param>
    /// <param name="appearance">Current chart palette and theme appearance.</param>
    /// <param name="mariner">Mariner depth unit settings.</param>
    /// <param name="marshal">Marshals layer mutations onto the UI thread.</param>
    /// <param name="requestRedraw">Asks the map to repaint.</param>
    /// <param name="sonar">Optional forward sonar service to avoid corridor/marker clutter.</param>
    public OwnShipLookAheadOverlayController(
        IMapLayerCollection layers,
        IOwnShipLookAhead lookAhead,
        IMeasureOverlayAppearanceProvider appearance,
        IMarinerSettingsProvider mariner,
        Action<Action> marshal,
        Action requestRedraw,
        SonarService? sonar = null)
    {
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(lookAhead);
        ArgumentNullException.ThrowIfNull(appearance);
        ArgumentNullException.ThrowIfNull(mariner);
        ArgumentNullException.ThrowIfNull(marshal);
        ArgumentNullException.ThrowIfNull(requestRedraw);

        _layers = layers;
        _lookAhead = lookAhead;
        _sonar = sonar;
        _appearance = appearance;
        _mariner = mariner;
        _marshal = marshal;
        _requestRedraw = requestRedraw;

        _lookAhead.Changed += OnChanged;
        _appearance.Changed += OnChanged;
        _mariner.Changed += OnMarinerChanged;
        if (_sonar is not null)
            _sonar.Changed += OnChanged;

        _marshal(() =>
        {
            if (_disposed)
                return;
            _layers.AddOverlayLayer(_layer);
            Rebuild();
        });
    }

    /// <summary>The overlay layer (exposed for tests).</summary>
    internal MemoryLayer Layer => _layer;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _lookAhead.Changed -= OnChanged;
        _appearance.Changed -= OnChanged;
        _mariner.Changed -= OnMarinerChanged;
        if (_sonar is not null)
            _sonar.Changed -= OnChanged;
        _marshal(() => _layers.RemoveOverlayLayer(_layer));
    }

    private void OnChanged(object? sender, EventArgs e) => _marshal(Rebuild);

    private void OnMarinerChanged(EncDotNet.S100.Pipelines.MarinerSettings settings) => _marshal(Rebuild);

    private void Rebuild()
    {
        if (_disposed)
            return;

        var snapshot = _lookAhead.Current;
        if (!snapshot.IsEnabled || !snapshot.IsOwnShipOn || snapshot.Assessment is not { } assessment)
        {
            if (!_hasDrawn)
                return;
            _hasDrawn = false;
            _layer.Features = [];
            _layer.DataHasChanged();
            _requestRedraw();
            return;
        }

        var features = BuildFeatures(assessment);
        if (features.Count == 0 && !_hasDrawn)
            return;

        _hasDrawn = features.Count > 0;
        _layer.Features = features;
        _layer.DataHasChanged();
        _requestRedraw();
    }

    private List<IFeature> BuildFeatures(LiveUkcAssessment assessment)
    {
        var features = new List<IFeature>();
        var colours = RouteCheckColors.For(_appearance.Current.Palette);
        var sonarActive = _sonar?.Current is { IsOn: true, Report: not null };

        if (assessment.Corridor is { Outline.Count: >= 2 } corridor)
        {
            // When forward sonar is already drawing its own corridor and chart look-ahead is clear,
            // omit the redundant neutral corridor outline to avoid visual clutter.
            var hasFindings = assessment.Findings.Count > 0 || assessment.UnderHull.Band is ClearanceBand.Tight or ClearanceBand.Below;
            if (!sonarActive || hasFindings)
            {
                var (stroke, width, style) = CorridorStroke(assessment, colours);
                AddCorridorOutline(features, corridor.Outline, stroke, width, style);
            }
        }

        if (PickHighlightedFinding(assessment) is { } worst)
        {
            AddFindingMarker(features, worst, colours);
        }

        return features;
    }

    private LiveUkcFinding? PickHighlightedFinding(LiveUkcAssessment assessment)
    {
        if (assessment.Findings.Count == 0)
            return null;

        var sonarFindings = _sonar?.Current is { IsOn: true, Report.Findings: { Count: > 0 } sf } ? sf : null;
        if (sonarFindings is null)
            return assessment.Findings[0];

        // Prefer a finding not already labelled by live forward sonar at the same shoal.
        for (var i = 0; i < assessment.Findings.Count; i++)
        {
            var finding = assessment.Findings[i];
            if (finding.Kind is not (LiveUkcFindingKind.UnderHullUkcBreach or LiveUkcFindingKind.LookAheadUkcBreach))
                return finding;

            var duplicatedBySonar = false;
            for (var s = 0; s < sonarFindings.Count; s++)
            {
                if (sonarFindings[s].Kind == LookAheadFindingKind.UkcBreach
                    && Wgs84Geodesy.GeodesicDistanceMetres(finding.Position, sonarFindings[s].Position)
                        <= OwnShipLookAheadAlertService.SamePlaceMetres)
                {
                    duplicatedBySonar = true;
                    break;
                }
            }

            if (!duplicatedBySonar)
                return finding;
        }

        return null;
    }

    private void AddFindingMarker(List<IFeature> features, LiveUkcFinding finding, RouteCheckColors colours)
    {
        var isAlert = finding.Severity >= LiveUkcSeverity.Warning
            || finding.Kind is LiveUkcFindingKind.LookAheadLand
                or LiveUkcFindingKind.UnderHullUkcBreach
                or LiveUkcFindingKind.LookAheadHazard
                or LiveUkcFindingKind.LookAheadUkcBreach;
        var toneSk = finding.Severity == LiveUkcSeverity.Critical
            || finding.Kind is LiveUkcFindingKind.LookAheadLand
                or LiveUkcFindingKind.UnderHullUkcBreach
                or LiveUkcFindingKind.LookAheadUkcBreach
                or LiveUkcFindingKind.LookAheadHazard
            ? colours.Below
            : colours.Tight;
        var tone = From(toneSk);
        var casing = From(colours.Casing);

        var point = new GeometryFeature(new Point(Project(finding.Position)));
        point.Styles.Add(new SymbolStyle
        {
            SymbolType = isAlert ? SymbolType.Triangle : SymbolType.Rectangle,
            SymbolScale = 0.55,
            Fill = new Brush(tone),
            Outline = new Pen(casing, 2),
        });
        point.Styles.Add(new LabelStyle
        {
            Text = OwnShipLookAheadText.MapLabel(finding, _mariner.Current.DepthUnit),
            Font = new Font { FontFamily = "Menlo,Consolas,Courier New,monospace", Size = 11.5, Bold = true },
            ForeColor = tone,
            BackColor = new Brush(From(colours.PillFill)),
            BorderColor = tone,
            BorderThickness = 1,
            CornerRounding = 3,
            HorizontalAlignment = LabelStyle.HorizontalAlignmentEnum.Center,
            VerticalAlignment = LabelStyle.VerticalAlignmentEnum.Center,
            Offset = new Offset(0, -24),
        });
        features.Add(point);
    }

    private static (MapsuiColor Colour, double Width, PenStyle Style) CorridorStroke(
        LiveUkcAssessment assessment,
        RouteCheckColors colours)
    {
        if (assessment.WorstSeverity >= LiveUkcSeverity.Warning
            || assessment.UnderHull.Band == ClearanceBand.Below
            || assessment.Findings.Any(static f => f.Kind is LiveUkcFindingKind.LookAheadLand
                or LiveUkcFindingKind.LookAheadHazard
                or LiveUkcFindingKind.LookAheadUkcBreach
                or LiveUkcFindingKind.UnderHullUkcBreach
                or LiveUkcFindingKind.LookAheadSafetyContour))
        {
            return (From(colours.Below), 2.0, PenStyle.Dash);
        }

        if (assessment.WorstSeverity == LiveUkcSeverity.Caution
            || assessment.UnderHull.Band == ClearanceBand.Tight)
        {
            return (From(colours.Tight), 1.8, PenStyle.Dash);
        }

        return (From(colours.Info.WithAlpha(165)), 1.4, PenStyle.Dash);
    }

    private static void AddCorridorOutline(
        List<IFeature> features,
        IReadOnlyList<GeoPosition> outline,
        MapsuiColor colour,
        double width,
        PenStyle style)
    {
        foreach (var part in Geodesy.MarineGeodesy.SplitAtAntimeridian(outline))
        {
            if (part.Count < 2)
                continue;
            var feature = new GeometryFeature(new LineString([.. part.Select(Project)]));
            feature.Styles.Add(new VectorStyle
            {
                Line = new Pen { Color = colour, Width = width, PenStyle = style },
            });
            features.Add(feature);
        }
    }

    private static Coordinate Project(GeoPosition position)
    {
        var (x, y) = SphericalMercator.FromLonLat(position.Longitude, position.Latitude);
        return new Coordinate(x, y);
    }

    private static MapsuiColor From(SKColor c) => new(c.Red, c.Green, c.Blue, c.Alpha);
}
