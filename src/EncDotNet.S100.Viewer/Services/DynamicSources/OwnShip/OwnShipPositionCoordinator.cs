using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Position;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Mediates <see cref="IOwnShipPositionProvider"/> between the steerable
/// simulator (<see cref="SteerableOwnShipPositionProvider"/>) and live
/// prioritized position inputs (<see cref="AggregatedPositionProvider"/>).
/// </summary>
internal sealed class OwnShipPositionCoordinator : IOwnShipPositionProvider, IOwnShipSourceController, IDisposable
{
    private readonly SteerableOwnShipPositionProvider _simulated;
    private readonly AggregatedPositionProvider _live;
    private readonly ViewerSettings _settings;
    private readonly Func<bool> _isOverlayEnabled;
    private readonly Action<bool>? _setOverlayEnabled;
    private readonly Action? _onBeforeUsePositionInput;
    private readonly Lock _gate = new();
    private bool _isPositionInput;
    private OwnShipPosition? _lastPublishedLive;
    private bool _disposed;

    /// <summary>Creates the coordinator.</summary>
    public OwnShipPositionCoordinator(
        SteerableOwnShipPositionProvider simulated,
        AggregatedPositionProvider live,
        ViewerSettings settings,
        Func<bool> isOverlayEnabled,
        Action<bool>? setOverlayEnabled = null,
        Action? onBeforeUsePositionInput = null)
    {
        ArgumentNullException.ThrowIfNull(simulated);
        ArgumentNullException.ThrowIfNull(live);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(isOverlayEnabled);

        _simulated = simulated;
        _live = live;
        _settings = settings;
        _isOverlayEnabled = isOverlayEnabled;
        _setOverlayEnabled = setOverlayEnabled;
        _onBeforeUsePositionInput = onBeforeUsePositionInput;

        _simulated.Updated += OnSimulatedUpdated;
        _live.FixReceived += OnLiveFixReceived;
        _live.StatusChanged += OnLiveStatusChanged;
    }

    /// <inheritdoc />
    public OwnShipPosition? Current
    {
        get
        {
            lock (_gate)
            {
                if (!_isPositionInput)
                {
                    return _simulated.Current;
                }

                if (_lastPublishedLive is { } live)
                {
                    return live with { IsStale = _live.IsStale };
                }

                return _simulated.Current;
            }
        }
    }

    /// <inheritdoc />
    public bool IsSimulated
    {
        get
        {
            lock (_gate)
            {
                return !_isPositionInput;
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>Until a position input's first fix, <see cref="Current"/> is still the simulator's.</remarks>
    public DynamicSourceKind Kind
    {
        get
        {
            lock (_gate)
            {
                if (!_isPositionInput || _lastPublishedLive is null)
                {
                    return DynamicSourceKind.Simulated;
                }
            }

            return LiveFixKind ?? DynamicSourceKind.Live;
        }
    }

    /// <inheritdoc />
    public bool IsPositionInput
    {
        get
        {
            lock (_gate)
            {
                return _isPositionInput;
            }
        }
    }

    /// <inheritdoc />
    public bool IsLiveFixStale => _live.IsStale;

    /// <inheritdoc />
    public bool HasConfiguredProviders => _live.ProviderStatuses.Count > 0;

    /// <inheritdoc />
    public PositionConnectionState ConnectionState
    {
        get
        {
            var statuses = _live.ProviderStatuses;
            if (statuses.Count == 0)
            {
                return PositionConnectionState.NotStarted;
            }

            var activeId = _live.ActiveProviderId;
            if (activeId is not null)
            {
                foreach (var status in statuses)
                {
                    if (string.Equals(status.ProviderId, activeId, StringComparison.Ordinal))
                    {
                        return status.ConnectionStatus.State;
                    }
                }
            }

            foreach (var status in statuses)
            {
                if (status.IsSubscribed)
                {
                    return status.ConnectionStatus.State;
                }
            }

            return statuses[0].ConnectionStatus.State;
        }
    }

    /// <inheritdoc />
    public string? ActiveProviderId => _live.ActiveProviderId;

    /// <inheritdoc />
    public string? ActiveProviderName => ResolveProviderName(_live.ActiveProviderId);

    /// <inheritdoc />
    public PositionFix? LastLiveFix => _live.CurrentFix;

    /// <inheritdoc />
    public string? LastLiveFixProviderName => ResolveProviderName(_live.ActiveProviderId ?? _live.CurrentFix?.ProviderId);

    /// <inheritdoc />
    public DateTimeOffset? LastLiveFixReceivedAt => _live.LastFixReceivedAt ?? _live.CurrentFix?.ReceivedAt;

    /// <inheritdoc />
    public DynamicSourceKind? LiveFixKind => FindProvider(_live.ActiveProviderId ?? _live.CurrentFix?.ProviderId)?.Kind;

    private string? ResolveProviderName(string? providerId) =>
        string.IsNullOrWhiteSpace(providerId) ? null : FindProvider(providerId)?.DisplayName ?? providerId;

    private PositionProviderStatus? FindProvider(string? providerId) =>
        _live.ProviderStatuses.FirstOrDefault(s => string.Equals(s.ProviderId, providerId, StringComparison.Ordinal));

    /// <inheritdoc />
    public event EventHandler<OwnShipPosition>? Updated;

    /// <inheritdoc />
    public event EventHandler? SourceChanged;

    /// <inheritdoc />
    public void UseSimulated()
    {
        OwnShipPosition? seedFromLive = null;
        bool changed;
        lock (_gate)
        {
            changed = _isPositionInput;
            if (!_isPositionInput)
            {
                return;
            }

            _isPositionInput = false;
            seedFromLive = _lastPublishedLive;
        }

        _ = _live.StopAsync();
        if (seedFromLive is { } live)
        {
            _simulated.SetState(
                live.Latitude,
                live.Longitude,
                live.CourseOverGround?.TotalDegrees,
                live.SpeedOverGround?.TotalMetresPerSecond,
                live.Heading?.TotalDegrees);
        }

        _settings.OwnShipPositionSource = OwnShipPositionSource.Simulated.ToString();
        TrySave();

        if (changed)
        {
            SourceChanged?.Invoke(this, EventArgs.Empty);
            if (_simulated.Current is { } current)
            {
                Updated?.Invoke(this, current);
            }
        }
    }

    /// <summary>
    /// Leaves <see cref="OwnShipPositionSource.PositionInput"/> without overwriting
    /// <see cref="ViewerSettings.OwnShipPositionSource"/> (for example when Pirate Mode
    /// engages an AIS vessel and writes its own source setting).
    /// </summary>
    public void DetachPositionInputForExternalMode()
    {
        bool changed;
        lock (_gate)
        {
            changed = _isPositionInput;
            if (!_isPositionInput)
            {
                return;
            }

            _isPositionInput = false;
        }

        _ = _live.StopAsync();
        if (changed)
        {
            SourceChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <inheritdoc />
    public void UsePositionInput(bool persist = true)
    {
        _onBeforeUsePositionInput?.Invoke();

        bool changed;
        lock (_gate)
        {
            changed = !_isPositionInput;
            _isPositionInput = true;
        }

        if (persist)
        {
            _settings.OwnShipPositionSource = OwnShipPositionSource.PositionInput.ToString();
            _settings.OwnShipFollowMmsi = null;
            TrySave();
        }

        _setOverlayEnabled?.Invoke(true);
        if (_isOverlayEnabled())
        {
            _live.Start();
        }

        if (changed)
        {
            SourceChanged?.Invoke(this, EventArgs.Empty);
            if (Current is { } current)
            {
                Updated?.Invoke(this, current);
            }
        }
    }

    /// <inheritdoc />
    public bool RestoreFromSettings()
    {
        if (!string.Equals(_settings.OwnShipPositionSource, OwnShipPositionSource.PositionInput.ToString(), StringComparison.Ordinal))
        {
            return false;
        }

        lock (_gate)
        {
            _isPositionInput = true;
        }

        if (_isOverlayEnabled())
        {
            _live.Start();
        }

        SourceChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <inheritdoc />
    public void OnOverlayEnabledChanged(bool enabled)
    {
        bool isPositionInput;
        lock (_gate)
        {
            isPositionInput = _isPositionInput;
        }

        if (!isPositionInput)
        {
            return;
        }

        if (enabled)
        {
            _live.Start();
        }
        else
        {
            _ = _live.StopAsync();
        }

        SourceChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public Task<PositionFix?> GetCurrentPositionAsync(CancellationToken cancellationToken = default) =>
        _live.GetCurrentPositionAsync(cancellationToken: cancellationToken);

    private void OnSimulatedUpdated(object? sender, OwnShipPosition position)
    {
        bool forward;
        lock (_gate)
        {
            forward = !_isPositionInput && !_disposed;
        }

        if (forward)
        {
            Updated?.Invoke(this, position);
        }
    }

    private void OnLiveFixReceived(object? sender, PositionFix fix)
    {
        OwnShipPosition? converted = null;
        var providerName = ResolveProviderName(fix.ProviderId);
        var receivedAt = fix.ReceivedAt ?? _live.LastFixReceivedAt;
        lock (_gate)
        {
            // No current fix: the input was removed and forgotten as this one arrived.
            if (!_isPositionInput || _disposed || _live.CurrentFix is null)
            {
                return;
            }

            converted = ToOwnShipPosition(fix, isStale: false, providerName, receivedAt);
            _lastPublishedLive = converted;
        }

        Updated?.Invoke(this, converted);
    }

    private void OnLiveStatusChanged(object? sender, EventArgs e)
    {
        OwnShipPosition? staleUpdate = null;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_lastPublishedLive is not null && _live.CurrentFix is null)
            {
                // The input it came from was removed and forgotten, so own ship is where it was before.
                _lastPublishedLive = null;
                staleUpdate = _isPositionInput ? _simulated.Current : null;
            }
            else if (_isPositionInput && _lastPublishedLive is { } last && last.IsStale != _live.IsStale)
            {
                staleUpdate = last with { IsStale = _live.IsStale };
                _lastPublishedLive = staleUpdate;
            }
        }

        SourceChanged?.Invoke(this, EventArgs.Empty);

        if (staleUpdate is not null)
        {
            Updated?.Invoke(this, staleUpdate);
        }
    }

    internal static OwnShipPosition ToOwnShipPosition(
        PositionFix fix,
        bool isStale,
        string? providerName = null,
        DateTimeOffset? receivedAt = null) =>
        new(
            Latitude: fix.Latitude,
            Longitude: fix.Longitude,
            CourseOverGround: fix.CourseOverGround,
            SpeedOverGround: fix.SpeedOverGround,
            Timestamp: fix.Timestamp,
            Heading: fix.Heading,
            Quality: fix.Quality,
            HorizontalAccuracy: fix.HorizontalAccuracy,
            ProviderId: fix.ProviderId,
            IsStale: isStale,
            SatellitesInUse: fix.SatellitesInUse,
            Hdop: fix.Hdop,
            RateOfTurnDegPerMin: fix.RateOfTurnDegPerMin,
            ReceivedAt: receivedAt ?? fix.ReceivedAt,
            ProviderName: providerName);

    private void TrySave()
    {
        try
        {
            _settings.Save();
        }
        catch
        {
            // Best-effort persistence.
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _simulated.Updated -= OnSimulatedUpdated;
        _live.FixReceived -= OnLiveFixReceived;
        _live.StatusChanged -= OnLiveStatusChanged;
    }
}
