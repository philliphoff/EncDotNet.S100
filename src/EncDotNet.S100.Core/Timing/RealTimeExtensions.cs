namespace EncDotNet.S100.Timing;

/// <summary>Finds the real clock behind one that may have been adjusted.</summary>
public static class RealTimeExtensions
{
    /// <summary>
    /// The clock for what happens outside the situation shown: how often a
    /// service is polled, how long to wait before reconnecting, and how long a
    /// connection may stay quiet. A live source takes one clock, stamps what it
    /// receives with that one, and waits on this one, so running or pausing the
    /// situation never changes how it treats the network.
    /// </summary>
    /// <param name="timeProvider">The clock a source was given.</param>
    /// <returns>
    /// The clock an <see cref="AdjustableTimeProvider"/> was made over;
    /// any other clock itself.
    /// </returns>
    public static TimeProvider GetRealTime(this TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        while (timeProvider is AdjustableTimeProvider adjustable)
            timeProvider = adjustable.Inner;
        return timeProvider;
    }
}
