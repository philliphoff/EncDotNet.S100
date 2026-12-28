using System.Threading.Channels;
using EncDotNet.S100.Timing;
using Google.Protobuf;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Host.HostServices;

/// <summary>The <c>Watch</c> call shared by the host services that have one.</summary>
internal static class HostWatch
{
    /// <summary>The interval <c>Watch</c> uses when the add-in doesn't ask for one.</summary>
    internal static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(1);

    /// <summary>The interval an add-in gets for <paramref name="requestedMilliseconds"/>.</summary>
    /// <param name="requestedMilliseconds">What the add-in asked for; 0 for the default.</param>
    /// <param name="minimum">The service's lower limit.</param>
    internal static TimeSpan Interval(uint requestedMilliseconds, TimeSpan minimum) =>
        requestedMilliseconds == 0
            ? DefaultInterval
            : TimeSpan.FromMilliseconds(Math.Max(requestedMilliseconds, minimum.TotalMilliseconds));

    /// <summary>
    /// Sends the state now, then again after each change, at most once an
    /// interval, and never the same state twice in a row, until the add-in
    /// ends the call.
    /// </summary>
    /// <typeparam name="TState">The state message.</typeparam>
    /// <param name="read">Reads the state.</param>
    /// <param name="subscribe">Subscribes to changes.</param>
    /// <param name="unsubscribe">Unsubscribes.</param>
    /// <param name="interval">The shortest time between two states.</param>
    /// <param name="time">The clock that spaces them.</param>
    /// <param name="stream">Where to send them.</param>
    /// <param name="cancellationToken">Ends the call.</param>
    internal static async Task RunAsync<TState>(
        Func<TState> read,
        Action<EventHandler> subscribe,
        Action<EventHandler> unsubscribe,
        TimeSpan interval,
        TimeProvider time,
        IServerStreamWriter<TState> stream,
        CancellationToken cancellationToken)
        where TState : class, IMessage<TState>
    {
        // One pending change is enough: the state is read afresh when it's sent.
        var changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
        EventHandler onChanged = (_, _) => changes.Writer.TryWrite(true);
        subscribe(onChanged);
        try
        {
            TState? last = null;
            while (true)
            {
                var state = read();
                if (!state.Equals(last))
                {
                    await stream.WriteAsync(state, cancellationToken).ConfigureAwait(false);
                    last = state;
                    await Task.Delay(interval, time.GetRealTime(), cancellationToken).ConfigureAwait(false);
                }

                await changes.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The add-in ended the call.
        }
        finally
        {
            unsubscribe(onChanged);
        }
    }
}
