using EncDotNet.S100.Viewer.Services.Sonar;

namespace EncDotNet.S100.Viewer.ViewModels.Activities;

/// <summary>
/// <see cref="ITabVisibilitySource"/> that shows the Sonar tab only while the
/// forward-looking sonar is turned on.
/// </summary>
internal sealed class SonarVisibilitySource : ITabVisibilitySource, IDisposable
{
    private readonly SonarState _state;
    private bool _lastVisible;

    public SonarVisibilitySource(SonarState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _state = state;
        _lastVisible = state.Current.IsOn;
        _state.Changed += OnChanged;
    }

    /// <inheritdoc />
    public bool IsVisible => _state.Current.IsOn;

    /// <inheritdoc />
    public event Action<bool>? VisibilityChanged;

    private void OnChanged(object? sender, EventArgs e)
    {
        var visible = _state.Current.IsOn;
        if (visible == _lastVisible)
            return;
        _lastVisible = visible;
        VisibilityChanged?.Invoke(visible);
    }

    public void Dispose() => _state.Changed -= OnChanged;
}
