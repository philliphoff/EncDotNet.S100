using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>Tuning for <see cref="LookAheadEvaluator"/> and <see cref="LookAheadCorridor"/>.</summary>
public sealed record LookAheadOptions
{
    /// <summary>The default options.</summary>
    public static LookAheadOptions Default { get; } = new();

    /// <summary>How far ahead in time to look at the present speed. Default 3 minutes.</summary>
    public TimeSpan LookAheadTime { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>The least distance to look ahead, also when the vessel is stopped. Default 100 m.</summary>
    public Length MinimumDistance { get; init; } = Length.FromMetres(100);

    /// <summary>The greatest distance to look ahead. Default 1,000 m.</summary>
    public Length MaximumDistance { get; init; } = Length.FromMetres(1000);

    /// <summary>The margin added to half the beam on each side. Default 10 m.</summary>
    public Length LateralMargin { get; init; } = Length.FromMetres(10);

    /// <summary>How much the corridor widens with distance, on each side. Default 2°.</summary>
    public Angle SpreadAngle { get; init; } = Angle.FromDegrees(2);

    /// <summary>
    /// The speed below which the vessel counts as stopped, so its course and
    /// turn aren't used. Default 0.5 knots.
    /// </summary>
    public Speed MinimumSpeed { get; init; } = Speed.FromKnots(0.5);

    /// <summary>Which live observations are trusted.</summary>
    public LiveDepthGate Gate { get; init; } = LiveDepthGate.Default;

    /// <summary>
    /// How much shoaler than the chart the sonar must read before it's a
    /// discrepancy. Default 1 m.
    /// </summary>
    public Length DiscrepancyTolerance { get; init; } = Length.FromMetres(1);

    /// <summary>
    /// Places of one kind closer than this to a worse one are reported as part
    /// of it. Default 50 m.
    /// </summary>
    public Length MergeDistance { get; init; } = Length.FromMetres(50);

    /// <summary>The most findings of each kind, worst first. Default 10.</summary>
    public int MaximumFindings { get; init; } = 10;

    /// <summary>
    /// The most points to sample. A corridor that needs more is sampled more
    /// coarsely (<see cref="LookAheadReport.IsSpacingLimited"/>). Default 100,000.
    /// </summary>
    public int MaximumSamples { get; init; } = 100_000;

    internal void Validate(string paramName)
    {
        Gate.Validate(paramName);
        if (LookAheadTime <= TimeSpan.Zero
            || !(MinimumDistance.TotalMetres > 0)
            || !(MaximumDistance >= MinimumDistance)
            || !(LateralMargin.TotalMetres >= 0)
            || !(SpreadAngle.TotalDegrees is >= 0 and < 90)
            || !(MinimumSpeed.TotalMetresPerSecond > 0)
            || !(DiscrepancyTolerance.TotalMetres >= 0)
            || !(MergeDistance.TotalMetres >= 0)
            || MaximumFindings < 1
            || MaximumSamples < 1)
        {
            throw new ArgumentException("The look-ahead options are out of range.", paramName);
        }
    }
}

/// <summary>What a <see cref="LookAheadFinding"/> reports.</summary>
public enum LookAheadFindingKind
{
    /// <summary>
    /// The water the sonar sees gives less than the required under-keel
    /// clearance, by the passage check's rule
    /// (<c>depth − draught − squat &lt; required UKC</c>).
    /// </summary>
    UkcBreach,

    /// <summary>
    /// The sonar reads shoaler than the chart at the present water level by
    /// more than the tolerance: a possible uncharted shoal or changed seabed.
    /// </summary>
    ChartDiscrepancy,
}

/// <summary>One place ahead that needs attention.</summary>
/// <param name="Kind">What's wrong.</param>
/// <param name="Position">The worst point, in WGS-84.</param>
/// <param name="Bearing">The true bearing of the point from the bow.</param>
/// <param name="Range">The distance to the point from the bow.</param>
/// <param name="DistanceAlong">The distance along the expected path.</param>
/// <param name="ObservedDepth">
/// The depth the sonar saw, on <see cref="VerticalReference"/>: below the
/// waterline, or below <see cref="VerticalDatum"/> when the source reduced it.
/// </param>
/// <param name="VerticalReference">What <see cref="ObservedDepth"/> is measured from.</param>
/// <param name="Confidence">The observation's confidence, from 0 to 1.</param>
/// <param name="ObservedAt">When the place was last observed.</param>
/// <param name="Age">How old the observation was when evaluated.</param>
public sealed record LookAheadFinding(
    LookAheadFindingKind Kind,
    GeoPosition Position,
    Angle Bearing,
    Length Range,
    Length DistanceAlong,
    Depth ObservedDepth,
    DynamicCoverageVerticalReferenceKind VerticalReference,
    double Confidence,
    DateTimeOffset ObservedAt,
    TimeSpan Age)
{
    /// <summary>The S-100 code of the datum <see cref="ObservedDepth"/> was reduced to, or <c>null</c>.</summary>
    public int? VerticalDatum { get; init; }

    /// <summary>The observed depth's vertical uncertainty, or <c>null</c> when it isn't known.</summary>
    public Length? Uncertainty { get; init; }

    /// <summary>The time to reach the point at the present speed, or <c>null</c> when stopped.</summary>
    public TimeSpan? TimeToReach { get; init; }

    /// <summary>The under-keel clearance at the point, or <c>null</c> when the depth of water isn't known.</summary>
    public Length? Clearance { get; init; }

    /// <summary>The official charted depth at the point, on its own datum, or <c>null</c> where there's none.</summary>
    public ChartedDepth? Charted { get; init; }

    /// <summary>
    /// The charted depth plus the water level, which is what the chart expects
    /// below the waterline; <c>null</c> when no compatible water level applies.
    /// </summary>
    public Depth? AdjustedChartedDepth { get; init; }

    /// <summary>
    /// The observed depth less the charted one, on one reference: negative
    /// where the sonar reads shoaler. <c>null</c> when they can't be compared.
    /// </summary>
    public Length? Difference { get; init; }

    /// <summary>
    /// The water level read for the comparison and why, if it doesn't apply;
    /// <c>null</c> where there's no charted depth.
    /// </summary>
    public WaterLevelAtPoint? WaterLevel { get; init; }

    /// <summary>
    /// Whether the datums compared are the same.
    /// <see cref="DatumAgreement.Unknown"/> means one isn't declared, so
    /// <see cref="Difference"/> is lower confidence; <c>null</c> when nothing
    /// was compared.
    /// </summary>
    public DatumAgreement? Datum { get; init; }
}

/// <summary>What the look-ahead found, and how much of the corridor the sonar had seen.</summary>
/// <param name="Time">The time evaluated.</param>
/// <param name="Corridor">The water looked at.</param>
/// <param name="Findings">UKC breaches, then chart discrepancies, each worst first.</param>
public sealed record LookAheadReport(
    DateTimeOffset Time,
    LookAheadCorridor Corridor,
    IReadOnlyList<LookAheadFinding> Findings)
{
    /// <summary>The points of the corridor that were read.</summary>
    public int SampledPoints { get; init; }

    /// <summary>The points with any live observation.</summary>
    public int ObservedPoints { get; init; }

    /// <summary>
    /// The points whose observation passed the gate. Only these were judged:
    /// no findings with few trusted points doesn't mean the water is clear.
    /// </summary>
    public int TrustedPoints { get; init; }

    /// <summary>
    /// The trusted points where the under-keel clearance was worked out. Fewer
    /// than <see cref="TrustedPoints"/> when depths reduced to a datum have no
    /// water level to bring them back to the surface.
    /// </summary>
    public int ClearancePoints { get; init; }

    /// <summary>
    /// The trusted points compared with the chart. A point isn't compared
    /// without a charted depth or a compatible water level, or where the only
    /// charted depth is a nearby sounding.
    /// </summary>
    public int ComparedPoints { get; init; }

    /// <summary>The least under-keel clearance at a trusted point, or <c>null</c>.</summary>
    public Length? MinimumClearance { get; init; }

    /// <summary>Whether the points were further apart than the sonar's cells, to keep within <see cref="LookAheadOptions.MaximumSamples"/>.</summary>
    public bool IsSpacingLimited { get; init; }

    /// <summary>Whether any point had a trusted observation. When <c>false</c>, nothing was checked.</summary>
    public bool HasLiveData => TrustedPoints > 0;

    /// <summary>The share of the corridor with a trusted observation, from 0 to 1.</summary>
    public double TrustedFraction => SampledPoints == 0 ? 0 : TrustedPoints / (double)SampledPoints;
}

/// <summary>Whether a <see cref="LiveDepthReading"/> was compared with the chart, and if not, why.</summary>
public enum LiveDepthComparison
{
    /// <summary>The two were compared: <see cref="LiveDepthReading.Difference"/> is set.</summary>
    Compared,

    /// <summary>The observation didn't pass <see cref="LookAheadOptions.Gate"/>.</summary>
    NotConfirmed,

    /// <summary>The chart has no depth here.</summary>
    NoChartedDepth,

    /// <summary>The only charted depth is a nearby sounding, which doesn't describe the seabed here.</summary>
    ChartedSounding,

    /// <summary>The datums to compare on differ.</summary>
    DatumMismatch,

    /// <summary>No water level applies, so the waterline can't be related to the chart's datum.</summary>
    NoWaterLevel,
}

/// <summary>
/// What the live sonar says about one place, beside the official chart: the
/// numbers a look-ahead finding there would carry.
/// </summary>
/// <param name="Position">The place, in WGS-84.</param>
/// <param name="Sample">The live observation.</param>
/// <param name="Age">How old the observation is.</param>
public sealed record LiveDepthReading(GeoPosition Position, DynamicCoverageCellSample Sample, TimeSpan Age)
{
    /// <summary>
    /// The depth that passed <see cref="LookAheadOptions.Gate"/>, or <c>null</c>
    /// when the observation isn't confirmed, is too old or has too little
    /// confidence. Only a trusted depth is compared or judged.
    /// </summary>
    public Depth? TrustedDepth { get; init; }

    /// <summary>The official charted depth here, on its own datum, or <c>null</c> where there's none.</summary>
    public ChartedDepth? Charted { get; init; }

    /// <summary>
    /// The charted depth brought to the observation's reference: plus the water
    /// level for a depth below the waterline, unchanged for a depth reduced to
    /// a datum. <c>null</c> when they can't be compared.
    /// </summary>
    public Depth? ReferenceDepth { get; init; }

    /// <summary>The charted depth plus the water level, or <c>null</c> when no compatible water level applies.</summary>
    public Depth? AdjustedChartedDepth { get; init; }

    /// <summary>
    /// The trusted depth less <see cref="ReferenceDepth"/>: negative where the
    /// sonar reads shoaler. <c>null</c> when either is missing.
    /// </summary>
    public Length? Difference { get; init; }

    /// <summary>The water level read for the comparison and why, if it doesn't apply; <c>null</c> without a charted depth to compare.</summary>
    public WaterLevelAtPoint? WaterLevel { get; init; }

    /// <summary>Whether the datums compared are the same, or <c>null</c> when nothing was compared.</summary>
    public DatumAgreement? Datum { get; init; }

    /// <summary>Whether the depth was compared with the chart, and if not, why.</summary>
    public LiveDepthComparison Comparison => this switch
    {
        { TrustedDepth: null } => LiveDepthComparison.NotConfirmed,
        { Charted: null } => LiveDepthComparison.NoChartedDepth,
        { Difference: not null } => LiveDepthComparison.Compared,
        { Charted.Kind: ChartedDepthKind.Sounding } => LiveDepthComparison.ChartedSounding,
        { Datum: DatumAgreement.Different } => LiveDepthComparison.DatumMismatch,
        _ => LiveDepthComparison.NoWaterLevel,
    };
}

/// <summary>
/// Judges the water ahead of the vessel from live sonar: where it gives too
/// little under-keel clearance, and where it's shoaler than the chart.
/// </summary>
/// <remarks>
/// <para>
/// <b>One set of rules.</b> Clearance uses the passage check's rule, and water
/// levels <see cref="WaterLevelSnapshot"/> and <see cref="VerticalDatumCheck"/>,
/// so the look-ahead, the passage check and the pick report agree.
/// </para>
/// <para>
/// <b>Datum.</b> The sonar measures depth below the waterline. Clearance uses
/// that directly. The chart is compared after adding the water level at the
/// time of the observation to the charted depth; without a compatible one the
/// point isn't compared. A depth the source already reduced is compared with
/// the chart on the datum, and needs a water level for its clearance.
/// </para>
/// <para>
/// <b>False echoes.</b> Only observations that pass
/// <see cref="LookAheadOptions.Gate"/> count.
/// </para>
/// <para>
/// Evaluate after each ping or on a timer. The evaluator remembers the charted
/// depth and water-level series of the points in the last corridor, so make a
/// new one when the loaded datasets change. It's safe to call from several
/// threads; calls run one at a time.
/// </para>
/// </remarks>
public sealed class LookAheadEvaluator
{
    private const int CancellationStride = 1024;

    // A square lattice this fraction of a cell apart puts a point in every
    // cell, whatever the angle between them (1/√2).
    private const double CellStepFactor = 0.7;

    private readonly Lock _gate = new();
    private readonly IDynamicCoverageSource _live;
    private readonly IChartedDepthSource? _charted;
    private readonly IWaterLevelSource? _waterLevel;

    // The lattice is fixed to the ground, so a point keeps its place, and its
    // charted depth, from one evaluation to the next.
    private Lattice? _lattice;
    private Dictionary<(long Row, long Column), ChartPoint> _chartPoints = [];

    /// <summary>Creates an evaluator.</summary>
    /// <param name="live">The live sonar coverage.</param>
    /// <param name="charted">
    /// The official charted depth, or <c>null</c> to check clearance only. Don't
    /// pass a <see cref="CompositeChartedDepthSource"/> over the same sonar: it
    /// would compare the sonar with itself.
    /// </param>
    /// <param name="waterLevel">The water level, or <c>null</c> when there's none; the chart is then only compared with depths already on its datum.</param>
    /// <param name="options">Tuning.</param>
    public LookAheadEvaluator(IDynamicCoverageSource live, IChartedDepthSource? charted, IWaterLevelSource? waterLevel, LookAheadOptions options)
    {
        ArgumentNullException.ThrowIfNull(live);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate(nameof(options));
        _live = live;
        _charted = charted;
        _waterLevel = waterLevel;
        Options = options;
    }

    /// <summary>The tuning.</summary>
    public LookAheadOptions Options { get; }

    /// <summary>Judges the water ahead of the vessel.</summary>
    /// <param name="vessel">The vessel's position, motion and draught.</param>
    /// <param name="time">The present time.</param>
    /// <param name="cancellationToken">Cancels the evaluation.</param>
    /// <returns>The findings, and how much of the corridor was covered.</returns>
    public LookAheadReport Evaluate(LookAheadVessel vessel, DateTimeOffset time, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        var corridor = LookAheadCorridor.Create(vessel, Options);
        lock (_gate)
        {
            return EvaluateCorridor(vessel, corridor, time, cancellationToken);
        }
    }

    /// <summary>
    /// Reads the live depth at one place and compares it with the chart by the
    /// rules <see cref="Evaluate"/> uses, for a pick or a map of differences.
    /// </summary>
    /// <param name="position">The place, in WGS-84.</param>
    /// <param name="time">The present time.</param>
    /// <returns>The reading, or <c>null</c> where the sonar has seen nothing.</returns>
    public LiveDepthReading? ReadAt(GeoPosition position, DateTimeOffset time)
    {
        if (_live.Sample(position) is not { } sample)
        {
            return null;
        }

        var trusted = Options.Gate.Read(sample, _live.Metadata.ConfirmationPings, time);
        var chart = new ChartPoint(_charted?.Sample(position), _waterLevel?.Locate(position) ?? []);
        var comparison = Compare(sample, chart, time);
        var age = time - sample.LastObservedUtc;
        return new LiveDepthReading(position, sample, age < TimeSpan.Zero ? TimeSpan.Zero : age)
        {
            TrustedDepth = trusted is { } t ? Depth.FromMetres(t) : null,
            Charted = chart.Depth,
            ReferenceDepth = comparison.Reference is { } r ? Depth.FromMetres(r) : null,
            AdjustedChartedDepth = comparison.Adjusted is { } a ? Depth.FromMetres(a) : null,
            Difference = trusted is { } depth && comparison.Reference is { } reference ? Length.FromMetres(depth - reference) : null,
            WaterLevel = comparison.Water,
            Datum = comparison.Datum,
        };
    }

    private LookAheadReport EvaluateCorridor(LookAheadVessel vessel, LookAheadCorridor corridor, DateTimeOffset time, CancellationToken cancellationToken)
    {
        var metadata = _live.Metadata;
        var (lattice, limited) = LatticeFor(corridor, LiveCoverageCells.SizeMeters(metadata, corridor.Origin.Latitude));
        var (south, west, north, east) = corridor.LocalExtent();
        var (metresNorth, metresEast) = Wgs84Geodesy.MetresPerDegree(corridor.Origin.Latitude);
        var firstRow = (long)Math.Floor((corridor.Origin.Latitude + (south / metresNorth)) / lattice.StepLatitude);
        var lastRow = (long)Math.Ceiling((corridor.Origin.Latitude + (north / metresNorth)) / lattice.StepLatitude);
        var firstColumn = (long)Math.Floor((corridor.Origin.Longitude + (west / metresEast)) / lattice.StepLongitude);
        var lastColumn = (long)Math.Ceiling((corridor.Origin.Longitude + (east / metresEast)) / lattice.StepLongitude);

        var draft = vessel.Draft.TotalMetres;
        var squat = vessel.AppliedSquat.Value.TotalMetres;
        var required = vessel.RequiredUkc?.TotalMetres ?? 0;
        var tolerance = Options.DiscrepancyTolerance.TotalMetres;

        var chartPoints = new Dictionary<(long Row, long Column), ChartPoint>(_chartPoints.Count);
        var breaches = new List<Place>();
        var discrepancies = new List<Place>();
        int sampled = 0, observed = 0, trusted = 0, withClearance = 0, compared = 0;
        double? minimum = null;
        for (var row = firstRow; row <= lastRow; row++)
        {
            for (var column = firstColumn; column <= lastColumn; column++)
            {
                var position = lattice.At(row, column);
                if (!corridor.TryLocate(position, out var along, out _))
                {
                    continue;
                }

                if (sampled++ % CancellationStride == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                if (_live.Sample(position) is not { } sample)
                {
                    continue;
                }

                observed++;
                if (Options.Gate.Read(sample, metadata.ConfirmationPings, time) is not { } depth)
                {
                    continue;
                }

                trusted++;
                if (!_chartPoints.TryGetValue((row, column), out var chart))
                {
                    chart = new ChartPoint(_charted?.Sample(position), _waterLevel?.Locate(position) ?? []);
                }

                chartPoints[(row, column)] = chart;
                var clearance = WaterDepth(sample, depth, chart, time) is { } water ? UkcRule.Clearance(water, draft, squat) : (double?)null;
                var comparison = Compare(sample, chart, time);
                var place = new Place(position, along.TotalMetres, sample, depth, clearance, chart.Depth, comparison, depth - comparison.Reference);
                if (clearance is { } c)
                {
                    withClearance++;
                    minimum = minimum is { } m ? Math.Min(m, c) : c;
                    if (UkcRule.Band(c, required, tightMarginMeters: 0) == ClearanceBand.Below)
                    {
                        breaches.Add(place);
                    }
                }

                if (place.Difference is { } difference)
                {
                    compared++;
                    if (difference < -tolerance)
                    {
                        discrepancies.Add(place);
                    }
                }
            }
        }

        // Points the corridor has left are dropped, so the memory stays bounded.
        _chartPoints = chartPoints;

        var findings = new List<LookAheadFinding>();
        Report(LookAheadFindingKind.UkcBreach, breaches, p => p.Clearance ?? 0);
        Report(LookAheadFindingKind.ChartDiscrepancy, discrepancies, p => p.Difference ?? 0);
        return new LookAheadReport(time, corridor, findings)
        {
            SampledPoints = sampled,
            ObservedPoints = observed,
            TrustedPoints = trusted,
            ClearancePoints = withClearance,
            ComparedPoints = compared,
            MinimumClearance = minimum is { } least ? Length.FromMetres(least) : null,
            IsSpacingLimited = limited,
        };

        // Worst first; a place near one already reported belongs to it.
        void Report(LookAheadFindingKind kind, List<Place> places, Func<Place, double> severity)
        {
            var merge = Options.MergeDistance.TotalMetres;
            var kept = new List<GeoPosition>();
            foreach (var place in places.OrderBy(severity).ThenBy(p => p.Along))
            {
                if (kept.Exists(k => Wgs84Geodesy.GeodesicDistanceMetres(k, place.Position) <= merge))
                {
                    continue;
                }

                kept.Add(place.Position);
                findings.Add(Finding(kind, place, vessel, corridor, time));
                if (kept.Count == Options.MaximumFindings)
                {
                    break;
                }
            }
        }
    }

    // The depth of water at the time, below the surface, or null when a depth
    // on a datum has no water level to bring it there.
    private static double? WaterDepth(in DynamicCoverageCellSample sample, double depth, ChartPoint chart, DateTimeOffset time)
    {
        if (sample.VerticalReference != DynamicCoverageVerticalReferenceKind.VerticalDatum)
        {
            return depth;
        }

        var water = WaterLevelSnapshot.Resolve(chart.Series, time.UtcDateTime, sample.VerticalDatumCode);
        return water is { Status: WaterLevelStatus.Applied, Sample: { } level } ? depth + level.HeightMeters : null;
    }

    private static Comparison Compare(in DynamicCoverageCellSample sample, ChartPoint chart, DateTimeOffset time)
    {
        // One sounding up to a few hundred metres away doesn't describe the
        // seabed here, so the sonar can't contradict it.
        if (chart.Depth is not { Kind: not ChartedDepthKind.Sounding } charted)
        {
            return default;
        }

        var reduced = sample.VerticalReference == DynamicCoverageVerticalReferenceKind.VerticalDatum;
        var water = WaterLevelSnapshot.Resolve(
            chart.Series,
            (reduced ? time : sample.LastObservedUtc).UtcDateTime,
            charted.VerticalDatum);
        double? adjusted = water is { Status: WaterLevelStatus.Applied, Sample: { } level } ? charted.DepthMeters + level.HeightMeters : null;
        if (!reduced)
        {
            return new Comparison(adjusted, adjusted, water, water.Datum);
        }

        var agreement = VerticalDatumCheck.Compare(charted.VerticalDatum, sample.VerticalDatumCode);
        return new Comparison(agreement == DatumAgreement.Different ? null : charted.DepthMeters, adjusted, water, agreement);
    }

    private static LookAheadFinding Finding(LookAheadFindingKind kind, Place place, LookAheadVessel vessel, LookAheadCorridor corridor, DateTimeOffset time)
    {
        var sample = place.Sample;
        var speed = vessel.SpeedOverGround?.TotalMetresPerSecond ?? 0;
        var age = time - sample.LastObservedUtc;
        return new LookAheadFinding(
            kind,
            place.Position,
            Angle.FromDegrees(Wgs84Geodesy.GeodesicInitialBearingDegrees(corridor.Origin, place.Position)).Normalized(),
            Length.FromMetres(Wgs84Geodesy.GeodesicDistanceMetres(corridor.Origin, place.Position)),
            Length.FromMetres(place.Along),
            Depth.FromMetres(place.Depth),
            sample.VerticalReference,
            sample.Confidence,
            sample.LastObservedUtc,
            age < TimeSpan.Zero ? TimeSpan.Zero : age)
        {
            VerticalDatum = sample.VerticalDatumCode,
            Uncertainty = float.IsFinite(sample.Uncertainty) ? Length.FromMetres(sample.Uncertainty) : null,
            TimeToReach = speed > 0 ? TimeSpan.FromSeconds(place.Along / speed) : null,
            Clearance = place.Clearance is { } c ? Length.FromMetres(c) : null,
            Charted = place.Charted,
            AdjustedChartedDepth = place.Comparison.Adjusted is { } a ? Depth.FromMetres(a) : null,
            Difference = place.Difference is { } d ? Length.FromMetres(d) : null,
            WaterLevel = place.Comparison.Water,
            Datum = place.Comparison.Datum,
        };
    }

    private (Lattice Lattice, bool Limited) LatticeFor(LookAheadCorridor corridor, double cellMeters)
    {
        var step = cellMeters * CellStepFactor;
        var limitedStep = Math.Sqrt(corridor.AreaSquareMeters / Options.MaximumSamples);
        var limited = limitedStep > step;
        step = Math.Max(step, limitedStep);

        // Keep the lattice while it's still the right size here.
        var latitude = corridor.Origin.Latitude;
        if (_lattice is not { } lattice
            || Math.Abs(lattice.Latitude - latitude) > 0.2
            || Math.Abs(lattice.StepMeters - step) > step * 0.01)
        {
            var (north, east) = Wgs84Geodesy.MetresPerDegree(latitude);
            lattice = new Lattice(latitude, step, step / north, step / east);
            _lattice = lattice;
            _chartPoints = [];
        }

        return (lattice, limited);
    }

    private sealed record Lattice(double Latitude, double StepMeters, double StepLatitude, double StepLongitude)
    {
        public GeoPosition At(long row, long column)
        {
            var longitude = column * StepLongitude;
            return new GeoPosition(row * StepLatitude, longitude > 180 ? longitude - 360 : longitude < -180 ? longitude + 360 : longitude);
        }
    }

    private readonly record struct ChartPoint(ChartedDepth? Depth, IReadOnlyList<IWaterLevelSeries> Series);

    private readonly record struct Comparison(double? Reference, double? Adjusted, WaterLevelAtPoint? Water, DatumAgreement? Datum);

    private readonly record struct Place(
        GeoPosition Position,
        double Along,
        DynamicCoverageCellSample Sample,
        double Depth,
        double? Clearance,
        ChartedDepth? Charted,
        Comparison Comparison,
        double? Difference);
}
