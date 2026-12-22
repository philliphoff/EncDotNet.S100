using System.Threading.Channels;

namespace EncDotNet.S100.Addins.Sdk.Streaming;

/// <summary>
/// Queues what a provider reports, from any number of threads, and writes it
/// in batches from one writer. gRPC allows one write at a time on a response
/// stream, so every write to it goes through <see cref="RunAsync"/>.
/// </summary>
/// <typeparam name="TItem">What the provider reports, such as a position.</typeparam>
/// <typeparam name="TStatus">The provider's status.</typeparam>
/// <remarks>
/// Capability packages use it; a provider uses its session's report methods
/// instead. Only the latest status is kept: one set while another is waiting
/// replaces it.
/// </remarks>
public sealed class AddinEventQueue<TItem, TStatus>
    where TStatus : class
{
    private readonly AddinStreamOptions _options;
    private readonly TimeProvider _time = TimeProvider.System;
    private readonly Channel<TItem> _items;
    private readonly Channel<TStatus> _status;

    /// <summary>Creates a queue.</summary>
    /// <param name="options">How to batch.</param>
    /// <exception cref="ArgumentOutOfRangeException">An option is out of range.</exception>
    public AddinEventQueue(AddinStreamOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _options = options;
        _items = Channel.CreateBounded<TItem>(new BoundedChannelOptions(options.Capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
        });
        _status = Channel.CreateBounded<TStatus>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });
    }

    /// <summary>
    /// Queues a report. When the queue is full, it blocks the calling thread
    /// until there's room; in asynchronous code, use <see cref="ReportAsync"/>.
    /// </summary>
    /// <param name="item">The report.</param>
    /// <returns><c>false</c> when the queue is closed and the report was dropped.</returns>
    public bool Report(TItem item)
    {
        if (_items.Writer.TryWrite(item))
        {
            return true;
        }

        try
        {
            return ReportAsync(item, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        }
        catch (ChannelClosedException)
        {
            return false;
        }
    }

    /// <summary>Queues a report, waiting for room when the queue is full.</summary>
    /// <param name="item">The report.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns><c>false</c> when the queue is closed and the report was dropped.</returns>
    public async ValueTask<bool> ReportAsync(TItem item, CancellationToken cancellationToken = default)
    {
        while (await _items.Writer.WaitToWriteAsync(cancellationToken).ConfigureAwait(false))
        {
            if (_items.Writer.TryWrite(item))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Sets the status, which goes out with the next write, or alone if nothing else is waiting.</summary>
    /// <param name="status">The status.</param>
    public void SetStatus(TStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        _status.Writer.TryWrite(status);
    }

    /// <summary>Closes the queue. Later reports are dropped, and <see cref="RunAsync"/> ends once the queue is empty.</summary>
    public void Complete()
    {
        _items.Writer.TryComplete();
        _status.Writer.TryComplete();
    }

    /// <summary>
    /// Writes batches until the queue is closed and empty, or until
    /// <paramref name="cancellationToken"/> is cancelled. Run it once.
    /// </summary>
    /// <param name="write">Writes one batch: the reports, at most <see cref="AddinStreamOptions.MaxBatchSize"/>, and the status if one is set.</param>
    /// <param name="cancellationToken">Stops writing.</param>
    /// <returns>A task that completes when writing stops.</returns>
    public async Task RunAsync(Func<IReadOnlyList<TItem>, TStatus?, CancellationToken, Task> write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);
        var batch = new List<TItem>(Math.Min(_options.MaxBatchSize, 1024));
        var lastWrite = long.MinValue;
        while (await WaitForAnythingAsync(cancellationToken).ConfigureAwait(false))
        {
            Drain(batch);
            if (batch.Count > 0 && lastWrite != long.MinValue)
            {
                // Wait out the rest of the interval, taking reports as they come, unless the batch fills.
                var due = lastWrite + (long)(_options.BatchInterval.TotalSeconds * _time.TimestampFrequency);
                while (batch.Count < _options.MaxBatchSize && _time.GetTimestamp() < due)
                {
                    var remaining = _time.GetElapsedTime(_time.GetTimestamp(), due);
                    if (!await WaitForItemsAsync(remaining, cancellationToken).ConfigureAwait(false))
                    {
                        break;
                    }

                    Drain(batch);
                }
            }

            _status.Reader.TryRead(out var status);
            if (batch.Count == 0 && status is null)
            {
                continue;
            }

            await write(batch.ToArray(), status, cancellationToken).ConfigureAwait(false);
            batch.Clear();
            lastWrite = _time.GetTimestamp();
        }
    }

    private void Drain(List<TItem> batch)
    {
        while (batch.Count < _options.MaxBatchSize && _items.Reader.TryRead(out var item))
        {
            batch.Add(item);
        }
    }

    // True when a report or a status is waiting; false once both channels are closed and empty.
    private async Task<bool> WaitForAnythingAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            if (_items.Reader.TryPeek(out _) || _status.Reader.TryPeek(out _))
            {
                return true;
            }

            if (_items.Reader.Completion.IsCompleted && _status.Reader.Completion.IsCompleted)
            {
                return false;
            }

            using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var items = _items.Reader.WaitToReadAsync(either.Token).AsTask();
            var status = _status.Reader.WaitToReadAsync(either.Token).AsTask();
            await Task.WhenAny(items, status).ConfigureAwait(false);
            await either.CancelAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            await Task.WhenAll(Quietly(items), Quietly(status)).ConfigureAwait(false);
        }
    }

    // True when a report arrived within the time; false when the time ran out or the queue closed.
    private async Task<bool> WaitForItemsAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (timeout <= TimeSpan.Zero)
        {
            return false;
        }

        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timer.CancelAfter(timeout);
        try
        {
            return await _items.Reader.WaitToReadAsync(timer.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private static async Task Quietly(Task<bool> wait)
    {
        try
        {
            await wait.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The other wait finished first.
        }
    }
}
