namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Saves own ship's helm state to <see cref="ViewerSettings.OwnShipState"/>
/// and puts it back on launch (own-ship UX design P2, decision Q2): own ship
/// comes back held at its last position and ordered course, with its last
/// speed remembered for Resume, and still steering by Track when it followed
/// a route (#2032).
/// </summary>
/// <remarks>
/// The provider publishes a fix every second while own ship moves, so the
/// state is saved at once when an ordered value changes and otherwise at
/// most once per save interval; <see cref="Flush"/> saves on shutdown.
/// Fixes arrive on any thread; saving is posted to the UI thread so the
/// settings file is written from one place.
/// The helm only knows the route it follows once
/// <see cref="OwnShipRouteFollower.RestoreTrack"/> has found it; until then
/// the route the follower still waits for is saved, so a save before the
/// route loads doesn't forget it.
/// </remarks>
internal sealed class OwnShipStatePersistence : IDisposable
{
    /// <summary>How often a moving own ship's position is saved.</summary>
    public static readonly TimeSpan DefaultSaveInterval = TimeSpan.FromSeconds(30);

    private readonly SteerableOwnShipPositionProvider _provider;
    private readonly ViewerSettings _settings;
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly TimeSpan _interval;
    private readonly Func<string?> _awaitedTrackRouteId;
    private readonly object _gate = new();
    private OwnShipHelmSnapshot? _saved;
    private DateTimeOffset _savedUtc;
    private bool _pending;

    /// <summary>Starts saving the provider's state into <paramref name="settings"/>.</summary>
    /// <param name="provider">Own ship's helm.</param>
    /// <param name="settings">Where the state is saved.</param>
    /// <param name="time">The clock the save interval is measured by.</param>
    /// <param name="post">Runs a save on the UI thread.</param>
    /// <param name="interval">How often a moving own ship's position is saved.</param>
    /// <param name="awaitedTrackRouteId">
    /// The route Track waits to be restored on
    /// (<see cref="OwnShipRouteFollower.RestoringRouteId"/>), saved while the
    /// helm steers by Heading.
    /// </param>
    public OwnShipStatePersistence(
        SteerableOwnShipPositionProvider provider,
        ViewerSettings settings,
        TimeProvider time,
        Action<Action> post,
        TimeSpan interval,
        Func<string?> awaitedTrackRouteId)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(post);
        ArgumentNullException.ThrowIfNull(awaitedTrackRouteId);
        _awaitedTrackRouteId = awaitedTrackRouteId;
        _provider = provider;
        _settings = settings;
        _time = time;
        _post = post;
        _interval = interval;
        _saved = FromSettings(settings.OwnShipState);
        _savedUtc = time.GetUtcNow();
        _provider.Updated += OnUpdated;
    }

    /// <summary>
    /// Puts own ship back, held, where <paramref name="settings"/> last saved
    /// it. Does nothing on a first run, when nothing has been saved.
    /// </summary>
    /// <param name="provider">Own ship's helm.</param>
    /// <param name="settings">The saved state.</param>
    /// <returns>Whether a saved state was restored.</returns>
    public static bool Restore(SteerableOwnShipPositionProvider provider, ViewerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(settings);
        if (FromSettings(settings.OwnShipState) is not { } snapshot)
            return false;
        provider.RestoreHeld(snapshot);
        return true;
    }

    /// <summary>
    /// The route own ship followed by Track when <paramref name="settings"/>
    /// were saved, or <see langword="null"/> when it steered by Heading (or
    /// nothing was saved). Hand it to <see cref="OwnShipRouteFollower.RestoreTrack"/>
    /// once the routes are loaded.
    /// </summary>
    /// <param name="settings">The saved state.</param>
    /// <returns>The route id, or <see langword="null"/>.</returns>
    public static string? SavedTrackRouteId(ViewerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return FromSettings(settings.OwnShipState)?.TrackRouteId;
    }

    /// <summary>Saves the current state now.</summary>
    public void Flush()
    {
        var snapshot = Capture();
        lock (_gate)
        {
            _pending = false;
            _saved = snapshot;
            _savedUtc = _time.GetUtcNow();
        }

        _settings.OwnShipState = ToSettings(snapshot);
        try { _settings.Save(); }
        catch (IOException) { /* best-effort: a failed save must not break the helm */ }
        catch (UnauthorizedAccessException) { }
    }

    private OwnShipHelmSnapshot Capture()
    {
        var snapshot = _provider.Capture();
        return snapshot.TrackRouteId is null && _awaitedTrackRouteId() is { } awaited
            ? snapshot with { TrackRouteId = awaited }
            : snapshot;
    }

    private void OnUpdated(object? sender, OwnShipPosition position)
    {
        var snapshot = Capture();
        lock (_gate)
        {
            if (_pending)
                return;
            var orderChanged = _saved is not { } saved
                || saved.CourseDeg != snapshot.CourseDeg
                || saved.SpeedMs != snapshot.SpeedMs
                || saved.TurnRateDegPerSec != snapshot.TurnRateDegPerSec
                || saved.ResumeOrder != snapshot.ResumeOrder
                || saved.ResumeTrimKnots != snapshot.ResumeTrimKnots
                || saved.TrackRouteId != snapshot.TrackRouteId;
            var moved = _saved is not { } last
                || last.Latitude != snapshot.Latitude
                || last.Longitude != snapshot.Longitude;
            if (!orderChanged && !(moved && _time.GetUtcNow() - _savedUtc >= _interval))
                return;
            _pending = true;
        }

        _post(Flush);
    }

    private static OwnShipHelmSnapshot? FromSettings(OwnShipStateSettings? state)
        => state is null
            || !double.IsFinite(state.Latitude) || Math.Abs(state.Latitude) > 90.0
            || !double.IsFinite(state.Longitude) || Math.Abs(state.Longitude) > 180.0
            ? null
            : new OwnShipHelmSnapshot(
                state.Latitude,
                state.Longitude,
                double.IsFinite(state.CourseDegrees) ? state.CourseDegrees : 0.0,
                double.IsFinite(state.SpeedMetresPerSecond) ? state.SpeedMetresPerSecond : 0.0,
                state.TurnRateDegreesPerSecond,
                Enum.TryParse<EngineOrder>(state.EngineOrder, ignoreCase: true, out var order) ? order : null,
                double.IsFinite(state.TrimKnots) ? state.TrimKnots : 0.0,
                string.Equals(state.SteerBy, nameof(OwnShipSteerBy.Track), StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrEmpty(state.RouteId)
                    ? state.RouteId
                    : null);

    private static OwnShipStateSettings ToSettings(OwnShipHelmSnapshot snapshot) => new()
    {
        Latitude = snapshot.Latitude,
        Longitude = snapshot.Longitude,
        CourseDegrees = snapshot.CourseDeg,
        SpeedMetresPerSecond = snapshot.SpeedMs,
        TurnRateDegreesPerSecond = snapshot.TurnRateDegPerSec,
        EngineOrder = snapshot.ResumeOrder?.ToString(),
        TrimKnots = snapshot.ResumeTrimKnots,
        SteerBy = (snapshot.TrackRouteId is null ? OwnShipSteerBy.Heading : OwnShipSteerBy.Track).ToString(),
        RouteId = snapshot.TrackRouteId,
    };

    /// <inheritdoc />
    public void Dispose() => _provider.Updated -= OnUpdated;
}
