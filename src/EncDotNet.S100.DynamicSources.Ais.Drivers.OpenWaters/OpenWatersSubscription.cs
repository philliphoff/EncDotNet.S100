using EncDotNet.S100.Core;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Timing;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters;

/// <summary>
/// One running Open Waters subscription: a transport, a background receive
/// loop that reconnects with backoff, and an NMEA decoder for the sentences
/// each event carries.
/// </summary>
internal sealed class OpenWatersSubscription : IAisSubscription
{
    private readonly OpenWatersOptions _options;
    private readonly Func<IWebSocketTextTransport> _transportFactory;
    private readonly IReadOnlyDictionary<string, string> _headers;
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _stateLock = new();
    // Multi-part messages may in principle span events, so one decoder serves the subscription.
    private readonly NmeaAisDecoder _decoder = new();

    private AisSubscriptionRequest _activeRequest;
    private OpenWatersLimits _limits = OpenWatersLimits.None;
    private IWebSocketTextTransport? _transport;
    private Task? _loop;
    private bool _disposed;
    // Completed when the areas change, so they're sent without waiting for a message.
    private TaskCompletionSource _areasChanged = NewSignal();
    private volatile AisConnectionStatus _connectionStatus = AisConnectionStatus.Connecting;
    private string? _serverError;
    private bool _receivedMessage;

    public OpenWatersSubscription(
        OpenWatersOptions options,
        Func<IWebSocketTextTransport> transportFactory,
        AisSubscriptionRequest initialRequest,
        TimeProvider timeProvider,
        ILogger logger)
    {
        _timeProvider = timeProvider;
        _options = options;
        _transportFactory = transportFactory;
        _logger = logger;
        _activeRequest = initialRequest;
        _headers = string.IsNullOrEmpty(options.Token)
            ? new Dictionary<string, string>()
            : new Dictionary<string, string> { ["Authorization"] = "Bearer " + options.Token };
    }

    public AisSubscriptionRequest ActiveRequest
    {
        get { lock (_stateLock) return _activeRequest; }
    }

    public AisConnectionStatus ConnectionStatus => _connectionStatus;

    public event EventHandler? ConnectionStatusChanged;
    public event EventHandler<AisPositionReport>? PositionReportReceived;
    public event EventHandler<AisStaticVoyageData>? StaticVoyageDataReceived;

    // The service doesn't say when a vessel is gone; the feature source ages targets out.
    public event EventHandler<AisTargetLost>? TargetLost
    {
        add { }
        remove { }
    }

    /// <summary>
    /// A new subscribe frame replaces the last on the same connection, so the
    /// areas always change in place; the receive loop sends it at once.
    /// </summary>
    public bool TryUpdateAreas(IReadOnlyList<BoundingBox>? areas)
    {
        lock (_stateLock)
        {
            _activeRequest = _activeRequest with { Areas = areas };
            _areasChanged.TrySetResult();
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
                        _options.Endpoint, _headers, _options.ConnectTimeout, _timeProvider.GetRealTime(), cancellationToken).ConfigureAwait(false);
                    _logger.LogInformation("Connected to Open Waters at {Endpoint}.", _options.Endpoint);
                    await ReceiveUntilDoneAsync(transport, cancellationToken).ConfigureAwait(false);
                    if (!cancellationToken.IsCancellationRequested)
                    {
                        _logger.LogInformation("Open Waters closed the connection; reconnecting after {Backoff}.", backoff);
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
                _logger.LogWarning("Open Waters timed out: {Cause} Reconnecting after {Backoff}.", ex.Message, backoff);
            }
            catch (Exception ex)
            {
                error = ex;
                _logger.LogWarning(ex, "Open Waters transport error; reconnecting after {Backoff}.", backoff);
            }

            // Connecting isn't proof of service: a refused token connects and is then closed.
            if (_receivedMessage)
                backoff = _options.InitialReconnectBackoff;

            var isRefused = IsAuthenticationError(_serverError);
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

    /// <summary>Whether the service's error is about the token, so retrying won't help until it changes.</summary>
    internal static bool IsAuthenticationError(string? error) =>
        error is not null
        && (error.Contains("token", StringComparison.OrdinalIgnoreCase) || error.Contains("key", StringComparison.OrdinalIgnoreCase))
        && !error.Contains("not allowed", StringComparison.OrdinalIgnoreCase);

    private async Task ReceiveUntilDoneAsync(IWebSocketTextTransport transport, CancellationToken cancellationToken)
    {
        Task<string?>? receive = null;
        // Started before the first receive, so it covers the whole connection.
        using var watchdog = _options.IdleTimeout is { } idleTimeout ? new ReceiveIdleWatchdog(idleTimeout, _timeProvider.GetRealTime()) : null;
        try
        {
            // The service greets each connection with its limits; fit the first subscribe to them.
            receive = transport.ReceiveTextAsync(cancellationToken);
            using (var welcomeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                var timeout = Task.Delay(_options.WelcomeTimeout, _timeProvider.GetRealTime(), welcomeCts.Token);
                await Task.WhenAny(receive, timeout).ConfigureAwait(false);
                await welcomeCts.CancelAsync().ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (receive.IsCompleted)
            {
                var first = await receive.ConfigureAwait(false);
                receive = null;
                if (first is null || !Dispatch(first))
                    return;
                watchdog?.FrameReceived();
            }

            await SendSubscribeAsync(transport, cancellationToken).ConfigureAwait(false);
            // A refused token connects and is then closed, so only a message proves it works again.
            if (!_connectionStatus.IsAuthenticationFailure)
                SetStatus(AisConnectionStatus.Connected);

            while (!cancellationToken.IsCancellationRequested)
            {
                Task areasChanged;
                lock (_stateLock) areasChanged = _areasChanged.Task;

                receive ??= transport.ReceiveTextAsync(cancellationToken);
                var idle = watchdog?.Expired ?? Never;
                await Task.WhenAny(areasChanged, receive, idle).ConfigureAwait(false);
                if (areasChanged.IsCompleted)
                {
                    lock (_stateLock) _areasChanged = NewSignal();
                    await SendSubscribeAsync(transport, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (receive.IsCompleted)
                {
                    var frame = await receive.ConfigureAwait(false);
                    receive = null;
                    if (frame is null || !Dispatch(frame))
                        return;
                    watchdog?.FrameReceived();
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

    private async Task SendSubscribeAsync(IWebSocketTextTransport transport, CancellationToken cancellationToken)
    {
        string frame;
        lock (_stateLock)
        {
            frame = OpenWatersJson.BuildSubscribeFrame(_activeRequest, _limits, _options.Snapshot);
        }

        await transport.SendTextAsync(frame, cancellationToken).ConfigureAwait(false);
        _logger.LogDebug("Open Waters subscribe sent: {Frame}", frame);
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

    /// <summary>Handles one frame; <see langword="false"/> for an error, which ends the connection.</summary>
    private bool Dispatch(string text)
    {
        switch (OpenWatersJson.ParseFrame(text))
        {
            case OpenWatersError error:
                _serverError = error.Message;
                _logger.LogWarning("Open Waters reported an error: {Error}", error.Message);
                return false;

            case OpenWatersWelcome welcome:
                lock (_stateLock) _limits = welcome.Limits;
                _logger.LogInformation(
                    "Open Waters welcomed a {Role} connection: area up to {Area} square degrees.",
                    welcome.Role ?? "unknown",
                    welcome.Limits.Area?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "any");
                return true;

            case OpenWatersEvent message:
                _receivedMessage = true;
                if (_connectionStatus.IsAuthenticationFailure)
                    SetStatus(AisConnectionStatus.Connected);
                foreach (var sentence in message.Sentences)
                {
                    if (_decoder.TryFeedLine(sentence, message.Time, out var decoded) && decoded is not null)
                        Raise(decoded);
                }

                return true;

            default:
                _logger.LogTrace("Ignoring an Open Waters frame ({Length} characters).", text.Length);
                return true;
        }
    }

    private void Raise(AisMessage message)
    {
        AisSubscriptionRequest request;
        lock (_stateLock) request = _activeRequest;
        if (request.Mmsis is { Count: > 0 } mmsis && !mmsis.Contains(message.Mmsi))
            return;

        // !AIVDO is the reporting station's own vessel, not this one's.
        switch (message with { IsOwnVessel = false })
        {
            case AisPositionReport position when request.Include.HasFlag(AisMessageKinds.PositionReports):
                PositionReportReceived?.Invoke(this, position);
                break;
            case AisStaticVoyageData data when request.Include.HasFlag(AisMessageKinds.StaticVoyageData):
                StaticVoyageDataReceived?.Invoke(this, data);
                break;
        }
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
        await _cts.CancelAsync().ConfigureAwait(false);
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

        _logger.LogInformation("Disconnected from Open Waters.");
        _cts.Dispose();
    }
}
