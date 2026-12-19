using System.Runtime.CompilerServices;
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

/// <summary>The status and reconnection shared by the built-in sources.</summary>
internal abstract class ReconnectingSonarSubscription(
    string description,
    bool reconnects,
    SonarReconnectOptions options,
    TimeProvider timeProvider,
    ILogger logger) : ISonarSubscription
{
    private readonly Lock _gate = new();
    private SonarConnectionState _state;
    private string? _error;
    private long _received;
    private long _rejected;
    private int _reading;

    public event EventHandler? StatusChanged;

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
                var error = "The connection was closed.";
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
                        catch (Exception ex) when (reconnects && !cancellationToken.IsCancellationRequested)
                        {
                            error = ex.Message;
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
                await Task.Delay(delay, timeProvider, cancellationToken).ConfigureAwait(false);
                delay = delay * 2 < options.MaximumReconnectDelay ? delay * 2 : options.MaximumReconnectDelay;
            }
        }
        finally
        {
            SetState(SonarConnectionState.Stopped, null);
            Volatile.Write(ref _reading, 0);
        }
    }

    /// <summary>Opens the input once and reads it, with the pings of each message.</summary>
    protected abstract IAsyncEnumerable<IReadOnlyList<DecodedSonarPing>> ReadMessagesAsync(CancellationToken cancellationToken);

    protected void CountMessage(bool understood)
    {
        Interlocked.Increment(ref _received);
        if (!understood && Interlocked.Increment(ref _rejected) == 1)
        {
            logger.LogWarning("Sonar input {Input} sent a message that can't be decoded.", description);
        }
    }

    protected void SetState(SonarConnectionState state, string? error)
    {
        lock (_gate)
        {
            if (_state == state && _error == error)
            {
                return;
            }

            _state = state;
            _error = error;
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
    }
}
