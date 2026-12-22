using System.ComponentModel;
using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Validation;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Validation;
using Mapsui.Layers;
using Mapsui.Projections;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Drives the reusable <see cref="S100ValidationFindingLayer"/> from the Viewer's
/// dataset selection: it plots the spatially-located validation findings of the
/// currently-selected dataset, rebuilding as selection or findings change so
/// findings never "pile up" across datasets. The <em>drawing</em> (marker/box
/// geometry and severity palette) lives in the reusable layer; this service owns
/// only the viewer-specific policy — which dataset is shown and when to rebuild.
/// While the Validation tab is shown it draws only the findings that pass the
/// tab's filters and emphasises the selection
/// (<see cref="ValidationViewModel.Markers"/>, validation-findings-ux D12).
/// A plain click on a marker selects its finding in the tab
/// (<see cref="HandleTap"/>, D20).
/// </summary>
internal sealed class ValidationOverlayService : IDisposable
{
    private readonly IMapLayerCollection _layers;
    private readonly DatasetsViewModel _datasets;
    private readonly ValidationViewModel? _validation;
    private DatasetEntry? _trackedEntry;
    private S100ValidationFindingLayer? _overlay;
    private IReadOnlyList<ValidationFinding> _shown = [];
    private MapTap? _lastTap;
    private bool _disposed;

    // Mapsui draws a SymbolStyle ellipse 32 pixels across at scale 1.
    private const double MarkerDiameterAtScaleOne = 32;

    /// <param name="layers">The map's layers.</param>
    /// <param name="datasets">The datasets, whose selected entry's findings are drawn.</param>
    /// <param name="validation">The Validation tab, whose filters and selection apply while it's shown; null draws every finding.</param>
    public ValidationOverlayService(IMapLayerCollection layers, DatasetsViewModel datasets, ValidationViewModel? validation = null)
    {
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(datasets);
        _layers = layers;
        _datasets = datasets;
        _validation = validation;
        _datasets.PropertyChanged += OnDatasetsPropertyChanged;
        if (_validation is not null)
            _validation.MarkersChanged += OnMarkersChanged;
        SyncSelection();
    }

    /// <summary>
    /// Exposed for tests so they can assert layer state without reaching into the
    /// (fake) map host. <c>null</c> when no overlay is currently attached.
    /// </summary>
    internal ILayer? CurrentLayer => _overlay?.Layer;

    private void OnDatasetsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DatasetsViewModel.SelectedEntry))
        {
            SyncSelection();
        }
    }

    private void OnEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DatasetEntry.Findings))
        {
            Rebuild();
        }
    }

    private void OnMarkersChanged(object? sender, EventArgs e) => Rebuild();

    private void SyncSelection()
    {
        var newEntry = _datasets.SelectedEntry;
        if (ReferenceEquals(newEntry, _trackedEntry))
        {
            Rebuild();
            return;
        }

        if (_trackedEntry is not null)
        {
            _trackedEntry.PropertyChanged -= OnEntryPropertyChanged;
        }
        _trackedEntry = newEntry;
        if (_trackedEntry is not null)
        {
            _trackedEntry.PropertyChanged += OnEntryPropertyChanged;
        }
        Rebuild();
    }

    private void Rebuild()
    {
        var entry = _trackedEntry;
        // The tab's markers apply only once it follows the same entry; until
        // then (mid selection change) every finding is drawn.
        var shown = entry is not null && _validation is { Markers: { } markers } && ReferenceEquals(_validation.Entry, entry)
            ? markers
            : entry?.Findings
                .Where(f => f.HasSpatialLocation)
                .Select(f => (f.Finding, Selected: false))
                .ToArray();
        _shown = shown?.Select(m => m.Finding).ToArray() ?? [];
        var spatial = shown?
            .Select(m => new S100ValidationFinding(m.Finding.Severity, m.Finding.Point, m.Finding.BoundingBox, m.Finding.IsExpected, m.Selected))
            .ToArray();

        if (spatial is not { Length: > 0 })
        {
            TeardownLayer();
            return;
        }

        if (_overlay is null)
        {
            _overlay = new S100ValidationFindingLayer();
            _layers.AddOverlayLayer(_overlay.Layer);
        }
        _overlay.Show(spatial);
    }

    /// <summary>
    /// A plain click on the map (D20): when it lands on a finding's marker or
    /// inside its box, opens the Validation tab (when the window is wide
    /// enough) and selects the finding there, without moving the map. A
    /// repeat click on the same spot steps through the findings under it.
    /// </summary>
    /// <returns>True when the click selected a finding.</returns>
    public bool HandleTap(MapTap tap)
    {
        ArgumentNullException.ThrowIfNull(tap);
        if (_validation is null || _overlay is null || _shown.Count == 0)
            return false;
        var hits = FindingsAt(_shown, tap, _validation.IsTabShown ? _validation.SelectedFinding : null);
        if (hits.Count == 0)
        {
            _lastTap = null;
            return false;
        }

        var pick = hits[0];
        if (MapTap.IsSameSpot(_lastTap, tap) && _validation.SelectedFinding is { } current)
        {
            var index = hits.ToList().FindIndex(f => ReferenceEquals(f, current));
            if (index >= 0)
                pick = hits[(index + 1) % hits.Count];
        }
        _lastTap = tap;

        _datasets.TryShowValidation();
        return _validation.SelectFinding(pick);
    }

    /// <summary>
    /// The findings under <paramref name="tap"/>: markers within their drawn
    /// radius plus the tap size, nearest first, then boxes that contain the
    /// tap, smallest first. Ties go by severity, most severe first.
    /// </summary>
    /// <param name="findings">The findings drawn.</param>
    /// <param name="tap">The click.</param>
    /// <param name="selected">The selected finding, whose marker is drawn larger.</param>
    internal static IReadOnlyList<ValidationFinding> FindingsAt(IEnumerable<ValidationFinding> findings, MapTap tap, ValidationFinding? selected)
    {
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(tap);
        if (tap.Resolution <= 0)
            return [];
        var style = S100ValidationFindingStyle.Default;
        List<(ValidationFinding Finding, int Tier, double Measure)> hits = [];
        foreach (var finding in findings)
        {
            if (finding.Point is { } point)
            {
                var (x, y) = SphericalMercator.FromLonLat(point.Longitude, point.Latitude);
                var dx = (x - tap.WorldX) / tap.Resolution;
                var dy = (y - tap.WorldY) / tap.Resolution;
                var distance = Math.Sqrt(dx * dx + dy * dy);
                var scale = ReferenceEquals(finding, selected) ? style.SelectedPointMarkerScale : style.PointMarkerScale;
                var radius = MarkerDiameterAtScaleOne * scale / 2 + style.PointHaloWidth;
                if (distance <= radius + tap.TapSize)
                {
                    hits.Add((finding, 0, distance));
                    continue;
                }
            }
            if (finding.BoundingBox is { } box)
            {
                var (minX, minY) = SphericalMercator.FromLonLat(box.WestLongitude, box.SouthLatitude);
                var (maxX, maxY) = SphericalMercator.FromLonLat(box.EastLongitude, box.NorthLatitude);
                if (tap.WorldX >= minX && tap.WorldX <= maxX && tap.WorldY >= minY && tap.WorldY <= maxY)
                    hits.Add((finding, 1, (maxX - minX) * (maxY - minY)));
            }
        }
        return hits
            .OrderBy(h => h.Tier)
            .ThenBy(h => h.Measure)
            .ThenBy(h => ValidationSeverityKinds.Of(h.Finding))
            .Select(h => h.Finding)
            .ToArray();
    }

    private void TeardownLayer()
    {
        if (_overlay is null) return;
        _layers.RemoveOverlayLayer(_overlay.Layer);
        _overlay = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _datasets.PropertyChanged -= OnDatasetsPropertyChanged;
        if (_validation is not null)
            _validation.MarkersChanged -= OnMarkersChanged;
        if (_trackedEntry is not null)
        {
            _trackedEntry.PropertyChanged -= OnEntryPropertyChanged;
            _trackedEntry = null;
        }
        TeardownLayer();
    }
}
