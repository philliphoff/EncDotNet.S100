using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Sources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>
/// Has the AIS inputs ask for every watch area's water whatever the maps
/// show (shore watch design note P1): each area adds its bounding box
/// through <see cref="ISourceWatchArea"/>, the seam own ship's watch box
/// uses. A watch is never zoom-gated: the source runs for the boxes while
/// its layer is hidden or every view is zoomed out too far.
/// </summary>
internal sealed class WatchAreaSubscription : ISourceHostExtension
{
    private readonly WatchAreaState _state;

    /// <summary>Creates the extension.</summary>
    /// <param name="state">The watch areas.</param>
    public WatchAreaSubscription(WatchAreaState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _state = state;
    }

    /// <inheritdoc />
    public string SourceId => AisSource.Id;

    /// <inheritdoc />
    public IDisposable Attach(DatasetEntry entry, IDatasetProcessor processor) => Open();

    /// <summary>The areas the source is told about, following the watch areas until disposed.</summary>
    internal Watch Open() => new(_state);

    /// <summary>The boxes to ask for: one per area, its edges beyond ±180° where it crosses the antimeridian.</summary>
    /// <param name="snapshot">The watch areas.</param>
    public static IReadOnlyList<GeographicBounds> BoxesOf(WatchAreaSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return [.. snapshot.Entries.Select(e => ToBounds(e.Area.Bounds))];
    }

    private static GeographicBounds ToBounds(BoundingBox box)
    {
        var east = box.EastLongitude < box.WestLongitude ? box.EastLongitude + 360 : box.EastLongitude;
        return new GeographicBounds(box.WestLongitude, box.SouthLatitude, east, box.NorthLatitude);
    }

    internal sealed class Watch : ISourceWatchArea, IDisposable
    {
        private readonly WatchAreaState _state;
        private volatile IReadOnlyList<GeographicBounds> _areas;

        public Watch(WatchAreaState state)
        {
            _state = state;
            _areas = BoxesOf(state.Current);
            state.Changed += OnChanged;
        }

        public IReadOnlyList<GeographicBounds> Areas => _areas;

        public event EventHandler? AreasChanged;

        private void OnChanged(object? sender, EventArgs e)
        {
            var next = BoxesOf(_state.Current);
            if (next.SequenceEqual(_areas))
                return;
            _areas = next;
            AreasChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose() => _state.Changed -= OnChanged;
    }
}
