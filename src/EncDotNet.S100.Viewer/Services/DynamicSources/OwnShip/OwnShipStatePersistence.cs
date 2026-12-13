namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Saves own ship's helm state to <see cref="ViewerSettings.OwnShipState"/>
/// and puts it back on launch (own-ship UX design P2, decision Q2): own ship
/// comes back held at its last position and ordered course, with its last
/// speed remembered for Resume.
/// </summary>
/// <remarks>
/// The provider publishes a fix every second while own ship moves, so the
/// state is saved at once when an ordered value changes and otherwise at
/// most once per save interval; <see cref="Flush"/> saves on shutdown.
/// Fixes arrive on any thread; saving is posted to the UI thread so the
/// settings file is written from one place.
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
    public OwnShipStatePersistence(
        SteerableOwnShipPositionProvider provider,
        ViewerSettings settings,
        TimeProvider time,
        Action<Action> post,
        TimeSpan interval)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(post);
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

    /// <summary>Saves the current state now.</summary>
    public void Flush()
    {
        var snapshot = _provider.Capture();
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

    private void OnUpdated(object? sender, OwnShipPosition position)
    {
        var snapshot = _provider.Capture();
        lock (_gate)
        {
            if (_pending)
                return;
            var orderChanged = _saved is not { } saved
                || saved.CourseDeg != snapshot.CourseDeg
                || saved.SpeedMs != snapshot.SpeedMs
                || saved.TurnRateDegPerSec != snapshot.TurnRateDegPerSec
                || saved.ResumeOrder != snapshot.ResumeOrder
                || saved.ResumeTrimKnots != snapshot.ResumeTrimKnots;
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
                double.IsFinite(state.TrimKnots) ? state.TrimKnots : 0.0);

    private static OwnShipStateSettings ToSettings(OwnShipHelmSnapshot snapshot) => new()
    {
        Latitude = snapshot.Latitude,
        Longitude = snapshot.Longitude,
        CourseDegrees = snapshot.CourseDeg,
        SpeedMetresPerSecond = snapshot.SpeedMs,
        TurnRateDegreesPerSecond = snapshot.TurnRateDegPerSec,
        EngineOrder = snapshot.ResumeOrder?.ToString(),
        TrimKnots = snapshot.ResumeTrimKnots,
    };

    /// <inheritdoc />
    public void Dispose() => _provider.Updated -= OnUpdated;
}
