using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Timing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>
/// Built-in <see cref="IPositionSource"/> that reads NMEA 0183 positioning and
/// heading sentences (<c>RMC</c>, <c>GGA</c>, <c>GLL</c>, <c>VTG</c>, <c>HDT</c>,
/// <c>HDG</c>, <c>GST</c>, <c>ROT</c>, <c>GSA</c>, <c>ZDA</c>) from any
/// <see cref="INmeaLineSource"/> (including a shared <see cref="NmeaLineHub"/>).
/// </summary>
public sealed class NmeaPositionSource : IPositionSource
{
    /// <summary>Default TTL for auxiliary epoch metadata (quality, accuracy, heading, ROT, COG/SOG).</summary>
    public static readonly TimeSpan DefaultAuxiliaryFieldTtl = TimeSpan.FromSeconds(5);

    private readonly INmeaLineSource _lineSource;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NmeaPositionSource> _logger;
    private readonly TimeSpan _retryDelay;
    private readonly TimeSpan _auxiliaryFieldTtl;

    /// <summary>Creates an NMEA 0183 position source.</summary>
    /// <param name="lineSource">The NMEA 0183 line input (for example from <see cref="NmeaLineHub"/> or <see cref="NmeaInput.Parse"/>).</param>
    /// <param name="displayName">Optional display name; defaults to <c>"NMEA 0183 ({lineSource.Description})"</c>.</param>
    /// <param name="timeProvider">Clock used for receive timestamps, auxiliary TTLs, and retries.</param>
    /// <param name="loggerFactory">Optional logger factory.</param>
    /// <param name="retryDelay">Wait before retrying after a transient line-source failure.</param>
    /// <param name="auxiliaryFieldTtl">Maximum age for coalesced auxiliary metadata (GGA/GST/HDT/ROT/VTG).</param>
    public NmeaPositionSource(
        INmeaLineSource lineSource,
        string? displayName = null,
        TimeProvider? timeProvider = null,
        ILoggerFactory? loggerFactory = null,
        TimeSpan? retryDelay = null,
        TimeSpan? auxiliaryFieldTtl = null)
    {
        ArgumentNullException.ThrowIfNull(lineSource);
        _lineSource = lineSource;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<NmeaPositionSource>();
        _retryDelay = retryDelay ?? TimeSpan.FromSeconds(5);
        _auxiliaryFieldTtl = auxiliaryFieldTtl ?? DefaultAuxiliaryFieldTtl;

        Metadata = new PositionSourceMetadata
        {
            DisplayName = string.IsNullOrWhiteSpace(displayName)
                ? $"NMEA 0183 ({lineSource.Description})"
                : displayName,
            Kind = lineSource.IsLive ? DynamicSourceKind.Live : DynamicSourceKind.Replayed,
            Description = $"Live or replayed NMEA 0183 GNSS/heading stream from {lineSource.Description}.",
            ProvidesPosition = true,
            ProvidesHeading = true,
            SupportsOneShotQuery = false,
        };
    }

    /// <inheritdoc />
    public PositionSourceMetadata Metadata { get; }

    /// <inheritdoc />
    public IPositionSubscription Subscribe(PositionSubscriptionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new NmeaPositionSubscription(_lineSource, _timeProvider, _logger, _retryDelay, _auxiliaryFieldTtl);
    }

    private sealed class NmeaPositionSubscription : IPositionSubscription
    {
        private readonly INmeaLineSource _lineSource;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger _logger;
        private readonly TimeSpan _retryDelay;
        private readonly TimeSpan _auxTtl;
        private readonly CancellationTokenSource _cts = new();
        private readonly Lock _startLock = new();
        private Task? _pumpTask;
        private bool _disposed;
        private volatile PositionConnectionStatus _connectionStatus = PositionConnectionStatus.Connecting;

        // Rolling epoch state (accessed only on the pump thread).
        private DateOnly? _lastUtcDate;
        private DateTimeOffset? _lastRmcOrGgaAt;

        private (PositionFixQuality Quality, DateTimeOffset At)? _ggaQuality;
        private (int Sats, DateTimeOffset At)? _satellites;
        private (double Hdop, DateTimeOffset At)? _hdop;
        private (Length Altitude, DateTimeOffset At)? _altitude;
        private (Length HorizontalAccuracy, DateTimeOffset At)? _horizontalAccuracy;
        private (Length VerticalAccuracy, DateTimeOffset At)? _verticalAccuracy;
        private (Angle Cog, DateTimeOffset At)? _cog;
        private (Speed Sog, DateTimeOffset At)? _sog;
        private (Angle Heading, DateTimeOffset At)? _hdtHeading;
        private (Angle Heading, DateTimeOffset At)? _hdgHeading;
        private (Angle MagVar, DateTimeOffset At)? _magVar;
        private (double Rot, DateTimeOffset At)? _rot;

        public NmeaPositionSubscription(
            INmeaLineSource lineSource,
            TimeProvider timeProvider,
            ILogger logger,
            TimeSpan retryDelay,
            TimeSpan auxTtl)
        {
            _lineSource = lineSource;
            _timeProvider = timeProvider;
            _logger = logger;
            _retryDelay = retryDelay;
            _auxTtl = auxTtl;
        }

        public void Start()
        {
            lock (_startLock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _pumpTask ??= Task.Run(() => PumpLoopAsync(_cts.Token));
            }
        }

        public PositionConnectionStatus ConnectionStatus => _connectionStatus;

        public event EventHandler? ConnectionStatusChanged;
        public event EventHandler<PositionFix>? FixReceived;
        public event EventHandler<HeadingReading>? HeadingReceived;

        private async Task PumpLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var lines = _lineSource is INmeaConnectionSource connection
                        ? connection.ReadLinesAsync(OnConnectionChanged, ct)
                        : _lineSource.ReadLinesAsync(ct);

                    await foreach (var line in lines.ConfigureAwait(false))
                    {
                        if (_connectionStatus.State is PositionConnectionState.Connecting or PositionConnectionState.WaitingToRetry)
                        {
                            SetStatus(PositionConnectionStatus.AcquiringFix);
                        }

                        if (!NmeaDecoder.TryDecode(line, out var message))
                        {
                            continue;
                        }

                        HandleMessage(message, _timeProvider.GetUtcNow());
                    }

                    if (!ct.IsCancellationRequested)
                    {
                        SetStatus(PositionConnectionStatus.Stopped);
                    }

                    break;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _logger.LogWarning(ex, "NMEA position input {Description} failed; retrying in {Delay}.", _lineSource.Description, _retryDelay);
                    SetStatus(new PositionConnectionStatus
                    {
                        State = PositionConnectionState.WaitingToRetry,
                        Error = ex.Message,
                        Failure = ConnectionErrors.From(ex, _lineSource.Description),
                        RetryAt = _timeProvider.GetRealTime().GetUtcNow() + _retryDelay,
                    });
                    try
                    {
                        await Task.Delay(_retryDelay, _timeProvider.GetRealTime(), ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
        }

        private void HandleMessage(NmeaMessage message, DateTimeOffset now)
        {
            switch (message)
            {
                case ZdaSentence { Time: { } zdaTime }:
                    _lastUtcDate = DateOnly.FromDateTime(zdaTime.UtcDateTime);
                    break;

                case GsaSentence gsa:
                    if (gsa.Hdop is { } gsaHdop)
                    {
                        _hdop = (gsaHdop, now);
                    }

                    break;

                case GstSentence gst:
                    if (gst.HorizontalAccuracy is { } hAcc)
                    {
                        _horizontalAccuracy = (hAcc, now);
                    }

                    if (gst.AltitudeSigma is { } vAcc)
                    {
                        _verticalAccuracy = (vAcc, now);
                    }

                    break;

                case VtgSentence vtg when vtg.IsValid:
                    if (vtg.CourseOverGround is { } vtgCog)
                    {
                        _cog = (vtgCog, now);
                    }

                    if (vtg.SpeedOverGround is { } vtgSog)
                    {
                        _sog = (vtgSog, now);
                    }

                    break;

                case HdtSentence { Heading: { } hdt }:
                    _hdtHeading = (hdt, now);
                    EmitHeading(now, hdt, Fresh(_rot, now), Fresh(_magVar, now));
                    break;

                case HdgSentence hdg:
                    if (hdg.Variation is { } hdgVar)
                    {
                        _magVar = (hdgVar, now);
                    }

                    var hdgTrue = hdg.TrueHeading;
                    if (hdgTrue is null && hdg.MagneticSensorHeading is { } mag && Fresh(_magVar, now) is { } knownVar)
                    {
                        hdgTrue = NmeaAngles.Normalise(mag + (hdg.Deviation ?? Angle.Zero) + knownVar);
                    }

                    if (hdgTrue is { } computedTrue)
                    {
                        _hdgHeading = (computedTrue, now);
                        EmitHeading(now, computedTrue, Fresh(_rot, now), Fresh(_magVar, now));
                    }

                    break;

                case RotSentence { IsValid: true, RateOfTurnDegPerMin: { } rot }:
                    _rot = (rot, now);
                    EmitHeading(now, FreshHeading(now), rot, Fresh(_magVar, now));
                    break;

                case RmcSentence rmc:
                    if (rmc.Time is { } rmcTime)
                    {
                        _lastUtcDate = DateOnly.FromDateTime(rmcTime.UtcDateTime);
                    }

                    if (rmc.MagneticVariation is { } rmcVar)
                    {
                        _magVar = (rmcVar, now);
                    }

                    if (!rmc.IsValid || rmc.Position is not { } rmcPos)
                    {
                        SetStatus(PositionConnectionStatus.NoFix);
                        break;
                    }

                    if (rmc.CourseOverGround is { } rmcCog)
                    {
                        _cog = (rmcCog, now);
                    }

                    if (rmc.SpeedOverGround is { } rmcSog)
                    {
                        _sog = (rmcSog, now);
                    }

                    _lastRmcOrGgaAt = now;
                    EmitFix(
                        rmcPos,
                        rmc.Time ?? now,
                        now,
                        Fresh(_ggaQuality, now) ?? PositionFixQuality.Autonomous);
                    break;

                case GgaSentence gga:
                    if (!gga.IsValid || gga.Position is not { } ggaPos)
                    {
                        SetStatus(PositionConnectionStatus.NoFix);
                        break;
                    }

                    var mappedQuality = MapGgaQuality(gga.Quality);
                    _ggaQuality = (mappedQuality, now);
                    if (gga.SatellitesInUse is { } sats)
                    {
                        _satellites = (sats, now);
                    }

                    if (gga.Hdop is { } ggaHdop)
                    {
                        _hdop = (ggaHdop, now);
                    }

                    if (gga.Altitude is { } alt)
                    {
                        _altitude = (alt, now);
                    }

                    _lastRmcOrGgaAt = now;
                    EmitFix(ggaPos, ResolveTimestamp(gga.TimeOfDay, now), now, mappedQuality);
                    break;

                case GllSentence gll:
                    if (!gll.IsValid || gll.Position is not { } gllPos)
                    {
                        if (_lastRmcOrGgaAt is null || now - _lastRmcOrGgaAt.Value > _auxTtl)
                        {
                            SetStatus(PositionConnectionStatus.NoFix);
                        }

                        break;
                    }

                    // Prefer RMC/GGA when active; use GLL when neither has arrived recently.
                    if (_lastRmcOrGgaAt is null || now - _lastRmcOrGgaAt.Value > _auxTtl)
                    {
                        EmitFix(
                            gllPos,
                            ResolveTimestamp(gll.TimeOfDay, now),
                            now,
                            Fresh(_ggaQuality, now) ?? PositionFixQuality.Autonomous);
                    }

                    break;
            }
        }

        private void EmitFix(GeoPosition pos, DateTimeOffset fixTime, DateTimeOffset receivedAt, PositionFixQuality quality)
        {
            SetStatus(PositionConnectionStatus.Connected);
            var fix = new PositionFix
            {
                Latitude = pos.Latitude,
                Longitude = pos.Longitude,
                Timestamp = fixTime,
                ReceivedAt = receivedAt,
                CourseOverGround = Fresh(_cog, receivedAt),
                SpeedOverGround = Fresh(_sog, receivedAt),
                Heading = FreshHeading(receivedAt),
                RateOfTurnDegPerMin = Fresh(_rot, receivedAt),
                MagneticVariation = Fresh(_magVar, receivedAt),
                Quality = quality,
                HorizontalAccuracy = Fresh(_horizontalAccuracy, receivedAt),
                Altitude = Fresh(_altitude, receivedAt),
                VerticalAccuracy = Fresh(_verticalAccuracy, receivedAt),
                Hdop = Fresh(_hdop, receivedAt),
                SatellitesInUse = Fresh(_satellites, receivedAt),
            };

            FixReceived?.Invoke(this, fix);
        }

        private void EmitHeading(DateTimeOffset now, Angle? heading, double? rot, Angle? magVar)
        {
            if (heading is null && rot is null)
            {
                return;
            }

            HeadingReceived?.Invoke(this, new HeadingReading
            {
                Timestamp = now,
                ReceivedAt = now,
                Heading = heading,
                RateOfTurnDegPerMin = rot,
                MagneticVariation = magVar,
            });
        }

        private DateTimeOffset ResolveTimestamp(TimeSpan? timeOfDay, DateTimeOffset fallback)
        {
            if (timeOfDay is not { } tod)
            {
                return fallback;
            }

            var date = _lastUtcDate ?? DateOnly.FromDateTime(fallback.UtcDateTime);
            return new DateTimeOffset(date.Year, date.Month, date.Day, 0, 0, 0, TimeSpan.Zero) + tod;
        }

        private Angle? FreshHeading(DateTimeOffset now) =>
            Fresh(_hdtHeading, now) ?? Fresh(_hdgHeading, now);

        private T? Fresh<T>((T Value, DateTimeOffset At)? sample, DateTimeOffset now) where T : struct =>
            sample is { } s && now - s.At <= _auxTtl ? s.Value : null;

        private static PositionFixQuality MapGgaQuality(GgaFixQuality quality) => quality switch
        {
            GgaFixQuality.Invalid => PositionFixQuality.NoFix,
            GgaFixQuality.Gps or GgaFixQuality.Pps => PositionFixQuality.Autonomous,
            GgaFixQuality.DifferentialGps => PositionFixQuality.Differential,
            GgaFixQuality.RealTimeKinematic => PositionFixQuality.RtkFixed,
            GgaFixQuality.FloatRtk => PositionFixQuality.RtkFloat,
            GgaFixQuality.Estimated => PositionFixQuality.DeadReckoned,
            GgaFixQuality.Simulation => PositionFixQuality.Simulated,
            _ => PositionFixQuality.Unknown,
        };

        private void OnConnectionChanged(NmeaConnectionChange change)
        {
            if (change.IsOpen)
            {
                if (_connectionStatus.State is not (PositionConnectionState.Connected or PositionConnectionState.NoFix))
                {
                    SetStatus(PositionConnectionStatus.AcquiringFix);
                }
            }
            else
            {
                SetStatus(new PositionConnectionStatus
                {
                    State = PositionConnectionState.WaitingToRetry,
                    Error = change.Error?.Detail ?? change.Error?.Message,
                    Failure = change.Error,
                    RetryAt = change.RetryAfter is { } wait ? _timeProvider.GetRealTime().GetUtcNow() + wait : null,
                });
            }
        }

        private void SetStatus(PositionConnectionStatus status)
        {
            if (_connectionStatus == status)
            {
                return;
            }

            _connectionStatus = status;
            ConnectionStatusChanged?.Invoke(this, EventArgs.Empty);
        }

        public async ValueTask DisposeAsync()
        {
            Task? pumpTask;
            lock (_startLock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                pumpTask = _pumpTask;
            }

            await _cts.CancelAsync().ConfigureAwait(false);
            try
            {
                if (pumpTask is not null)
                {
                    await pumpTask.ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown.
            }

            _cts.Dispose();
        }
    }
}
