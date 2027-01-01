using EncDotNet.S100.Core;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Timing;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo;

/// <summary>
/// One running subscription to aisstream.io, or another service
/// that speaks its protocol. Owns a transport, a background receive
/// loop, and a reconnect controller.
/// </summary>
internal sealed class AisStreamIoSubscription : IAisSubscription
{
    private readonly AisStreamIoOptions _options;
    private readonly Func<IWebSocketTextTransport> _transportFactory;
    private readonly string _service;
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _stateLock = new();

    private static readonly IReadOnlyDictionary<string, string> NoHeaders = new Dictionary<string, string>();

    private AisSubscriptionRequest _activeRequest;
    private IWebSocketTextTransport? _transport;
    private Task? _loop;
    private bool _disposed;
    // Completed when the filter (areas or MMSIs) changes, so it's resent without waiting for a message.
    private TaskCompletionSource _filterChanged = NewSignal();
    private volatile AisConnectionStatus _connectionStatus = AisConnectionStatus.Connecting;
    private string? _serverError;
    private bool _receivedMessage;

    public AisStreamIoSubscription(
        AisStreamIoOptions options,
        Func<IWebSocketTextTransport> transportFactory,
        string service,
        AisSubscriptionRequest initialRequest,
        TimeProvider timeProvider,
        ILogger logger)
    {
        _timeProvider = timeProvider;
        _options = options;
        _transportFactory = transportFactory;
        _service = service;
        _logger = logger;
        _activeRequest = initialRequest;
    }

    public AisSubscriptionRequest ActiveRequest
    {
        get { lock (_stateLock) return _activeRequest; }
    }

    public AisConnectionStatus ConnectionStatus => _connectionStatus;

    public event EventHandler? ConnectionStatusChanged;
    public event EventHandler<AisPositionReport>? PositionReportReceived;
    public event EventHandler<AisStaticVoyageData>? StaticVoyageDataReceived;
    public event EventHandler<AisTargetLost>? TargetLost;

    /// <summary>
    /// aisstream.io maps swap-and-replace cleanly to in-place
    /// updates — we always return <see langword="true"/>. The
    /// receive loop resends the subscribe frame at once, even while the
    /// old areas are quiet.
    /// </summary>
    public bool TryUpdateAreas(IReadOnlyList<BoundingBox>? areas)
    {
        lock (_stateLock)
        {
            _activeRequest = _activeRequest with { Areas = areas };
            _filterChanged.TrySetResult();
        }
        return true;
    }

    /// <summary>
    /// Replaces <see cref="AisSubscriptionRequest.Mmsis"/> in place and signals
    /// the receive loop to resend the subscribe frame immediately.
    /// </summary>
    public bool TryUpdateMmsis(IReadOnlyCollection<uint>? mmsis)
    {
        lock (_stateLock)
        {
            _activeRequest = _activeRequest with { Mmsis = mmsis is null ? null : [.. mmsis] };
            _filterChanged.TrySetResult();
        }
        return true;
    }

    public void Start()
    {
        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _loop ??= Task.Run(() => RunLoopAsync(_cts.Token));
        }
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        var backoff = _options.InitialReconnectBackoff;

        while (!cancellationToken.IsCancellationRequested)
        {
            Exception? error = null;
            _serverError = null;
            _receivedMessage = false;
            // Why the last try failed stays known until one works.
            SetStatus(_connectionStatus with { State = AisConnectionState.Connecting, RetryAt = null });
            try
            {
                var transport = _transportFactory();
                lock (_stateLock) _transport = transport;
                try
                {
                    await transport.ConnectWithTimeoutAsync(
                        _options.Endpoint, NoHeaders, _options.ConnectTimeout, _timeProvider.GetRealTime(), cancellationToken).ConfigureAwait(false);

                    // Sends the current filter, so a reconnect restores the areas and MMSIs.
                    await SendSubscribeAsync(transport, cancellationToken).ConfigureAwait(false);
                    // A refused key connects and is then closed, so only a message proves it works again.
                    if (!_connectionStatus.IsAuthenticationFailure)
                        SetStatus(AisConnectionStatus.Connected);
                    // The API key travels in the subscribe frame, never the URI.
                    _logger.LogInformation("Connected to {Service} at {Endpoint}.", _service, _options.Endpoint);

                    await ReceiveUntilDoneAsync(transport, cancellationToken).ConfigureAwait(false);
                    if (!cancellationToken.IsCancellationRequested)
                    {
                        _logger.LogInformation("{Service} closed the connection; reconnecting after {Backoff}.", _service, backoff);
                    }
                }
                finally
                {
                    lock (_stateLock) _transport = null;
                    await transport.DisposeAsync().ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (TimeoutException ex)
            {
                // A connect or idle timeout: say which, without a stack trace.
                error = ex;
                _logger.LogWarning("{Service} timed out: {Cause} Reconnecting after {Backoff}.", _service, ex.Message, backoff);
            }
            catch (Exception ex)
            {
                error = ex;
                _logger.LogWarning(ex, "{Service} transport error; reconnecting after {Backoff}.", _service, backoff);
            }

            // Connecting isn't proof of service: a refused key connects and is then closed.
            if (_receivedMessage)
                backoff = _options.InitialReconnectBackoff;

            var isRefused = _serverError?.Contains("key", StringComparison.OrdinalIgnoreCase) == true;
            SetStatus(new AisConnectionStatus
            {
                State = AisConnectionState.WaitingToRetry,
                Error = _serverError ?? error?.Message,
                Failure = _serverError is { } reported
                    ? new CodedError(isRefused ? ConnectionErrors.KeyRefused : ConnectionErrors.ReportedBySource).WithDetail(reported)
                    : error is null ? null : ConnectionErrors.From(error, _options.Endpoint.AbsoluteUri),
                IsAuthenticationFailure = isRefused,
                RetryAt = _timeProvider.GetRealTime().GetUtcNow() + backoff,
            });
            try
            {
                await Task.Delay(backoff, _timeProvider.GetRealTime(), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }

            backoff = TimeSpan.FromMilliseconds(
                Math.Min(backoff.TotalMilliseconds * 2, _options.MaxReconnectBackoff.TotalMilliseconds));
        }
    }

    private async Task SendSubscribeAsync(IWebSocketTextTransport transport, CancellationToken cancellationToken)
    {
        AisSubscriptionRequest snapshot;
        lock (_stateLock) snapshot = _activeRequest;

        var frame = AisStreamIoJson.BuildSubscribeFrame(_options.ApiKey, snapshot);
        using var timeoutCts = new CancellationTokenSource(_options.SubscribeDeadline, _timeProvider.GetRealTime());
        using var deadlineCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        await transport.SendTextAsync(frame, deadlineCts.Token).ConfigureAwait(false);

        if (_logger.IsEnabled(LogLevel.Debug))
        {
            _logger.LogDebug("{Service} subscribe sent: {Frame}", _service, AisStreamIoJson.RedactApiKey(frame, _options.ApiKey));
        }
    }

    private async Task ReceiveUntilDoneAsync(IWebSocketTextTransport transport, CancellationToken cancellationToken)
    {
        Task<string?>? receive = null;
        // Started before the first receive, so it covers the whole connection.
        using var watchdog = _options.IdleTimeout is { } idleTimeout ? new ReceiveIdleWatchdog(idleTimeout, _timeProvider.GetRealTime()) : null;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                Task filterChanged;
                lock (_stateLock) filterChanged = _filterChanged.Task;

                receive ??= transport.ReceiveTextAsync(cancellationToken);
                var idle = watchdog?.Expired ?? Never;
                await Task.WhenAny(filterChanged, receive, idle).ConfigureAwait(false);
                if (filterChanged.IsCompleted)
                {
                    lock (_stateLock) _filterChanged = NewSignal();
                    await SendSubscribeAsync(transport, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (receive.IsCompleted)
                {
                    var frame = await receive.ConfigureAwait(false);
                    receive = null;
                    if (frame is null) return; // peer closed
                    watchdog?.FrameReceived();
                    DispatchFrame(frame);
                    continue;
                }

                if (watchdog is not null && idle.IsCompleted)
                {
                    // Pinned vessels may rightly stay quiet; the socket's keep-alive covers those.
                    if (ActiveRequest.Mmsis is { Count: > 0 })
                    {
                        watchdog.Restart();
                        continue;
                    }

                    throw new TimeoutException($"Received nothing for {watchdog.Timeout.TotalSeconds:0.###} s.");
                }
            }
        }
        finally
        {
            // A receive left behind by a failed send fails when the transport closes; that's expected.
            _ = receive?.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    // Stands in for the watchdog when there's no idle timeout.
    private static readonly Task Never = new TaskCompletionSource().Task;

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private void SetStatus(AisConnectionStatus status)
    {
        if (_connectionStatus == status)
            return;
        _connectionStatus = status;
        ConnectionStatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void DispatchFrame(string frame)
    {
        if (AisStreamIoJson.ReadError(frame) is { } error)
        {
            _serverError = AisStreamIoJson.RedactApiKey(error, _options.ApiKey);
            _logger.LogWarning("{Service} reported an error: {Error}", _service, _serverError);
            return;
        }

        _receivedMessage = true;
        if (_connectionStatus.IsAuthenticationFailure)
            SetStatus(AisConnectionStatus.Connected);
        var message = AisStreamIoJson.ParseInbound(frame);
        switch (message)
        {
            case AisPositionReport pr:
                if (PassesFilter(pr.Mmsi))
                {
                    PositionReportReceived?.Invoke(this, pr);
                }
                break;
            case AisStaticVoyageData sd:
                if (PassesFilter(sd.Mmsi))
                {
                    StaticVoyageDataReceived?.Invoke(this, sd);
                }
                break;
            default:
                _logger.LogTrace("Ignoring inbound {Service} frame ({Length} bytes).", _service, frame.Length);
                break;
        }
        _ = TargetLost; // suppress unused-event warning; populated only by future drivers.
    }

    private bool PassesFilter(uint mmsi)
    {
        AisSubscriptionRequest active;
        lock (_stateLock) active = _activeRequest;
        if (active.Mmsis is { Count: > 0 } mmsis && !mmsis.Contains(mmsi)) return false;
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        Task? loop;
        lock (_stateLock)
        {
            if (_disposed) return;
            _disposed = true;
            loop = _loop;
        }
        _cts.Cancel();
        try
        {
            if (loop is not null) await loop.ConfigureAwait(false);
        }
        catch (OperationCanceledException) { /* normal shutdown */ }
        IWebSocketTextTransport? transport;
        lock (_stateLock)
        {
            transport = _transport;
            _transport = null;
        }
        if (transport is not null)
        {
            await transport.DisposeAsync().ConfigureAwait(false);
        }
        _logger.LogInformation("Disconnected from {Service}.", _service);
        _cts.Dispose();
    }
}
