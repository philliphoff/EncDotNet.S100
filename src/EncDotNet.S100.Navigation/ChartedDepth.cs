using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// Which kind of source supplied a charted depth, in the priority order the
/// <see cref="ChartedDepthResolver"/> applies.
/// </summary>
public enum ChartedDepthKind
{
    /// <summary>
    /// An S-102 bathymetric surface cell: continuous, surveyed, and carrying
    /// an uncertainty and a declared vertical datum (S-102 Ed 3.0.0 §5.3).
    /// </summary>
    Bathymetry,

    /// <summary>
    /// The minimum depth of an S-101 <c>DredgedArea</c>
    /// (<c>depthRangeMinimumValue</c>, DRVAL1): a maintained depth.
    /// </summary>
    DredgedArea,

    /// <summary>
    /// The minimum depth of an S-101 <c>DepthArea</c>
    /// (<c>depthRangeMinimumValue</c>, DRVAL1): the shoalest depth anywhere
    /// in the area.
    /// </summary>
    DepthArea,

    /// <summary>The nearest S-101 <c>Sounding</c>.</summary>
    Sounding,

    /// <summary>
    /// A live sonar depth reduced to a vertical datum. It isn't charted: only
    /// a <see cref="CompositeChartedDepthSource"/> with a fusion policy
    /// returns it.
    /// </summary>
    LiveSonar,
}

/// <summary>A charted depth at a point and where it came from.</summary>
/// <param name="DepthMeters">Depth in metres below the vertical datum (positive down; negative for drying heights).</param>
/// <param name="Kind">The kind of source.</param>
/// <param name="UncertaintyMeters">The S-102 vertical uncertainty in metres, or <c>null</c>.</param>
/// <param name="VerticalDatum">
/// The vertical datum as an S-100 register code (source identifier 996), or
/// <c>null</c> when the source doesn't declare one.
/// </param>
/// <param name="DatasetId">Identifier of the dataset or cell that supplied the depth.</param>
/// <param name="Reference">
/// Where in the dataset the depth came from: the grid cell (<c>row,col</c>)
/// for S-102, or the feature record id for S-101.
/// </param>
/// <param name="SoundingDistanceMeters">Distance to the sounding, for <see cref="ChartedDepthKind.Sounding"/>.</param>
public sealed record ChartedDepth(
    double DepthMeters,
    ChartedDepthKind Kind,
    double? UncertaintyMeters = null,
    int? VerticalDatum = null,
    string? DatasetId = null,
    string? Reference = null,
    double? SoundingDistanceMeters = null)
{
    /// <summary>
    /// <c>true</c> when the depth doesn't come from an S-102 surface. An S-101
    /// depth is a band minimum or a single sounding, and a live sonar depth
    /// isn't surveyed, so the check marks them low confidence.
    /// </summary>
    public bool IsLowConfidence => Kind != ChartedDepthKind.Bathymetry;

    /// <summary>
    /// For a <see cref="ChartedDepthKind.DepthArea"/> or
    /// <see cref="ChartedDepthKind.DredgedArea"/>, the area's maximum depth
    /// (<c>depthRangeMaximumValue</c>, DRVAL2) in metres; <c>null</c> when the
    /// area doesn't carry one, and for other kinds. <see cref="DepthMeters"/>
    /// is the area's minimum depth.
    /// </summary>
    public double? DepthRangeMaximumMeters { get; init; }

    /// <summary>
    /// The product the depth is from, such as <c>S-102</c>, <c>S-101</c>,
    /// <c>S-401</c> or <c>S-57</c>: a cell translated to S-101 keeps its own.
    /// When the source doesn't set it, <c>S-102</c> for
    /// <see cref="ChartedDepthKind.Bathymetry"/>, <c>null</c> for
    /// <see cref="ChartedDepthKind.LiveSonar"/> and <c>S-101</c> otherwise.
    /// </summary>
    public string? Product
    {
        get => field ?? Kind switch
        {
            ChartedDepthKind.Bathymetry => "S-102",
            ChartedDepthKind.LiveSonar => null,
            _ => "S-101",
        };
        init;
    }
}

/// <summary>
/// Supplies charted depth at a point: S-102 bathymetry, with S-101 as the
/// fallback where no S-102 covers it. The clearance check reads the whole
/// chain (<see cref="Sample(GeoPosition)"/>); the chart check's S-102 shoal test reads
/// S-102 only (<see cref="SampleBathymetry"/>), so one source serves both.
/// </summary>
/// <remarks>
/// Implementations must be safe to call from several threads at once: the
/// checks of one route run concurrently over shared sources.
/// </remarks>
public interface IChartedDepthSource
{
    /// <summary>
    /// The finest gridded-depth (S-102) cell size in metres among the
    /// surfaces that overlap the box, or <c>null</c> when none does. The
    /// checks sample at this spacing so they don't step over grid cells.
    /// </summary>
    /// <param name="extent">The box, in WGS-84.</param>
    /// <returns>The finest cell size in metres, or <c>null</c>.</returns>
    double? FinestGridSpacingMeters(BoundingBox extent);

    /// <summary>
    /// The charted depth at a point by the <see cref="ChartedDepthResolver"/>
    /// priority, or <c>null</c> when no source covers it.
    /// </summary>
    /// <param name="position">The point, in WGS-84.</param>
    /// <returns>The depth, or <c>null</c>.</returns>
    ChartedDepth? Sample(GeoPosition position);

    /// <summary>
    /// The S-102 depth at a point (<see cref="ChartedDepthKind.Bathymetry"/>),
    /// or <c>null</c> where no S-102 surface has a value, without falling
    /// back to S-101.
    /// </summary>
    /// <param name="position">The point, in WGS-84.</param>
    /// <returns>The depth, or <c>null</c>.</returns>
    ChartedDepth? SampleBathymetry(GeoPosition position);

    /// <summary>
    /// Every charted depth that covers a point, not only the one
    /// <see cref="Sample(GeoPosition)"/> picks: each S-102 surface with a value
    /// there, finest grid first, then each S-101 cell's shoalest dredged area
    /// and depth area, or its nearest sounding where it has neither, finest
    /// cell first. A host that lets its user choose a depth (an add-in's
    /// <c>host.environment.v1</c>) reads this.
    /// </summary>
    /// <remarks>
    /// The default returns <see cref="Sample(GeoPosition)"/>'s depth alone.
    /// </remarks>
    /// <param name="position">The point, in WGS-84.</param>
    /// <returns>The depths, empty where none covers the point.</returns>
    IReadOnlyList<ChartedDepth> SampleAll(GeoPosition position) =>
        Sample(position) is { } depth ? [depth] : [];

    /// <summary>
    /// The charted depth at every point of a regular grid, by the same
    /// priority as <see cref="Sample(GeoPosition)"/>, for a whole area at
    /// once (the navigability grid, #1558). An implementation can do it much
    /// faster than one point at a time, by filling depth areas row by row.
    /// </summary>
    /// <remarks>
    /// A grid implementation may leave out the nearest-sounding fallback,
    /// which only applies where no depth or dredged area covers a point: the
    /// depth areas of a chart cover all of its water, so a point without one
    /// is land or off the chart.
    /// </remarks>
    /// <param name="grid">The grid.</param>
    /// <param name="depthMeters">
    /// Receives the depths in metres (positive down), row by row from the
    /// south-west, with <see cref="float.NaN"/> where there's none; at least
    /// <see cref="WaterMaskGrid.Count"/> long.
    /// </param>
    void Sample(WaterMaskGrid grid, Span<float> depthMeters)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(depthMeters.Length, grid.Count, nameof(depthMeters));
        for (var row = 0; row < grid.Rows; row++)
        {
            for (var col = 0; col < grid.Columns; col++)
            {
                depthMeters[(row * grid.Columns) + col] = Sample(grid.PositionAt(row, col)) is { } depth
                    ? (float)depth.DepthMeters
                    : float.NaN;
            }
        }
    }
}

/// <summary>
/// The depth priority chain shared by the viewer's pick report and the
/// passage check: S-102 bathymetry, then S-101 <c>DredgedArea</c>, then
/// S-101 <c>DepthArea</c>, then the nearest S-101 <c>Sounding</c>.
/// </summary>
public static class ChartedDepthResolver
{
    /// <summary>
    /// Attribute codes that carry an S-101 area's minimum depth
    /// (<c>depthRangeMinimumValue</c>, and its S-57 acronym DRVAL1).
    /// </summary>
    public static IReadOnlyList<string> MinimumDepthAttributeCodes { get; } =
    [
        "depthRangeMinimumValue",
        "DRVAL1",
    ];

    /// <summary>
    /// Attribute codes that carry an S-101 area's maximum depth
    /// (<c>depthRangeMaximumValue</c>, and its S-57 acronym DRVAL2).
    /// </summary>
    public static IReadOnlyList<string> MaximumDepthAttributeCodes { get; } =
    [
        "depthRangeMaximumValue",
        "DRVAL2",
    ];

    /// <summary>Picks the highest-priority candidate that is present.</summary>
    /// <param name="bathymetry">The S-102 sample, or <c>null</c>.</param>
    /// <param name="dredgedArea">The shoalest covering S-101 dredged area, or <c>null</c>.</param>
    /// <param name="depthArea">The shoalest covering S-101 depth area, or <c>null</c>.</param>
    /// <param name="sounding">The nearest S-101 sounding, or <c>null</c>.</param>
    /// <returns>The chosen depth, or <c>null</c> when every candidate is absent.</returns>
    public static ChartedDepth? Resolve(
        ChartedDepth? bathymetry,
        ChartedDepth? dredgedArea,
        ChartedDepth? depthArea,
        ChartedDepth? sounding) =>
        bathymetry ?? dredgedArea ?? depthArea ?? sounding;

    /// <summary>The shoaler of two candidates (smaller depth); either may be <c>null</c>.</summary>
    /// <param name="a">A candidate.</param>
    /// <param name="b">Another candidate.</param>
    /// <returns>The shoaler candidate, or <c>null</c> when both are absent.</returns>
    public static ChartedDepth? Shoaler(ChartedDepth? a, ChartedDepth? b) =>
        a is null ? b : b is null ? a : b.DepthMeters < a.DepthMeters ? b : a;

    /// <summary>
    /// Reads a depth attribute value as metres. S-101 stores attribute values
    /// as text in the dataset's encoding; numbers parse with the invariant
    /// culture.
    /// </summary>
    /// <param name="value">The raw attribute value.</param>
    /// <param name="meters">The parsed value.</param>
    /// <returns><c>true</c> when the value is a finite number.</returns>
    public static bool TryReadMeters(object? value, out double meters)
    {
        switch (value)
        {
            case double d when double.IsFinite(d):
                meters = d;
                return true;
            case float f when float.IsFinite(f):
                meters = f;
                return true;
            case int i:
                meters = i;
                return true;
            case string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                               && double.IsFinite(parsed):
                meters = parsed;
                return true;
            default:
                meters = 0;
                return false;
        }
    }
}
