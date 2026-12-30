using System.Threading.Channels;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Alerts.V1;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Timing;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Addins.Alerts;

/// <summary>
/// The alerts of an <c>alerts.provider.v1</c> service: an add-in in its own
/// process, or an endpoint on another computer. While started, it keeps the
/// add-in running, holds the alerts it has raised and not cleared, and sends
/// the user's acknowledgements.
/// </summary>
/// <remarks>
/// <para>
/// When the call fails or the add-in ends it, every alert is cleared, since
/// nothing will clear them any more, and the feed tries again after a wait
/// that grows from <see cref="AddinAlertFeedOptions.FirstRetryDelay"/> to
/// <see cref="AddinAlertFeedOptions.MaxRetryDelay"/>.
/// </para>
/// <para>
/// An alert without an id, a severity or a title, or with an id, title or
/// text that's too long, or a position that isn't one, is refused and
/// logged, and so is a new alert once
/// <see cref="AddinAlertFeedOptions.MaxAlerts"/> are raised.
/// </para>
/// <para>
/// <see cref="Changed"/> is raised on a background thread. Every member is
/// safe to call from any thread.
/// </para>
/// </remarks>
public sealed class AddinAlertFeed : IAsyncDisposable
{
    /// <summary>The longest alert id.</summary>
    public const int MaxIdLength = 128;

    /// <summary>The longest alert title.</summary>
    public const int MaxTitleLength = 120;

    /// <summary>The longest alert text.</summary>
    public const int MaxTextLength = 1000;

    private readonly Func<Connection> _createConnection;
    private readonly TimeProvider _time;
    private readonly AddinAlertFeedOptions _options;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, AddinAlert> _alerts = new(StringComparer.Ordinal);
    private Channel<string>? _acknowledgements;
    private CancellationTokenSource? _stop;
    private Task? _run;
    private AddinAlertFeedState _state;
    private string? _error;

    private AddinAlertFeed(Func<Connection> createConnection, string displayName, TimeProvider timeProvider, AddinAlertFeedOptions? options, ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _createConnection = createConnection;
        DisplayName = displayName;
        _time = timeProvider;
        _options = options ?? new AddinAlertFeedOptions();
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Raised on a background thread when <see cref="State"/>, <see cref="Error"/> or <see cref="Alerts"/> change.</summary>
    public event EventHandler? Changed;

    /// <summary>The name the feed's messages use: the add-in's id or the address.</summary>
    public string DisplayName { get; }

    /// <summary>What the feed is doing.</summary>
    public AddinAlertFeedState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    /// <summary>Why it's <see cref="AddinAlertFeedState.Waiting"/>, or <see langword="null"/>.</summary>
    public string? Error
    {
        get
        {
            lock (_gate)
            {
                return _error;
            }
        }
    }

    /// <summary>The alerts raised and not cleared, in the order they were first raised.</summary>
    public IReadOnlyList<AddinAlert> Alerts
    {
        get
        {
            lock (_gate)
            {
                return [.. _alerts.Values];
            }
        }
    }

    /// <summary>
    /// A local add-in. Its process is started when the feed starts, if the user
    /// has allowed it, and can be shared with its other capabilities.
    /// </summary>
    /// <param name="addins">The add-ins.</param>
    /// <param name="addinId">The add-in's id.</param>
    /// <param name="resolveConfig">Gives the options to send, from the add-in's manifest. Called at each connection.</param>
    /// <param name="timeProvider">The clock the waits run on.</param>
    /// <param name="options">The waits and limits; <see langword="null"/> for the defaults.</param>
    /// <param name="logger">Receives failures and refused alerts.</param>
    /// <returns>The feed, not started.</returns>
    public static AddinAlertFeed ForAddin(
        AddinHostManager addins,
        string addinId,
        Func<AddinManifestFile, IReadOnlyDictionary<string, string>> resolveConfig,
        TimeProvider timeProvider,
        AddinAlertFeedOptions? options = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(addins);
        ArgumentException.ThrowIfNullOrWhiteSpace(addinId);
        ArgumentNullException.ThrowIfNull(resolveConfig);
        return new AddinAlertFeed(() => new AddinConnection(addins, addinId, resolveConfig), addinId, timeProvider, options, logger);
    }

    /// <summary>A service at an address.</summary>
    /// <param name="address">An address that <see cref="AddinChannelFactory.IsAllowedRemoteAddress"/> accepts.</param>
    /// <param name="config">The options to send, with any secrets resolved.</param>
    /// <param name="timeProvider">The clock the waits run on.</param>
    /// <param name="options">The waits and limits; <see langword="null"/> for the defaults.</param>
    /// <param name="logger">Receives failures and refused alerts.</param>
    /// <returns>The feed, not started.</returns>
    public static AddinAlertFeed ForEndpoint(
        Uri address,
        IReadOnlyDictionary<string, string> config,
        TimeProvider timeProvider,
        AddinAlertFeedOptions? options = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(config);
        if (!AddinChannelFactory.IsAllowedRemoteAddress(address))
        {
            throw new ArgumentException("The address must use https, unless it's on this computer.", nameof(address));
        }

        return new AddinAlertFeed(
            () => new ChannelConnection(() => AddinChannelFactory.CreateRemoteChannel(address), config),
            address.ToString(),
            timeProvider,
            options,
            logger);
    }

    /// <summary>A feed over channels <paramref name="createChannel"/> makes, for tests.</summary>
    internal static AddinAlertFeed ForChannel(
        Func<GrpcChannel> createChannel,
        IReadOnlyDictionary<string, string> config,
        TimeProvider timeProvider,
        AddinAlertFeedOptions? options = null) =>
        new(() => new ChannelConnection(createChannel, config), "test", timeProvider, options, null);

    /// <summary>Starts the feed: the add-in is started or connected to, and kept running until <see cref="StopAsync"/>.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_run is not null)
            {
                return;
            }

            _stop = new CancellationTokenSource();
            _state = AddinAlertFeedState.Connecting;
            _error = null;
            var token = _stop.Token;
            _run = Task.Run(() => RunAsync(token));
        }

        OnChanged();
    }

    /// <summary>Stops the feed, ends the call, releases the add-in and clears every alert.</summary>
    /// <returns>A task that completes when the feed has stopped.</returns>
    public async Task StopAsync()
    {
        Task? run;
        CancellationTokenSource? stop;
        lock (_gate)
        {
            (run, stop) = (_run, _stop);
            _run = null;
            _stop = null;
        }

        if (run is null || stop is null)
        {
            return;
        }

        await stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await run.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }

        stop.Dispose();
        lock (_gate)
        {
            _alerts.Clear();
            _state = AddinAlertFeedState.Stopped;
            _error = null;
        }

        OnChanged();
    }

    /// <summary>
    /// Acknowledges an alert: marks it and tells the add-in. Does nothing for
    /// an alert that isn't raised or is already acknowledged.
    /// </summary>
    /// <param name="alertId">The alert's id.</param>
    public void Acknowledge(string alertId)
    {
        ArgumentNullException.ThrowIfNull(alertId);
        Channel<string>? acknowledgements;
        lock (_gate)
        {
            if (!_alerts.TryGetValue(alertId, out var alert) || alert.IsAcknowledged)
            {
                return;
            }

            _alerts[alertId] = alert with { IsAcknowledged = true };
            acknowledgements = _acknowledgements;
        }

        acknowledgements?.Writer.TryWrite(alertId);
        OnChanged();
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => new(StopAsync());

    /// <summary>Reads an alert, or gives the reason it's refused.</summary>
    internal static (AddinAlert? Alert, string? Problem) Decode(Alert alert, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(alert.Id) || alert.Id.Length > MaxIdLength)
        {
            return (null, $"its id is empty or longer than {MaxIdLength} characters");
        }

        AddinAlertSeverity? severity = alert.Severity switch
        {
            AlertSeverity.Alarm => AddinAlertSeverity.Alarm,
            AlertSeverity.Warning => AddinAlertSeverity.Warning,
            AlertSeverity.Caution => AddinAlertSeverity.Caution,
            _ => null,
        };
        if (severity is not { } known)
        {
            return (null, "it has no severity");
        }

        if (string.IsNullOrWhiteSpace(alert.Title) || alert.Title.Length > MaxTitleLength)
        {
            return (null, $"its title is empty or longer than {MaxTitleLength} characters");
        }

        if (alert.Text.Length > MaxTextLength)
        {
            return (null, $"its text is longer than {MaxTextLength} characters");
        }

        GeoPosition? position = null;
        if (alert.HasLatitude || alert.HasLongitude)
        {
            if (!alert.HasLatitude || !alert.HasLongitude || !(alert.Latitude is >= -90 and <= 90) || !(alert.Longitude is >= -180 and <= 180))
            {
                return (null, "its position isn't a WGS 84 latitude and longitude");
            }

            position = new GeoPosition(alert.Latitude, alert.Longitude);
        }

        var time = alert.TimeUnixMs > 0 && alert.TimeUnixMs <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()
            ? DateTimeOffset.FromUnixTimeMilliseconds(alert.TimeUnixMs)
            : now;
        return (new AddinAlert(alert.Id, known, alert.Title.Trim(), alert.Text.Trim(), position, time), null);
    }

    private static string ErrorText(Exception exception) => exception is RpcException rpc
        ? rpc.StatusCode == StatusCode.Unimplemented ? $"It doesn't offer {AddinCapabilities.AlertsProviderV1}."
            : rpc.Status.DebugException is { } inner && rpc.StatusCode == StatusCode.Unavailable ? inner.GetBaseException().Message
            : rpc.Status.Detail is { Length: > 0 } detail ? detail : rpc.Message
        : exception.Message;

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var connection = _createConnection();
        var delay = _options.FirstRetryDelay;
        while (!cancellationToken.IsCancellationRequested)
        {
            string? failure;
            try
            {
                await ReadAsync(connection, cancellationToken).ConfigureAwait(false);
                failure = "The add-in ended the call.";
                delay = _options.FirstRetryDelay;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Cancelled && cancellationToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // Any failure is reported and retried.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                failure = ErrorText(ex);
                _logger.LogWarning(ex, "Alerts from {Feed} failed: {Error}", DisplayName, failure);
                await connection.ResetAsync().ConfigureAwait(false);
            }

            lock (_gate)
            {
                _alerts.Clear();
                _acknowledgements = null;
                _state = AddinAlertFeedState.Waiting;
                _error = failure;
            }

            OnChanged();
            try
            {
                await Task.Delay(delay, _time.GetRealTime(), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, _options.MaxRetryDelay.Ticks));
            lock (_gate)
            {
                _state = AddinAlertFeedState.Connecting;
            }

            OnChanged();
        }
    }

    private async Task ReadAsync(Connection connection, CancellationToken cancellationToken)
    {
        var (channel, config) = await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var client = new AlertsProvider.AlertsProviderClient(channel);
        using var call = client.Stream(cancellationToken: cancellationToken);
        var subscribe = new AlertsSubscribeCommand();
        foreach (var (name, value) in config)
        {
            subscribe.Config[name] = value;
        }

        await call.RequestStream.WriteAsync(new AlertsClientCommand { Subscribe = subscribe }, cancellationToken).ConfigureAwait(false);

        var acknowledgements = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
        lock (_gate)
        {
            _acknowledgements = acknowledgements;
        }

        using var stopWriting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var writer = WriteAcknowledgementsAsync(call.RequestStream, acknowledgements.Reader, stopWriting.Token);
        try
        {
            while (await call.ResponseStream.MoveNext(cancellationToken).ConfigureAwait(false))
            {
                Apply(call.ResponseStream.Current);
            }
        }
        finally
        {
            await stopWriting.CancelAsync().ConfigureAwait(false);
            try
            {
                await writer.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or RpcException or InvalidOperationException)
            {
                // The call is over.
            }
        }
    }

    private static async Task WriteAcknowledgementsAsync(IClientStreamWriter<AlertsClientCommand> stream, ChannelReader<string> acknowledgements, CancellationToken cancellationToken)
    {
        await foreach (var id in acknowledgements.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            await stream.WriteAsync(new AlertsClientCommand { Acknowledged = new AlertAcknowledgedCommand { AlertId = id } }, cancellationToken).ConfigureAwait(false);
        }
    }

    private void Apply(AlertsServerEvent message)
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            if (message.Status is { } status)
            {
                switch (status.State)
                {
                    case AlertsStreamState.Starting:
                        _state = AddinAlertFeedState.Connecting;
                        _error = null;
                        break;
                    case AlertsStreamState.Watching:
                        _state = AddinAlertFeedState.Watching;
                        _error = null;
                        break;
                    case AlertsStreamState.Error:
                        _state = AddinAlertFeedState.Waiting;
                        _error = status.Message is { Length: > 0 } text ? text : "The add-in reported an error.";
                        break;
                }
            }
            else if (_state == AddinAlertFeedState.Connecting && (message.Raised.Count > 0 || message.Cleared.Count > 0))
            {
                _state = AddinAlertFeedState.Watching;
            }

            foreach (var id in message.Cleared)
            {
                _alerts.Remove(id);
            }

            foreach (var raised in message.Raised)
            {
                var (alert, problem) = Decode(raised, now);
                if (alert is null)
                {
                    _logger.LogWarning("{Feed} raised an alert that was refused: {Problem}.", DisplayName, problem);
                    continue;
                }

                if (_alerts.TryGetValue(alert.Id, out var existing))
                {
                    // A severity that goes up (Alarm is the lowest value) needs acknowledging again.
                    _alerts[alert.Id] = alert with { IsAcknowledged = existing.IsAcknowledged && alert.Severity >= existing.Severity };
                }
                else if (_alerts.Count >= _options.MaxAlerts)
                {
                    _logger.LogWarning("{Feed} raised more than {Max} alerts; '{Id}' was refused.", DisplayName, _options.MaxAlerts, alert.Id);
                }
                else
                {
                    _alerts[alert.Id] = alert;
                }
            }
        }

        OnChanged();
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>How the feed reaches its service.</summary>
    private abstract class Connection : IAsyncDisposable
    {
        /// <summary>Gives the channel and the options to send. Called again after a failure.</summary>
        public abstract Task<(GrpcChannel Channel, IReadOnlyDictionary<string, string> Config)> OpenAsync(CancellationToken cancellationToken);

        /// <summary>Lets go of anything a failure may have broken.</summary>
        public virtual ValueTask ResetAsync() => ValueTask.CompletedTask;

        public abstract ValueTask DisposeAsync();
    }

    private sealed class ChannelConnection(Func<GrpcChannel> createChannel, IReadOnlyDictionary<string, string> config) : Connection
    {
        private GrpcChannel? _channel;

        public override Task<(GrpcChannel Channel, IReadOnlyDictionary<string, string> Config)> OpenAsync(CancellationToken cancellationToken) =>
            Task.FromResult((_channel ??= createChannel(), config));

        public override ValueTask DisposeAsync()
        {
            _channel?.Dispose();
            _channel = null;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class AddinConnection(
        AddinHostManager addins, string addinId, Func<AddinManifestFile, IReadOnlyDictionary<string, string>> resolveConfig) : Connection
    {
        private IAddinLease? _lease;

        public override async Task<(GrpcChannel Channel, IReadOnlyDictionary<string, string> Config)> OpenAsync(CancellationToken cancellationToken)
        {
            // The host starts a crashed add-in again by itself. Leasing it anew meanwhile
            // would take the process away from its other capabilities.
            if (_lease is { Host.Status: { State: OutOfProcAddinState.Restarting or OutOfProcAddinState.Starting } status })
            {
                throw new InvalidOperationException(status.Error ?? "The add-in is being started again.");
            }

            if (_lease is not { Host: { IsRunning: true, Channel: not null } })
            {
                await DisposeAsync().ConfigureAwait(false);
                _lease = await addins.AcquireAsync(addinId, AddinCapabilities.AlertsProviderV1, cancellationToken).ConfigureAwait(false);
            }

            return (_lease.Host.Channel ?? _lease.Channel, resolveConfig(_lease.ManifestFile));
        }

        public override async ValueTask DisposeAsync()
        {
            if (_lease is { } lease)
            {
                _lease = null;
                await lease.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}

/// <summary>The waits and limits of an <see cref="AddinAlertFeed"/>.</summary>
public sealed record AddinAlertFeedOptions
{
    /// <summary>The wait before trying again after a first failure.</summary>
    public TimeSpan FirstRetryDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The longest wait between tries; each failure in a row doubles the wait up to it.</summary>
    public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The most alerts a feed holds at once.</summary>
    public int MaxAlerts { get; init; } = 100;
}
