using EncDotNet.S100.Core;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Position;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Resources;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Position.DeviceLocation;

/// <summary>
/// <see cref="IPositionSource"/> backed by an in-proc OS <see cref="IPlatformLocationBackend"/>.
/// Never starts the backend or prompts for OS permissions during construction; OS APIs are
/// only touched when <see cref="Subscribe"/> or <see cref="GetCurrentPositionAsync"/> is called.
/// </summary>
internal sealed class DeviceLocationPositionSource : IPositionSource
{
    /// <summary>
    /// Horizontal accuracy threshold in metres at or above which an OS location
    /// reading is classified as coarse <see cref="PositionFixQuality.Network"/>
    /// rather than satellite <see cref="PositionFixQuality.Autonomous"/>.
    /// </summary>
    public const double CoarseAccuracyThresholdMetres = 50.0;

    private readonly IPlatformLocationBackend _backend;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Func<PlatformLocationStatus, string?> _guidanceProvider;

    public DeviceLocationPositionSource(
        IPlatformLocationBackend backend,
        TimeProvider? timeProvider = null,
        ILoggerFactory? loggerFactory = null,
        string? displayName = null,
        Func<PlatformLocationStatus, string?>? guidanceProvider = null)
    {
        ArgumentNullException.ThrowIfNull(backend);

        _backend = backend;
        _time = timeProvider ?? TimeProvider.System;
        _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<DeviceLocationPositionSource>();
        _guidanceProvider = guidanceProvider ?? DeviceLocationGuidance.ForCurrentPlatform;

        Metadata = new PositionSourceMetadata
        {
            DisplayName = string.IsNullOrWhiteSpace(displayName)
                ? Strings.PositionInput_DefaultDeviceLocationName
                : displayName.Trim(),
            Kind = DynamicSourceKind.Live,
            Description = backend.DisplayName,
            ProvidesPosition = true,
            ProvidesHeading = false,
            SupportsOneShotQuery = true,
        };
    }

    /// <inheritdoc />
    public PositionSourceMetadata Metadata { get; }

    /// <inheritdoc />
    public IPositionSubscription Subscribe(PositionSubscriptionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new DeviceLocationSubscription(this, request);
    }

    /// <inheritdoc />
    public async Task<PositionFix?> GetCurrentPositionAsync(
        PositionSubscriptionRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var reading = await _backend
            .GetCurrentLocationAsync(request ?? PositionSubscriptionRequest.Default, cancellationToken)
            .ConfigureAwait(false);

        if (reading is null || !TryMapReading(reading, _time.GetUtcNow(), out var fix))
        {
            return null;
        }

        return fix;
    }

    /// <summary>Returns whether a raw platform reading represents a usable geographic fix.</summary>
    internal static bool IsValidReading(PlatformLocationReading reading)
    {
        if (!double.IsFinite(reading.Latitude) || reading.Latitude is < -90.0 or > 90.0)
        {
            return false;
        }

        if (!double.IsFinite(reading.Longitude) || reading.Longitude is < -180.0 or > 180.0)
        {
            return false;
        }

        // CoreLocation (and several other OS APIs) signal an invalid fix with negative horizontalAccuracy.
        if (reading.HorizontalAccuracyMetres is { } accuracy
            && (!double.IsFinite(accuracy) || accuracy < 0.0))
        {
            return false;
        }

        return true;
    }

    /// <summary>Converts a <see cref="PlatformLocationReading"/> to a canonical <see cref="PositionFix"/>.</summary>
    internal static bool TryMapReading(PlatformLocationReading reading, DateTimeOffset receivedAt, out PositionFix? fix)
    {
        if (!IsValidReading(reading))
        {
            fix = null;
            return false;
        }

        Length? horizontalAccuracy = reading.HorizontalAccuracyMetres is { } hAcc && double.IsFinite(hAcc) && hAcc >= 0.0
            ? Length.FromMetres(hAcc)
            : null;

        bool verticalValid = reading.VerticalAccuracyMetres is not { } rawVAcc || (double.IsFinite(rawVAcc) && rawVAcc >= 0.0);
        Length? verticalAccuracy = reading.VerticalAccuracyMetres is { } vAcc && double.IsFinite(vAcc) && vAcc >= 0.0
            ? Length.FromMetres(vAcc)
            : null;

        Length? altitude = verticalValid && reading.AltitudeMetres is { } alt && double.IsFinite(alt)
            ? Length.FromMetres(alt)
            : null;

        Angle? cog = reading.CourseDegrees is { } course && double.IsFinite(course) && course >= 0.0
            ? Angle.FromDegrees(NormalizeDegrees(course))
            : null;

        Speed? sog = reading.SpeedMetresPerSecond is { } speed && double.IsFinite(speed) && speed >= 0.0
            ? Speed.FromMetresPerSecond(speed)
            : null;

        Angle? heading = reading.HeadingDegrees is { } hdg && double.IsFinite(hdg) && hdg >= 0.0
            ? Angle.FromDegrees(NormalizeDegrees(hdg))
            : null;

        var quality = ClassifyQuality(reading.HorizontalAccuracyMetres, reading.IsNetworkDerived);
        var timestamp = reading.Timestamp == default ? receivedAt : reading.Timestamp.ToUniversalTime();

        fix = new PositionFix
        {
            Latitude = reading.Latitude,
            Longitude = reading.Longitude,
            Timestamp = timestamp,
            ReceivedAt = receivedAt,
            CourseOverGround = cog,
            SpeedOverGround = sog,
            Heading = heading,
            Quality = quality,
            HorizontalAccuracy = horizontalAccuracy,
            Altitude = altitude,
            VerticalAccuracy = verticalAccuracy,
        };
        return true;
    }

    private static PositionFixQuality ClassifyQuality(double? horizontalAccuracyMetres, bool? isNetworkDerived)
    {
        if (isNetworkDerived == true)
        {
            return PositionFixQuality.Network;
        }

        if (horizontalAccuracyMetres is { } accuracy && double.IsFinite(accuracy) && accuracy >= 0.0)
        {
            return accuracy >= CoarseAccuracyThresholdMetres
                ? PositionFixQuality.Network
                : PositionFixQuality.Autonomous;
        }

        return isNetworkDerived == false
            ? PositionFixQuality.Autonomous
            : PositionFixQuality.Unknown;
    }

    private static double NormalizeDegrees(double degrees)
    {
        var normalized = degrees % 360.0;
        return normalized < 0.0 ? normalized + 360.0 : normalized;
    }

    private PositionConnectionStatus MapStatus(PlatformLocationStatus status, string? detail, bool hasValidFix)
    {
        var guidance = _guidanceProvider(status);
        var message = CombineMessage(detail, guidance);

        return status switch
        {
            PlatformLocationStatus.Acquiring => string.IsNullOrWhiteSpace(detail)
                ? PositionConnectionStatus.AcquiringFix
                : new PositionConnectionStatus { State = PositionConnectionState.AcquiringFix, Error = detail },
            PlatformLocationStatus.Ready => hasValidFix
                ? PositionConnectionStatus.Connected
                : PositionConnectionStatus.AcquiringFix,
            PlatformLocationStatus.PermissionDenied => new PositionConnectionStatus
            {
                State = PositionConnectionState.PermissionDenied,
                Failure = new CodedError(ConnectionErrors.NoPermission).WithDetail(detail),
                Error = message,
            },
            PlatformLocationStatus.Unavailable => new PositionConnectionStatus
            {
                State = PositionConnectionState.Unavailable,
                Failure = new CodedError(ConnectionErrors.Unavailable).WithDetail(detail),
                Error = message,
            },
            PlatformLocationStatus.Error => new PositionConnectionStatus
            {
                State = PositionConnectionState.NoFix,
                Failure = new CodedError(ConnectionErrors.ReportedBySource).WithDetail(detail),
                Error = detail,
            },
            _ => PositionConnectionStatus.AcquiringFix,
        };
    }

    private static string? CombineMessage(string? detail, string? guidance)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return guidance;
        }

        if (string.IsNullOrWhiteSpace(guidance)
            || detail.Contains(guidance, StringComparison.OrdinalIgnoreCase))
        {
            return detail;
        }

        return $"{detail} {guidance}";
    }

    private sealed class DeviceLocationSubscription : IPositionSubscription
    {
        private readonly DeviceLocationPositionSource _owner;
        private readonly Lock _gate = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly PositionSubscriptionRequest _request;
        private Task? _startTask;
        private PositionConnectionStatus _status = PositionConnectionStatus.AcquiringFix;
        private IAsyncDisposable? _session;
        private bool _hasValidFix;
        private bool _disposed;

        public DeviceLocationSubscription(DeviceLocationPositionSource owner, PositionSubscriptionRequest request)
        {
            _owner = owner;
            _request = request;
        }

        public void Start()
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _startTask ??= StartCoreAsync(_request);
            }
        }

        public PositionConnectionStatus ConnectionStatus
        {
            get
            {
                lock (_gate)
                {
                    return _status;
                }
            }
        }

        public event EventHandler? ConnectionStatusChanged;

        public event EventHandler<PositionFix>? FixReceived;

        public event EventHandler<HeadingReading>? HeadingReceived
        {
            add { }
            remove { }
        }

        public async ValueTask DisposeAsync()
        {
            IAsyncDisposable? sessionToDispose;
            Task? startTask;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                startTask = _startTask;
                sessionToDispose = _session;
                _session = null;
                _status = PositionConnectionStatus.Stopped;
            }

            await _cts.CancelAsync().ConfigureAwait(false);
            try
            {
                if (startTask is not null)
                {
                    await startTask.ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown.
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _owner._logger.LogDebug(ex, "Device location startup ended with an exception during disposal.");
            }

            if (sessionToDispose is null)
            {
                lock (_gate)
                {
                    sessionToDispose = _session;
                    _session = null;
                }
            }

            if (sessionToDispose is not null)
            {
                try
                {
                    await sessionToDispose.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _owner._logger.LogDebug(ex, "Error while disposing device location session.");
                }
            }

            _cts.Dispose();
        }

        private async Task StartCoreAsync(PositionSubscriptionRequest request)
        {
            try
            {
                var session = await _owner._backend
                    .StartAsync(request, OnReading, OnStatus, _cts.Token)
                    .ConfigureAwait(false);

                bool shouldDisposeImmediately;
                lock (_gate)
                {
                    shouldDisposeImmediately = _disposed;
                    if (!_disposed)
                    {
                        _session = session;
                    }
                }

                if (shouldDisposeImmediately)
                {
                    await session.DisposeAsync().ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested)
            {
                // Disposed before startup finished.
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _owner._logger.LogWarning(ex, "Device location backend '{Backend}' failed to start.", _owner._backend.DisplayName);
                OnStatus(PlatformLocationStatus.Unavailable, ex.Message);
            }
        }

        private void OnReading(PlatformLocationReading reading)
        {
            var receivedAt = _owner._time.GetUtcNow();
            if (!TryMapReading(reading, receivedAt, out var fix) || fix is null)
            {
                UpdateStatus(PositionConnectionStatus.NoFix);
                return;
            }

            bool raiseStatus;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _hasValidFix = true;
                raiseStatus = _status != PositionConnectionStatus.Connected;
                _status = PositionConnectionStatus.Connected;
            }

            if (raiseStatus)
            {
                ConnectionStatusChanged?.Invoke(this, EventArgs.Empty);
            }

            FixReceived?.Invoke(this, fix);
        }

        private void OnStatus(PlatformLocationStatus status, string? detail)
        {
            PositionConnectionStatus mapped;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                if (status is PlatformLocationStatus.PermissionDenied or PlatformLocationStatus.Unavailable)
                {
                    _hasValidFix = false;
                }

                mapped = _owner.MapStatus(status, detail, _hasValidFix);
            }

            UpdateStatus(mapped);
        }

        private void UpdateStatus(PositionConnectionStatus next)
        {
            lock (_gate)
            {
                if (_disposed || _status == next)
                {
                    return;
                }

                _status = next;
            }

            ConnectionStatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
