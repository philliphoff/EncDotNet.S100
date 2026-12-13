namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Keeps own ship in view (own-ship UX design P4 "Keep in view"):
/// <see cref="Centre"/> centres the chart on it once, and while
/// <see cref="IsFollowing"/> the chart re-centres whenever own ship leaves
/// the middle third of the view.
/// </summary>
/// <remarks>
/// Fixes arrive on any thread; the check runs on the UI thread through the
/// injected post. The chart keeps its scale.
/// </remarks>
internal sealed class OwnShipKeepInView : IDisposable
{
    private readonly IOwnShipPositionProvider _provider;
    private readonly Func<IMapViewportController?> _viewport;
    private readonly Func<MapViewportSnapshot?> _view;
    private readonly Action<Action> _post;
    private int _pending;
    private bool _isFollowing;

    /// <summary>Creates the service.</summary>
    /// <param name="provider">Own ship's live fix.</param>
    /// <param name="viewport">Moves the chart, or <see langword="null"/> before there is one.</param>
    /// <param name="view">The chart's current view, or <see langword="null"/> before there is one.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    public OwnShipKeepInView(
        IOwnShipPositionProvider provider,
        Func<IMapViewportController?> viewport,
        Func<MapViewportSnapshot?> view,
        Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(viewport);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(post);
        _provider = provider;
        _viewport = viewport;
        _view = view;
        _post = post;
        _provider.Updated += OnUpdated;
    }

    /// <summary>Raised when <see cref="IsFollowing"/> changes.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Whether the chart follows own ship. Turning it on centres the chart at
    /// once.
    /// </summary>
    public bool IsFollowing
    {
        get => _isFollowing;
        set
        {
            if (_isFollowing == value)
                return;
            _isFollowing = value;
            if (value)
                Centre();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Centres the chart on own ship, at the same scale.</summary>
    /// <returns>Whether there was a fix and a chart to centre.</returns>
    public bool Centre()
    {
        if (_provider.Current is not { } fix || _viewport() is not { } viewport)
            return false;
        viewport.CenterOn(fix.Latitude, fix.Longitude);
        return true;
    }

    /// <summary>
    /// Re-centres the chart if <see cref="IsFollowing"/> and own ship is
    /// outside the middle third of the view.
    /// </summary>
    /// <returns>Whether the chart was re-centred.</returns>
    internal bool FollowNow()
    {
        if (!_isFollowing || _provider.Current is not { } fix || _view() is not { } view)
            return false;
        if (InMiddleThird(view, fix.Latitude, fix.Longitude))
            return false;
        return Centre();
    }

    /// <summary>Whether a position is in the middle third of the view, both ways.</summary>
    internal static bool InMiddleThird(MapViewportSnapshot view, double latitude, double longitude)
    {
        var latThird = view.LatitudeSpanDegrees / 3.0;
        if (latitude < view.MinLatitude + latThird || latitude > view.MaxLatitude - latThird)
            return false;
        var lonThird = view.LongitudeSpanDegrees / 3.0;
        var shifted = view.MinLongitude + SteerableOwnShipPositionProvider.Normalize360(longitude - view.MinLongitude);
        return shifted >= view.MinLongitude + lonThird && shifted <= view.MaxLongitude - lonThird;
    }

    private void OnUpdated(object? sender, OwnShipPosition position)
    {
        if (!_isFollowing || Interlocked.Exchange(ref _pending, 1) == 1)
            return;
        _post(() =>
        {
            Interlocked.Exchange(ref _pending, 0);
            FollowNow();
        });
    }

    /// <inheritdoc />
    public void Dispose() => _provider.Updated -= OnUpdated;
}
