using System.ComponentModel;
using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Validation;
using Mapsui.Layers;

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
/// </summary>
internal sealed class ValidationOverlayService : IDisposable
{
    private readonly IMapLayerCollection _layers;
    private readonly DatasetsViewModel _datasets;
    private readonly ValidationViewModel? _validation;
    private DatasetEntry? _trackedEntry;
    private S100ValidationFindingLayer? _overlay;
    private bool _disposed;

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
        var spatial = entry is not null && _validation is { Markers: { } markers } && ReferenceEquals(_validation.Entry, entry)
            ? markers
                .Select(m => new S100ValidationFinding(m.Finding.Severity, m.Finding.Point, m.Finding.BoundingBox, m.Finding.IsExpected, m.Selected))
                .ToArray()
            : entry?.Findings
                .Where(f => f.HasSpatialLocation)
                .Select(f => new S100ValidationFinding(f.Severity, f.Point, f.BoundingBox, f.IsExpected))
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
