using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Query;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// What one of SoundCharts' maps draws, for the MCP <c>identify_features</c>,
/// <c>pick_features</c> and <c>sample</c> tools (#1354): its time, which it
/// draws time-dependent products at, and the features each dataset hides
/// there (<see cref="DatasetEntry.HiddenFeaturesIn"/>, the S-124 parts not
/// drawn at its time; split map step 3 §2.2, §2.10).
/// </summary>
internal sealed class ViewerMapDrawState : IMapDrawState
{
    private readonly MapTimes _times;
    private readonly ViewerDatasetCatalog _catalog;
    private readonly MapViewId? _map;

    /// <summary>Reads <paramref name="map"/>'s time from <paramref name="times"/> and the hidden features from <paramref name="catalog"/>.</summary>
    /// <param name="times">Each map's time.</param>
    /// <param name="catalog">The loaded datasets.</param>
    /// <param name="map">The map, or <see langword="null"/> for whichever map is active when read.</param>
    public ViewerMapDrawState(MapTimes times, ViewerDatasetCatalog catalog, MapViewId? map)
    {
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(catalog);
        _times = times;
        _catalog = catalog;
        _map = map;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The map's time while the Timeline is active; with no time-aware data
    /// loaded the map draws without a time step, so <see langword="null"/>.
    /// </remarks>
    public DateTimeOffset? Time => _times.Range.IsActive && _times.TimeOf(_map) is not null ? _times.CurrentOf(_map) : null;

    /// <inheritdoc />
    public IReadOnlySet<string>? HiddenFeatures(LoadedDataset dataset) => _catalog.HiddenFeaturesOf(dataset, _map ?? _times.ActiveMap);

    /// <inheritdoc />
    public DateTimeOffset? TimeOf(LoadedDataset dataset) => _catalog.PortrayalTimeOf(dataset, _map ?? _times.ActiveMap);
}

/// <summary>
/// Each map's <see cref="ViewerMapDrawState"/> for the MCP tools' <c>map</c>
/// argument (split map D28, step 3 §2.10): every map draws at its own time.
/// </summary>
internal sealed class ViewerMapDrawStates : IMapCapabilityAccessor<IMapDrawState>
{
    private readonly MapTimes _times;
    private readonly ViewerDatasetCatalog _catalog;

    /// <summary>Creates the accessor.</summary>
    /// <param name="times">Each map's time; its <see cref="MapTimes.Views"/> are the maps.</param>
    /// <param name="catalog">The loaded datasets.</param>
    public ViewerMapDrawStates(MapTimes times, ViewerDatasetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(catalog);
        _times = times;
        _catalog = catalog;
        Current = new ViewerMapDrawState(times, catalog, map: null);
    }

    /// <inheritdoc />
    /// <remarks>The active map's, whichever it is when read.</remarks>
    public IMapDrawState? Current { get; }

    /// <inheritdoc />
    public IReadOnlyList<string> Maps => _times.Views.MapIds();

    /// <inheritdoc />
    public IMapDrawState? Get(string map) =>
        _times.Views.Find(map) is { } view ? new ViewerMapDrawState(_times, _catalog, view.Id) : null;
}
