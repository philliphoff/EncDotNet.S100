using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.Pipelines.Conversion;

/// <summary>
/// What <see cref="NetCdfWaterLevelConverter.Convert"/> keeps from the file,
/// and the S-104 metadata the file can't supply.
/// </summary>
/// <remarks>
/// The vertical datum is required and never guessed: it states what the
/// heights written are relative to. Without a <see cref="DatumOffset"/> or a
/// <see cref="DatumOffsetGrid"/> the heights in the file must already be
/// relative to it, and the converter writes them as given; with one, it adds
/// the offset (constant, or sampled at each node) to every height it writes.
/// </remarks>
public sealed class S104ConversionOptions
{
    /// <summary>The default <see cref="DataDynamicity"/>: 5, hydrodynamic forecast.</summary>
    public const int DefaultDataDynamicity = 5;

    /// <summary>The default <see cref="TrendThreshold"/>, in metres per hour.</summary>
    public const double DefaultTrendThreshold = 0.2;

    /// <summary>
    /// The largest <see cref="DatumOffset"/>, and the largest offset sampled
    /// from a <see cref="DatumOffsetGrid"/> at a node written, accepted
    /// either way, in metres.
    /// </summary>
    /// <remarks>
    /// Mean sea level lies at most about 9 m above the lowest chart datums
    /// (Lowest Astronomical Tide in the Bay of Fundy, the largest tidal range
    /// charted), and a geoid or model mean sea level differs from local mean
    /// sea level by no more than about 2 m. An offset over 20 m is almost
    /// certainly a units mistake (centimetres or feet given as metres) or a
    /// datum this conversion isn't meant for (an ellipsoid), and is refused.
    /// </remarks>
    public const double MaxDatumOffset = 20.0;

    /// <summary>
    /// The S-100 vertical datum code (S-100 Part 17 vertical datum register,
    /// <see cref="DataModel.VerticalDatums"/>) the heights written are
    /// relative to, written as the dataset's <c>verticalDatum</c> (S-104
    /// Edition 2.0.0 Table 12-1, row 33, with <c>verticalDatumReference</c>
    /// 1). Without a <see cref="DatumOffset"/> or <see cref="DatumOffsetGrid"/>
    /// it's the datum the file's heights are already relative to.
    /// </summary>
    public required int VerticalDatum { get; init; }

    /// <summary>
    /// A constant offset, in metres, from the file's own vertical datum to
    /// <see cref="VerticalDatum"/>: the height of the file's datum above the
    /// target datum (negative when it lies below), so that
    /// <c>written height = file height + DatumOffset</c>. For example, model
    /// heights above mean sea level, where mean sea level lies 1.2 m above
    /// LAT, become heights above LAT (<see cref="VerticalDatum"/> 23) with
    /// an offset of 1.2. The default, 0, writes the heights as the file gives
    /// them.
    /// </summary>
    /// <remarks>
    /// The offset applies to every height written, and not to missing
    /// heights (fill values). Trends are rates and uncertainty is a spread,
    /// so neither changes. It must be finite and at most
    /// <see cref="MaxDatumOffset"/> either way. A non-zero offset is recorded
    /// in <c>methodWaterLevelProduct</c> (S-104 Edition 2.0.0 Table 12-2,
    /// row 8), as S-104 has no attribute for it. A non-zero offset can't be
    /// given with a <see cref="DatumOffsetGrid"/>.
    /// </remarks>
    public double DatumOffset { get; init; }

    /// <summary>
    /// An offset that varies over the area, in metres, from the file's own
    /// vertical datum to <see cref="VerticalDatum"/>, with the same sign
    /// convention as <see cref="DatumOffset"/> (the height of the file's datum
    /// above the target datum, so <c>written height = file height + offset</c>),
    /// interpolated bilinearly at each node written; or <see langword="null"/>
    /// for none. For example a separation grid of mean sea level above LAT,
    /// for model heights above mean sea level and <see cref="VerticalDatum"/>
    /// 23.
    /// </summary>
    /// <remarks>
    /// Strict on write: every node written with a height must lie inside the
    /// grid and interpolate from offsets that aren't missing, and each offset
    /// sampled must be at most <see cref="MaxDatumOffset"/> either way, or the
    /// conversion throws <see cref="GridConversionException"/>
    /// (<see cref="GridConversionError.DatumOffsetUnavailable"/>,
    /// <see cref="GridConversionError.DatumOffsetOutOfRange"/>); nothing is
    /// extrapolated or skipped. Nodes missing at every time (fill values)
    /// need no offset and stay fill. Trends and uncertainty don't change. The
    /// grid's source, variable, interpolation and the range of offsets applied
    /// are recorded in <c>methodWaterLevelProduct</c> (S-104 Edition 2.0.0
    /// Table 12-2, row 8). It can't be given with a non-zero
    /// <see cref="DatumOffset"/>.
    /// </remarks>
    public DatumOffsetGrid? DatumOffsetGrid { get; init; }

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
