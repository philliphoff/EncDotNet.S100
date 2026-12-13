using EncDotNet.S100.DynamicSources;

namespace EncDotNet.S100.Viewer.Services.Tides;

/// <summary>
/// The station features a predicted station source last built for other maps'
/// views and times (<see cref="ITimeDependentDynamicSource.FeaturesAt"/>), so
/// each map's re-render doesn't predict its stations again. Holds a few, oldest
/// dropped first; the source clears it when a view or its list changes. Not
/// thread-safe: the source holds its lock around it.
/// </summary>
internal sealed class StationFeaturesAtCache
{
    /// <summary>How many are kept: one per other pane, with room for a scrub.</summary>
    public const int Capacity = 4;

    private readonly List<(MapViewportSnapshot? View, DateTime Time, IReadOnlyList<DynamicFeature> Features)> _entries = [];

    /// <summary>The features built for <paramref name="view"/> at <paramref name="time"/>, if still held.</summary>
    /// <param name="view">The map's view.</param>
    /// <param name="time">The time (UTC).</param>
    /// <param name="features">The features.</param>
    /// <returns>Whether they were held.</returns>
    public bool TryGet(MapViewportSnapshot? view, DateTime time, out IReadOnlyList<DynamicFeature> features)
    {
        foreach (var entry in _entries)
        {
            if (entry.Time == time && Equals(entry.View, view))
            {
                features = entry.Features;
                return true;
            }
        }

        features = [];
        return false;
    }

    /// <summary>Keeps the features built for <paramref name="view"/> at <paramref name="time"/>.</summary>
    /// <param name="view">The map's view.</param>
    /// <param name="time">The time (UTC).</param>
    /// <param name="features">The features.</param>
    public void Add(MapViewportSnapshot? view, DateTime time, IReadOnlyList<DynamicFeature> features)
    {
        _entries.RemoveAll(entry => entry.Time == time && Equals(entry.View, view));
        if (_entries.Count >= Capacity)
        {
            _entries.RemoveAt(0);
        }

        _entries.Add((view, time, features));
    }

    /// <summary>Drops every entry.</summary>
    public void Clear() => _entries.Clear();
}
