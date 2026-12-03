using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Datasets.S111;
using EncDotNet.S100.Datasets.S111.Writing;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.Pipelines.Conversion;

/// <summary>
/// The S-111 dataset <see cref="NetCdfCurrentConverter.Convert"/> built,
/// and what it chose on the way, for a host to report.
/// </summary>
public sealed class S111ConversionResult
{
    internal S111ConversionResult(
        S111DatasetData dataset,
        DateTime issueTime,
        IssueTimeSource issueTimeSource,
        IReadOnlyList<DateTime> times,
        NetCdfGridGeometry geometry,
        GridMetadata? grid,
        int nodeCount,
        double depth)
    {
        Dataset = dataset;
        IssueTime = issueTime;
        IssueTimeSource = issueTimeSource;
        Times = times;
        Geometry = geometry;
        Grid = grid;
        NodeCount = nodeCount;
        Depth = depth;
    }

    /// <summary>
    /// The dataset: a <see cref="S111DatasetData.GriddedCoverage"/> in data
    /// coding format 2, one coverage per time kept, for
    /// <see cref="S111GriddedWriter"/>; or a
    /// <see cref="S111DatasetData.StationSeries"/> in data coding format 3,
    /// one node per point kept with a value per time, for
    /// <see cref="S111UngeorectifiedGridWriter"/>. <see cref="Encode"/> picks
    /// the writer.
    /// </summary>
    public S111DatasetData Dataset { get; }

    /// <summary>
    /// The S-111 data coding format of <see cref="Dataset"/> (S-111 Ed 2.0.0
    /// Table 10-1): 2 (regularly gridded) for a regular grid, 3
    /// (ungeorectified grid) for the points of a curvilinear grid or a mesh.
    /// </summary>
    public int DataCodingFormat => Dataset is S111DatasetData.GriddedCoverage ? 2 : 3;

    /// <summary>How the file laid out the currents, which decides <see cref="DataCodingFormat"/>.</summary>
    public NetCdfGridGeometry Geometry { get; }

    /// <summary>The issue time written, in UTC.</summary>
    public DateTime IssueTime { get; }

    /// <summary>Where <see cref="IssueTime"/> came from.</summary>
    public IssueTimeSource IssueTimeSource { get; }

    /// <summary>The times kept, in UTC, in order.</summary>
    public IReadOnlyList<DateTime> Times { get; }

    /// <summary>
    /// The time between the times kept, or <see langword="null"/> when one
    /// time was kept.
    /// </summary>
    public TimeSpan? Step => Times.Count > 1 ? Times[1] - Times[0] : null;

    /// <summary>
    /// For data coding format 2, the grid of the nodes kept (the whole grid,
    /// or the part inside the bounding box): origin at the south-west node,
    /// rows running north. <see langword="null"/> for data coding format 3.
    /// </summary>
    public GridMetadata? Grid { get; }

    /// <summary>
    /// The number of nodes written: the grid's nodes for data coding format
    /// 2, or the points kept for format 3 (inside the bounding box, and not
    /// missing at every time).
    /// </summary>
    public int NodeCount { get; }

    /// <summary>
    /// The depth of the currents, in metres below the sea surface; the
    /// dataset's <c>surfaceCurrentDepth</c> is its negative (a height).
    /// </summary>
    public double Depth { get; }

    /// <summary>
    /// The <c>surfaceCurrentDepth</c> written: the negative of
    /// <see cref="Depth"/>, a height relative to the sea surface (S-111
    /// Ed 2.0.0 Table 12-1, Annex E-6.1).
    /// </summary>
    public float SurfaceCurrentDepth => Dataset switch
    {
        S111DatasetData.GriddedCoverage gridded => gridded.Dataset.SurfaceCurrentDepth ?? 0,
        S111DatasetData.StationSeries points => points.Dataset.SurfaceCurrentDepth ?? 0,
        _ => 0,
    };

    /// <summary>
    /// Encodes <see cref="Dataset"/> with the writer for its data coding
    /// format: <see cref="S111GriddedWriter"/> or
    /// <see cref="S111UngeorectifiedGridWriter"/>.
    /// </summary>
    /// <returns>The file's root group, for an HDF5 backend such as <c>PureHdfWriter.Write</c>.</returns>
    /// <exception cref="ArgumentException">The writer refuses the dataset; the message says why.</exception>
    public Hdf5WriteGroup Encode() => Dataset switch
    {
        S111DatasetData.GriddedCoverage gridded => S111GriddedWriter.Encode(gridded.Dataset),
        S111DatasetData.StationSeries points => S111UngeorectifiedGridWriter.Encode(points.Dataset),
        _ => throw new InvalidOperationException("Unhandled S111DatasetData variant."),
    };
}
