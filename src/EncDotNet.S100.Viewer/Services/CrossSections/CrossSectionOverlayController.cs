using EncDotNet.S100.Viewer.Tools;
using Mapsui.Layers;

namespace EncDotNet.S100.Viewer.Services.CrossSections;

/// <summary>
/// Draws the cross section's line on one map (design note D3). Each pane of a
/// split has one: they share the line, and each highlights the width at its
/// own time. Drawn until the section is closed, whatever tool is on.
/// </summary>
internal sealed class CrossSectionOverlayController : IDisposable
{
    private readonly IMapLayerCollection _layers;
    private readonly CrossSectionService _service;
    private readonly MapViewId _map;
    private readonly IMeasureOverlayAppearanceProvider _appearance;
    private readonly Action<Action> _marshal;
    private readonly Action _requestRedraw;
    private readonly MemoryLayer _layer = CrossSectionOverlayLayer.Create();
    private bool _disposed;

    /// <param name="layers">The map's layers; the overlay goes on its tool tier.</param>
    /// <param name="service">The line and its section.</param>
    /// <param name="map">The map, for its time.</param>
    /// <param name="appearance">Accent, theme and chart palette.</param>
    /// <param name="marshal">Runs work on the UI thread.</param>
    /// <param name="requestRedraw">Asks the map to repaint.</param>
    public CrossSectionOverlayController(
        IMapLayerCollection layers,
        CrossSectionService service,
        MapViewId map,
        IMeasureOverlayAppearanceProvider appearance,
        Action<Action> marshal,
        Action requestRedraw)
    {
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(appearance);
        ArgumentNullException.ThrowIfNull(marshal);
        ArgumentNullException.ThrowIfNull(requestRedraw);
        _layers = layers;
        _service = service;
        _map = map;
        _appearance = appearance;
        _marshal = marshal;
        _requestRedraw = requestRedraw;

        _service.Changed += OnChanged;
        _service.State.Changed += OnChanged;
        _service.State.CursorChanged += OnChanged;
        _appearance.Changed += OnChanged;
        _marshal(() =>
        {
            if (_disposed)
                return;
            _layers.AddToolLayer(_layer);
            Rebuild();
        });
    }

    /// <summary>Removes the overlay and unsubscribes. Idempotent.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _service.Changed -= OnChanged;
        _service.State.Changed -= OnChanged;
        _service.State.CursorChanged -= OnChanged;
        _appearance.Changed -= OnChanged;
        _marshal(() => _layers.RemoveToolLayer(_layer));
    }

    private void OnChanged(object? sender, EventArgs e) => _marshal(Rebuild);

    private void Rebuild()
    {
        if (_disposed)
            return;
        if (_service.State.A is null && !_layer.Features.Any())
            return;

        // A width from before the line moved isn't drawn on where it is now.
        var current = _service.IsStale || _service.Current is not { } c
            || _service.State.Line is not { } line || c.Section.A != line.A || c.Section.B != line.B
                ? null
                : _service.Current;
        _layer.Features = CrossSectionOverlayLayer.Build(_service.State, current?.Section, current?.For(_map), _appearance.Current);
        _layer.DataHasChanged();
        _requestRedraw();
    }
}
