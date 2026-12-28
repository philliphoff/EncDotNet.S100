using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Geometry;

namespace EncDotNet.S100.Viewer.Services.LazyLoading;

/// <summary>
/// Reads the registered cells of an area that haven't been read since they
/// were opened, wherever the maps are. <see cref="ViewerDatasetCatalog"/>
/// forwards <see cref="IDatasetCatalog.ReadAreaAsync"/> to it.
/// </summary>
internal interface ILazyAreaReader
{
    /// <summary>Reads the area's unread cells.</summary>
    /// <param name="area">Boxes that make up the area, most wanted first.</param>
    /// <param name="products">The products to read, or <see langword="null"/> for every one.</param>
    /// <param name="cancellationToken">Stops waiting and drops the cells not started yet.</param>
    /// <returns>What the area still lacks.</returns>
    Task<DatasetAreaRead> ReadAreaAsync(IReadOnlyList<GeoBoundingBox> area, IReadOnlyCollection<string>? products, CancellationToken cancellationToken);

    /// <summary>The names of the registered cells that haven't been read, in order.</summary>
    /// <param name="products">The products to list, or <see langword="null"/> for every one.</param>
    IReadOnlyList<string> ListUnread(IReadOnlyCollection<string>? products);

    /// <summary>Raised when unread cells are registered or forgotten.</summary>
    event EventHandler? UnreadChanged;
}
