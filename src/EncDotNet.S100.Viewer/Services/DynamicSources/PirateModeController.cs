using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.DynamicSources;

/// <summary>
/// Outcome of a <see cref="PirateModeController.Follow"/> call.
/// </summary>
internal enum PirateFollowOutcome
{
    /// <summary>The target was already known and its fix was applied
    /// immediately.</summary>
    AppliedFix,

    /// <summary>Pirate mode is armed, but the target is not yet in the AIS
    /// snapshot (e.g. the zoom-gated AIS source has not activated, or the
    /// target has not reported since selection). Own-ship will jump to the
    /// target on its next report; the UI should surface a "waiting"
    /// status.</summary>
    ArmedWaiting,
}

/// <summary>
/// Links own ship to a live AIS vessel (own-ship UX design P7): <b>Start
/// from this vessel</b> copies the vessel's fix and size <em>once</em>, then
/// detaches so the user steers a simulated copy; <b>Shadow this vessel</b>
/// puts own ship on the vessel and takes each of its reports until released
/// or lost.
/// </summary>
/// <remarks>
/// <para>
/// <b>Start from.</b> <see cref="Follow"/> with
/// <see cref="HelmVesselMode.StartFrom"/> snapshots the vessel's fix and
/// geometry into the helm. From then on the user drives a simulated vessel;
/// later reports are deliberately ignored, so pressing port / starboard /
/// changing speed is not silently overwritten by the next AIS update.
/// </para>
/// <para>
/// <b>Shadow.</b> With <see cref="HelmVesselMode.Shadow"/> each new report
/// (one whose report time differs from the last one taken) is applied to
/// the helm as it arrives. Change events that carry no new report, such as
/// a source re-publishing predictions, are ignored, so own ship
/// dead-reckons smoothly between reports instead of jumping back.
/// </para>
/// <para>
/// <b>Lost.</b> A shadowed vessel is lost when it has been silent for
/// <see cref="LostAfter"/>: 1 minute when its last report had it moving
/// faster than 2 kn, else 6 minutes. ITU-R M.1371-5 has Class A report every
/// 2–10 s under way and Class B "CS" every 30 s above 2 kn, so a minute is
/// two missed Class B reports; a slow, anchored or moored vessel reports
/// every 3 minutes, and 6 minutes is two of those (the AIS source's own
/// retention window). Silence is measured on the viewer's clock from when
/// the report arrived, not from the report's time stamp, so replayed
/// traffic isn't lost at once. While lost, own ship dead-reckons on the last
/// course and speed; the next report recovers it. A
/// <see cref="TimeProvider"/> timer raises <see cref="StatusChanged"/>
/// while shadowing so the UI can say "Lost N min ago".
/// </para>
/// <para>
/// <b>Armed-waiting.</b> If the vessel is not present in the AIS snapshot
/// at <see cref="Follow"/> time (e.g. the zoom-gated source has not
/// activated yet), the controller stays armed and takes the very first
/// report it sees for that MMSI.
/// </para>
/// <para>
/// <b>Hidden while linked.</b> The linked vessel is hidden from the
/// overlay, the vessel list, pick and traffic alerts via
/// <see cref="ExcludingAisFeatureSource"/>, so it is not drawn twice and
/// own ship does not alert against itself. <see cref="Stop"/> shows it
/// again and drops the geometry override; own ship stays at its current
/// position, course and speed, simulated.
/// </para>
/// <para>
/// <b>Two AIS surfaces.</b> The controller reads the raw, undecorated
/// source; the overlay / vessel list / pick read the decorated
/// (excluding) source. Subscribing to the decorator would starve the
/// controller of the very vessel it needs.
/// </para>
/// <para>
/// <b>Geometry.</b> The vessel's <see cref="DynamicVesselGeometry"/> is
/// adopted transiently via <see cref="IOwnShipVesselGeometryOverride"/> —
/// never persisted to <see cref="ViewerSettings.OwnShip"/>. A vessel with
/// unknown dimensions overrides with <see langword="null"/> (pictogram
/// fallback) rather than falling back to the user's configured size.
/// </para>
/// <para>
/// <b>Serialization.</b> <see cref="Follow"/>, <see cref="Stop"/>, and
/// each fix application run under a single lock <em>including their side
/// effects</em> (helm correction, exclusion id, geometry override), so a
/// fix computed for vessel A can never land after a switch to vessel B or a
/// stop. The helm and geometry services do not call back into this
/// controller, so holding the lock across them cannot deadlock.
/// <see cref="StatusChanged"/> is raised after the lock is released.
/// </para>
/// <para>
/// <b>Motion semantics.</b> Missing motion components (a vessel that
/// reports position but not COG/SOG) are passed through as
/// <see langword="null"/>, which <see cref="IOwnShipHelm.SetState"/>
/// treats as "keep current".
/// </para>
/// </remarks>
internal sealed class PirateModeController : IDisposable, IHelmStatusProvider
{
    /// <summary>How long a shadowed vessel that was moving can be silent before it is lost.</summary>
    public static readonly TimeSpan MovingLostAfter = TimeSpan.FromMinutes(1);

    /// <summary>How long a slow, anchored or moored shadowed vessel can be silent before it is lost.</summary>
    public static readonly TimeSpan SlowLostAfter = TimeSpan.FromMinutes(6);

    /// <summary>Above this speed over ground (2 kn, in m/s) a vessel reports often (ITU-R M.1371-5 Table 1).</summary>
    public const double MovingSpeedMs = 2.0 * 1852.0 / 3600.0;

    /// <summary>How often a shadowing controller checks whether its vessel is lost.</summary>
    public static readonly TimeSpan LostCheckInterval = TimeSpan.FromSeconds(5);

    private IDynamicFeatureSource? _rawAis;
    private ExcludingAisFeatureSource? _exclusion;
    private readonly IOwnShipHelm _helm;
    private readonly IOwnShipVesselGeometryOverride _geometryOverride;
    private readonly TimeProvider _time;
    private readonly object _gate = new();

    private bool _active;
    private HelmVesselMode _mode;
    private uint _followedMmsi;
    private string? _followedFeatureId;
    private string? _followedName;
    private DateTimeOffset? _lastFixUtc;
    private DateTimeOffset? _lastReportReceivedUtc;
    private double? _lastSogMs;
    private bool _hasGeometry;
    private DynamicVesselGeometry? _geometry;
    private bool _wasLost;
    private ITimer? _lostTimer;
    private bool _disposed;

    /// <summary>Creates the controller.</summary>
    /// <param name="exclusion">The AIS source to read and hide the vessel from, or <see langword="null"/> until one is loaded.</param>
    /// <param name="helm">Where the vessel's fixes go.</param>
    /// <param name="geometryOverride">Where the vessel's size goes.</param>
    /// <param name="time">The clock silence is measured on, and the lost check's timer.</param>
    public PirateModeController(
        ExcludingAisFeatureSource? exclusion,
        IOwnShipHelm helm,
        IOwnShipVesselGeometryOverride geometryOverride,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(helm);
        ArgumentNullException.ThrowIfNull(geometryOverride);
        ArgumentNullException.ThrowIfNull(time);

        _helm = helm;
        _geometryOverride = geometryOverride;
        _time = time;
        AttachAis(exclusion);
    }

    /// <summary>
    /// Raised when <see cref="Status"/> changes: a vessel is linked or
    /// released, a shadowed vessel's report is taken, and every
    /// <see cref="LostCheckInterval"/> while shadowing so "Lost N min ago"
    /// stays current. May be raised on any thread.
    /// </summary>
    public event EventHandler? StatusChanged;

    /// <summary>Whether an AIS source is attached, so a vessel can be linked.</summary>
    public bool HasAis
    {
        get { lock (_gate) return _exclusion is not null; }
    }

    /// <summary>
    /// How long a shadowed vessel can be silent before it is lost:
    /// <see cref="MovingLostAfter"/> when its last speed over ground was
    /// above <see cref="MovingSpeedMs"/>, else <see cref="SlowLostAfter"/>.
    /// </summary>
    /// <param name="lastSpeedMs">The speed over ground of its last report, m/s, or <see langword="null"/> if it gave none.</param>
    /// <returns>The silence after which it is lost.</returns>
    public static TimeSpan LostAfter(double? lastSpeedMs) =>
        lastSpeedMs is { } sog && sog > MovingSpeedMs ? MovingLostAfter : SlowLostAfter;

    /// <summary>
    /// Follows the AIS source of the loaded AIS entry (data source design note
    /// D8), or none when it's removed. Removing AIS while a vessel is linked
    /// releases it.
    /// </summary>
    /// <param name="exclusion">The loaded entry's AIS source, or <see langword="null"/>.</param>
    public void AttachAis(ExcludingAisFeatureSource? exclusion)
    {
        bool changed = false;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (ReferenceEquals(_exclusion, exclusion))
                return;
            if (_rawAis is not null)
                _rawAis.Changed -= OnRawChanged;
            if (_exclusion is not null)
                _exclusion.ExcludedId = null;
            _exclusion = exclusion;
            _rawAis = exclusion?.Inner;
            if (_rawAis is not null)
                _rawAis.Changed += OnRawChanged;
            if (_active)
            {
                if (_exclusion is null)
                {
                    StopLocked();
                    changed = true;
                }
                else
                {
                    _exclusion.ExcludedId = _followedFeatureId;

                    // Start from copies once: only a link still waiting for
                    // its vessel takes a fix from the newly attached source.
                    // A shadow takes the vessel's latest report.
                    if (_mode == HelmVesselMode.Shadow || _lastFixUtc is null)
                        changed = ApplyFixLocked();
                    else
                        RefreshNameLocked();
                }
            }
        }
        if (changed)
            RaiseStatusChanged();
    }

    /// <summary><see langword="true"/> while a vessel is linked.</summary>
    public bool IsActive
    {
        get { lock (_gate) return _active; }
    }

    /// <summary>MMSI of the linked vessel, or <see langword="null"/>
    /// when inactive.</summary>
    public uint? FollowedMmsi
    {
        get { lock (_gate) return _active ? _followedMmsi : null; }
    }

    /// <summary>How own ship uses the linked vessel, or <see langword="null"/> when inactive.</summary>
    public HelmVesselMode? Mode
    {
        get { lock (_gate) return _active ? _mode : null; }
    }

    /// <summary>Report time of the last AIS report taken, or
    /// <see langword="null"/> until the first one lands.</summary>
    public DateTimeOffset? LastFixUtc
    {
        get { lock (_gate) return _lastFixUtc; }
    }

    /// <inheritdoc />
    public HelmVesselStatus? Status
    {
        get
        {
            lock (_gate)
            {
                if (!_active)
                    return null;
                return new HelmVesselStatus(_followedMmsi, _followedName, _mode, _lastReportReceivedUtc, LostForLocked());
            }
        }
    }

    /// <summary>
    /// Re-attaches to <paramref name="mmsi"/> after a restart. Own ship
    /// stays where it was restored (own-ship UX design Q2) and the vessel
    /// stays hidden, as it was when the last session ended. A vessel own
    /// ship started from isn't copied again; a shadowed vessel is waited
    /// for, and its next report moves own ship onto it.
    /// </summary>
    /// <param name="mmsi">The vessel own ship started from or shadowed.</param>
    /// <param name="mode">How own ship used it.</param>
    /// <param name="restoredUtc">When own ship was restored; reported as <see cref="LastFixUtc"/> after Start from.</param>
    public void Reattach(uint mmsi, HelmVesselMode mode, DateTimeOffset restoredUtc)
    {
        var featureId = AisDynamicFeatureSource.FeatureIdForMmsi(mmsi);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            BeginLocked(mmsi, featureId, mode);
            if (mode == HelmVesselMode.StartFrom)
            {
                _lastFixUtc = restoredUtc;
                _lastReportReceivedUtc = restoredUtc;
                RefreshNameLocked();
            }
            else
            {
                ApplyFixLocked();
            }
        }
        RaiseStatusChanged();
    }

    /// <summary>
    /// Links own ship to the AIS vessel <paramref name="mmsi"/> (or
    /// re-targets, or switches mode): hides the vessel from the overlay,
    /// then takes its current report into the helm if present. If the
    /// vessel is not yet present, stays armed and takes its first report.
    /// After that, Start from ignores further reports; Shadow takes each
    /// one.
    /// </summary>
    /// <param name="mmsi">The vessel.</param>
    /// <param name="mode">Start from it once, or shadow it.</param>
    /// <returns>
    /// <see cref="PirateFollowOutcome.AppliedFix"/> when the vessel was
    /// already known and own ship took its report; otherwise
    /// <see cref="PirateFollowOutcome.ArmedWaiting"/>.
    /// </returns>
    public PirateFollowOutcome Follow(uint mmsi, HelmVesselMode mode)
    {
        var featureId = AisDynamicFeatureSource.FeatureIdForMmsi(mmsi);
        PirateFollowOutcome outcome;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            BeginLocked(mmsi, featureId, mode);

            // Take the vessel's current state right away if it is already
            // known, so own ship jumps to it without waiting for a report.
            outcome = ApplyFixLocked()
                ? PirateFollowOutcome.AppliedFix
                : PirateFollowOutcome.ArmedWaiting;
        }
        RaiseStatusChanged();
        return outcome;
    }

    /// <summary>
    /// Releases the vessel. Shows it again, drops the adopted geometry, and
    /// leaves the helm at its current position, course and speed so the
    /// (now simulated) own ship keeps going without a teleport.
    /// </summary>
    public void Stop()
    {
        lock (_gate)
        {
            if (!_active) return;
            StopLocked();
        }
        RaiseStatusChanged();
    }

    private void BeginLocked(uint mmsi, string featureId, HelmVesselMode mode)
    {
        if (_followedFeatureId != featureId)
            _followedName = null;
        _active = true;
        _mode = mode;
        _followedMmsi = mmsi;
        _followedFeatureId = featureId;
        _lastFixUtc = null;
        _lastReportReceivedUtc = null;
        _lastSogMs = null;
        _hasGeometry = false;
        _geometry = null;
        _wasLost = false;

        // Hide the linked vessel from the overlay/list/pick/alerts.
        if (_exclusion is not null)
            _exclusion.ExcludedId = featureId;

        if (mode == HelmVesselMode.Shadow)
        {
            _lostTimer ??= _time.CreateTimer(OnLostCheck, null, LostCheckInterval, LostCheckInterval);
        }
        else
        {
            _lostTimer?.Dispose();
            _lostTimer = null;
        }
    }

    private void StopLocked()
    {
        _active = false;
        _followedFeatureId = null;
        _followedName = null;
        _lastFixUtc = null;
        _lastReportReceivedUtc = null;
        _lastSogMs = null;
        _wasLost = false;
        _lostTimer?.Dispose();
        _lostTimer = null;

        if (_exclusion is not null)
            _exclusion.ExcludedId = null;
        _geometryOverride.ClearOverride();
    }

    private TimeSpan? LostForLocked()
    {
        if (!_active || _mode != HelmVesselMode.Shadow || _lastReportReceivedUtc is not { } received)
            return null;
        var silent = _time.GetUtcNow() - received;
        return silent >= LostAfter(_lastSogMs) ? silent : null;
    }

    private void OnLostCheck(object? state)
    {
        lock (_gate)
        {
            if (!_active || _disposed || _mode != HelmVesselMode.Shadow)
                return;
            var isLost = LostForLocked() is not null;

            // Raise when the state flips, and every check while lost so
            // "Lost N min ago" counts up.
            if (!isLost && !_wasLost)
                return;
            _wasLost = isLost;
        }
        RaiseStatusChanged();
    }

    private void OnRawChanged(object? sender, DynamicFeaturesChanged e)
    {
        bool changed;
        lock (_gate)
        {
            if (!_active || _disposed) return;
            var followedId = _followedFeatureId;
            if (followedId is null) return;

            // A Reset carries no ids; always re-read. Otherwise act only
            // when our vessel is among the touched ids.
            if (e.Kind != DynamicSourceChangeKind.Reset
                && !ContainsId(e.ChangedIds, followedId))
            {
                return;
            }

            // Start from: once the copy has landed, ignore further reports
            // so the user's helm commands are not silently overwritten; only
            // pick up the vessel's name if it arrives later.
            if (_mode == HelmVesselMode.StartFrom && _lastFixUtc is not null)
            {
                RefreshNameLocked();
                return;
            }

            changed = ApplyFixLocked();
        }
        if (changed)
            RaiseStatusChanged();
    }

    private DynamicFeature? FindLocked()
    {
        if (_rawAis is null || _followedFeatureId is not { } followedId)
            return null;
        foreach (var candidate in _rawAis.CurrentFeatures)
        {
            if (string.Equals(candidate.Id, followedId, StringComparison.Ordinal))
                return candidate;
        }
        return null;
    }

    private void RefreshNameLocked()
    {
        if (FindLocked() is { } feature && VesselSnapshot.From(feature, own: null)?.Name is { Length: > 0 } name)
            _followedName = name;
    }

    /// <summary>
    /// Takes the linked vessel's current report into the helm. Must be
    /// called while holding <see cref="_gate"/>; performs its side effects
    /// (geometry override, then helm correction) under the lock so a
    /// concurrent <see cref="Stop"/> or re-target cannot interleave. A
    /// report already taken (same report time) is not applied again, so
    /// own ship isn't pulled back to it while it dead-reckons.
    /// </summary>
    /// <returns><see langword="true"/> when a report was taken.</returns>
    private bool ApplyFixLocked()
    {
        if (!_active || _disposed) return false;

        // Vessel absent (not yet reported, or aged out): keep
        // dead-reckoning the last known motion.
        if (FindLocked() is not { } feature || feature.Coordinates.Count == 0) return false;
        if (_lastFixUtc is { } last && last == feature.LastUpdated) return false;

        var (lat, lon) = feature.Coordinates[0];
        double? cog = feature.Motion?.CourseOverGround?.TotalDegrees;
        double? sogMs = feature.Motion?.SpeedOverGround?.TotalMetresPerSecond;

        if (VesselSnapshot.From(feature, own: null)?.Name is { Length: > 0 } name)
            _followedName = name;

        // Geometry first so the own-ship republish triggered by the helm
        // correction already sees the adopted dimensions. A vessel with no
        // dimensions overrides with null (pictogram), not the user's size.
        if (!_hasGeometry || !Equals(_geometry, feature.VesselGeometry))
        {
            _geometryOverride.SetOverride(feature.VesselGeometry);
            _geometry = feature.VesselGeometry;
            _hasGeometry = true;
        }

        // Heading is deliberately passed as null so the steerable
        // provider mirrors course → heading. The helm panel only
        // commands course; pinning gyro heading to the adopted AIS
        // heading would leave the arrow stuck at that bearing as the
        // user steers (course rotates, heading does not), both while
        // linked and after release.
        _helm.SetState(lat, lon, cog, sogMs, headingDeg: null);
        _lastFixUtc = feature.LastUpdated;
        _lastReportReceivedUtc = _time.GetUtcNow();
        if (sogMs is not null)
            _lastSogMs = sogMs;
        _wasLost = false;
        return true;
    }

    private void RaiseStatusChanged() => StatusChanged?.Invoke(this, EventArgs.Empty);

    private static bool ContainsId(IReadOnlyList<string> ids, string id)
    {
        for (var i = 0; i < ids.Count; i++)
        {
            if (string.Equals(ids[i], id, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _active = false;
            _followedFeatureId = null;
            _lostTimer?.Dispose();
            _lostTimer = null;
        }
        if (_rawAis is not null)
            _rawAis.Changed -= OnRawChanged;
    }
}
