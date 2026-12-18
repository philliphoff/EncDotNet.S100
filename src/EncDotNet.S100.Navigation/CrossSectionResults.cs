using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// One sample of a <see cref="CrossSection"/>: where it is and its charted
/// depth. Its water level depends on the time, so it's in
/// <see cref="CrossSectionPoint"/>.
/// </summary>
public sealed class CrossSectionSample
{
    internal CrossSectionSample(int index, GeoPosition position, Length distance, ChartedDepth? depth, IReadOnlyList<IWaterLevelSeries> series)
    {
        Index = index;
        Position = position;
        Distance = distance;
        Depth = depth;
        Series = series;
    }

    /// <summary>The sample's index, from 0 at A.</summary>
    public int Index { get; }

    /// <summary>Where the sample is, in WGS-84.</summary>
    public GeoPosition Position { get; }

    /// <summary>The distance from A along the line.</summary>
    public Length Distance { get; }

    /// <summary>
    /// The charted depth by the <see cref="ChartedDepthResolver"/> priority,
    /// or <c>null</c> where no source covers the point. An S-101 depth or
    /// dredged area gives its minimum depth with
    /// <see cref="ChartedDepth.DepthRangeMaximumMeters"/>, and is drawn as a
    /// step, never joined into a slope (D16). A
    /// <see cref="ChartedDepthKind.Sounding"/> is kept for display but
    /// counts as a gap (D17).
    /// </summary>
    public ChartedDepth? Depth { get; }

    /// <summary>
    /// <c>true</c> when the sample has no depth to count and stands on a
    /// charted <c>LandArea</c>, so its gap reads "Land" (D17).
    /// </summary>
    public bool IsLand { get; internal set; }

    /// <summary>The water-level series that cover the point, most preferred first.</summary>
    public IReadOnlyList<IWaterLevelSeries> Series { get; }
}

/// <summary>What a <see cref="CrossSectionPoint"/> is, for a needed depth.</summary>
public enum CrossSectionPointState
{
    /// <summary>The charted depth plus the water level is at least the needed depth.</summary>
    Navigable,

    /// <summary>The charted depth plus the water level is less than the needed depth.</summary>
    TooShallow,

    /// <summary>The depth isn't known well enough to count, or a danger stands here; see <see cref="CrossSectionPoint.Gap"/>.</summary>
    Gap,
}

/// <summary>Why part of a cross section isn't counted.</summary>
public enum CrossSectionGapReason
{
    /// <summary>No S-102 or S-101 depth covers the point (D17), such as land or off the chart.</summary>
    NoChartedDepth,

    /// <summary>
    /// The only depth is a nearby S-101 sounding, which doesn't describe the
    /// seabed at the point (D17).
    /// </summary>
    SoundingOnly,

    /// <summary>
    /// The time is before the first or after the last step of the water-level
    /// series that cover the point, which are never held past their ends (D19).
    /// </summary>
    OutsideWaterLevelTime,

    /// <summary>A charted danger that's too shallow, or of unknown depth, stands here (D10).</summary>
    Danger,
}

/// <summary>A sample of a <see cref="CrossSection"/> at one time.</summary>
/// <param name="SampleIndex">The index into <see cref="CrossSection.Samples"/>.</param>
/// <param name="WaterLevel">
/// The water level by <see cref="WaterLevelSnapshot.Resolve(IReadOnlyList{IWaterLevelSeries}, DateTime, int?)"/>:
/// the same status, source and height as the clearance check's for the point and time.
/// </param>
/// <param name="WaterLevelHeight">
/// The water surface above the vertical datum where a water level is applied
/// (<see cref="WaterLevelStatus.Applied"/>); otherwise <c>null</c>, and no
/// surface is drawn there (D18).
/// </param>
/// <param name="Depth">
/// The charted depth plus the applied water level, or the charted depth alone
/// at chart datum where none is applied (D18); <c>null</c> at a gap other than
/// a danger.
/// </param>
/// <param name="State">Whether the point is deep enough.</param>
/// <param name="Gap">Why the point isn't counted, when <paramref name="State"/> is <see cref="CrossSectionPointState.Gap"/>.</param>
/// <param name="DangerIndex">The index into <see cref="CrossSection.Dangers"/> of the danger that stands here, for <see cref="CrossSectionGapReason.Danger"/>.</param>
public sealed record CrossSectionPoint(
    int SampleIndex,
    WaterLevelAtPoint WaterLevel,
    Length? WaterLevelHeight,
    Depth? Depth,
    CrossSectionPointState State,
    CrossSectionGapReason? Gap = null,
    int? DangerIndex = null);

/// <summary>What ends a <see cref="CrossSectionStretch"/> on one side.</summary>
public enum CrossSectionLimit
{
    /// <summary>The next sample is too shallow.</summary>
    TooShallow,

    /// <summary>A danger stands beside the next sample.</summary>
    Danger,

    /// <summary>The next sample is a gap in the data, so the stretch may go on: its width reads "at least" (D17).</summary>
    Gap,

    /// <summary>The line ends, so the stretch may go on beyond it.</summary>
    LineEnd,
}

/// <summary>
/// A run of samples that are all deep enough: from the first to the last,
/// never extended towards a sample that isn't (§4).
/// </summary>
/// <param name="FirstSample">The index of the first sample.</param>
/// <param name="LastSample">The index of the last sample.</param>
/// <param name="Start">The first sample's distance from A.</param>
/// <param name="End">The last sample's distance from A.</param>
/// <param name="Width">The distance from <paramref name="Start"/> to <paramref name="End"/>, rounded down to a whole metre.</param>
/// <param name="StartLimit">What ends the stretch towards A.</param>
/// <param name="EndLimit">What ends the stretch towards B.</param>
/// <param name="FromDepthAreas">
/// <c>true</c> when any of its depths comes from S-101, the minimum of a depth
/// or dredged area: lower confidence, and the width reads "at least" (D16).
/// </param>
/// <param name="ShallowestDepth">The least depth in the stretch, with the water level.</param>
public sealed record CrossSectionStretch(
    int FirstSample,
    int LastSample,
    Length Start,
    Length End,
    Length Width,
    CrossSectionLimit StartLimit,
    CrossSectionLimit EndLimit,
    bool FromDepthAreas,
    Depth ShallowestDepth)
{
    /// <summary>
    /// <c>true</c> when the real width may be more: an end is a gap in the
    /// data or the end of the line, or the depths are area minimums (D16, D17).
    /// </summary>
    public bool IsAtLeast =>
        FromDepthAreas
        || StartLimit is CrossSectionLimit.Gap or CrossSectionLimit.LineEnd
        || EndLimit is CrossSectionLimit.Gap or CrossSectionLimit.LineEnd;
}

/// <summary>A run of samples that aren't counted, for one reason.</summary>
/// <param name="Reason">Why.</param>
/// <param name="FirstSample">The index of the first sample.</param>
/// <param name="LastSample">The index of the last sample.</param>
/// <param name="Start">The first sample's distance from A.</param>
/// <param name="End">The last sample's distance from A.</param>
/// <param name="DangerIndex">The index into <see cref="CrossSection.Dangers"/>, for <see cref="CrossSectionGapReason.Danger"/>.</param>
public sealed record CrossSectionGap(
    CrossSectionGapReason Reason,
    int FirstSample,
    int LastSample,
    Length Start,
    Length End,
    int? DangerIndex = null);

/// <summary>
/// A charted danger (a <c>Wreck</c>, <c>Obstruction</c> or
/// <c>UnderwaterAwashRock</c>) within <see cref="CrossSection.DangerReach"/>
/// of a cross section's line (D10).
/// </summary>
public sealed class CrossSectionDanger
{
    internal CrossSectionDanger(
        RouteChartFeature feature,
        GeoPosition position,
        Length distance,
        Length offset,
        Length startDistance,
        Length endDistance,
        Depth? chartedDepth,
        int nearestSample)
    {
        Feature = feature;
        Position = position;
        Distance = distance;
        Offset = offset;
        StartDistance = startDistance;
        EndDistance = endDistance;
        ChartedDepth = chartedDepth;
        NearestSample = nearestSample;
    }

    /// <summary>The charted feature.</summary>
    public RouteChartFeature Feature { get; }

    /// <summary>The danger's point nearest the line.</summary>
    public GeoPosition Position { get; }

    /// <summary>The distance from A to the foot of <see cref="Position"/> on the line: where it's drawn on the section.</summary>
    public Length Distance { get; }

    /// <summary>The distance from the line to <see cref="Position"/>: zero when the line crosses the danger.</summary>
    public Length Offset { get; }

    /// <summary>The distance from A to the start of the part of the line the danger stands beside, within the reach.</summary>
    public Length StartDistance { get; }

    /// <summary>The distance from A to the end of the part of the line the danger stands beside, within the reach.</summary>
    public Length EndDistance { get; }

    /// <summary>
    /// The depth the route check judges it by (<see cref="ChartCheck"/>): its
    /// <c>valueOfSounding</c>, otherwise the S-101 <c>defaultClearanceDepth</c>
    /// (<see cref="RouteChartFeature.DepthIsDefault"/>), unless its
    /// <c>waterLevelEffect</c> says it reaches the surface; <c>null</c> when
    /// unknown, which always ends a stretch (§8 Q2).
    /// </summary>
    public Depth? ChartedDepth { get; }

    /// <summary>The index of the sample nearest the danger, whose water level is added to it.</summary>
    public int NearestSample { get; }
}

/// <summary>How a <see cref="CrossSectionDanger"/> compares with the needed depth at a time.</summary>
public enum CrossSectionDangerJudgement
{
    /// <summary>Its depth plus the water level is at least the needed depth.</summary>
    DeepEnough,

    /// <summary>Its depth plus the water level is less than the needed depth; it ends the stretch.</summary>
    TooShallow,

    /// <summary>Its depth is unknown; it always ends the stretch.</summary>
    UnknownDepth,
}

/// <summary>A danger at one time.</summary>
/// <param name="Judgement">How it compares with the needed depth.</param>
/// <param name="Depth">
/// Its charted depth plus the water level applied at its nearest sample, or
/// its charted depth where none is; <c>null</c> when its depth is unknown.
/// </param>
public sealed record CrossSectionDangerState(CrossSectionDangerJudgement Judgement, Depth? Depth);

/// <summary>A <see cref="CrossSection"/> at one time, for one needed depth.</summary>
public sealed class CrossSectionEvaluation
{
    internal CrossSectionEvaluation(
        DateTimeOffset time,
        Depth neededDepth,
        IReadOnlyList<CrossSectionPoint> points,
        IReadOnlyList<CrossSectionStretch> stretches,
        IReadOnlyList<CrossSectionGap> gaps,
        IReadOnlyList<CrossSectionDangerState> dangers,
        Length? navigableWidth,
        Length? navigableWidthLessUncertainty,
        bool outsideWaterLevelTime)
    {
        Time = time;
        NeededDepth = neededDepth;
        Points = points;
        Stretches = stretches;
        Gaps = gaps;
        Dangers = dangers;
        NavigableWidth = navigableWidth;
        NavigableWidthLessUncertainty = navigableWidthLessUncertainty;
        IsOutsideWaterLevelTime = outsideWaterLevelTime;

        var reasons = new List<WaterLevelStatus>();
        var sources = new List<WaterLevelSourceInfo>();
        double? deepest = null;
        foreach (var point in points)
        {
            var water = point.WaterLevel;
            if (water.Status == WaterLevelStatus.Applied)
            {
                HasSurface = true;
                // Without a charted depth there's no depth datum to confirm.
                IsDatumUnconfirmed |= water.Datum == DatumAgreement.Unknown && point.Depth is not null;
                IsPredicted |= water.Source?.IsPredicted == true;
            }
            else if (!reasons.Contains(water.Status))
            {
                reasons.Add(water.Status);
            }

            if (water.Source is { } source && !sources.Contains(source))
            {
                sources.Add(source);
            }

            if (point.State != CrossSectionPointState.Gap && point.Depth is { } depth && (deepest is null || depth.TotalMetres > deepest))
            {
                deepest = depth.TotalMetres;
            }
        }

        WaterLevelReasons = reasons;
        WaterLevelSources = sources;
        DeepestDepth = deepest is { } d ? Depth.FromMetres(d) : null;
    }

    /// <summary>The time the section is evaluated at.</summary>
    public DateTimeOffset Time { get; }

    /// <summary>The needed depth, as given: never changed by a missing or refused water level (D8).</summary>
    public Depth NeededDepth { get; }

    /// <summary>Each sample at this time, in the order of <see cref="CrossSection.Samples"/>.</summary>
    public IReadOnlyList<CrossSectionPoint> Points { get; }

    /// <summary>
    /// The stretches deep enough, from A to B. They're never added together:
    /// a vessel can't use two channels at once (D7). Empty when
    /// <see cref="IsOutsideWaterLevelTime"/>.
    /// </summary>
    public IReadOnlyList<CrossSectionStretch> Stretches { get; }

    /// <summary>The runs of samples that aren't counted, with their reasons, from A to B.</summary>
    public IReadOnlyList<CrossSectionGap> Gaps { get; }

    /// <summary>Each danger at this time, in the order of <see cref="CrossSection.Dangers"/>.</summary>
    public IReadOnlyList<CrossSectionDangerState> Dangers { get; }

    /// <summary>
    /// The width of the longest stretch (D7): zero when none is deep enough,
    /// and <c>null</c> when the time is outside the water-level data (D19).
    /// </summary>
    public Length? NavigableWidth { get; }

    /// <summary>
    /// The navigable width with each S-102 depth's uncertainty taken off, for
    /// the width's tooltip (D9); <c>null</c> when <see cref="NavigableWidth"/> is.
    /// </summary>
    public Length? NavigableWidthLessUncertainty { get; }

    /// <summary>
    /// <c>true</c> when water-level series cover the line but none covers the
    /// time: the seabed is drawn with no surface and no width (D19).
    /// </summary>
    public bool IsOutsideWaterLevelTime { get; }

    /// <summary><c>true</c> when a water level is applied at any sample, so there's a surface to draw.</summary>
    public bool HasSurface { get; }

    /// <summary>
    /// <c>true</c> when an applied water level's datum, or its depth's, isn't
    /// declared: applied anyway and marked "Datums not confirmed" (D18), as
    /// in the clearance check.
    /// </summary>
    public bool IsDatumUnconfirmed { get; }

    /// <summary><c>true</c> when an applied water level is a harmonic prediction (D20).</summary>
    public bool IsPredicted { get; }

    /// <summary>
    /// Why the water level isn't applied at some samples, each reason once
    /// in order of first occurrence; empty when it's applied everywhere.
    /// Where the reason is <see cref="WaterLevelStatus.NoCoverage"/>,
    /// <see cref="WaterLevelStatus.DatumMismatch"/> or
    /// <see cref="WaterLevelStatus.NoData"/>, the depth there is at chart
    /// datum for the same needed depth (D18).
    /// </summary>
    public IReadOnlyList<WaterLevelStatus> WaterLevelReasons { get; }

    /// <summary>The water-level sources read, each once in order of first use, also when one wasn't applied.</summary>
    public IReadOnlyList<WaterLevelSourceInfo> WaterLevelSources { get; }

    /// <summary>The greatest depth with the water level among the counted samples, or <c>null</c> when none is counted.</summary>
    public Depth? DeepestDepth { get; }

    /// <summary>
    /// How much water is missing when no stretch is deep enough: the needed
    /// depth less <see cref="DeepestDepth"/>; otherwise <c>null</c>.
    /// </summary>
    public Depth? Shortfall =>
        NavigableWidth is null || Stretches.Count > 0 || DeepestDepth is not { } deepest
            ? null
            : Depth.FromMetres(NeededDepth.TotalMetres - deepest.TotalMetres);
}
