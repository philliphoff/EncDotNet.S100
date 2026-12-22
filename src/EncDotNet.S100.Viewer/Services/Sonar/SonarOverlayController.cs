using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Renderers.Mapsui.DynamicSources;
using EncDotNet.S100.Viewer.Tools;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Nts;
using Mapsui.Projections;
using Mapsui.Styles;
using NetTopologySuite.Geometries;
using MapsuiColor = Mapsui.Styles.Color;

namespace EncDotNet.S100.Viewer.Services.Sonar;

/// <summary>
/// Draws the sonar on one map: the swath on the bathymetry plane, under the
/// chart's lines and symbols, and over the charts the sector the sonar sees,
/// the water ahead it checks and the places found there. Each pane of a split
/// has one, so they all show the same.
/// </summary>
internal sealed class SonarOverlayController : IDisposable
{
    /// <summary>The name of the layer with the sector and the places found.</summary>
    public const string LayerName = "Sonar Overlay";

    /// <summary>A difference smaller than this counts as none, in metres.</summary>
    public const float DifferenceThreshold = 0.5f;

    // Soundings fade without any ping, so the swath is drawn again at this pace.
    private static readonly TimeSpan FadeInterval = TimeSpan.FromSeconds(15);

    private readonly IMapLayerCollection _layers;
    private readonly SonarService _sonar;
    private readonly IMeasureOverlayAppearanceProvider _appearance;
    private readonly IMarinerSettingsProvider _mariner;
    private readonly TimeProvider _time;
    private readonly Action<Action> _marshal;
    private readonly Action _requestRedraw;
    private readonly MapsuiDynamicCoverageHost _host;
    private readonly IDisposable _registration;
    private readonly ForwardSonarFeatureRenderer _renderer = new();
    private readonly MemoryLayer _layer = new() { Name = LayerName, Style = null, Features = [] };
    private SwathLook? _drawn;
    private DateTimeOffset _drawnAt;
    private bool _disposed;

    /// <param name="plane">The map's dataset session, which places the swath among the charts.</param>
    /// <param name="layers">The map's layers.</param>
    /// <param name="sonar">The sonar.</param>
    /// <param name="appearance">The chart palette.</param>
    /// <param name="mariner">Depth contours and unit.</param>
    /// <param name="time">The clock soundings fade by.</param>
    /// <param name="marshal">Runs work on the UI thread.</param>
    /// <param name="requestRedraw">Asks the map to repaint.</param>
    public SonarOverlayController(
        IS100DynamicCoveragePlaneHost plane,
        IMapLayerCollection layers,
        SonarService sonar,
        IMeasureOverlayAppearanceProvider appearance,
        IMarinerSettingsProvider mariner,
        TimeProvider time,
        Action<Action> marshal,
        Action requestRedraw)
    {
        ArgumentNullException.ThrowIfNull(plane);
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(sonar);
        ArgumentNullException.ThrowIfNull(appearance);
        ArgumentNullException.ThrowIfNull(mariner);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(marshal);
        ArgumentNullException.ThrowIfNull(requestRedraw);
        _layers = layers;
        _sonar = sonar;
        _appearance = appearance;
        _mariner = mariner;
        _time = time;
        _marshal = marshal;
        _requestRedraw = requestRedraw;
        _host = new MapsuiDynamicCoverageHost(plane, marshal, requestRedraw: requestRedraw);
        _registration = _host.Register(sonar.Coverage, Options(Look()));

        _sonar.Changed += OnChanged;
        _appearance.Changed += OnChanged;
        _mariner.Changed += OnMarinerChanged;
        _marshal(() =>
        {
            if (_disposed)
                return;
            _layers.AddOverlayLayer(_layer);
            Rebuild();
        });
    }

    /// <summary>The layer with the sector and the places found.</summary>
    internal MemoryLayer Layer => _layer;

    /// <summary>The swath's layer.</summary>
    internal MapsuiDynamicCoverageLayer? SwathLayer => _host.GetLayer(_sonar.Coverage.Id);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _sonar.Changed -= OnChanged;
        _appearance.Changed -= OnChanged;
        _mariner.Changed -= OnMarinerChanged;
        _registration.Dispose();
        _host.Dispose();
        _marshal(() => _layers.RemoveOverlayLayer(_layer));
    }

    private void OnChanged(object? sender, EventArgs e) => _marshal(Rebuild);

    private void OnMarinerChanged(EncDotNet.S100.Pipelines.MarinerSettings settings) => _marshal(Rebuild);

    private void Rebuild()
    {
        if (_disposed)
            return;
        var sonar = _sonar.Current;
        UpdateSwath(sonar);
        if (!sonar.IsOn && !_layer.Features.Any())
            return;
        _layer.Features = Build(sonar);
        _layer.DataHasChanged();
        _requestRedraw();
    }

    private void UpdateSwath(SonarSnapshot sonar)
    {
        if (SwathLayer is not { } swath)
            return;
        var configuration = sonar.Configuration;
        swath.Enabled = sonar.IsOn && configuration.Swath != SonarSwathMode.Off;
        swath.Opacity = configuration.Opacity;
        if (!swath.Enabled)
            return;

        var look = Look();
        var now = _time.GetUtcNow();
        if (look == _drawn && (configuration.FadeMinutes <= 0 || now - _drawnAt < FadeInterval))
            return;
        _drawn = look;
        _drawnAt = now;
        _host.UpdateRenderOptions(_sonar.Coverage.Id, Options(look));
    }

    private SwathLook Look() => new(
        _sonar.Current.Configuration.Swath == SonarSwathMode.Difference,
        _sonar.Current.Configuration.FadeMinutes,
        _appearance.Current.Palette,
        _mariner.Current);

    private DynamicCoverageRenderOptions Options(SwathLook look) => new()
    {
        Mode = look.IsDifference ? DynamicCoverageRenderMode.ChartDifference : DynamicCoverageRenderMode.Bathymetry,
        Palette = look.Palette,
        ColorScheme = DynamicCoverageColorSchemes.CreateBathymetryScheme(look.Mariner, look.Palette),
        MaxObservationAge = look.FadeMinutes > 0 ? TimeSpan.FromMinutes(look.FadeMinutes) : null,
        AnomalyThresholdMetres = DifferenceThreshold,
        ReferenceDepthProvider = _sonar.Coverage.ReferenceAt,
        Clock = _time.GetUtcNow,
    };

    private List<IFeature> Build(SonarSnapshot sonar)
    {
        var features = new List<IFeature>();
        if (sonar.Configuration.Swath != SonarSwathMode.Off)
            features.AddRange(sonar.Features.Where(_renderer.CanRender).SelectMany(_renderer.Render));

        if (sonar.Report is not { } report)
            return features;
        var colours = RouteCheckColors.For(_appearance.Current.Palette);
        var casing = From(colours.Casing);
        AddPath(features, report.Corridor.Outline, From(colours.Info));

        // Least serious first, so the worst is on top.
        foreach (var finding in report.Findings.Reverse())
        {
            var breach = finding.Kind == LookAheadFindingKind.UkcBreach;
            var tone = From(breach ? colours.Below : colours.Tight);
            var at = new GeometryFeature(new NetTopologySuite.Geometries.Point(Project(finding.Position)));
            at.Styles.Add(new SymbolStyle
            {
                SymbolType = breach ? SymbolType.Triangle : SymbolType.Rectangle,
                SymbolScale = 0.55,
                Fill = new Brush(tone),
                Outline = new Pen(casing, 2),
            });
            at.Styles.Add(new LabelStyle
            {
                Text = SonarText.MapLabel(finding, _mariner.Current.DepthUnit),
                Font = new Font { FontFamily = "Menlo,Consolas,Courier New,monospace", Size = 12, Bold = true },
                ForeColor = tone,
                BackColor = new Brush(From(colours.PillFill)),
                BorderColor = tone,
                BorderThickness = 1,
                CornerRounding = 3,
                HorizontalAlignment = LabelStyle.HorizontalAlignmentEnum.Center,
                VerticalAlignment = LabelStyle.VerticalAlignmentEnum.Center,
                Offset = new Offset(0, breach ? -24 : 24),
            });
            features.Add(at);
        }

        return features;
    }

    private static void AddPath(List<IFeature> features, IReadOnlyList<GeoPosition> outline, MapsuiColor colour)
    {
        foreach (var part in Geodesy.MarineGeodesy.SplitAtAntimeridian(outline))
        {
            if (part.Count < 2)
                continue;
            var feature = new GeometryFeature(new LineString([.. part.Select(Project)]));
            feature.Styles.Add(new VectorStyle { Line = new Pen { Color = colour, Width = 1.5, PenStyle = PenStyle.Dot } });
            features.Add(feature);
        }
    }

    private static Coordinate Project(GeoPosition position)
    {
        var (x, y) = SphericalMercator.FromLonLat(position.Longitude, position.Latitude);
        return new Coordinate(x, y);
    }

    private static MapsuiColor From(SkiaSharp.SKColor c) => new(c.Red, c.Green, c.Blue, c.Alpha);

    private sealed record SwathLook(
        bool IsDifference, double FadeMinutes, EncDotNet.S100.Pipelines.PaletteType Palette, EncDotNet.S100.Pipelines.MarinerSettings Mariner);
}
