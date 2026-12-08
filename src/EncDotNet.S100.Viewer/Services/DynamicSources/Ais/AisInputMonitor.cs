using EncDotNet.S100.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>
/// How the AIS inputs are doing, for what depends on them without managing
/// them: the Vessels footer, the TRAFFIC cell and route traffic.
/// </summary>
internal interface IAisInputMonitor
{
    /// <summary>The inputs that are on, highest first; empty when AIS targets aren't added.</summary>
    IReadOnlyList<AisProviderStatus> Inputs { get; }

    /// <summary>How many inputs received a message in the last 60 seconds.</summary>
    int ReceivingCount { get; }

    /// <summary>The highest input that has failed and isn't connected, or <see langword="null"/>.</summary>
    AisProviderStatus? Failing { get; }

    /// <summary>Raised when any of these change, at most once a second, on any thread.</summary>
    event EventHandler? Changed;
}

/// <summary>Reads the inputs from the loaded AIS layer once a second.</summary>
internal sealed class AisInputMonitor : IAisInputMonitor, IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly AisLayerSession _session;
    private readonly ITimer _timer;
    private volatile AisProviderStatus[] _inputs = [];

    /// <summary>Creates the monitor and starts it.</summary>
    /// <param name="session">The loaded AIS layer.</param>
    /// <param name="timeProvider">The clock to poll on.</param>
    public AisInputMonitor(AisLayerSession session, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _session = session;
        _timer = timeProvider.CreateTimer(_ => Refresh(), null, TimeSpan.Zero, Interval);
    }

    /// <inheritdoc />
    public IReadOnlyList<AisProviderStatus> Inputs => _inputs;

    /// <inheritdoc />
    public int ReceivingCount => _inputs.Count(i => i.MessagesInLastMinute > 0);

    /// <inheritdoc />
    public AisProviderStatus? Failing => _inputs.FirstOrDefault(i =>
        i.Connection.State is AisConnectionState.Restarting or AisConnectionState.Stopped or AisConnectionState.WaitingToRetry
        && i.Connection.Error is not null);

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <summary>Reads the inputs now.</summary>
    internal void Refresh()
    {
        var next = _session.Current?.ProviderStatuses.OrderByDescending(i => i.Priority).ToArray() ?? [];
        if (next.SequenceEqual(_inputs))
            return;
        _inputs = next;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public void Dispose() => _timer.Dispose();
}
