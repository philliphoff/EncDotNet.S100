using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Tools;
using Mapsui;
using Mapsui.Layers;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Draws the selected own ship's handles on one map
/// (<see cref="OwnShipSelectionOverlayLayer"/>). Rebuilt when the
/// selection or drag changes, when own ship moves, and, while it's
/// selected, when the view changes (the vector handle keeps a minimum
/// length on screen).
/// </summary>
internal sealed class OwnShipSelectionOverlayController : IDisposable
{
    private readonly IMapLayerCollection _layers;
    private readonly OwnShipMapEditor _editor;
    private readonly IOwnShipPositionProvider _provider;
    private readonly OwnShipMapGestures _gestures;
    private readonly IMeasureOverlayAppearanceProvider _appearance;
    private readonly Navigator? _navigator;
    private readonly Action<Action> _marshal;
    private readonly Action _requestRedraw;
    private readonly MemoryLayer _layer = OwnShipSelectionOverlayLayer.Create();
    private readonly Navigator.ViewportChangedEventHandler _viewportChanged;
    private int _posted;
    private bool _drawn;
    private bool _disposed;

    /// <param name="layers">The map's layers; the overlay goes on its tool tier.</param>
    /// <param name="editor">The shared own-ship editor.</param>
    /// <param name="provider">Own ship's live fix.</param>
    /// <param name="gestures">This map's gestures, for its scale at own ship.</param>
    /// <param name="appearance">Accent and theme.</param>
    /// <param name="navigator">This map's navigator, or <see langword="null"/> before there is one.</param>
    /// <param name="marshal">Runs work on the UI thread.</param>
    /// <param name="requestRedraw">Asks the map to repaint.</param>
    public OwnShipSelectionOverlayController(
        IMapLayerCollection layers,
        OwnShipMapEditor editor,
        IOwnShipPositionProvider provider,
        OwnShipMapGestures gestures,
        IMeasureOverlayAppearanceProvider appearance,
        Navigator? navigator,
        Action<Action> marshal,
        Action requestRedraw)
    {
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(gestures);
        ArgumentNullException.ThrowIfNull(appearance);
        ArgumentNullException.ThrowIfNull(marshal);
        ArgumentNullException.ThrowIfNull(requestRedraw);
        _layers = layers;
        _editor = editor;
        _provider = provider;
        _gestures = gestures;
        _appearance = appearance;
        _navigator = navigator;
        _viewportChanged = (_, _) => OnViewportChanged();
        _marshal = marshal;
        _requestRedraw = requestRedraw;

        _editor.Changed += OnChanged;
        _appearance.Changed += OnChanged;
        _provider.Updated += OnUpdated;
        if (_navigator is not null)
            _navigator.ViewportChanged += _viewportChanged;

        _marshal(() =>
        {
            if (_disposed)
                return;
            _layers.AddToolLayer(_layer);
            Rebuild();
        });
    }

    private void OnChanged(object? sender, EventArgs e) => Post();

    private void OnUpdated(object? sender, OwnShipPosition e)
    {
        if (_editor.IsSelected || _drawn)
            Post();
    }

    private void OnViewportChanged()
    {
        if (_editor.IsSelected)
            Post();
    }

    private void Post()
    {
        if (Interlocked.Exchange(ref _posted, 1) != 0)
            return;
        _marshal(() =>
        {
            Volatile.Write(ref _posted, 0);
            Rebuild();
        });
    }

    private void Rebuild()
    {
        if (_disposed)
            return;
        if (!_editor.IsSelected)
        {
            if (!_drawn)
                return;
            _drawn = false;
            _layer.Features = new List<IFeature>();
            _layer.DataHasChanged();
            _requestRedraw();
            return;
        }

        OwnShipSelectionOverlayLayer.Update(_layer, _editor, _gestures.MetresPerPixel, _appearance.Current);
        _drawn = true;
        _requestRedraw();
    }

    /// <summary>Removes the overlay and unsubscribes. Idempotent.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _editor.Changed -= OnChanged;
        _appearance.Changed -= OnChanged;
        _provider.Updated -= OnUpdated;
        if (_navigator is not null)
            _navigator.ViewportChanged -= _viewportChanged;
        _marshal(() => _layers.RemoveToolLayer(_layer));
    }
}
