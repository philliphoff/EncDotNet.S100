using EncDotNet.S100.Core;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Timing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>
/// Built-in <see cref="IAisMessageSource"/> that reads NMEA 0183 encapsulated
/// AIS sentences (<c>!AIVDM</c> / <c>!AIVDO</c>) from any
/// <see cref="INmeaLineSource"/> (local UDP/TCP receiver, multiplexer, or
/// recorded NMEA replay file).
/// </summary>
public sealed class NmeaAisMessageSource : IAisMessageSource
{
    private readonly INmeaLineSource _lineSource;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NmeaAisMessageSource> _logger;
    private readonly TimeSpan _retryDelay;

    /// <summary>Creates an NMEA AIS message source.</summary>
    /// <param name="lineSource">The NMEA 0183 line input.</param>
    /// <param name="displayName">Optional display name; defaults to <c>"NMEA AIS ({lineSource.Description})"</c>.</param>
    /// <param name="timeProvider">Clock for stamping receive timestamps and retries.</param>
    /// <param name="loggerFactory">Optional logger factory.</param>
    /// <param name="retryDelay">Delay before re-opening the line source after a transient read failure.</param>
    public NmeaAisMessageSource(
        INmeaLineSource lineSource,
        string? displayName = null,
        TimeProvider? timeProvider = null,
        ILoggerFactory? loggerFactory = null,
        TimeSpan? retryDelay = null)
    {
        ArgumentNullException.ThrowIfNull(lineSource);
        _lineSource = lineSource;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<NmeaAisMessageSource>();
        _retryDelay = retryDelay ?? TimeSpan.FromSeconds(5);

        Metadata = new AisSourceMetadata
        {
            DisplayName = string.IsNullOrWhiteSpace(displayName)
                ? $"NMEA AIS ({lineSource.Description})"
                : displayName,
            Kind = lineSource.IsLive ? DynamicSourceKind.Live : DynamicSourceKind.Replayed,
            Description = $"Live or replayed NMEA 0183 !AIVDM/!AIVDO stream from {lineSource.Description}.",
        };
    }

    /// <inheritdoc />
    public AisSourceMetadata Metadata { get; }

    /// <inheritdoc />
    public IAisSubscription Subscribe(AisSubscriptionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new NmeaAisSubscription(_lineSource, request, _timeProvider, _logger, _retryDelay);
    }

    private sealed class NmeaAisSubscription : IAisSubscription
    {
        private readonly INmeaLineSource _lineSource;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger _logger;
        private readonly TimeSpan _retryDelay;
        private readonly Lock _filterLock = new();
        private readonly CancellationTokenSource _cts = new();
        private Task? _pumpTask;
        private bool _disposed;
        private AisSubscriptionRequest _activeRequest;
        private volatile AisConnectionStatus _connectionStatus = AisConnectionStatus.Connecting;

        public NmeaAisSubscription(
            INmeaLineSource lineSource,
            AisSubscriptionRequest request,
            TimeProvider timeProvider,
            ILogger logger,
            TimeSpan retryDelay)
        {
            _lineSource = lineSource;
            _activeRequest = request;
            _timeProvider = timeProvider;
            _logger = logger;
            _retryDelay = retryDelay;
        }

        public void Start()
        {
            lock (_filterLock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _pumpTask ??= Task.Run(() => PumpLoopAsync(_cts.Token));
            }
        }

        public AisSubscriptionRequest ActiveRequest
        {
            get
            {
                lock (_filterLock)
                {
                    return _activeRequest;
                }
            }
        }

        public AisConnectionStatus ConnectionStatus => _connectionStatus;

        public event EventHandler? ConnectionStatusChanged;
        public event EventHandler<AisPositionReport>? PositionReportReceived;
        public event EventHandler<AisStaticVoyageData>? StaticVoyageDataReceived;
        public event EventHandler<AisTargetLost>? TargetLost
        {
            add { }
            remove { }
        }

        public bool TryUpdateAreas(IReadOnlyList<BoundingBox>? areas)
        {
            lock (_filterLock)
            {
                _activeRequest = _activeRequest with { Areas = areas };
            }

            return true;
        }

        private async Task PumpLoopAsync(CancellationToken ct)
        {
            var decoder = new NmeaAisDecoder();
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    // An input that reports its connection opens before its first line.
                    var lines = _lineSource is INmeaConnectionSource connection
                        ? connection.ReadLinesAsync(OnConnectionChanged, ct)
                        : _lineSource.ReadLinesAsync(ct);
                    await foreach (var line in lines.ConfigureAwait(false))
                    {
                        SetStatus(AisConnectionStatus.Connected);
                        var now = _timeProvider.GetUtcNow();
                        if (!decoder.TryFeedLine(line, now, out var decoded) || decoded is null)
                        {
                            continue;
                        }

                        var req = ActiveRequest;
                        if (req.Mmsis is { Count: > 0 } mmsiFilter && !mmsiFilter.Contains(decoded.Mmsi))
                        {
                            continue;
                        }

                        switch (decoded)
                        {
                            case AisPositionReport pos:
                                if (!req.Include.HasFlag(AisMessageKinds.PositionReports))
                                {
                                    break;
                                }

                                if (!req.Covers(pos.Latitude, pos.Longitude))
                                {
                                    break;
                                }

                                PositionReportReceived?.Invoke(this, pos);
                                break;

                            case AisStaticVoyageData staticData:
                                if (!req.Include.HasFlag(AisMessageKinds.StaticVoyageData))
                                {
                                    break;
                                }

                                StaticVoyageDataReceived?.Invoke(this, staticData);
                                break;
                        }
                    }

                    // Normal EOF (for example a one-shot test or replay stream).
                    if (!ct.IsCancellationRequested)
                    {
                        SetStatus(new AisConnectionStatus { State = AisConnectionState.Stopped });
                    }

                    break;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _logger.LogWarning(ex, "NMEA AIS input {Description} failed; retrying in {Delay}.", _lineSource.Description, _retryDelay);
                    SetStatus(new AisConnectionStatus
                    {
                        State = AisConnectionState.WaitingToRetry,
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

        private void OnConnectionChanged(NmeaConnectionChange change) =>
            SetStatus(change.IsOpen
                ? AisConnectionStatus.Connected
                : new AisConnectionStatus
                {
                    State = AisConnectionState.WaitingToRetry,
                    Error = change.Error?.Detail ?? change.Error?.Message,
                    Failure = change.Error,
                    RetryAt = change.RetryAfter is { } wait ? _timeProvider.GetRealTime().GetUtcNow() + wait : null,
                });

        private void SetStatus(AisConnectionStatus status)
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
            lock (_filterLock)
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
