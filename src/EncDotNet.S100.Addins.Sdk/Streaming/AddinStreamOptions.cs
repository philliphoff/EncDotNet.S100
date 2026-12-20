namespace EncDotNet.S100.Addins.Sdk.Streaming;

/// <summary>
/// How a capability batches what a provider reports before it writes it to the
/// host. Each capability package sets defaults that suit its data.
/// </summary>
public sealed record AddinStreamOptions
{
    /// <summary>
    /// The shortest time between two writes. A report that arrives after a quiet
    /// spell goes out at once; reports that arrive within this time of the last
    /// write wait and go out together. Zero writes each report as it comes.
    /// </summary>
    public TimeSpan BatchInterval { get; init; } = TimeSpan.FromMilliseconds(200);

    /// <summary>The most reports in one write. A full batch goes out without waiting for <see cref="BatchInterval"/>.</summary>
    public int MaxBatchSize { get; init; } = 500;

    /// <summary>
    /// The most reports waiting to be written. When the queue is full, a report
    /// waits for room, so a provider that's faster than the host slows down
    /// rather than using more and more memory.
    /// </summary>
    public int Capacity { get; init; } = 10_000;

    /// <summary>Checks the values.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of range.</exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(BatchInterval, TimeSpan.Zero, nameof(BatchInterval));
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxBatchSize, 1, nameof(MaxBatchSize));
        ArgumentOutOfRangeException.ThrowIfLessThan(Capacity, 1, nameof(Capacity));
    }
}
