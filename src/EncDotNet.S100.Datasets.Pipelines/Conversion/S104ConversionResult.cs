using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.Pipelines.Conversion;

/// <summary>
/// The S-104 dataset <see cref="NetCdfWaterLevelConverter.Convert"/> built,
/// and what it chose on the way, for a host to report.
/// </summary>
public sealed class S104ConversionResult
{
    internal S104ConversionResult(
        S104Dataset dataset,
        DateTime issueTime,
        IssueTimeSource issueTimeSource,
        IReadOnlyList<DateTime> times,
        GridMetadata grid,
        DatumOffsetRange? datumOffsets)
    {
        Dataset = dataset;
        IssueTime = issueTime;
        IssueTimeSource = issueTimeSource;
        Times = times;
        Grid = grid;
        DatumOffsets = datumOffsets;
    }

    /// <summary>
    /// The dataset: data coding format 2, one coverage per time kept, ready
    /// for <see cref="S104.Writing.S104GriddedWriter"/>.
    /// </summary>
    public S104Dataset Dataset { get; }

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
    /// The smallest and largest datum offset added to a height written: the
    /// constant <see cref="S104ConversionOptions.DatumOffset"/>, or the range
    /// sampled from <see cref="S104ConversionOptions.DatumOffsetGrid"/> at the
    /// nodes written with a height. <see langword="null"/> when no offset was
    /// applied.
    /// </summary>
    public DatumOffsetRange? DatumOffsets { get; }
}
