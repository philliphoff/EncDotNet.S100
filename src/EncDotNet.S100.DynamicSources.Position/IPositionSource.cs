namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>
/// Abstraction over a producer of own-ship position fixes and/or heading readings:
/// built-in NMEA 0183 receivers, <c>gpsd</c>, local OS location services,
/// out-of-process gRPC add-ins, remote endpoints, or test fakes.
/// </summary>
public interface IPositionSource
{
    /// <summary>Display and capability metadata for this position source.</summary>
    /// <remarks>
    /// A source that learns its <see cref="PositionSourceMetadata.Kind"/> from
    /// another program, such as an add-in, can change it when it connects,
    /// before it reports anything.
    /// </remarks>
    PositionSourceMetadata Metadata { get; }

    /// <summary>Creates a streaming subscription to this position source.</summary>
    /// <remarks>
    /// The subscription is returned idle: attach its event handlers, then call
    /// <see cref="IPositionSubscription.Start"/>. A driver must not connect or raise any
    /// event before <see cref="IPositionSubscription.Start"/>.
    /// </remarks>
    /// <param name="request">Desired accuracy and update-rate preferences.</param>
    /// <returns>The idle subscription.</returns>
    IPositionSubscription Subscribe(PositionSubscriptionRequest request);

    /// <summary>
    /// Performs a one-shot query for the current position (for example "Centre on my location").
    /// The default implementation opens a short-lived subscription, awaits the first valid fix,
    /// and disposes the subscription.
    /// </summary>
    /// <param name="request">Optional request preferences; defaults to <see cref="PositionSubscriptionRequest.Default"/>.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The first valid fix received, or <see langword="null"/> if the stream ended or failed without a fix.</returns>
    async Task<PositionFix?> GetCurrentPositionAsync(
        PositionSubscriptionRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (!Metadata.ProvidesPosition)
        {
            return null;
        }

        var tcs = new TaskCompletionSource<PositionFix?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var subscription = Subscribe(request ?? PositionSubscriptionRequest.Default);

        void OnFix(object? sender, PositionFix fix)
        {
            if (fix.Quality != PositionFixQuality.NoFix)
            {
                tcs.TrySetResult(fix);
            }
        }

        void OnStatus(object? sender, EventArgs e)
        {
            var state = subscription.ConnectionStatus.State;
            if (state is PositionConnectionState.PermissionDenied
                or PositionConnectionState.Unavailable
                or PositionConnectionState.Stopped)
            {
                tcs.TrySetResult(null);
            }
        }

        await using (subscription.ConfigureAwait(false))
        {
            subscription.FixReceived += OnFix;
            subscription.ConnectionStatusChanged += OnStatus;
            try
            {
                subscription.Start();
                OnStatus(subscription, EventArgs.Empty);
                using var registration = cancellationToken.Register(
                    static state => ((TaskCompletionSource<PositionFix?>)state!).TrySetCanceled(),
                    tcs);
                return await tcs.Task.ConfigureAwait(false);
            }
            finally
            {
                subscription.FixReceived -= OnFix;
                subscription.ConnectionStatusChanged -= OnStatus;
            }
        }
    }
}
