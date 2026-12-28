using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Navigation;

namespace EncDotNet.S100.Datasets.Pipelines.Catalog;

/// <summary>
/// Reads the areas one answer needs from an <see cref="IDatasetCatalog"/>, in
/// one or more requests, and keeps what they lacked, for the answer to report.
/// Take <see cref="IDatasetCatalog.Datasets"/> after the last read.
/// </summary>
/// <remarks>For one answer; not thread-safe.</remarks>
public sealed class CatalogAreaReader
{
    /// <summary>The products that chart water and land: S-101, S-401 and S-57 cells.</summary>
    public static IReadOnlyCollection<string> ChartProducts { get; } = ["S-101", "S-401", "S-57"];

    private static readonly string[] StationProducts = ["S-104", "S-111"];

    private readonly IDatasetCatalog _catalog;
    private readonly SortedSet<string> _unread = new(StringComparer.Ordinal);

    /// <summary>Creates a reader for one answer.</summary>
    /// <param name="catalog">The catalog.</param>
    public CatalogAreaReader(IDatasetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
    }

    /// <summary>The names of the datasets that may lie in the areas read so far and aren't read, in order.</summary>
    public IReadOnlyList<string> Unread => [.. _unread];

    /// <summary>
    /// Whether a request held more datasets than the host reads at once. An
    /// answer that reads its areas in turn should stop at the first such one.
    /// </summary>
    public bool ReachedLimit { get; private set; }

    /// <summary>
    /// Beyond an area, a dataset whose catalogue extent is rounded inwards can
    /// still hold something in it: read this much more round it, in metres.
    /// </summary>
    public const double MarginMeters = 500;

    /// <summary>Reads an area.</summary>
    /// <param name="area">Boxes that make up the area, most wanted first.</param>
    /// <param name="products">The products to read, or <see langword="null"/> for every one.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    public async Task ReadAsync(IReadOnlyList<GeoBoundingBox> area, IReadOnlyCollection<string>? products = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(area);
        var read = await _catalog.ReadAreaAsync(area, products, cancellationToken).ConfigureAwait(false);
        _unread.UnionWith(read.Unread);
        ReachedLimit |= read.ReachedLimit;
    }

    /// <summary>
    /// Reads an area, and what gives it a water level from outside
    /// (<see cref="ReadStationsAsync"/>).
    /// </summary>
    /// <param name="area">Boxes that make up the area, most wanted first.</param>
    /// <param name="sources">The host's route-check sources, for how far a station's level applies and whether levels are predicted.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    public async Task ReadWithStationsAsync(IReadOnlyList<GeoBoundingBox> area, RouteCheckSourceCache sources, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(area);
        ArgumentNullException.ThrowIfNull(sources);
        await ReadAsync(area, null, cancellationToken).ConfigureAwait(false);
        await ReadStationsAsync(area, sources.Options.MaxStationDistanceMeters, sources.TidePredictions is not null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads what decides which station's water level or current applies in an
    /// area: the S-104 and S-111 datasets within a station's reach of it, and,
    /// where there is a station to reach from, the charts between, since a level
    /// doesn't cross charted land.
    /// </summary>
    /// <param name="area">Boxes that make up the area, most wanted first.</param>
    /// <param name="reachMeters">How far a station's level applies, in metres.</param>
    /// <param name="hasPredictions">Whether the host predicts levels at stations of its own, which are in no dataset.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    public async Task ReadStationsAsync(IReadOnlyList<GeoBoundingBox> area, double reachMeters, bool hasPredictions, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(area);
        IReadOnlyList<GeoBoundingBox> within = [.. area.Select(b => b.Expand(reachMeters))];
        await ReadAsync(within, StationProducts, cancellationToken).ConfigureAwait(false);
        if (hasPredictions || _catalog.Datasets.Any(d => StationProducts.Contains(d.Spec.Name) && within.Any(b => b.Meets(d.Bounds))))
            await ReadAsync(within, ChartProducts, cancellationToken).ConfigureAwait(false);
    }
}
