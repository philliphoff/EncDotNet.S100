using EncDotNet.S100.DynamicSources.Position;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Position.DeviceLocation;

/// <summary>
/// Per-OS device location backend (CoreLocation on macOS, COM <c>ILocation</c>
/// on Windows, and GeoClue2 over D-Bus on Linux). Implementations must remain
/// completely dormant until <see cref="StartAsync"/> or
/// <see cref="GetCurrentLocationAsync"/> is invoked so constructing a backend
/// never triggers an OS permission prompt at startup.
/// </summary>
internal interface IPlatformLocationBackend
{
    /// <summary>Human-readable backend name for diagnostics and metadata.</summary>
    string DisplayName { get; }

    /// <summary>
    /// Starts continuous location updates from the OS and returns a session handle
    /// whose disposal stops updates and releases OS location hardware.
    /// </summary>
    /// <param name="request">Accuracy and throttling hints.</param>
    /// <param name="onReading">Callback invoked whenever the OS delivers a location reading.</param>
    /// <param name="onStatus">Callback invoked whenever the OS authorization or availability status changes.</param>
    /// <param name="cancellationToken">Cancels starting the session.</param>
    ValueTask<IAsyncDisposable> StartAsync(
        PositionSubscriptionRequest request,
        Action<PlatformLocationReading> onReading,
        Action<PlatformLocationStatus, string?> onStatus,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Performs a one-shot location query, waking the OS location service only long
    /// enough to obtain a single valid reading and stopping it before returning.
    /// </summary>
    /// <param name="request">Accuracy and throttling hints.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    async Task<PlatformLocationReading?> GetCurrentLocationAsync(
        PositionSubscriptionRequest request,
        CancellationToken cancellationToken = default)
    {
        var tcs = new TaskCompletionSource<PlatformLocationReading?>(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnReading(PlatformLocationReading reading)
        {
            if (DeviceLocationPositionSource.IsValidReading(reading))
            {
                tcs.TrySetResult(reading);
            }
        }

        void OnStatus(PlatformLocationStatus status, string? _)
        {
            if (status is PlatformLocationStatus.PermissionDenied or PlatformLocationStatus.Unavailable)
            {
                tcs.TrySetResult(null);
            }
        }

        IAsyncDisposable? session = null;
        try
        {
            session = await StartAsync(request, OnReading, OnStatus, cancellationToken).ConfigureAwait(false);
            using var registration = cancellationToken.Register(
                static state => ((TaskCompletionSource<PlatformLocationReading?>)state!).TrySetCanceled(),
                tcs);
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            if (session is not null)
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
