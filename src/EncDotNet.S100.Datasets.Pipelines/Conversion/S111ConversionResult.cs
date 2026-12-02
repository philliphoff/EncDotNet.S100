using EncDotNet.S100.Datasets.S111;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.Pipelines.Conversion;

/// <summary>
/// The S-111 dataset <see cref="NetCdfCurrentConverter.Convert"/> built,
/// and what it chose on the way, for a host to report.
/// </summary>
public sealed class S111ConversionResult
{
    internal S111ConversionResult(
        S111Dataset dataset,
        DateTime issueTime,
        IssueTimeSource issueTimeSource,
        IReadOnlyList<DateTime> times,
        GridMetadata grid,
        double depth)
    {
        Dataset = dataset;
        IssueTime = issueTime;
        IssueTimeSource = issueTimeSource;
        Times = times;
        Grid = grid;
        Depth = depth;
    }

    /// <summary>
    /// The dataset: data coding format 2, one coverage per time kept, ready
    /// for <see cref="S111.Writing.S111GriddedWriter"/>.
    /// </summary>
    public S111Dataset Dataset { get; }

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
    /// The grid of the nodes kept (the whole grid, or the part inside the
    /// bounding box): origin at the south-west node, rows running north.
    /// </summary>
    public GridMetadata Grid { get; }

    /// <summary>
    /// The depth of the currents, in metres below the sea surface; the
    /// dataset's <c>surfaceCurrentDepth</c> is its negative (a height).
    /// </summary>
    public double Depth { get; }
}
