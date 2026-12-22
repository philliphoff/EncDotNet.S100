using EncDotNet.S100.Viewer.Tools;

namespace EncDotNet.S100.Viewer.ViewModels.Activities;

/// <summary>Shows the Cross section tab only while there's a section (cross-section design note D4).</summary>
internal sealed class CrossSectionVisibilitySource : ITabVisibilitySource, IDisposable
{
    private readonly CrossSectionState _state;

    public CrossSectionVisibilitySource(CrossSectionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _state = state;
        IsVisible = state.HasSection;
        _state.Changed += OnChanged;
    }

    /// <inheritdoc />
    public bool IsVisible { get; private set; }

    /// <inheritdoc />
    public event Action<bool>? VisibilityChanged;

    public void Dispose() => _state.Changed -= OnChanged;

    private void OnChanged(object? sender, EventArgs e)
    {
        if (_state.HasSection == IsVisible)
            return;
        IsVisible = _state.HasSection;
        VisibilityChanged?.Invoke(IsVisible);
    }
}
