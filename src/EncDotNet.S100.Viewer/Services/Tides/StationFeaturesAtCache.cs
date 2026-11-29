using EncDotNet.S100.DynamicSources;

namespace EncDotNet.S100.Viewer.Services.Tides;

/// <summary>
/// The station features a predicted station source last built for other maps'
/// times (<see cref="ITimeDependentDynamicSource.FeaturesAt"/>), so each map's
/// re-render doesn't predict its stations again. Holds a few times, oldest
/// dropped first; the source clears it when its view or list changes. Not
/// thread-safe: the source holds its lock around it.
/// </summary>
internal sealed class StationFeaturesAtCache
{
    /// <summary>How many times are kept: one per other pane, with room for a scrub.</summary>
    public const int Capacity = 4;

    private readonly List<(DateTime Time, IReadOnlyList<DynamicFeature> Features)> _entries = [];

    /// <summary>The features built for <paramref name="time"/>, if still held.</summary>
    /// <param name="time">The time (UTC).</param>
    /// <param name="features">The features.</param>
    /// <returns>Whether they were held.</returns>
    public bool TryGet(DateTime time, out IReadOnlyList<DynamicFeature> features)
    {
        foreach (var entry in _entries)
        {
            if (entry.Time == time)
            {
                features = entry.Features;
                return true;
            }
        }

        features = [];
        return false;
    }

    /// <summary>Keeps the features built for <paramref name="time"/>.</summary>
    /// <param name="time">The time (UTC).</param>
    /// <param name="features">The features.</param>
    public void Add(DateTime time, IReadOnlyList<DynamicFeature> features)
    {
        _entries.RemoveAll(entry => entry.Time == time);
        if (_entries.Count >= Capacity)
        {
            _entries.RemoveAt(0);
        }

        _entries.Add((time, features));
    }

    /// <summary>Drops every time.</summary>
    public void Clear() => _entries.Clear();
}
