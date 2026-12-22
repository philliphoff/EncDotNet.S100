using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.ViewModels.Activities;

/// <summary>
/// <see cref="ITabVisibilitySource"/> that shows the Navigational Warnings tab
/// only while at least one warning dataset or collection is loaded.
/// </summary>
internal sealed class NavigationalWarningsVisibilitySource : ITabVisibilitySource, IDisposable
{
    private readonly NavigationalWarningsService _warnings;
    private bool _lastVisible;

    public NavigationalWarningsVisibilitySource(NavigationalWarningsService warnings)
    {
        ArgumentNullException.ThrowIfNull(warnings);
        _warnings = warnings;
        _lastVisible = ComputeVisible();
        _warnings.Changed += OnChanged;
    }

    /// <inheritdoc />
    public bool IsVisible => ComputeVisible();

    /// <inheritdoc />
    public event Action<bool>? VisibilityChanged;

    private bool ComputeVisible() => _warnings.HasWarningDatasets || _warnings.Warnings.Count > 0;

    private void OnChanged(object? sender, EventArgs e)
    {
        var visible = ComputeVisible();
        if (visible == _lastVisible)
            return;
        _lastVisible = visible;
        VisibilityChanged?.Invoke(visible);
    }

    public void Dispose() => _warnings.Changed -= OnChanged;
}
