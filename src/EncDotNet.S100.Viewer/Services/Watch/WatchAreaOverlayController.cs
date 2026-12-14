using EncDotNet.S100.Viewer.Tools;
using Mapsui.Layers;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>
/// Keeps one map's watch overlay (<see cref="WatchAreaOverlayLayer"/>) in
/// step with the watch areas, the drawing in progress and the chart palette.
/// Every map of a split has its own; the areas and the drawing are shared.
/// The layer sits in the route band: above the charts, under own ship and
/// the vessels.
/// </summary>
internal sealed class WatchAreaOverlayController : IDisposable
{
    private readonly IMapLayerCollection _layers;
    private readonly WatchAreaState _state;
    private readonly WatchAreaEditor _editor;
    private readonly IMeasureOverlayAppearanceProvider _appearance;
    private readonly Action<Action> _marshal;
    private readonly Action _requestRedraw;
    private readonly MemoryLayer _layer = WatchAreaOverlayLayer.Create();
    private bool _disposed;

    /// <summary>Creates the controller and adds the layer to the map.</summary>
    /// <param name="layers">The map's layers.</param>
    /// <param name="state">The watch areas.</param>
    /// <param name="editor">The drawing in progress.</param>
    /// <param name="appearance">The chart palette.</param>
    /// <param name="marshal">Runs an action on the UI thread.</param>
    /// <param name="requestRedraw">Asks the map to redraw.</param>
    public WatchAreaOverlayController(
        IMapLayerCollection layers,
        WatchAreaState state,
        WatchAreaEditor editor,
        IMeasureOverlayAppearanceProvider appearance,
        Action<Action> marshal,
        Action requestRedraw)
    {
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(appearance);
        ArgumentNullException.ThrowIfNull(marshal);
        ArgumentNullException.ThrowIfNull(requestRedraw);
        _layers = layers;
        _state = state;
        _editor = editor;
        _appearance = appearance;
        _marshal = marshal;
        _requestRedraw = requestRedraw;

        _state.Changed += OnChanged;
        _editor.Changed += OnChanged;
        _appearance.Changed += OnChanged;
        _marshal(() =>
        {
            if (_disposed)
                return;
            _layers.AddRouteLayer(_layer);
            Rebuild();
        });
    }

    /// <summary>The layer, for tests.</summary>
    internal MemoryLayer Layer => _layer;

    private void OnChanged(object? sender, EventArgs e) => _marshal(Rebuild);

    private void Rebuild()
    {
        if (_disposed)
            return;
        WatchAreaOverlayLayer.Update(_layer, WatchAreaOverlayScene.Build(_state.Current, _editor, _appearance.Current.Palette));
        _requestRedraw();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _state.Changed -= OnChanged;
        _editor.Changed -= OnChanged;
        _appearance.Changed -= OnChanged;
        _marshal(() => _layers.RemoveRouteLayer(_layer));
    }
}
