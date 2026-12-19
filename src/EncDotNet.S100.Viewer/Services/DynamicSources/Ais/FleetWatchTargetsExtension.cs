using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Sources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>
/// Connects <see cref="FleetState"/> to the hosted AIS layer: reports all bound
/// fleet MMSIs as <see cref="ISourceWatchTargets"/> so pinned fleet vessels keep
/// updating regardless of map zoom or dataset visibility, and ingests AIS static
/// reports for live IMO ↔ MMSI auto-binding, reflagging, and last-known fix sync.
/// </summary>
internal sealed class FleetWatchTargetsExtension : ISourceHostExtension
{
    private static readonly TimeSpan LastKnownSyncInterval = TimeSpan.FromSeconds(5);

    private readonly FleetState _fleets;

    /// <summary>Creates the extension.</summary>
    /// <param name="fleets">The managed fleet state.</param>
    public FleetWatchTargetsExtension(FleetState fleets)
    {
        ArgumentNullException.ThrowIfNull(fleets);
        _fleets = fleets;
    }

    /// <inheritdoc />
    public string SourceId => AisSource.Id;

    /// <inheritdoc />
    public IDisposable Attach(DatasetEntry entry, IDatasetProcessor processor)
    {
        ArgumentNullException.ThrowIfNull(processor);
        var aggregate = AisSource.SourceOf(processor)?.Inner as AggregatedAisFeatureSource;
        return new Attachment(_fleets, aggregate);
    }

    private sealed class Attachment : ISourceWatchTargets, IDisposable
    {
        private readonly FleetState _fleets;
        private readonly AggregatedAisFeatureSource? _aggregate;
        private readonly Lock _lock = new();
        private HashSet<uint> _mmsis;
        private DateTimeOffset _lastSyncUtc = DateTimeOffset.MinValue;
        private bool _disposed;

        public Attachment(FleetState fleets, AggregatedAisFeatureSource? aggregate)
        {
            _fleets = fleets;
            _aggregate = aggregate;
            _mmsis = [.. _fleets.GetAllBoundMmsis()];
            _fleets.Changed += OnFleetsChanged;
            if (_aggregate is not null)
            {
                _aggregate.Changed += OnAisChanged;
                IngestCurrent();
            }
        }

        public IReadOnlySet<uint> Mmsis
        {
            get
            {
                lock (_lock)
                    return new HashSet<uint>(_mmsis);
            }
        }

        public event EventHandler? TargetsChanged;

        private void OnFleetsChanged(object? sender, EventArgs e)
        {
            var next = _fleets.GetAllBoundMmsis();
            bool changed;
            lock (_lock)
            {
                if (_disposed || _mmsis.SetEquals(next))
                    return;
                _mmsis = [.. next];
                changed = true;
            }

            if (changed)
                TargetsChanged?.Invoke(this, EventArgs.Empty);
        }

        private void OnAisChanged(object? sender, DynamicFeaturesChanged e) => IngestCurrent();

        private void IngestCurrent()
        {
            if (_aggregate is null)
                return;

            lock (_lock)
            {
                if (_disposed)
                    return;
            }

            try
            {
                var features = _aggregate.CurrentFeatures;
                if (features.Count > 0)
                    _fleets.IngestStaticFromFeatures(features);

                var now = _fleets.Time.GetUtcNow();
                var shouldSync = false;
                lock (_lock)
                {
                    if (!_disposed && now - _lastSyncUtc >= LastKnownSyncInterval)
                    {
                        _lastSyncUtc = now;
                        shouldSync = true;
                    }
                }

                if (shouldSync)
                    _fleets.SyncLastKnown(_aggregate.Tracker, now);
            }
            catch (ObjectDisposedException)
            {
                // The AIS layer was unloaded concurrently.
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed)
                    return;
                _disposed = true;
            }

            _fleets.Changed -= OnFleetsChanged;
            if (_aggregate is not null)
            {
                _aggregate.Changed -= OnAisChanged;
                try
                {
                    _fleets.SyncLastKnown(_aggregate.Tracker, _fleets.Time.GetUtcNow());
                }
                catch (ObjectDisposedException)
                {
                    // The AIS layer was already disposed.
                }
            }
        }
    }
}
