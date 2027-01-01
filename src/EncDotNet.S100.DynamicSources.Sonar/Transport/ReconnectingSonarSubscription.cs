using System.Runtime.CompilerServices;
using EncDotNet.S100.Core;
using EncDotNet.S100.Timing;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.DynamicSources.Sonar.Transport;

/// <summary>How long to wait before opening a sonar source that failed.</summary>
public sealed record SonarReconnectOptions
{
    /// <summary>The wait before the first reconnection. It doubles at each failure. Default 1 s.</summary>
    public TimeSpan ReconnectDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The longest wait between reconnections. Default 30 s.</summary>
    public TimeSpan MaximumReconnectDelay { get; init; } = TimeSpan.FromSeconds(30);

    internal void Validate(string parameterName)
    {
        if (ReconnectDelay <= TimeSpan.Zero || MaximumReconnectDelay < ReconnectDelay)
        {
            throw new ArgumentException("The reconnection delays are out of range.", parameterName);
        }
    }
}

/// <summary>The status and reconnection shared by sonar sources.</summary>
/// <param name="description">The source, for the log.</param>
/// <param name="reconnects">Whether to open the source again when it fails or ends: all but a recording.</param>
/// <param name="options">The waits between reconnections.</param>
/// <param name="timeProvider">The clock the waits run on.</param>
/// <param name="logger">Receives failures and the first rejected message.</param>
public abstract class ReconnectingSonarSubscription(
    string description,
    bool reconnects,
    SonarReconnectOptions options,
    TimeProvider timeProvider,
    ILogger logger) : ISonarSubscription
{
    private readonly Lock _gate = new();
    private SonarConnectionState _state;
    private CodedError? _error;
    private long _received;
    private long _rejected;
    private int _reading;

    /// <inheritdoc />
    public event EventHandler? StatusChanged;

    /// <inheritdoc />
    public SonarSourceStatus Status
    {
        get
        {
            lock (_gate)
            {
                return new SonarSourceStatus(_state, _error, Interlocked.Read(ref _received), Interlocked.Read(ref _rejected));
            }
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<DecodedSonarPing> ReadPingsAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _reading, 1) != 0)
        {
            throw new InvalidOperationException("The subscription is already being read.");
        }

        try
        {
            var delay = options.ReconnectDelay;
            while (true)
            {
                SetState(SonarConnectionState.Connecting, null);
                var error = new CodedError(ConnectionErrors.Failed).WithDetail("The connection was closed.");
                var batches = ReadMessagesAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);
                await using (batches.ConfigureAwait(false))
                {
                    while (true)
                    {
                        try
                        {
                            if (!await batches.MoveNextAsync().ConfigureAwait(false))
                            {
                                break;
                            }
                        }
                        catch (Exception ex) when (reconnects || cancellationToken.IsCancellationRequested)
                        {
                            // A source can have its own exception for a cancelled read; it's thrown as a cancellation below.
                            error = Describe(ex);
                            break;
                        }

                        delay = options.ReconnectDelay;
                        foreach (var ping in batches.Current)
                        {
                            yield return ping;
                        }
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (!reconnects)
                {
                    yield break;
                }

                logger.LogWarning("Sonar input {Input} failed: {Error} Retrying in {Delay}.", description, error, delay);
                SetState(SonarConnectionState.Waiting, error);
                await Task.Delay(delay, timeProvider.GetRealTime(), cancellationToken).ConfigureAwait(false);
                delay = delay * 2 < options.MaximumReconnectDelay ? delay * 2 : options.MaximumReconnectDelay;
            }
        }
        finally
        {
            await CloseAsync().ConfigureAwait(false);
            SetState(SonarConnectionState.Stopped, null);
            Volatile.Write(ref _reading, 0);
        }
    }

    /// <summary>Opens the input once and reads it, with the pings of each message.</summary>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The pings of each message; none for a message without any.</returns>
    protected abstract IAsyncEnumerable<IReadOnlyList<DecodedSonarPing>> ReadMessagesAsync(CancellationToken cancellationToken);

    /// <summary>Releases what was kept between connections. It's called once, when the reading ends.</summary>
    /// <returns>A task for the release.</returns>
    protected virtual ValueTask CloseAsync() => ValueTask.CompletedTask;

    /// <summary>What to show the user for a failure.</summary>
    /// <param name="exception">The failure.</param>
    /// <returns>The text.</returns>
    protected virtual CodedError Describe(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return ConnectionErrors.From(exception, description);
    }

    /// <summary>Counts a message in <see cref="Status"/>.</summary>
    /// <param name="understood">Whether it could be decoded.</param>
    protected void CountMessage(bool understood)
    {
        Interlocked.Increment(ref _received);
        if (!understood && Interlocked.Increment(ref _rejected) == 1)
        {
            logger.LogWarning("Sonar input {Input} sent a message that can't be decoded.", description);
        }
    }

    /// <summary>Changes the state in <see cref="Status"/>.</summary>
    /// <param name="state">The state.</param>
    /// <param name="error">Why it failed, or <c>null</c>.</param>
    protected void SetState(SonarConnectionState state, CodedError? error)
    {
        lock (_gate)
        {
            if (_state == state && Equals(_error, error))
            {
                return;
            }

            _state = state;
            _error = error;
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
    }
}
