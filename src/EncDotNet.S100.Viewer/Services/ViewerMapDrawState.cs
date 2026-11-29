using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Query;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// What SoundCharts' map draws, for the MCP <c>identify_features</c> and
/// <c>pick_features</c> tools (#1354): the map clock, which the map draws
/// time-dependent products at (the active map's until each map's session draws
/// its own time, split map step 3 slice 2), and the features each dataset hides
/// (<see cref="DatasetEntry.HiddenFeatures"/>, the S-124 parts not drawn at
/// the view time).
/// </summary>
internal sealed class ViewerMapDrawState : IMapDrawState
{
    private readonly ActiveViewTime _time;
    private readonly ViewerDatasetCatalog _catalog;

    /// <summary>Reads the map clock from <paramref name="time"/> and the hidden features from <paramref name="catalog"/>.</summary>
    /// <param name="time">The active map's view time.</param>
    /// <param name="catalog">The loaded datasets.</param>
    public ViewerMapDrawState(ActiveViewTime time, ViewerDatasetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(catalog);
        _time = time;
        _catalog = catalog;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The map clock while the Timeline is active; with no time-aware data
    /// loaded the map draws without a time step, so <see langword="null"/>.
    /// </remarks>
    public DateTimeOffset? Time => _time.Range.IsActive && _time.Time is not null ? _time.Current : null;

    /// <inheritdoc />
    public IReadOnlySet<string>? HiddenFeatures(LoadedDataset dataset) => _catalog.HiddenFeaturesOf(dataset);
}
