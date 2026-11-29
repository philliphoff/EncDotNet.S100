using System.Collections.Immutable;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// What each map draws of this dataset at that map's own time (split map
/// step 3 §2.2, #1798): the S-101 portrayal time (S-98 §12.8.1) and the
/// S-124 parts not in force (S-98 §12.12).
/// </summary>
internal sealed partial class DatasetEntry
{
    // A map that has its own value; any other map draws the every-map value
    // (PortrayalTime, HiddenFeatures). Swapped, never mutated, like the
    // visibility exceptions.
    private volatile ImmutableDictionary<MapViewId, PortrayalTime?> _portrayalTimeIn =
        ImmutableDictionary<MapViewId, PortrayalTime?>.Empty;
    private volatile ImmutableDictionary<MapViewId, IReadOnlySet<string>?> _hiddenFeaturesIn =
        ImmutableDictionary<MapViewId, IReadOnlySet<string>?>.Empty;

    /// <summary>
    /// Raised after <see cref="PortrayalTimeIn"/> or <see cref="HiddenFeaturesIn"/>
    /// changes in one map, with that map. A change for every map raises
    /// <see cref="ViewModelBase.PropertyChanged"/> for
    /// <see cref="PortrayalTime"/> or <see cref="HiddenFeatures"/> instead.
    /// </summary>
    public event EventHandler<MapViewId>? MapPortrayalChanged;

    /// <summary>
    /// The time map <paramref name="map"/> draws this dataset's date-dependent
    /// instructions at (S-98 §12.8.1): its own value from
    /// <see cref="SetPortrayalTimeIn"/>, or <see cref="PortrayalTime"/>.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <returns>The time, or <see langword="null"/> to draw them all.</returns>
    public PortrayalTime? PortrayalTimeIn(MapViewId map) =>
        _portrayalTimeIn.TryGetValue(map, out var value) ? value : PortrayalTime;

    /// <summary>
    /// The ids of this dataset's features map <paramref name="map"/> doesn't
    /// draw (S-98 §12.12): its own value from <see cref="SetHiddenFeaturesIn"/>,
    /// or <see cref="HiddenFeatures"/>.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <returns>The ids, or <see langword="null"/> for none.</returns>
    public IReadOnlySet<string>? HiddenFeaturesIn(MapViewId map) =>
        _hiddenFeaturesIn.TryGetValue(map, out var value) ? value : HiddenFeatures;

    /// <summary>
    /// Sets the time map <paramref name="map"/> draws this dataset's
    /// date-dependent instructions at. Raises <see cref="MapPortrayalChanged"/>
    /// when that map's value changes.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <param name="value">The time, or <see langword="null"/> to draw them all.</param>
    public void SetPortrayalTimeIn(MapViewId map, PortrayalTime? value)
    {
        var changed = !Equals(PortrayalTimeIn(map), value);
        _portrayalTimeIn = _portrayalTimeIn.SetItem(map, value);
        if (changed)
            MapPortrayalChanged?.Invoke(this, map);
    }

    /// <summary>
    /// Sets the ids of this dataset's features map <paramref name="map"/>
    /// doesn't draw. Raises <see cref="MapPortrayalChanged"/> when that map's
    /// value changes.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <param name="value">The ids, or <see langword="null"/> for none.</param>
    public void SetHiddenFeaturesIn(MapViewId map, IReadOnlySet<string>? value)
    {
        var normalised = value is { Count: > 0 } ? value : null;
        var changed = !SameFeatures(HiddenFeaturesIn(map), normalised);
        _hiddenFeaturesIn = _hiddenFeaturesIn.SetItem(map, normalised);
        if (changed)
            MapPortrayalChanged?.Invoke(this, map);
    }

    /// <summary>
    /// Whether some map draws this dataset at a portrayal time or hides some
    /// of its features, so its rendering depends on the map and its time.
    /// </summary>
    public bool HasTimeDrawing =>
        PortrayalTime is not null
        || HiddenFeatures is { Count: > 0 }
        || _portrayalTimeIn.Values.Any(value => value is not null)
        || _hiddenFeaturesIn.Values.Any(value => value is not null);

    // The every-map setters drop the maps' own values.
    private void ClearPortrayalTimeIn() =>
        _portrayalTimeIn = ImmutableDictionary<MapViewId, PortrayalTime?>.Empty;

    private void ClearHiddenFeaturesIn() =>
        _hiddenFeaturesIn = ImmutableDictionary<MapViewId, IReadOnlySet<string>?>.Empty;

    private void RetainMapTimes(IReadOnlyCollection<MapViewId> openMaps)
    {
        _portrayalTimeIn = _portrayalTimeIn.RemoveRange(_portrayalTimeIn.Keys.Where(map => !openMaps.Contains(map)));
        _hiddenFeaturesIn = _hiddenFeaturesIn.RemoveRange(_hiddenFeaturesIn.Keys.Where(map => !openMaps.Contains(map)));
    }
}
