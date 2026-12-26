using System.Text.Json.Nodes;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Rendering.Scene;

namespace EncDotNet.S100.Cli.Infrastructure.Tiles;

/// <summary>
/// One dataset of a <see cref="TileRenderSession"/> (issue #1933): what the
/// tiles need to know about it without portraying it. A chart cell that
/// doesn't vary with time is indexed and closed (<see cref="IsCell"/>), then
/// opened again and portrayed only when a tile it reaches is drawn
/// (<see cref="PreparedCellCache"/>). Any other dataset stays open
/// (<see cref="Resident"/>) and is portrayed with each scene, as before.
/// </summary>
internal sealed class TileDataset
{
    private TileDataset(
        string path,
        string spec,
        string name,
        bool applyUpdates,
        IDatasetProcessor? resident,
        VectorCellSummary? cell,
        BoundingBox? extent,
        string productSpec,
        bool isVector,
        int? declaredMinimumScale,
        DatasetTiming? timing,
        JsonObject description,
        DatasetSourceFile? sourceFile)
    {
        SourceFile = sourceFile;
        Path = path;
        Spec = spec;
        Name = name;
        ApplyUpdates = applyUpdates;
        Resident = resident;
        Cell = cell;
        Extent = extent;
        ProductSpec = productSpec;
        IsVector = isVector;
        DeclaredMinimumScale = declaredMinimumScale;
        Timing = timing;
        Description = description;
        WorldExtent = ToWorld(extent);
    }

    /// <summary>The full path of the dataset file; in an exchange set's archive, the path that identifies it.</summary>
    public string Path { get; }

    /// <summary>Where to read it when it's in an exchange set; otherwise <see langword="null"/>.</summary>
    public DatasetSourceFile? SourceFile { get; }

    /// <summary>The product specification it was detected as (<c>S-57</c>, <c>S-101</c>, …).</summary>
    public string Spec { get; }

    /// <summary>The file name.</summary>
    public string Name { get; }

    /// <summary>Whether its sibling update files are applied when it is opened.</summary>
    public bool ApplyUpdates { get; }

    /// <summary>The open dataset, or <see langword="null"/> for a chart cell opened on demand.</summary>
    public IDatasetProcessor? Resident { get; }

    /// <summary>
    /// A chart cell's portrayal-wide values (<see cref="IVectorCellSummary"/>),
    /// or <see langword="null"/> for a resident dataset.
    /// </summary>
    public VectorCellSummary? Cell { get; }

    /// <summary>Whether this is a chart cell opened on demand rather than a resident dataset.</summary>
    public bool IsCell => Cell is not null;

    /// <summary>The WGS-84 extent of its data, or <see langword="null"/> when unknown.</summary>
    public BoundingBox? Extent { get; }

    /// <summary>
    /// The EPSG:3857 extent, or <see langword="null"/> when it may reach
    /// anywhere: unknown, or crossing or past the antimeridian.
    /// </summary>
    public (double MinX, double MinY, double MaxX, double MaxY)? WorldExtent { get; }

    /// <summary>The specification its portrayal names (<c>S-101</c>, <c>S-401</c> or <c>S-57</c> for a cell).</summary>
    public string ProductSpec { get; }

    /// <summary>Whether it is portrayed as vector data rather than a coverage.</summary>
    public bool IsVector { get; }

    /// <summary>Its metadata's minimum display scale (for the default zoom range under <c>--bbox</c>).</summary>
    public int? DeclaredMinimumScale { get; }

    /// <summary>How it picks its time step, or <see langword="null"/> when it doesn't vary with time.</summary>
    public DatasetTiming? Timing { get; }

    /// <summary>
    /// Its <c>/datasets</c> entry without the id, coverage, timing and layer
    /// (<see cref="DatasetsDocument.Describe"/>). Shared: clone it before use.
    /// </summary>
    public JsonObject Description { get; }

    /// <summary>
    /// Indexes <paramref name="processor"/>. A chart cell that doesn't vary
    /// with time becomes a cell, and the caller closes the processor;
    /// otherwise it becomes the <see cref="Resident"/>.
    /// </summary>
    /// <param name="processor">The opened dataset.</param>
    /// <param name="input">What was opened.</param>
    /// <param name="crs">Reprojects coverage extents to WGS-84.</param>
    public static TileDataset Index(IDatasetProcessor processor, TileInput input, ICrsTransformFactory crs)
    {
        ArgumentNullException.ThrowIfNull(processor);
        ArgumentNullException.ThrowIfNull(input);
        var path = System.IO.Path.GetFullPath(input.Path);
        var timing = DatasetTiming.Of(processor);
        BoundingBox? extent;
        try
        {
            extent = processor.Metadata.GetGeographicExtent(crs);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            extent = null;
        }

        int? declaredMinimum;
        try
        {
            declaredMinimum = processor.Metadata.DisplayScale?.Minimum;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            declaredMinimum = null;
        }

        var name = System.IO.Path.GetFileName(path);
        var cell = timing is null && processor is IVectorCellSummary summary ? summary.CellSummary : null;
        return new TileDataset(
            path,
            input.Spec,
            name,
            input.ApplyUpdates,
            cell is null ? processor : null,
            cell,
            extent,
            processor.Spec.Name,
            processor is IVectorPortrayalSource,
            declaredMinimum,
            timing,
            DatasetsDocument.Describe(processor, name, extent),
            input.SourceFile);
    }

    /// <summary>
    /// Whether the dataset's extent comes within the EPSG:3857 box, on
    /// either side of the antimeridian; a dataset whose extent isn't known
    /// reaches every box.
    /// </summary>
    public bool Reaches(double minX, double minY, double maxX, double maxY)
    {
        if (WorldExtent is not { } extent)
            return true;
        if (extent.MaxY < minY || extent.MinY > maxY)
            return false;

        double world = 2.0 * XyzTileGrid.Extent;
        for (int shift = -1; shift <= 1; shift++)
        {
            double offset = shift * world;
            if (extent.MaxX + offset >= minX && extent.MinX + offset <= maxX)
                return true;
        }

        return false;
    }

    private static (double MinX, double MinY, double MaxX, double MaxY)? ToWorld(BoundingBox? extent)
    {
        if (extent is null
            || extent.WestLongitude > extent.EastLongitude
            || extent.WestLongitude < -180 || extent.EastLongitude > 180
            || double.IsNaN(extent.SouthLatitude) || double.IsNaN(extent.NorthLatitude))
        {
            return null;
        }

        var (minX, minY) = WebMercator.FromLonLat(extent.WestLongitude, extent.SouthLatitude);
        var (maxX, maxY) = WebMercator.FromLonLat(extent.EastLongitude, extent.NorthLatitude);
        return (minX, minY, maxX, maxY);
    }
}
