using System.Globalization;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>
/// The Layer stack's <b>Watch areas</b> row (shore watch design note P1):
/// listed while an area exists, in the mariner's overlay plane, and turns the
/// areas on the map on and off.
/// </summary>
internal sealed class WatchAreaLayerStackEntry : ILayerStackOverlay
{
    private readonly WatchAreaState _state;
    private readonly Action<Action> _post;

    /// <summary>Creates the row's source.</summary>
    /// <param name="state">The watch areas.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    public WatchAreaLayerStackEntry(WatchAreaState state, Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(post);
        _state = state;
        _post = post;
        _state.Changed += (_, _) => _post(() => Changed?.Invoke(this, EventArgs.Empty));
    }

    /// <inheritdoc />
    public string Id => "WatchAreas";

    /// <inheritdoc />
    public string DisplayName => Strings.Watch_LayerStackName;

    /// <inheritdoc />
    public string? Description => string.Format(CultureInfo.CurrentCulture, Strings.Watch_LayerStackDescription, _state.Current.Entries.Count);

    /// <inheritdoc />
    public S98DisplayPlane Plane => S98DisplayPlane.MarinerOverlay;

    /// <inheritdoc />
    public bool IsAvailable => !_state.Current.IsEmpty;

    /// <inheritdoc />
    public bool IsVisible
    {
        get => _state.Current.ShowOnMap;
        set => _state.SetShowOnMap(value);
    }

    /// <inheritdoc />
    public event EventHandler? Changed;
}
