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

/// <summary>Reports <see cref="AisInputService.Inputs"/> while AIS targets are on the map.</summary>
internal sealed class AisInputMonitor : IAisInputMonitor, IDisposable
{
    private readonly AisInputService _service;

    /// <summary>Creates the monitor.</summary>
    /// <param name="service">The inputs.</param>
    public AisInputMonitor(AisInputService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        _service = service;
        _service.Changed += OnChanged;
    }

    /// <inheritdoc />
    public IReadOnlyList<AisProviderStatus> Inputs =>
        _service.IsLayerLoaded ? [.. _service.Inputs.Where(i => i.IsOn).Select(i => i.Status)] : [];

    /// <inheritdoc />
    public int ReceivingCount => Inputs.Count(i => i.MessagesInLastMinute > 0);

    /// <inheritdoc />
    public AisProviderStatus? Failing => Inputs.FirstOrDefault(i =>
        i.Connection.State is AisConnectionState.Restarting or AisConnectionState.Stopped or AisConnectionState.WaitingToRetry
            or AisConnectionState.Connecting
        && i.Connection.Error is not null);

    /// <inheritdoc />
    public event EventHandler? Changed;

    private void OnChanged(object? sender, EventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    /// <inheritdoc />
    public void Dispose() => _service.Changed -= OnChanged;
}
