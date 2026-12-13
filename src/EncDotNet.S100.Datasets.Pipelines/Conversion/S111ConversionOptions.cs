using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.Pipelines.Conversion;

/// <summary>
/// What <see cref="NetCdfCurrentConverter.Convert"/> keeps from the file,
/// and the S-111 metadata the file can't supply.
/// </summary>
/// <remarks>
/// S-111 has no vertical datum for the values themselves: speed and
/// direction aren't heights. The depth of the current is the level the
/// <see cref="NetCdf.NetCdfCurrentGrid"/> read, written relative to the sea surface;
/// pick or state it with <see cref="NetCdf.NetCdfCurrentGridOptions.Depth"/>
/// when the grid is opened.
/// </remarks>
public sealed class S111ConversionOptions
{
    /// <summary>The default <see cref="DataDynamicity"/>: 5, hydrodynamic forecast.</summary>
    public const int DefaultDataDynamicity = 5;

    /// <summary>
    /// The S-111 <c>dataDynamicity</c> (S-111 Edition 2.0.0 Table 12-3 row 10,
    /// Table 12-10): 1 observation, 2 astronomical prediction, 3 analysis or
    /// hybrid, 4 hydrodynamic hindcast, 5 hydrodynamic forecast (the
    /// default), or 6 to 10 for a difference between two of those.
    /// </summary>
    public int DataDynamicity { get; init; } = DefaultDataDynamicity;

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
    /// <c>methodCurrentsProduct</c>, or <see langword="null"/> to leave it out.
    /// </summary>
    public string? SourceName { get; init; }

    /// <summary>
    /// What did the conversion, named in <c>methodCurrentsProduct</c>:
    /// by default <c>EncDotNet.S100</c>. A host names itself, as
    /// <c>s100 s111 convert</c> does with <c>EncDotNet.S100 s100 s111 convert</c>.
    /// </summary>
    public string ConvertedBy { get; init; } = "EncDotNet.S100";

    /// <summary>The clock for the issue time when the file gives none. Defaults to the system clock.</summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
}
