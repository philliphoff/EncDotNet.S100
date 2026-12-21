using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Navigation;

/// <summary>How <see cref="CompositeChartedDepthSource"/> combines charted depth with live sonar.</summary>
public enum DepthFusionPolicy
{
    /// <summary>
    /// Charted depth only. The default, and the one for planning a passage:
    /// live data is never read.
    /// </summary>
    ChartOnly,

    /// <summary>
    /// The shoaler of the charted depth and a trusted live depth, so the live
    /// data can only make a place shallower. Where the chart has no depth, the
    /// live depth is used.
    /// </summary>
    ShoalBiased,

    /// <summary>
    /// A trusted live depth wherever there is one, even when it's deeper than
    /// the chart, for survey and dredging work; charted depth elsewhere.
    /// </summary>
    LiveSensorPriority,
}

/// <summary>Options for <see cref="CompositeChartedDepthSource"/>.</summary>
public sealed record CompositeDepthOptions
{
    /// <summary>How the two depths are combined. Default <see cref="DepthFusionPolicy.ChartOnly"/>.</summary>
    public DepthFusionPolicy Policy { get; init; } = DepthFusionPolicy.ChartOnly;

    /// <summary>Which live observations are trusted.</summary>
    public LiveDepthGate Gate { get; init; } = LiveDepthGate.Default;

    /// <summary>
    /// Whether to combine depths when the charted, live or water-level datum
    /// isn't declared. Default <c>false</c>: the charted depth is kept, since
    /// the two can't be confirmed to share a reference.
    /// </summary>
    public bool AllowUndeclaredDatum { get; init; }
}

/// <summary>
/// A charted-depth source that combines an official one (S-102, then S-101)
/// with a live sonar coverage, by an explicit <see cref="DepthFusionPolicy"/>.
/// The official datasets are only read, never changed.
/// </summary>
/// <remarks>
/// <para>
/// <b>Datum.</b> Every depth returned is below a vertical datum, as
/// <see cref="ChartedDepth"/> requires. A live depth below the waterline is
/// reduced with the water level at the time it was observed
/// (<see cref="WaterLevelSnapshot"/>), on the charted depth's datum. When no
/// compatible water level covers the place and time, or a depth already
/// reduced is on another datum, the live depth isn't used and the charted one
/// is returned.
/// </para>
/// <para>
/// <b>What a live depth looks like.</b> Its
/// <see cref="ChartedDepth.Kind"/> is <see cref="ChartedDepthKind.LiveSonar"/>
/// and its dataset id is the live source's id, so a consumer can always tell it
/// from a charted one.
/// </para>
/// <para>
/// <b>Live data changes.</b> <see cref="RouteChecker"/> keeps the depths it has
/// sampled while the legs are unchanged, so make a new checker to see later
/// pings. <see cref="SampleBathymetry"/> stays the official S-102 depth under
/// every policy, since the chart check reports it as S-102.
/// </para>
/// </remarks>
public sealed class CompositeChartedDepthSource : IChartedDepthSource
{
    private readonly IChartedDepthSource _charted;
    private readonly IDynamicCoverageSource _live;
    private readonly IWaterLevelSource? _waterLevel;
    private readonly TimeProvider _time;

    /// <summary>Creates the source.</summary>
    /// <param name="charted">The official charted depth.</param>
    /// <param name="live">The live sonar coverage.</param>
    /// <param name="waterLevel">
    /// The water level used to reduce live depths below the waterline to the
    /// chart's datum, or <c>null</c> when there's none; such depths are then
    /// never used.
    /// </param>
    /// <param name="options">The policy and gate.</param>
    /// <param name="timeProvider">The clock the age of an observation is measured on.</param>
    public CompositeChartedDepthSource(
        IChartedDepthSource charted,
        IDynamicCoverageSource live,
        IWaterLevelSource? waterLevel,
        CompositeDepthOptions options,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(charted);
        ArgumentNullException.ThrowIfNull(live);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        options.Gate.Validate(nameof(options));
        _charted = charted;
        _live = live;
        _waterLevel = waterLevel;
        Options = options;
        _time = timeProvider;
    }

    /// <summary>The policy and gate.</summary>
    public CompositeDepthOptions Options { get; }

    /// <inheritdoc />
    public double? FinestGridSpacingMeters(BoundingBox extent)
    {
        ArgumentNullException.ThrowIfNull(extent);
        var charted = _charted.FinestGridSpacingMeters(extent);
        if (Options.Policy == DepthFusionPolicy.ChartOnly || _live.GeographicExtent is not { } live || !Overlaps(extent, live))
        {
            return charted;
        }

        var cell = LiveCoverageCells.SizeMeters(_live.Metadata, (live.SouthLatitude + live.NorthLatitude) / 2);
        return charted is { } c ? Math.Min(c, cell) : cell;
    }

    /// <inheritdoc />
    public ChartedDepth? Sample(GeoPosition position)
    {
        var charted = _charted.Sample(position);
        if (Options.Policy == DepthFusionPolicy.ChartOnly || ReadLive(position, charted) is not { } live)
        {
            return charted;
        }

        return Options.Policy == DepthFusionPolicy.LiveSensorPriority ? live : ChartedDepthResolver.Shoaler(charted, live);
    }

    /// <inheritdoc />
    public ChartedDepth? SampleBathymetry(GeoPosition position) => _charted.SampleBathymetry(position);

    /// <inheritdoc />
    /// <remarks>
    /// The charted depths, then the live depth on the chart's datum when the
    /// policy isn't <see cref="DepthFusionPolicy.ChartOnly"/> and the gate
    /// trusts it.
    /// </remarks>
    public IReadOnlyList<ChartedDepth> SampleAll(GeoPosition position)
    {
        var charted = _charted.SampleAll(position);
        if (Options.Policy == DepthFusionPolicy.ChartOnly
            || ReadLive(position, _charted.Sample(position)) is not { } live)
        {
            return charted;
        }

        return [.. charted, live];
    }

    /// <inheritdoc />
    public void Sample(WaterMaskGrid grid, Span<float> depthMeters)
    {
        _charted.Sample(grid, depthMeters);
        if (Options.Policy == DepthFusionPolicy.ChartOnly || _live.GeographicExtent is not { } extent)
        {
            return;
        }

        for (var row = 0; row < grid.Rows; row++)
        {
            for (var col = 0; col < grid.Columns; col++)
            {
                var position = grid.PositionAt(row, col);
                if (Contains(extent, position) && _live.Sample(position) is not null && Sample(position) is { } depth)
                {
                    depthMeters[(row * grid.Columns) + col] = (float)depth.DepthMeters;
                }
            }
        }
    }

    // The live depth on the chart's datum, or null when it isn't trusted or can't be put there.
    private ChartedDepth? ReadLive(GeoPosition position, ChartedDepth? charted)
    {
        if (_live.Sample(position) is not { } sample
            || Options.Gate.Read(sample, _live.Metadata.ConfirmationPings, _time.GetUtcNow()) is not { } depth)
        {
            return null;
        }

        double? uncertainty = float.IsFinite(sample.Uncertainty) ? sample.Uncertainty : null;
        int? datum;
        if (sample.VerticalReference == DynamicCoverageVerticalReferenceKind.VerticalDatum)
        {
            datum = sample.VerticalDatumCode;
        }
        else
        {
            var water = WaterLevelSnapshot.Resolve(_waterLevel?.Locate(position) ?? [], sample.LastObservedUtc.UtcDateTime, charted?.VerticalDatum);
            if (water.Status != WaterLevelStatus.Applied || water.Sample is not { } level)
            {
                return null;
            }

            depth -= level.HeightMeters;
            datum = level.Source.VerticalDatum;
            if (level.UncertaintyMeters is { } w)
            {
                uncertainty = Math.Sqrt(((uncertainty ?? 0) * (uncertainty ?? 0)) + (w * w));
            }
        }

        // Where the chart has no depth there's nothing to agree with, but the
        // live depth's own datum must still be a known one.
        var agreement = VerticalDatumCheck.Compare(charted is null ? datum : charted.VerticalDatum, datum);
        if (agreement == DatumAgreement.Different || (agreement == DatumAgreement.Unknown && !Options.AllowUndeclaredDatum))
        {
            return null;
        }

        return new ChartedDepth(depth, ChartedDepthKind.LiveSonar, uncertainty, datum, _live.Id);
    }

    private static bool Overlaps(BoundingBox a, BoundingBox b) =>
        a.SouthLatitude <= b.NorthLatitude && b.SouthLatitude <= a.NorthLatitude
        && a.WestLongitude <= b.EastLongitude && b.WestLongitude <= a.EastLongitude;

    private static bool Contains(BoundingBox box, GeoPosition p) =>
        p.Latitude >= box.SouthLatitude && p.Latitude <= box.NorthLatitude
        && p.Longitude >= box.WestLongitude && p.Longitude <= box.EastLongitude;
}
