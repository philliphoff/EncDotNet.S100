using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.Pipelines.Conversion;

/// <summary>
/// What <see cref="NetCdfWaterLevelConverter.Convert"/> keeps from the file,
/// and the S-104 metadata the file can't supply.
/// </summary>
/// <remarks>
/// The vertical datum is required and never guessed: it states what the
/// heights in the file are already relative to. The converter writes it as
/// given and doesn't shift the heights.
/// </remarks>
public sealed class S104ConversionOptions
{
    /// <summary>The default <see cref="DataDynamicity"/>: 5, hydrodynamic forecast.</summary>
    public const int DefaultDataDynamicity = 5;

    /// <summary>The default <see cref="TrendThreshold"/>, in metres per hour.</summary>
    public const double DefaultTrendThreshold = 0.2;

    /// <summary>
    /// The S-100 vertical datum code (S-100 Part 17 vertical datum register,
    /// <see cref="DataModel.VerticalDatums"/>) the file's heights are
    /// relative to, written as the dataset's <c>verticalDatum</c>.
    /// </summary>
    public required int VerticalDatum { get; init; }

    /// <summary>
    /// The S-104 <c>dataDynamicity</c> (S-104 Edition 2.0.0 Table 12-10):
    /// 1 observation, 2 astronomical prediction, 3 analysis or hybrid,
    /// 5 hydrodynamic forecast (the default). 4 (hindcast) was dropped in
    /// Edition 2.0.0 and is refused.
    /// </summary>
    public int DataDynamicity { get; init; } = DefaultDataDynamicity;

    /// <summary>
    /// The <c>waterLevelTrendThreshold</c> (S-104 Table 12-1), in metres per
    /// hour: a level changing more slowly than this over the trend interval
    /// (60 minutes) is steady.
    /// </summary>
    public double TrendThreshold { get; init; } = DefaultTrendThreshold;

    /// <summary>
    /// The first time to keep, or <see langword="null"/> for the file's
    /// first. A time of unspecified kind is read as UTC.
    /// </summary>
    public DateTime? From { get; init; }

    /// <summary>
    /// The last time to keep, or <see langword="null"/> for the file's last.
    /// A time of unspecified kind is read as UTC.
    /// </summary>
    public DateTime? To { get; init; }

    /// <summary>
    /// Keep a time every <see cref="Step"/> from the first one kept, or
    /// <see langword="null"/> to keep every time (which must then be evenly
    /// spaced). It must be a multiple of the file's time step.
    /// </summary>
    public TimeSpan? Step { get; init; }

    /// <summary>
    /// Keep the grid nodes in this box (WGS-84), or <see langword="null"/>
    /// for the whole grid.
    /// </summary>
    public BoundingBox? Bounds { get; init; }

    /// <summary>
    /// The dataset's issue time, or <see langword="null"/> to take the file's
    /// <c>forecast_reference_time</c>, else its <c>date_issued</c>, else its
    /// <c>date_created</c>, else the time of the conversion. A time of
    /// unspecified kind is read as UTC.
    /// </summary>
    public DateTime? IssueTime { get; init; }

    /// <summary>
    /// The input's name (usually its file name), named in
    /// <c>methodWaterLevelProduct</c>, or <see langword="null"/> to leave it out.
    /// </summary>
    public string? SourceName { get; init; }

    /// <summary>
    /// What did the conversion, named in <c>methodWaterLevelProduct</c>:
    /// by default <c>EncDotNet.S100</c>. A host names itself, as
    /// <c>s100 s104 convert</c> does with <c>EncDotNet.S100 s100 s104 convert</c>.
    /// </summary>
    public string ConvertedBy { get; init; } = "EncDotNet.S100";

    /// <summary>The clock for the issue time when the file gives none. Defaults to the system clock.</summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
}
