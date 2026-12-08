using EncDotNet.S100.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>
/// The loaded AIS layer, for what follows it: alerts, route traffic, the
/// inputs' state. It keeps the layer's
/// <see cref="AggregatedAisFeatureSource.TrafficOptions"/> on the user's settings.
/// </summary>
internal sealed class AisLayerSession : IDisposable
{
    private readonly VesselTrafficState _traffic;
    private AggregatedAisFeatureSource? _current;

    /// <summary>Creates the session, with no layer.</summary>
    /// <param name="traffic">The user's vessel settings.</param>
    public AisLayerSession(VesselTrafficState traffic)
    {
        ArgumentNullException.ThrowIfNull(traffic);
        _traffic = traffic;
        _traffic.Changed += OnTrafficChanged;
    }

    /// <summary>The loaded layer's source, or <see langword="null"/> when AIS targets aren't added.</summary>
    public AggregatedAisFeatureSource? Current => Volatile.Read(ref _current);

    /// <summary>Raised after <see cref="Current"/> changes, on any thread.</summary>
    public event EventHandler? CurrentChanged;

    /// <summary>Makes <paramref name="source"/> the loaded layer.</summary>
    /// <param name="source">The layer's source.</param>
    public void Attach(AggregatedAisFeatureSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        source.TrafficOptions = _traffic.Current.ToTrafficOptions();
        Volatile.Write(ref _current, source);
        CurrentChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Lets go of <paramref name="source"/>, unless another layer has replaced it.</summary>
    /// <param name="source">The removed layer's source.</param>
    public void Detach(AggregatedAisFeatureSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (ReferenceEquals(Interlocked.CompareExchange(ref _current, null, source), source))
            CurrentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnTrafficChanged(object? sender, EventArgs e)
    {
        try
        {
            if (Current is { } source)
                source.TrafficOptions = _traffic.Current.ToTrafficOptions();
        }
        catch (ObjectDisposedException)
        {
            // The layer was removed meanwhile.
        }
    }

    /// <inheritdoc />
    public void Dispose() => _traffic.Changed -= OnTrafficChanged;
}
