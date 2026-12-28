using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Mcp.Tools;

/// <summary>
/// The boxes a route search has asked for and the host has read
/// (<see cref="RoutePlanRequest.ReadArea"/>). The planner names each box it
/// needs before it searches it, so the answer comes from the same charts
/// wherever the host's maps have been.
/// </summary>
/// <param name="catalog">The loaded datasets.</param>
/// <param name="sources">The route-check sources, for how far a water level reaches.</param>
internal sealed class RouteSearchArea(IDatasetCatalog catalog, RouteCheckSourceCache sources)
{
    private readonly CatalogAreaReader _reader = new(catalog);
    private readonly List<BoundingBox> _boxes = [];

    /// <summary>The boxes, in the order asked for.</summary>
    public IReadOnlyList<BoundingBox> Boxes => _boxes;

    /// <summary>The datasets of the boxes that weren't read, or <c>null</c>.</summary>
    public UnreadDatasets? Unread => UnreadDatasets.From(_reader.Unread);

    /// <summary>
    /// Adds boxes, reading them first. Once a request held more than the host
    /// reads at once, later boxes are searched as they are: reading on would
    /// take in several times that for one route.
    /// </summary>
    /// <param name="boxes">The boxes to add.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    public async Task AddAsync(IReadOnlyList<BoundingBox> boxes, CancellationToken cancellationToken)
    {
        if (!_reader.ReachedLimit)
        {
            await _reader.ReadWithStationsAsync(
                [.. boxes.Select(ToGeo)],
                sources,
                cancellationToken).ConfigureAwait(false);
        }

        _boxes.AddRange(boxes);
    }

    /// <summary>Whether a dataset's extent meets one of the boxes.</summary>
    /// <param name="bounds">The extent.</param>
    public bool Meets(BoundingBox bounds) => _boxes.Exists(b => ToGeo(b).Meets(bounds));

    private static GeoBoundingBox ToGeo(BoundingBox b) => new(b.SouthLatitude, b.WestLongitude, b.NorthLatitude, b.EastLongitude);
}
