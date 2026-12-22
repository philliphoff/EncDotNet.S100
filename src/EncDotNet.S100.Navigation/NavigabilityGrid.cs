using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Navigation;

/// <summary>What one cell of a <see cref="NavigabilityGrid"/> is.</summary>
public enum NavigabilityCellClass : byte
{
    /// <summary>No loaded chart covers the cell.</summary>
    Uncharted = 0,

    /// <summary>A loaded chart charts land at the cell's centre.</summary>
    Land = 1,

    /// <summary>Charted water at least the minimum depth, with no danger in the cell: the boat can go here.</summary>
    Navigable = 2,

    /// <summary>Charted water shallower than the minimum depth (drying ground included).</summary>
    Shoal = 3,

    /// <summary>
    /// Charted water with a danger (wreck, obstruction or rock) in the cell at
    /// or shallower than the hazard depth, a structure standing in it (one
    /// that raises the SafetyContour alert such as a breakwater, pier, pontoon
    /// or hulk, or a pile, platform or other structure the hazards check flags),
    /// or an overhead feature whose charted vertical clearance is at or below
    /// <see cref="NavigabilityGridRequest.SafetyHeightMeters"/>.
    /// </summary>
    Hazard = 4,

    /// <summary>Charted water with no charted depth.</summary>
    NoDepth = 5,
}

/// <summary>What a <see cref="NavigabilityGrid"/> covers and how it judges a cell.</summary>
/// <param name="Extent">The box, in WGS-84. An east longitude less than the west one crosses the antimeridian.</param>
/// <param name="CellMeters">The cell size in metres, along both axes (at the box's middle latitude for longitude).</param>
/// <param name="MinimumDepthMeters">
/// The least charted depth a cell needs to be <see cref="NavigabilityCellClass.Navigable"/>, in metres:
/// typically the draft plus the clearance wanted, or the safety contour.
/// </param>
/// <param name="HazardDepthMeters">
/// Dangers whose depth is at or shallower than this mark their cells
/// <see cref="NavigabilityCellClass.Hazard"/>, as do dangers with no known depth;
/// <c>null</c> uses <paramref name="MinimumDepthMeters"/>.
/// </param>
/// <param name="IncludeHazards">Whether to read the charted dangers at all.</param>
/// <param name="SafetyHeightMeters">
/// The vessel's Safety Height (air draft plus required air gap), in metres:
/// overhead features whose portrayal raises <see cref="RouteFindingAlert.NavHazard"/>
/// and whose charted vertical clearance is at or below this mark their cells
/// <see cref="NavigabilityCellClass.Hazard"/>; <c>null</c> does not block
/// overhead features.
/// </param>
/// <param name="WaterLevel">
/// Optional water-level field applied to charted depths before classifying cells as
/// <see cref="NavigabilityCellClass.Navigable"/> or <see cref="NavigabilityCellClass.Shoal"/>
/// (effective depth = charted depth + applied height; both positive and negative tides apply).
/// Where coverage is missing, <see cref="WaterLevelStatus.NoData"/>, or the vertical datum
/// differs from the charted depth's (<see cref="WaterLevelStatus.DatumMismatch"/>), the cell
/// falls back conservatively to static charted depth (0 m adjustment). Charted dangers and
/// structures remain judged conservatively at static chart datum (matching <see cref="ChartCheck"/>).
/// <c>null</c> uses static charted depths.
/// </param>
public sealed record NavigabilityGridRequest(
    BoundingBox Extent,
    double CellMeters,
    double MinimumDepthMeters,
    double? HazardDepthMeters = null,
    bool IncludeHazards = true,
    double? SafetyHeightMeters = null,
    IWaterLevelField? WaterLevel = null)
{
    /// <summary>The most cells a grid may have.</summary>
    public const int MaxCells = 6_000_000;

    /// <summary>The number of rows and columns the request gives.</summary>
    /// <returns>The rows and columns.</returns>
    public (int Rows, int Columns) Size()
    {
        var (latStep, lonStep, span) = Steps();
        var rows = Math.Max(1, (int)Math.Ceiling((Extent.NorthLatitude - Extent.SouthLatitude) / latStep));
        var columns = Math.Max(1, (int)Math.Ceiling(span / lonStep));
        return (rows, columns);
    }

    /// <summary>The cell count the request gives, as a long so a huge box doesn't overflow.</summary>
    /// <returns>The cell count.</returns>
    public long CellCount()
    {
        var (latStep, lonStep, span) = Steps();
        var rows = Math.Max(1L, (long)Math.Ceiling((Extent.NorthLatitude - Extent.SouthLatitude) / latStep));
        var columns = Math.Max(1L, (long)Math.Ceiling(span / lonStep));
        return rows * columns;
    }

    /// <summary>The smallest cell size, in metres, that keeps the box within a cell count.</summary>
    /// <param name="maxCells">The cell count.</param>
    /// <returns>The cell size, rounded up to a whole metre.</returns>
    public double CellMetersFor(long maxCells)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCells, 1);
        var midLat = (Extent.SouthLatitude + Extent.NorthLatitude) / 2;
        var height = (Extent.NorthLatitude - Extent.SouthLatitude) * PassageGeodesy.MetersPerDegreeLatitude;
        var width = LongitudeSpan() * PassageGeodesy.MetersPerDegreeLatitude * Math.Max(Math.Cos(midLat * Math.PI / 180), 1e-6);
        var cell = Math.Sqrt(Math.Max(height, 1) * Math.Max(width, 1) / maxCells);
        while ((this with { CellMeters = Math.Ceiling(cell) }).CellCount() > maxCells)
        {
            cell *= 1.05;
        }

        return Math.Ceiling(cell);
    }

    internal (double LatStep, double LonStep, double LonSpan) Steps()
    {
        var midLat = (Extent.SouthLatitude + Extent.NorthLatitude) / 2;
        var latStep = CellMeters / PassageGeodesy.MetersPerDegreeLatitude;
        var lonStep = CellMeters / (PassageGeodesy.MetersPerDegreeLatitude * Math.Max(Math.Cos(midLat * Math.PI / 180), 1e-6));
        return (latStep, lonStep, LongitudeSpan());
    }

    private double LongitudeSpan()
    {
        var span = Extent.EastLongitude - Extent.WestLongitude;
        return span < 0 ? span + 360 : span;
    }
}

/// <summary>A cell of a <see cref="NavigabilityGrid"/>.</summary>
/// <param name="Row">The row, from the south.</param>
/// <param name="Column">The column, from the west.</param>
public readonly record struct NavigabilityCell(int Row, int Column);

/// <summary>
/// Whether two positions are joined through navigable cells, and the
/// narrowest place on the widest way between them.
/// </summary>
/// <param name="Connected">Whether a way through navigable cells joins them.</param>
/// <param name="From">The cell of the first position, or <c>null</c> when it's off the grid.</param>
/// <param name="To">The cell of the second position, or <c>null</c> when it's off the grid.</param>
/// <param name="Reason">
/// Why they aren't connected: <c>from_off_grid</c>, <c>to_off_grid</c>,
/// <c>from_not_navigable</c>, <c>to_not_navigable</c> or
/// <c>no_navigable_way</c>; <c>null</c> when they are.
/// </param>
/// <param name="Narrowest">
/// The cell where the widest way between them is narrowest (by
/// <see cref="NavigabilityGrid.ClearanceMeters"/>), or <c>null</c> when they
/// aren't connected.
/// </param>
/// <param name="NarrowestClearanceMeters">
/// At <paramref name="Narrowest"/>, the distance from the cell's centre to
/// the nearest cell that isn't navigable, in metres.
/// </param>
public sealed record NavigabilityConnection(
    bool Connected,
    NavigabilityCell? From,
    NavigabilityCell? To,
    string? Reason,
    NavigabilityCell? Narrowest = null,
    double? NarrowestClearanceMeters = null);

/// <summary>
/// Water, land and charted depth over a box on a regular grid, with
/// overlapping cells resolved as the route check resolves them: for each
/// cell its class (<see cref="NavigabilityCellClass"/>), its least charted
/// depth, and whether a charted danger is in it. Built by
/// <see cref="Build(RouteCheckSources, NavigabilityGridRequest, CancellationToken)"/>.
/// </summary>
/// <remarks>
/// <para>
/// A cell's class comes from the water mask at its centre
/// (<see cref="IWaterMask"/>: finest chart cell wins). Its least depth is the
/// shoalest charted depth (<see cref="IChartedDepthSource"/>: S-102, else
/// the finest S-101 cell's dredged or depth area) at its centre and its four
/// corners, so a depth contour through the cell counts its shoaler side.
/// When <see cref="NavigabilityGridRequest.WaterLevel"/> is supplied, the
/// water-level height is sampled on a coarse sub-grid (with vertical datum
/// validation matching <see cref="ClearanceCheck"/>) and applied as an overlay
/// before thresholding navigable vs shoal cells; missing coverage, NoData, or
/// a datum mismatch falls back conservatively to static charted depth (0 m).
/// Charted dangers and structures always remain judged conservatively at
/// static chart datum, matching <see cref="ChartCheck"/>.
/// </para>
/// <para>
/// The grid is the base the route planning tools search over: the nearest
/// navigable point (#1559) and route suggestions (#1560) read
/// <see cref="IsNavigable(int, int)"/> and <see cref="ClearanceMeters"/>.
/// </para>
/// <para>Safe to read from several threads at once once built.</para>
/// </remarks>
public sealed class NavigabilityGrid
{
    private const double WaterLevelSampleStepMeters = 250.0;

    private readonly NavigabilityCellClass[] _classes;
    private readonly float[] _depths;
    private readonly bool[] _hazards;
    private readonly object _gate = new();
    private float[]? _clearance;
    private int[]? _components;
    private int[]? _componentSizes;

    private NavigabilityGrid(
        NavigabilityGridRequest request,
        WaterMaskGrid centres,
        NavigabilityCellClass[] classes,
        float[] depths,
        bool[] hazards,
        IReadOnlyList<string> dangerDatasets)
    {
        Request = request;
        Centres = centres;
        _classes = classes;
        _depths = depths;
        _hazards = hazards;
        HazardDatasets = dangerDatasets;
    }

    /// <summary>The request the grid was built for.</summary>
    public NavigabilityGridRequest Request { get; }

    /// <summary>The cell centres, as a grid of points: row 0 is the southernmost row, column 0 the westernmost.</summary>
    public WaterMaskGrid Centres { get; }

    /// <summary>The number of rows.</summary>
    public int Rows => Centres.Rows;

    /// <summary>The number of columns.</summary>
    public int Columns => Centres.Columns;

    /// <summary>The cell size in metres.</summary>
    public double CellMeters => Request.CellMeters;

    /// <summary>The least depth a cell needs to be navigable, in metres.</summary>
    public double MinimumDepthMeters => Request.MinimumDepthMeters;

    /// <summary>The datasets whose dangers marked a cell.</summary>
    public IReadOnlyList<string> HazardDatasets { get; }

    /// <summary>Every cell's class, row by row from the south-west.</summary>
    public ReadOnlySpan<NavigabilityCellClass> Classes => _classes;

    /// <summary>Every cell's least depth in metres (positive down; adjusted by <see cref="NavigabilityGridRequest.WaterLevel"/> where applied), row by row from the south-west; NaN where there's none.</summary>
    public ReadOnlySpan<float> LeastDepths => _depths;

    /// <summary>Whether each cell has a danger in it, row by row from the south-west.</summary>
    public ReadOnlySpan<bool> Hazards => _hazards;

    /// <summary>The class of a cell.</summary>
    /// <param name="row">The row.</param>
    /// <param name="column">The column.</param>
    /// <returns>The class.</returns>
    public NavigabilityCellClass ClassAt(int row, int column) => _classes[Index(row, column)];

    /// <summary>The least depth of a cell in metres (adjusted by <see cref="NavigabilityGridRequest.WaterLevel"/> where applied), or <c>null</c>.</summary>
    /// <param name="row">The row.</param>
    /// <param name="column">The column.</param>
    /// <returns>The depth, or <c>null</c>.</returns>
    public double? LeastDepthAt(int row, int column) =>
        _depths[Index(row, column)] is var d && !float.IsNaN(d) ? d : null;

    /// <summary>Whether a cell is navigable.</summary>
    /// <param name="row">The row.</param>
    /// <param name="column">The column.</param>
    /// <returns><c>true</c> when it is.</returns>
    public bool IsNavigable(int row, int column) =>
        row >= 0 && column >= 0 && row < Rows && column < Columns
        && _classes[Index(row, column)] == NavigabilityCellClass.Navigable;

    /// <summary>The centre of a cell.</summary>
    /// <param name="cell">The cell.</param>
    /// <returns>The centre, with its longitude in −180…180°.</returns>
    public GeoPosition CenterOf(NavigabilityCell cell) => Centres.PositionAt(cell.Row, cell.Column);

    /// <summary>The cell a position falls in, or <c>null</c> when it's off the grid.</summary>
    /// <param name="position">The position.</param>
    /// <returns>The cell, or <c>null</c>.</returns>
    public NavigabilityCell? CellAt(GeoPosition position)
    {
        var row = (int)Math.Floor(((position.Latitude - Centres.South) / Centres.LatitudeStep) + 0.5);
        var dLon = (((position.Longitude - Centres.West) + 540) % 360) - 180;
        if (dLon < -Centres.LongitudeStep)
        {
            dLon += 360;
        }

        var column = (int)Math.Floor((dLon / Centres.LongitudeStep) + 0.5);
        return row < 0 || column < 0 || row >= Rows || column >= Columns ? null : new NavigabilityCell(row, column);
    }

    /// <summary>
    /// The distance from a cell's centre to the centre of the nearest cell
    /// that isn't navigable, in metres; 0 for a cell that isn't navigable.
    /// The grid's edge isn't an obstacle, and a cell with no obstacle
    /// anywhere on the grid takes the grid's width plus height. Worked out
    /// once for the whole grid (a chamfer distance, within about 8 % of the
    /// straight one).
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="column">The column.</param>
    /// <returns>The clearance in metres.</returns>
    public double ClearanceMeters(int row, int column) => Clearance()[Index(row, column)] * CellMeters;

    /// <summary>
    /// The connected areas of navigable cells (cells joined through their
    /// four sides): each cell's area number, or −1 where it isn't navigable.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="column">The column.</param>
    /// <returns>The area number, or −1.</returns>
    public int ComponentAt(int row, int column) => Components().Labels[Index(row, column)];

    /// <summary>The number of cells in each connected navigable area, by area number.</summary>
    public IReadOnlyList<int> ComponentSizes => Components().Sizes;

    /// <summary>
    /// Whether two positions are joined through navigable cells, and if so
    /// the narrowest place on the widest way between them.
    /// </summary>
    /// <param name="from">The first position.</param>
    /// <param name="to">The second position.</param>
    /// <returns>The connection.</returns>
    public NavigabilityConnection Connect(GeoPosition from, GeoPosition to)
    {
        var a = CellAt(from);
        var b = CellAt(to);
        if (a is not { } start)
        {
            return new NavigabilityConnection(false, a, b, "from_off_grid");
        }

        if (b is not { } end)
        {
            return new NavigabilityConnection(false, a, b, "to_off_grid");
        }

        if (!IsNavigable(start.Row, start.Column))
        {
            return new NavigabilityConnection(false, a, b, "from_not_navigable");
        }

        if (!IsNavigable(end.Row, end.Column))
        {
            return new NavigabilityConnection(false, a, b, "to_not_navigable");
        }

        if (ComponentAt(start.Row, start.Column) != ComponentAt(end.Row, end.Column))
        {
            return new NavigabilityConnection(false, a, b, "no_navigable_way");
        }

        var (narrowest, clearance) = WidestWayBottleneck(start, end);
        return new NavigabilityConnection(true, a, b, null, narrowest, clearance);
    }

    /// <summary>
    /// Whether a cell is navigable with room to spare: navigable, and with at
    /// least <paramref name="clearanceMeters"/> from the edge of the nearest
    /// cell that isn't (its centre's clearance less half a cell).
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="column">The column.</param>
    /// <param name="clearanceMeters">The room wanted, in metres; 0 for none.</param>
    /// <returns><c>true</c> when the cell qualifies.</returns>
    public bool IsNavigable(int row, int column, double clearanceMeters) =>
        IsNavigable(row, column)
        && (clearanceMeters <= 0 || ClearanceMeters(row, column) - (CellMeters / 2) >= clearanceMeters);

    /// <summary>
    /// The navigable cell nearest a position (#1559): of the cells with at
    /// least <paramref name="clearanceMeters"/> of room
    /// (<see cref="IsNavigable(int, int, double)"/>) within
    /// <paramref name="maxDistanceMeters"/>, the one whose centre is nearest.
    /// </summary>
    /// <param name="position">The position.</param>
    /// <param name="clearanceMeters">The room wanted round the cell, in metres; 0 for none.</param>
    /// <param name="maxDistanceMeters">How far to look, in metres.</param>
    /// <param name="accept">Further test a cell must pass, or <c>null</c>.</param>
    /// <returns>The cell and the distance to its centre in metres, or <c>null</c> when none qualifies.</returns>
    public (NavigabilityCell Cell, double DistanceMeters)? NearestNavigable(
        GeoPosition position,
        double clearanceMeters,
        double maxDistanceMeters,
        Func<NavigabilityCell, bool>? accept = null)
    {
        // Rows and columns within the distance, by the grid's own steps.
        var span = Math.Max(0, maxDistanceMeters) + CellMeters;
        var rowSpan = (int)Math.Ceiling(span / CellMeters) + 1;
        var colSpan = (int)Math.Ceiling(span / (Centres.LongitudeStep * PassageGeodesy.MetersPerDegreeLatitude
            * Math.Max(0.01, Math.Cos(position.Latitude * Math.PI / 180)))) + 1;
        var row0 = (int)Math.Round((position.Latitude - Centres.South) / Centres.LatitudeStep);
        var dLon = (((position.Longitude - Centres.West) + 540) % 360) - 180;
        if (dLon < -Centres.LongitudeStep)
        {
            dLon += 360;
        }

        var col0 = (int)Math.Round(dLon / Centres.LongitudeStep);
        (NavigabilityCell Cell, double DistanceMeters)? best = null;
        for (var r = Math.Max(0, row0 - rowSpan); r <= Math.Min(Rows - 1, row0 + rowSpan); r++)
        {
            for (var c = Math.Max(0, col0 - colSpan); c <= Math.Min(Columns - 1, col0 + colSpan); c++)
            {
                if (!IsNavigable(r, c, clearanceMeters))
                {
                    continue;
                }

                var cell = new NavigabilityCell(r, c);
                var distance = PassageGeodesy.GreatCircleDistanceMeters(position, CenterOf(cell));
                if (distance > maxDistanceMeters || (best is { } b && distance >= b.DistanceMeters))
                {
                    continue;
                }

                if (accept is null || accept(cell))
                {
                    best = (cell, distance);
                }
            }
        }

        return best;
    }

    /// <summary>Builds the grid from the loaded data.</summary>
    /// <param name="sources">The route-check sources: the water mask, charted depth and, for dangers, the charts.</param>
    /// <param name="request">The box, cell size and depths.</param>
    /// <param name="cancellationToken">Cancels the build.</param>
    /// <returns>The grid.</returns>
    /// <exception cref="ArgumentException">The request is out of range: no cell size, no box, or more than <see cref="NavigabilityGridRequest.MaxCells"/> cells.</exception>
    public static NavigabilityGrid Build(RouteCheckSources sources, NavigabilityGridRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRequest(sources, request);

        var (rows, columns) = request.Size();
        var (latStep, lonStep, _) = request.Steps();
        var count = rows * columns;
        var south = request.Extent.SouthLatitude;
        var west = request.Extent.WestLongitude;
        var centres = new WaterMaskGrid(south + (latStep / 2), west + (lonStep / 2), latStep, lonStep, rows, columns);
        var corners = new WaterMaskGrid(south, west, latStep, lonStep, rows + 1, columns + 1);

        // Land and water at the centres.
        var water = new WaterMaskClass[count];
        if (sources.WaterMask is { } mask)
        {
            mask.Classify(centres, water);
        }
        else
        {
            Array.Fill(water, WaterMaskClass.Uncharted);
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Least depth: the shoalest of the centre and the four corners.
        var depths = new float[count];
        Array.Fill(depths, float.NaN);
        if (sources.Depth is { } depthSource)
        {
            depthSource.Sample(centres, depths);
            cancellationToken.ThrowIfCancellationRequested();
            var cornerDepths = new float[corners.Count];
            depthSource.Sample(corners, cornerDepths);
            var stride = columns + 1;
            for (var row = 0; row < rows; row++)
            {
                for (var col = 0; col < columns; col++)
                {
                    var i = (row * columns) + col;
                    var c = (row * stride) + col;
                    var least = depths[i];
                    least = Shoaler(least, cornerDepths[c]);
                    least = Shoaler(least, cornerDepths[c + 1]);
                    least = Shoaler(least, cornerDepths[c + stride]);
                    least = Shoaler(least, cornerDepths[c + stride + 1]);
                    depths[i] = least;
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        var hazards = new bool[count];
        var hazardDatasets = new SortedSet<string>(StringComparer.Ordinal);
        if (request.IncludeHazards && sources.Charts is { } charts)
        {
            MarkDangers(charts, request, centres, hazards, hazardDatasets, cancellationToken);
        }

        if (request.WaterLevel is { } waterLevel && sources.Depth is { } waterDepthSource)
        {
            ApplyWaterLevel(centres, new WaterView(water), depths, waterDepthSource, waterLevel, request.CellMeters, cancellationToken);
        }

        var minimum = request.MinimumDepthMeters;
        var classes = new NavigabilityCellClass[count];
        for (var i = 0; i < count; i++)
        {
            classes[i] = ClassifyCell(water[i], hazards[i], depths[i], minimum);
        }

        return new NavigabilityGrid(request, centres, classes, depths, hazards, [.. hazardDatasets]);
    }

    /// <summary>
    /// Builds a grid snapped outward to the shared geographic tile lattice on
    /// <see cref="RouteCheckSources.TileCache"/>, reusing cached depth-independent
    /// water/depth base tiles and per-depth / safety-height hazard tiles across calls.
    /// </summary>
    internal static NavigabilityGrid BuildTiled(RouteCheckSources sources, NavigabilityGridRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRequest(sources, request);

        var lonSpan = request.Extent.EastLongitude - request.Extent.WestLongitude;
        if (lonSpan < 0)
        {
            lonSpan += 360.0;
        }

        if (lonSpan >= 180.0 || !NavigabilityTileCache.TileLattice.TryCreate(request.Extent, request.CellMeters, out var lattice))
        {
            return Build(sources, request, cancellationToken);
        }

        var rowStart = (long)Math.Floor(request.Extent.SouthLatitude / lattice.LatStep);
        var rowEnd = Math.Max(rowStart + 1, (long)Math.Ceiling(request.Extent.NorthLatitude / lattice.LatStep));
        var westOffset = Wrap(request.Extent.WestLongitude) + 180.0;
        var colStart = (long)Math.Floor(westOffset / lattice.LonStep);
        var colEnd = Math.Max(colStart + 1, (long)Math.Ceiling((westOffset + lonSpan) / lattice.LonStep));
        var rowsLong = rowEnd - rowStart;
        var colsLong = colEnd - colStart;
        if (rowsLong > int.MaxValue || colsLong > int.MaxValue || rowsLong * colsLong > NavigabilityGridRequest.MaxCells)
        {
            return Build(sources, request, cancellationToken);
        }

        var rows = (int)rowsLong;
        var columns = (int)colsLong;
        var count = rows * columns;
        var centres = new WaterMaskGrid(
            (rowStart + 0.5) * lattice.LatStep,
            Wrap(-180.0 + ((colStart + 0.5) * lattice.LonStep)),
            lattice.LatStep,
            lattice.LonStep,
            rows,
            columns);

        // Fast path when no source is configured (e.g. RouteCheckSources.Empty):
        // avoid polluting any cache instance.
        if (sources.WaterMask is null && sources.Depth is null && (!request.IncludeHazards || sources.Charts is null))
        {
            var emptyClasses = new NavigabilityCellClass[count];
            var emptyDepths = new float[count];
            Array.Fill(emptyDepths, float.NaN);
            return new NavigabilityGrid(request, centres, emptyClasses, emptyDepths, new bool[count], []);
        }

        var cache = sources.TileCache;
        var water = new byte[count];
        var depths = new float[count];
        var hazards = new bool[count];
        var hazardDatasets = new SortedSet<string>(StringComparer.Ordinal);

        const int tileSize = NavigabilityTileCache.TileSize;
        var tileRowStart = NavigabilityTileCache.FloorDiv(rowStart, tileSize);
        var tileRowEnd = NavigabilityTileCache.FloorDiv(rowEnd - 1, tileSize);
        var tileColStart = NavigabilityTileCache.FloorDiv(colStart, tileSize);
        var tileColEnd = NavigabilityTileCache.FloorDiv(colEnd - 1, tileSize);

        var includeHazards = request.IncludeHazards && sources.Charts is not null;
        var effectiveHazardDepth = request.HazardDepthMeters ?? request.MinimumDepthMeters;
        var minDepthBits = NavigabilityTileCache.DoubleBits(request.MinimumDepthMeters);
        var hazardDepthBits = NavigabilityTileCache.DoubleBits(effectiveHazardDepth);
        var safetyHeightBits = NavigabilityTileCache.NullableDoubleBits(request.SafetyHeightMeters);

        for (var tileRow = tileRowStart; tileRow <= tileRowEnd; tileRow++)
        {
            var globalRowMin = Math.Max(rowStart, tileRow * tileSize);
            var globalRowMax = Math.Min(rowEnd - 1, ((tileRow + 1) * tileSize) - 1);
            var localRowStart = (int)(globalRowMin - (tileRow * tileSize));
            var copyRows = (int)(globalRowMax - globalRowMin + 1);
            var destRowStart = (int)(globalRowMin - rowStart);

            for (var rawTileCol = tileColStart; rawTileCol <= tileColEnd; rawTileCol++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var globalColMin = Math.Max(colStart, rawTileCol * tileSize);
                var globalColMax = Math.Min(colEnd - 1, ((rawTileCol + 1) * tileSize) - 1);
                var localColStart = (int)(globalColMin - (rawTileCol * tileSize));
                var copyCols = (int)(globalColMax - globalColMin + 1);
                var destColStart = (int)(globalColMin - colStart);

                var wrappedTileCol = NavigabilityTileCache.FloorMod(rawTileCol, lattice.TotalTilesLon);
                var key = new NavigabilityTileCache.TileKey(lattice.CellMetersBits, lattice.LatBand, tileRow, wrappedTileCol);
                var capturedTileRow = tileRow;
                var capturedTileCol = wrappedTileCol;
                var baseTile = cache.GetOrAddBaseTile(key, () => BuildBaseTile(sources, lattice, capturedTileRow, capturedTileCol));

                for (var r = 0; r < copyRows; r++)
                {
                    var srcOffset = ((localRowStart + r) * tileSize) + localColStart;
                    var dstOffset = ((destRowStart + r) * columns) + destColStart;
                    baseTile.Water.AsSpan(srcOffset, copyCols).CopyTo(water.AsSpan(dstOffset, copyCols));
                    baseTile.LeastDepths.AsSpan(srcOffset, copyCols).CopyTo(depths.AsSpan(dstOffset, copyCols));
                }

                if (includeHazards && sources.Charts is { } charts)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var hazardKey = new NavigabilityTileCache.HazardTileKey(key, minDepthBits, hazardDepthBits, safetyHeightBits);
                    var hazardTile = cache.GetOrAddHazardTile(
                        hazardKey,
                        () => BuildHazardTile(charts, lattice, capturedTileRow, capturedTileCol, request.MinimumDepthMeters, effectiveHazardDepth, request.SafetyHeightMeters));

                    var localRowEnd = localRowStart + copyRows - 1;
                    var localColEnd = localColStart + copyCols - 1;
                    foreach (var entry in hazardTile.Entries)
                    {
                        var anyInSlice = false;
                        foreach (var idx in entry.Cells)
                        {
                            var lr = idx / tileSize;
                            var lc = idx % tileSize;
                            if (lr >= localRowStart && lr <= localRowEnd && lc >= localColStart && lc <= localColEnd)
                            {
                                var dstRow = destRowStart + (lr - localRowStart);
                                var dstCol = destColStart + (lc - localColStart);
                                hazards[(dstRow * columns) + dstCol] = true;
                                anyInSlice = true;
                            }
                        }

                        if (anyInSlice)
                        {
                            hazardDatasets.Add(entry.DatasetId);
                        }
                    }
                }
            }
        }

        // Apply water level as a post-assembly overlay so cached base tiles stay
        // depth- and time-independent across snapshots.
        if (request.WaterLevel is { } waterLevel && sources.Depth is { } waterDepthSource)
        {
            ApplyWaterLevel(centres, new WaterView(water), depths, waterDepthSource, waterLevel, request.CellMeters, cancellationToken);
        }

        var minimum = request.MinimumDepthMeters;
        var classes = new NavigabilityCellClass[count];
        for (var i = 0; i < count; i++)
        {
            classes[i] = ClassifyCell((WaterMaskClass)water[i], hazards[i], depths[i], minimum);
        }

        return new NavigabilityGrid(request, centres, classes, depths, hazards, [.. hazardDatasets]);
    }

    // Samples the water-level field on a coarse sub-grid (at ~max(250 m, cellMeters))
    // with vertical-datum checking matching ClearanceCheck, then bilinearly
    // interpolates across each coarse quad. Quads crossing a datum/coverage
    // boundary or containing narrow channels between land corners are refined
    // adaptively so mismatched datums are never added and narrow channels still
    // receive their water level.
    private static void ApplyWaterLevel(
        WaterMaskGrid centres,
        WaterView water,
        float[] depths,
        IChartedDepthSource depthSource,
        IWaterLevelField waterLevel,
        double cellMeters,
        CancellationToken cancellationToken)
    {
        var rows = centres.Rows;
        var columns = centres.Columns;
        var stride = Math.Max(1, (int)Math.Floor(WaterLevelSampleStepMeters / cellMeters));
        var sampleRows = BuildSampleIndices(rows, stride);
        var sampleCols = BuildSampleIndices(columns, stride);
        var sRows = sampleRows.Length;
        var sCols = sampleCols.Length;
        var coarse = new WaterLevelNode[sRows * sCols];

        for (var sr = 0; sr < sRows; sr++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var r = sampleRows[sr];
            for (var sc = 0; sc < sCols; sc++)
            {
                coarse[(sr * sCols) + sc] = SampleWaterLevelNode(centres, water, depths, depthSource, waterLevel, r, sampleCols[sc]);
            }
        }

        Dictionary<(int Row, int Col), WaterLevelNode>? extraSamples = null;
        var quadRows = Math.Max(1, sRows - 1);
        var quadCols = Math.Max(1, sCols - 1);
        for (var qr = 0; qr < quadRows; qr++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var r0 = sampleRows[qr];
            var r1 = sRows > 1 ? sampleRows[qr + 1] : r0;
            var rEnd = qr == quadRows - 1 ? r1 : r1 - 1;
            var nr = sRows > 1 ? qr + 1 : qr;

            for (var qc = 0; qc < quadCols; qc++)
            {
                var c0 = sampleCols[qc];
                var c1 = sCols > 1 ? sampleCols[qc + 1] : c0;
                var cEnd = qc == quadCols - 1 ? c1 : c1 - 1;
                var nc = sCols > 1 ? qc + 1 : qc;

                var sw = coarse[(qr * sCols) + qc];
                var se = coarse[(qr * sCols) + nc];
                var nw = coarse[(nr * sCols) + qc];
                var ne = coarse[(nr * sCols) + nc];

                if (sw.Kind == WaterLevelNodeKind.Applied
                    && se.Kind == WaterLevelNodeKind.Applied
                    && nw.Kind == WaterLevelNodeKind.Applied
                    && ne.Kind == WaterLevelNodeKind.Applied)
                {
                    InterpolateAllApplied(water, depths, columns, r0, r1, c0, c1, r0, rEnd, c0, cEnd, sw.Height, se.Height, nw.Height, ne.Height);
                    continue;
                }

                if (sw.Kind == WaterLevelNodeKind.NotApplied
                    && se.Kind == WaterLevelNodeKind.NotApplied
                    && nw.Kind == WaterLevelNodeKind.NotApplied
                    && ne.Kind == WaterLevelNodeKind.NotApplied)
                {
                    continue;
                }

                var anyApplied = sw.Kind == WaterLevelNodeKind.Applied
                    || se.Kind == WaterLevelNodeKind.Applied
                    || nw.Kind == WaterLevelNodeKind.Applied
                    || ne.Kind == WaterLevelNodeKind.Applied;
                var anyNotApplied = sw.Kind == WaterLevelNodeKind.NotApplied
                    || se.Kind == WaterLevelNodeKind.NotApplied
                    || nw.Kind == WaterLevelNodeKind.NotApplied
                    || ne.Kind == WaterLevelNodeKind.NotApplied;

                if (anyApplied && !anyNotApplied)
                {
                    InterpolateAppliedCorners(water, depths, columns, r0, r1, c0, c1, r0, rEnd, c0, cEnd, sw, se, nw, ne);
                    continue;
                }

                if (!HasWater(water, depths, columns, r0, rEnd, c0, cEnd))
                {
                    continue;
                }

                extraSamples ??= new Dictionary<(int Row, int Col), WaterLevelNode>();
                extraSamples[(r0, c0)] = sw;
                extraSamples[(r0, c1)] = se;
                extraSamples[(r1, c0)] = nw;
                extraSamples[(r1, c1)] = ne;

                ApplyBoundarySubQuad(
                    centres,
                    water,
                    depths,
                    depthSource,
                    waterLevel,
                    extraSamples,
                    r0,
                    rEnd,
                    c0,
                    cEnd,
                    cancellationToken);
            }
        }
    }

    private static void ApplyBoundarySubQuad(
        WaterMaskGrid centres,
        WaterView water,
        float[] depths,
        IChartedDepthSource depthSource,
        IWaterLevelField waterLevel,
        Dictionary<(int Row, int Col), WaterLevelNode> cache,
        int rStart,
        int rEnd,
        int cStart,
        int cEnd,
        CancellationToken cancellationToken)
    {
        if (!HasWater(water, depths, centres.Columns, rStart, rEnd, cStart, cEnd))
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        var sw = GetOrSample(centres, water, depths, depthSource, waterLevel, cache, rStart, cStart);
        var se = GetOrSample(centres, water, depths, depthSource, waterLevel, cache, rStart, cEnd);
        var nw = GetOrSample(centres, water, depths, depthSource, waterLevel, cache, rEnd, cStart);
        var ne = GetOrSample(centres, water, depths, depthSource, waterLevel, cache, rEnd, cEnd);

        if (sw.Kind == WaterLevelNodeKind.Applied
            && se.Kind == WaterLevelNodeKind.Applied
            && nw.Kind == WaterLevelNodeKind.Applied
            && ne.Kind == WaterLevelNodeKind.Applied)
        {
            InterpolateAllApplied(water, depths, centres.Columns, rStart, rEnd, cStart, cEnd, rStart, rEnd, cStart, cEnd, sw.Height, se.Height, nw.Height, ne.Height);
            return;
        }

        if (sw.Kind == WaterLevelNodeKind.NotApplied
            && se.Kind == WaterLevelNodeKind.NotApplied
            && nw.Kind == WaterLevelNodeKind.NotApplied
            && ne.Kind == WaterLevelNodeKind.NotApplied)
        {
            return;
        }

        var anyApplied = sw.Kind == WaterLevelNodeKind.Applied
            || se.Kind == WaterLevelNodeKind.Applied
            || nw.Kind == WaterLevelNodeKind.Applied
            || ne.Kind == WaterLevelNodeKind.Applied;
        var anyNotApplied = sw.Kind == WaterLevelNodeKind.NotApplied
            || se.Kind == WaterLevelNodeKind.NotApplied
            || nw.Kind == WaterLevelNodeKind.NotApplied
            || ne.Kind == WaterLevelNodeKind.NotApplied;

        if (anyApplied && !anyNotApplied)
        {
            InterpolateAppliedCorners(water, depths, centres.Columns, rStart, rEnd, cStart, cEnd, rStart, rEnd, cStart, cEnd, sw, se, nw, ne);
            return;
        }

        if (rEnd - rStart <= 1 && cEnd - cStart <= 1)
        {
            for (var r = rStart; r <= rEnd; r++)
            {
                for (var c = cStart; c <= cEnd; c++)
                {
                    var node = GetOrSample(centres, water, depths, depthSource, waterLevel, cache, r, c);
                    if (node.Kind == WaterLevelNodeKind.Applied)
                    {
                        depths[(r * centres.Columns) + c] += node.Height;
                    }
                }
            }

            return;
        }

        var splitRows = rEnd > rStart;
        var splitCols = cEnd > cStart;
        var rm = (rStart + rEnd) / 2;
        var cm = (cStart + cEnd) / 2;
        if (splitRows && splitCols)
        {
            ApplyBoundarySubQuad(centres, water, depths, depthSource, waterLevel, cache, rStart, rm, cStart, cm, cancellationToken);
            ApplyBoundarySubQuad(centres, water, depths, depthSource, waterLevel, cache, rStart, rm, cm + 1, cEnd, cancellationToken);
            ApplyBoundarySubQuad(centres, water, depths, depthSource, waterLevel, cache, rm + 1, rEnd, cStart, cm, cancellationToken);
            ApplyBoundarySubQuad(centres, water, depths, depthSource, waterLevel, cache, rm + 1, rEnd, cm + 1, cEnd, cancellationToken);
        }
        else if (splitRows)
        {
            ApplyBoundarySubQuad(centres, water, depths, depthSource, waterLevel, cache, rStart, rm, cStart, cEnd, cancellationToken);
            ApplyBoundarySubQuad(centres, water, depths, depthSource, waterLevel, cache, rm + 1, rEnd, cStart, cEnd, cancellationToken);
        }
        else
        {
            ApplyBoundarySubQuad(centres, water, depths, depthSource, waterLevel, cache, rStart, rEnd, cStart, cm, cancellationToken);
            ApplyBoundarySubQuad(centres, water, depths, depthSource, waterLevel, cache, rStart, rEnd, cm + 1, cEnd, cancellationToken);
        }
    }

    private static WaterLevelNode GetOrSample(
        WaterMaskGrid centres,
        WaterView water,
        float[] depths,
        IChartedDepthSource depthSource,
        IWaterLevelField waterLevel,
        Dictionary<(int Row, int Col), WaterLevelNode> cache,
        int row,
        int col)
    {
        var key = (row, col);
        if (!cache.TryGetValue(key, out var node))
        {
            node = SampleWaterLevelNode(centres, water, depths, depthSource, waterLevel, row, col);
            cache[key] = node;
        }

        return node;
    }

    private static WaterLevelNode SampleWaterLevelNode(
        WaterMaskGrid centres,
        WaterView water,
        float[] depths,
        IChartedDepthSource depthSource,
        IWaterLevelField waterLevel,
        int row,
        int col)
    {
        var idx = (row * centres.Columns) + col;
        if (!water.IsWater(idx) || float.IsNaN(depths[idx]))
        {
            return WaterLevelNode.NoWater;
        }

        var pos = centres.PositionAt(row, col);
        var depthDatum = depthSource.Sample(pos)?.VerticalDatum;
        var resolved = waterLevel.Resolve(pos, depthDatum);
        if (resolved is { Status: WaterLevelStatus.Applied, Sample: { } sample }
            && resolved.Datum != DatumAgreement.Different
            && double.IsFinite(sample.HeightMeters))
        {
            return WaterLevelNode.Applied((float)sample.HeightMeters);
        }

        return WaterLevelNode.NotApplied;
    }

    private static int[] BuildSampleIndices(int length, int stride)
    {
        if (length <= 1)
        {
            return [0];
        }

        var count = ((length - 1) / stride) + 1;
        var hasTail = ((count - 1) * stride) < length - 1;
        var indices = new int[hasTail ? count + 1 : count];
        for (var i = 0; i < count; i++)
        {
            indices[i] = i * stride;
        }

        if (hasTail)
        {
            indices[^1] = length - 1;
        }

        return indices;
    }

    private static bool HasWater(WaterView water, float[] depths, int columns, int rStart, int rEnd, int cStart, int cEnd)
    {
        for (var r = rStart; r <= rEnd; r++)
        {
            var rowOffset = r * columns;
            for (var c = cStart; c <= cEnd; c++)
            {
                var idx = rowOffset + c;
                if (water.IsWater(idx) && !float.IsNaN(depths[idx]))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void InterpolateAllApplied(
        WaterView water,
        float[] depths,
        int columns,
        int r0,
        int r1,
        int c0,
        int c1,
        int rStart,
        int rEnd,
        int cStart,
        int cEnd,
        float hSW,
        float hSE,
        float hNW,
        float hNE)
    {
        var rSpan = r1 - r0;
        var cSpan = c1 - c0;
        for (var r = rStart; r <= rEnd; r++)
        {
            var v = rSpan > 0 ? (double)(r - r0) / rSpan : 0.0;
            var oneMinusV = 1.0 - v;
            var rowOffset = r * columns;
            for (var c = cStart; c <= cEnd; c++)
            {
                var idx = rowOffset + c;
                if (!water.IsWater(idx) || float.IsNaN(depths[idx]))
                {
                    continue;
                }

                var u = cSpan > 0 ? (double)(c - c0) / cSpan : 0.0;
                var oneMinusU = 1.0 - u;
                var height = (oneMinusU * oneMinusV * hSW)
                    + (u * oneMinusV * hSE)
                    + (oneMinusU * v * hNW)
                    + (u * v * hNE);
                depths[idx] = (float)(depths[idx] + height);
            }
        }
    }

    private static void InterpolateAppliedCorners(
        WaterView water,
        float[] depths,
        int columns,
        int r0,
        int r1,
        int c0,
        int c1,
        int rStart,
        int rEnd,
        int cStart,
        int cEnd,
        WaterLevelNode sw,
        WaterLevelNode se,
        WaterLevelNode nw,
        WaterLevelNode ne)
    {
        var meanHeight = 0.0;
        var appliedCount = 0;
        if (sw.Kind == WaterLevelNodeKind.Applied)
        {
            meanHeight += sw.Height;
            appliedCount++;
        }

        if (se.Kind == WaterLevelNodeKind.Applied)
        {
            meanHeight += se.Height;
            appliedCount++;
        }

        if (nw.Kind == WaterLevelNodeKind.Applied)
        {
            meanHeight += nw.Height;
            appliedCount++;
        }

        if (ne.Kind == WaterLevelNodeKind.Applied)
        {
            meanHeight += ne.Height;
            appliedCount++;
        }

        meanHeight /= appliedCount;

        var rSpan = r1 - r0;
        var cSpan = c1 - c0;
        for (var r = rStart; r <= rEnd; r++)
        {
            var v = rSpan > 0 ? (double)(r - r0) / rSpan : 0.0;
            var oneMinusV = 1.0 - v;
            var rowOffset = r * columns;
            for (var c = cStart; c <= cEnd; c++)
            {
                var idx = rowOffset + c;
                if (!water.IsWater(idx) || float.IsNaN(depths[idx]))
                {
                    continue;
                }

                var u = cSpan > 0 ? (double)(c - c0) / cSpan : 0.0;
                var oneMinusU = 1.0 - u;
                var sumWeight = 0.0;
                var sumHeight = 0.0;
                if (sw.Kind == WaterLevelNodeKind.Applied)
                {
                    var w = oneMinusU * oneMinusV;
                    sumWeight += w;
                    sumHeight += w * sw.Height;
                }

                if (se.Kind == WaterLevelNodeKind.Applied)
                {
                    var w = u * oneMinusV;
                    sumWeight += w;
                    sumHeight += w * se.Height;
                }

                if (nw.Kind == WaterLevelNodeKind.Applied)
                {
                    var w = oneMinusU * v;
                    sumWeight += w;
                    sumHeight += w * nw.Height;
                }

                if (ne.Kind == WaterLevelNodeKind.Applied)
                {
                    var w = u * v;
                    sumWeight += w;
                    sumHeight += w * ne.Height;
                }

                var height = sumWeight > 1e-12 ? sumHeight / sumWeight : meanHeight;
                depths[idx] = (float)(depths[idx] + height);
            }
        }
    }

    private enum WaterLevelNodeKind : byte
    {
        NoWater = 0,
        NotApplied = 1,
        Applied = 2,
    }

    private readonly record struct WaterLevelNode(WaterLevelNodeKind Kind, float Height)
    {
        public static WaterLevelNode NoWater => new(WaterLevelNodeKind.NoWater, 0f);

        public static WaterLevelNode NotApplied => new(WaterLevelNodeKind.NotApplied, 0f);

        public static WaterLevelNode Applied(float height) => new(WaterLevelNodeKind.Applied, height);
    }

    private readonly ref struct WaterView
    {
        private readonly ReadOnlySpan<WaterMaskClass> _classes;
        private readonly ReadOnlySpan<byte> _bytes;

        public WaterView(ReadOnlySpan<WaterMaskClass> classes) => _classes = classes;

        public WaterView(ReadOnlySpan<byte> bytes) => _bytes = bytes;

        public bool IsWater(int index) => _bytes.IsEmpty
            ? _classes[index] == WaterMaskClass.Water
            : (WaterMaskClass)_bytes[index] == WaterMaskClass.Water;
    }

    private static void ValidateRequest(RouteCheckSources sources, NavigabilityGridRequest request)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(request);
        if (!(request.CellMeters > 0) || !double.IsFinite(request.CellMeters))
        {
            throw new ArgumentException("The cell size must be a positive number of metres.", nameof(request));
        }

        if (!(request.Extent.NorthLatitude > request.Extent.SouthLatitude))
        {
            throw new ArgumentException("The box's north latitude must be greater than its south latitude.", nameof(request));
        }

        if (request.CellCount() > NavigabilityGridRequest.MaxCells)
        {
            throw new ArgumentException($"The grid would have more than {NavigabilityGridRequest.MaxCells} cells.", nameof(request));
        }

        if (request.SafetyHeightMeters is { } safetyHeight && (!(safetyHeight > 0) || !double.IsFinite(safetyHeight)))
        {
            throw new ArgumentException("The safety height must be a positive number of metres.", nameof(request));
        }
    }

    private static NavigabilityCellClass ClassifyCell(WaterMaskClass water, bool hazard, float depth, double minimum) =>
        water switch
        {
            WaterMaskClass.Uncharted => NavigabilityCellClass.Uncharted,
            WaterMaskClass.Land => NavigabilityCellClass.Land,
            _ when hazard => NavigabilityCellClass.Hazard,
            _ when float.IsNaN(depth) => NavigabilityCellClass.NoDepth,
            _ when depth < minimum => NavigabilityCellClass.Shoal,
            _ => NavigabilityCellClass.Navigable,
        };

    private static NavigabilityTileCache.BaseTile BuildBaseTile(
        RouteCheckSources sources,
        NavigabilityTileCache.TileLattice lattice,
        long tileRow,
        long tileCol)
    {
        const int size = NavigabilityTileCache.TileSize;
        const int count = NavigabilityTileCache.TileCells;
        var centres = lattice.CentresFor(tileRow, tileCol);

        var waterBytes = new byte[count];
        if (sources.WaterMask is { } mask)
        {
            var water = new WaterMaskClass[count];
            mask.Classify(centres, water);
            for (var i = 0; i < count; i++)
            {
                waterBytes[i] = (byte)water[i];
            }
        }
        else
        {
            Array.Fill(waterBytes, (byte)WaterMaskClass.Uncharted);
        }

        var depths = new float[count];
        Array.Fill(depths, float.NaN);
        if (sources.Depth is { } depthSource)
        {
            depthSource.Sample(centres, depths);
            if (lattice.IsAntimeridianEastTile(tileCol))
            {
                // Avoid corners.East == 180° wrapping to -180° inside depth sources:
                // sample columns 0..size-1 in [tileWest, 180 - lonStep] and the east
                // edge separately just west of +180°.
                var mainCorners = new WaterMaskGrid(
                    lattice.TileSouth(tileRow),
                    lattice.TileWest(tileCol),
                    lattice.LatStep,
                    lattice.LonStep,
                    size + 1,
                    size);
                var mainCornerDepths = new float[mainCorners.Count];
                depthSource.Sample(mainCorners, mainCornerDepths);

                var eastCorners = new WaterMaskGrid(
                    lattice.TileSouth(tileRow),
                    180.0 - 1e-9,
                    lattice.LatStep,
                    lattice.LonStep,
                    size + 1,
                    1);
                var eastCornerDepths = new float[eastCorners.Count];
                depthSource.Sample(eastCorners, eastCornerDepths);

                for (var row = 0; row < size; row++)
                {
                    for (var col = 0; col < size; col++)
                    {
                        var i = (row * size) + col;
                        var sw = mainCornerDepths[(row * size) + col];
                        var nw = mainCornerDepths[((row + 1) * size) + col];
                        var se = col + 1 < size ? mainCornerDepths[(row * size) + col + 1] : eastCornerDepths[row];
                        var ne = col + 1 < size ? mainCornerDepths[((row + 1) * size) + col + 1] : eastCornerDepths[row + 1];
                        var least = depths[i];
                        least = Shoaler(least, sw);
                        least = Shoaler(least, se);
                        least = Shoaler(least, nw);
                        least = Shoaler(least, ne);
                        depths[i] = least;
                    }
                }
            }
            else
            {
                var corners = lattice.CornersFor(tileRow, tileCol);
                var cornerDepths = new float[corners.Count];
                depthSource.Sample(corners, cornerDepths);
                const int stride = size + 1;
                for (var row = 0; row < size; row++)
                {
                    for (var col = 0; col < size; col++)
                    {
                        var i = (row * size) + col;
                        var c = (row * stride) + col;
                        var least = depths[i];
                        least = Shoaler(least, cornerDepths[c]);
                        least = Shoaler(least, cornerDepths[c + 1]);
                        least = Shoaler(least, cornerDepths[c + stride]);
                        least = Shoaler(least, cornerDepths[c + stride + 1]);
                        depths[i] = least;
                    }
                }
            }
        }

        return new NavigabilityTileCache.BaseTile(waterBytes, depths);
    }

    private static NavigabilityTileCache.HazardTile BuildHazardTile(
        IRouteChartSource charts,
        NavigabilityTileCache.TileLattice lattice,
        long tileRow,
        long tileCol,
        double minimumDepthMeters,
        double hazardDepthMeters,
        double? safetyHeightMeters)
    {
        var bounds = lattice.BoundsFor(tileRow, tileCol);
        var centres = lattice.CentresFor(tileRow, tileCol);
        var ring = new[]
        {
            new GeoPosition(bounds.SouthLatitude, bounds.WestLongitude),
            new GeoPosition(bounds.SouthLatitude, bounds.EastLongitude),
            new GeoPosition(bounds.NorthLatitude, bounds.EastLongitude),
            new GeoPosition(bounds.NorthLatitude, bounds.WestLongitude),
            new GeoPosition(bounds.SouthLatitude, bounds.WestLongitude),
        };
        var cells = charts.CellsNear(bounds);
        var features = charts.FeaturesInCorridor(ring, bounds, new RouteChartQuery(minimumDepthMeters, minimumDepthMeters, safetyHeightMeters));
        Dictionary<string, HashSet<ushort>>? byDataset = null;
        foreach (var feature in features)
        {
            if (!IsBlockingFeature(feature, hazardDepthMeters, safetyHeightMeters))
            {
                continue;
            }

            HashSet<ushort>? markedCells = null;
            MarkFeature(feature, cells, centres, index =>
            {
                if (markedCells is null)
                {
                    byDataset ??= new Dictionary<string, HashSet<ushort>>(StringComparer.Ordinal);
                    if (!byDataset.TryGetValue(feature.Cell.DatasetId, out markedCells))
                    {
                        markedCells = [];
                        byDataset[feature.Cell.DatasetId] = markedCells;
                    }
                }

                markedCells.Add((ushort)index);
            });
        }

        if (byDataset is null || byDataset.Count == 0)
        {
            return NavigabilityTileCache.HazardTile.Empty;
        }

        var entries = new NavigabilityTileCache.HazardDatasetEntry[byDataset.Count];
        var k = 0;
        foreach (var (datasetId, set) in byDataset)
        {
            entries[k++] = new NavigabilityTileCache.HazardDatasetEntry(datasetId, [.. set]);
        }

        return new NavigabilityTileCache.HazardTile(entries);
    }

    private static float Shoaler(float a, float b) => float.IsNaN(a) ? b : float.IsNaN(b) ? a : Math.Min(a, b);

    internal (HashSet<int> OverheadCells, HashSet<int> NonOverheadCells) ClassifyHazardCells(
        IRouteChartSource charts,
        IReadOnlyCollection<int> targetCells,
        CancellationToken cancellationToken)
    {
        var overhead = new HashSet<int>();
        var nonOverhead = new HashSet<int>();
        if (targetCells.Count == 0 || Request.SafetyHeightMeters is not { } safetyHeight)
        {
            return (overhead, nonOverhead);
        }

        var targetSet = targetCells as HashSet<int> ?? [.. targetCells];
        int minRow = Rows, maxRow = -1, minCol = Columns, maxCol = -1;
        foreach (var idx in targetSet)
        {
            var r = idx / Columns;
            var c = idx % Columns;
            minRow = Math.Min(minRow, r);
            maxRow = Math.Max(maxRow, r);
            minCol = Math.Min(minCol, c);
            maxCol = Math.Max(maxCol, c);
        }

        var south = Math.Max(-90, Centres.South + ((minRow - 1.5) * Centres.LatitudeStep));
        var north = Math.Min(90, Centres.South + ((maxRow + 1.5) * Centres.LatitudeStep));
        var west = Wrap(Centres.West + ((minCol - 1.5) * Centres.LongitudeStep));
        var east = Wrap(Centres.West + ((maxCol + 1.5) * Centres.LongitudeStep));
        var extent = new BoundingBox(south, west, north, east);
        var ring = new[]
        {
            new GeoPosition(south, west),
            new GeoPosition(south, east),
            new GeoPosition(north, east),
            new GeoPosition(north, west),
            new GeoPosition(south, west),
        };
        var threshold = Request.HazardDepthMeters ?? Request.MinimumDepthMeters;
        var cells = charts.CellsNear(extent);
        var features = charts.FeaturesInCorridor(ring, extent, new RouteChartQuery(Request.MinimumDepthMeters, Request.MinimumDepthMeters, safetyHeight));
        foreach (var feature in features)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var isOverhead = IsOverheadBlockingFeature(feature, safetyHeight);
            var isNonOverhead = IsNonOverheadBlockingFeature(feature, threshold);
            if (!isOverhead && !isNonOverhead)
            {
                continue;
            }

            MarkFeature(feature, cells, Centres, index =>
            {
                if (!targetSet.Contains(index))
                {
                    return;
                }

                if (isOverhead)
                {
                    overhead.Add(index);
                }

                if (isNonOverhead)
                {
                    nonOverhead.Add(index);
                }
            });
        }

        return (overhead, nonOverhead);
    }

    private static bool IsNonOverheadBlockingFeature(RouteChartFeature feature, double threshold)
    {
        // Dangers at or shallower than the hazard depth, and what stands
        // in the water and raises the SafetyContour alert as the chart
        // check sees it (breakwaters, piers, pontoons, hulks: #1560), so
        // a way through the grid doesn't cut a structure check_route flags.
        var danger = feature.Kind == RouteChartFeatureKind.Danger && !(feature.DepthMeters is { } depth && depth > threshold);
        // So does a structure the hazards check flags on the track, such
        // as a pile or platform (NavHazard; not an aid).
        var structure = feature.Kind == RouteChartFeatureKind.Alerted
            && (feature.Alerts.Any(a => a.Alert == RouteFindingAlert.SafetyContour)
                || (feature.Alerts.Any(a => a.Alert == RouteFindingAlert.NavHazard)
                    && RouteHazardClasses.Of(feature.FeatureType) == RouteHazardClass.Structure));
        return danger || structure;
    }

    private static bool IsOverheadBlockingFeature(RouteChartFeature feature, double? safetyHeightMeters) =>
        // An overhead feature whose charted vertical clearance is at or below
        // the vessel's safety height (matching ChartCheck.Hazards MustReview: #1965).
        safetyHeightMeters is { } safetyHeight
        && feature.Kind == RouteChartFeatureKind.Alerted
        && feature.Alerts.Any(a => a.Alert == RouteFindingAlert.NavHazard)
        && RouteHazardClasses.Of(feature.FeatureType) == RouteHazardClass.Overhead
        && feature.VerticalClearanceMeters is { } clearance
        && clearance <= safetyHeight;

    private static bool IsBlockingFeature(RouteChartFeature feature, double threshold, double? safetyHeightMeters) =>
        IsNonOverheadBlockingFeature(feature, threshold) || IsOverheadBlockingFeature(feature, safetyHeightMeters);

    // Marks the cells a danger shallower than the hazard depth (or of unknown
    // depth) touches. Only dangers from the finest cells charting their
    // position count, as in the chart check.
    private static void MarkDangers(
        IRouteChartSource charts,
        NavigabilityGridRequest request,
        WaterMaskGrid centres,
        bool[] hazards,
        SortedSet<string> datasets,
        CancellationToken cancellationToken)
    {
        var extent = request.Extent;
        var east = extent.EastLongitude < extent.WestLongitude ? extent.EastLongitude + 360 : extent.EastLongitude;
        var ring = new[]
        {
            new GeoPosition(extent.SouthLatitude, extent.WestLongitude),
            new GeoPosition(extent.SouthLatitude, Wrap(east)),
            new GeoPosition(extent.NorthLatitude, Wrap(east)),
            new GeoPosition(extent.NorthLatitude, extent.WestLongitude),
            new GeoPosition(extent.SouthLatitude, extent.WestLongitude),
        };
        var threshold = request.HazardDepthMeters ?? request.MinimumDepthMeters;
        var cells = charts.CellsNear(extent);
        var features = charts.FeaturesInCorridor(ring, extent, new RouteChartQuery(request.MinimumDepthMeters, request.MinimumDepthMeters, request.SafetyHeightMeters));
        foreach (var feature in features)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsBlockingFeature(feature, threshold, request.SafetyHeightMeters))
            {
                continue;
            }

            var marked = false;
            MarkFeature(feature, cells, centres, index =>
            {
                hazards[index] = true;
                marked = true;
            });

            if (marked)
            {
                datasets.Add(feature.Cell.DatasetId);
            }
        }
    }

    private static void MarkFeature(
        RouteChartFeature feature,
        IReadOnlyList<RouteChartCell> cells,
        WaterMaskGrid centres,
        Action<int> mark)
    {
        foreach (var position in Positions(feature, centres))
        {
            if (!IsFinestAt(feature.Cell, cells, position))
            {
                continue;
            }

            var row = (int)Math.Floor(((position.Latitude - centres.South) / centres.LatitudeStep) + 0.5);
            var dLon = (((position.Longitude - centres.West) + 540) % 360) - 180;
            var col = (int)Math.Floor((dLon / centres.LongitudeStep) + 0.5);
            if (row >= 0 && col >= 0 && row < centres.Rows && col < centres.Columns)
            {
                mark((row * centres.Columns) + col);
            }
        }

        foreach (var surface in feature.Surfaces)
        {
            MarkSurface(feature, surface, cells, centres, mark);
        }
    }

    // A danger's points, and its curves' and surfaces' edges walked at a
    // third of a cell, so a long obstruction marks every cell it crosses.
    private static IEnumerable<GeoPosition> Positions(RouteChartFeature feature, WaterMaskGrid centres)
    {
        foreach (var p in feature.Points)
        {
            yield return p;
        }

        var step = Math.Min(centres.LatitudeStep, centres.LongitudeStep) / 3;
        foreach (var curve in feature.Curves)
        {
            foreach (var p in Walk(curve, step))
            {
                yield return p;
            }
        }

        foreach (var surface in feature.Surfaces)
        {
            foreach (var p in Walk(surface.ExteriorRing, step))
            {
                yield return p;
            }
        }
    }

    private static IEnumerable<GeoPosition> Walk(IReadOnlyList<GeoPosition> line, double step)
    {
        for (var k = 0; k < line.Count; k++)
        {
            yield return line[k];
            if (k + 1 >= line.Count)
            {
                break;
            }

            var a = line[k];
            var b = line[k + 1];
            var dLon = (((b.Longitude - a.Longitude) + 540) % 360) - 180;
            var n = (int)Math.Ceiling(Math.Max(Math.Abs(b.Latitude - a.Latitude), Math.Abs(dLon)) / step);
            for (var i = 1; i < n; i++)
            {
                var t = (double)i / n;
                yield return new GeoPosition(a.Latitude + ((b.Latitude - a.Latitude) * t), Wrap(a.Longitude + (dLon * t)));
            }
        }
    }

    // A danger area also marks the cells whose centres it contains.
    private static void MarkSurface(
        RouteChartFeature feature,
        SurfacePart surface,
        IReadOnlyList<RouteChartCell> cells,
        WaterMaskGrid centres,
        Action<int> mark)
    {
        var ring = surface.ExteriorRing;
        if (ring.Count < 3)
        {
            return;
        }

        double south = double.MaxValue, north = double.MinValue, west = double.MaxValue, east = double.MinValue;
        foreach (var p in ring)
        {
            south = Math.Min(south, p.Latitude);
            north = Math.Max(north, p.Latitude);
            var lon = centres.West + ((((p.Longitude - centres.West) + 540) % 360) - 180);
            west = Math.Min(west, lon);
            east = Math.Max(east, lon);
        }

        var r0 = Math.Max(0, (int)Math.Ceiling((south - centres.South) / centres.LatitudeStep));
        var r1 = Math.Min(centres.Rows - 1, (int)Math.Floor((north - centres.South) / centres.LatitudeStep));
        var c0 = Math.Max(0, (int)Math.Ceiling((west - centres.West) / centres.LongitudeStep));
        var c1 = Math.Min(centres.Columns - 1, (int)Math.Floor((east - centres.West) / centres.LongitudeStep));
        for (var row = r0; row <= r1; row++)
        {
            for (var col = c0; col <= c1; col++)
            {
                var centre = centres.PositionAt(row, col);
                if (GeoGeometry.Contains(surface, centre) && IsFinestAt(feature.Cell, cells, centre))
                {
                    mark((row * centres.Columns) + col);
                }
            }
        }
    }

    private static bool IsFinestAt(RouteChartCell cell, IReadOnlyList<RouteChartCell> cells, GeoPosition position)
    {
        foreach (var other in cells)
        {
            if (!ReferenceEquals(other, cell)
                && CellScaleRanking.IsFiner(other.Rank, cell.Rank)
                && other.Covers(position))
            {
                return false;
            }
        }

        return true;
    }

    private static double Wrap(double lon) => (((lon % 360) + 540) % 360) - 180;

    private int Index(int row, int column)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, Rows);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(column, Columns);
        return (row * Columns) + column;
    }

    // Chamfer (3-4) distance in cells from each navigable cell to the nearest
    // one that isn't. The grid's edge isn't an obstacle (the water goes on
    // past it); a cell with no obstacle on the grid takes the grid's size.
    private float[] Clearance()
    {
        if (_clearance is { } built)
        {
            return built;
        }

        lock (_gate)
        {
            if (_clearance is { } again)
            {
                return again;
            }

            const int straight = 3, diagonal = 4;
            int rows = Rows, cols = Columns;
            var d = new int[rows * cols];
            for (var i = 0; i < d.Length; i++)
            {
                d[i] = _classes[i] == NavigabilityCellClass.Navigable ? int.MaxValue / 2 : 0;
            }

            const int far = int.MaxValue / 2;
            int At(int r, int c) => r < 0 || c < 0 || r >= rows || c >= cols ? far : d[(r * cols) + c];

            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < cols; c++)
                {
                    var i = (r * cols) + c;
                    if (d[i] == 0)
                    {
                        continue;
                    }

                    d[i] = Math.Min(d[i], Math.Min(
                        Math.Min(At(r, c - 1) + straight, At(r - 1, c) + straight),
                        Math.Min(At(r - 1, c - 1) + diagonal, At(r - 1, c + 1) + diagonal)));
                }
            }

            for (var r = rows - 1; r >= 0; r--)
            {
                for (var c = cols - 1; c >= 0; c--)
                {
                    var i = (r * cols) + c;
                    if (d[i] == 0)
                    {
                        continue;
                    }

                    d[i] = Math.Min(d[i], Math.Min(
                        Math.Min(At(r, c + 1) + straight, At(r + 1, c) + straight),
                        Math.Min(At(r + 1, c + 1) + diagonal, At(r + 1, c - 1) + diagonal)));
                }
            }

            var result = new float[d.Length];
            var cap = (float)(rows + cols);
            for (var i = 0; i < d.Length; i++)
            {
                result[i] = Math.Min(d[i] / (float)straight, cap);
            }

            return _clearance = result;
        }
    }

    private (int[] Labels, int[] Sizes) Components()
    {
        if (_components is { } labels && _componentSizes is { } sizes)
        {
            return (labels, sizes);
        }

        lock (_gate)
        {
            if (_components is { } l2 && _componentSizes is { } s2)
            {
                return (l2, s2);
            }

            int rows = Rows, cols = Columns;
            var result = new int[rows * cols];
            Array.Fill(result, -1);
            var counts = new List<int>();
            var stack = new Stack<int>();
            for (var seed = 0; seed < result.Length; seed++)
            {
                if (result[seed] != -1 || _classes[seed] != NavigabilityCellClass.Navigable)
                {
                    continue;
                }

                var label = counts.Count;
                var size = 0;
                result[seed] = label;
                stack.Push(seed);
                while (stack.TryPop(out var i))
                {
                    size++;
                    int r = i / cols, c = i % cols;
                    Visit(r - 1, c);
                    Visit(r + 1, c);
                    Visit(r, c - 1);
                    Visit(r, c + 1);
                }

                counts.Add(size);

                void Visit(int r, int c)
                {
                    if (r < 0 || c < 0 || r >= rows || c >= cols)
                    {
                        return;
                    }

                    var j = (r * cols) + c;
                    if (result[j] == -1 && _classes[j] == NavigabilityCellClass.Navigable)
                    {
                        result[j] = label;
                        stack.Push(j);
                    }
                }
            }

            _componentSizes = [.. counts];
            return (_components = result, _componentSizes);
        }
    }

    // The way between two cells of one area that keeps the most clearance:
    // a maximin search, cells taken widest first. Returns where that way is
    // narrowest.
    private (NavigabilityCell Cell, double ClearanceMeters) WidestWayBottleneck(NavigabilityCell start, NavigabilityCell end)
    {
        var clearance = Clearance();
        int cols = Columns, rows = Rows;
        var best = new float[clearance.Length];
        var via = new int[clearance.Length];
        Array.Fill(best, -1);
        Array.Fill(via, -1);
        var s = (start.Row * cols) + start.Column;
        var e = (end.Row * cols) + end.Column;
        var queue = new PriorityQueue<int, float>();
        best[s] = clearance[s];
        queue.Enqueue(s, -best[s]);
        while (queue.TryDequeue(out var i, out var negative))
        {
            if (-negative < best[i])
            {
                continue;
            }

            if (i == e)
            {
                break;
            }

            int r = i / cols, c = i % cols;
            ReadOnlySpan<(int Dr, int Dc)> moves = [(1, 0), (-1, 0), (0, 1), (0, -1)];
            foreach (var (dr, dc) in moves)
            {
                int nr = r + dr, nc = c + dc;
                if (nr < 0 || nc < 0 || nr >= rows || nc >= cols)
                {
                    continue;
                }

                var j = (nr * cols) + nc;
                if (_classes[j] != NavigabilityCellClass.Navigable)
                {
                    continue;
                }

                var width = Math.Min(best[i], clearance[j]);
                if (width > best[j])
                {
                    best[j] = width;
                    via[j] = i;
                    queue.Enqueue(j, -width);
                }
            }
        }

        // Many ways share the widest bottleneck, and one that hugs a shore is
        // as narrow there as the bottleneck itself. Of the ways at least that
        // wide, take the one that keeps clear of shores (each step costs more
        // the closer it is to one), so its narrowest cell is the bottleneck a
        // boat would pass, not a shore it needn't go near.
        var bottleneck = best[e];
        var from = new int[clearance.Length];
        var cost = new double[clearance.Length];
        Array.Fill(from, -1);
        Array.Fill(cost, double.PositiveInfinity);
        var frontier = new PriorityQueue<int, double>();
        from[s] = s;
        cost[s] = 0;
        frontier.Enqueue(s, 0);
        while (frontier.TryDequeue(out var i, out var spent))
        {
            if (spent > cost[i])
            {
                continue;
            }

            if (i == e)
            {
                break;
            }

            int r = i / cols, c = i % cols;
            ReadOnlySpan<(int Dr, int Dc)> moves = [(1, 0), (-1, 0), (0, 1), (0, -1)];
            foreach (var (dr, dc) in moves)
            {
                int nr = r + dr, nc = c + dc;
                if (nr < 0 || nc < 0 || nr >= rows || nc >= cols)
                {
                    continue;
                }

                var j = (nr * cols) + nc;
                if (_classes[j] != NavigabilityCellClass.Navigable || clearance[j] < bottleneck)
                {
                    continue;
                }

                var next = spent + 1 + (4 / Math.Max(clearance[j], 0.25));
                if (next < cost[j])
                {
                    cost[j] = next;
                    from[j] = i;
                    frontier.Enqueue(j, next);
                }
            }
        }

        var narrowest = e;
        for (var k = e; ; k = from[k])
        {
            if (clearance[k] < clearance[narrowest])
            {
                narrowest = k;
            }

            if (k == s || from[k] == -1)
            {
                break;
            }
        }

        return (new NavigabilityCell(narrowest / cols, narrowest % cols), clearance[narrowest] * CellMeters);
    }
}
