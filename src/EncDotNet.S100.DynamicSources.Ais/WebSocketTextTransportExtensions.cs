using EncDotNet.S100.Timing;

namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>Helpers that WebSocket AIS drivers share on top of <see cref="IWebSocketTextTransport"/>.</summary>
public static class WebSocketTextTransportExtensions
{
    /// <summary>
    /// Opens the connection, giving up with a <see cref="TimeoutException"/>
    /// if it hasn't opened within <paramref name="timeout"/>.
    /// </summary>
    /// <remarks>
    /// The connect is cancelled at the deadline. A transport that ignores the
    /// cancellation is abandoned rather than awaited, so a connect that hangs
    /// can't hold up the caller's reconnect loop; dispose the transport
    /// afterwards.
    /// </remarks>
    /// <param name="transport">The transport.</param>
    /// <param name="endpoint">The <c>ws</c> or <c>wss</c> address.</param>
    /// <param name="headers">Request headers to send with the handshake; empty for none.</param>
    /// <param name="timeout">How long the connect may take, or <see langword="null"/> for no limit.</param>
    /// <param name="timeProvider">The clock that times the connect.</param>
    /// <param name="cancellationToken">Cancels the connect; cancelling it throws <see cref="OperationCanceledException"/>, not <see cref="TimeoutException"/>.</param>
    /// <exception cref="TimeoutException">The connect took longer than <paramref name="timeout"/>.</exception>
    public static async Task ConnectWithTimeoutAsync(
        this IWebSocketTextTransport transport,
        Uri endpoint,
        IReadOnlyDictionary<string, string> headers,
        TimeSpan? timeout,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (timeout is not { } limit)
        {
            await transport.ConnectAsync(endpoint, headers, cancellationToken).ConfigureAwait(false);
            return;
        }

        using var timeoutCts = new CancellationTokenSource(limit, timeProvider.GetRealTime());
        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        var connect = transport.ConnectAsync(endpoint, headers, connectCts.Token);
        try
        {
            await connect.WaitAsync(connectCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // An abandoned connect may still fail later; that's expected.
            _ = connect.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            if (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                throw new TimeoutException($"Connecting to {endpoint} took longer than {limit.TotalSeconds:0.###} s.");
            throw;
        }
    }
}
