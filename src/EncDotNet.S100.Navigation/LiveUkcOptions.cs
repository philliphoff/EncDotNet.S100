using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// Configuration for <see cref="ChartLookAheadEvaluator"/> and
/// <see cref="LiveUkcMonitor"/> controlling look-ahead corridor geometry,
/// under-keel clearance thresholds, vertical-datum strictness, dwell
/// hysteresis, and per-vessel caching.
/// </summary>
public sealed record LiveUkcOptions
{
    /// <summary>The default live UKC evaluation and monitoring options.</summary>
    public static LiveUkcOptions Default { get; } = new();

    /// <summary>How far ahead in time to project the look-ahead corridor at the vessel's speed. Defaults to 5 minutes.</summary>
    public TimeSpan LookAheadTime { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>The minimum look-ahead corridor length for a moving vessel. Defaults to 150 m.</summary>
    public Length MinimumDistance { get; init; } = Length.FromMetres(150);

    /// <summary>The maximum look-ahead corridor length. Defaults to 1,852 m (1 NM).</summary>
    public Length MaximumDistance { get; init; } = Length.FromMetres(1852);

    /// <summary>The lateral margin added to half the vessel's beam on each side of the corridor. Defaults to 15 m.</summary>
    public Length LateralMargin { get; init; } = Length.FromMetres(15);

    /// <summary>How much the corridor widens on each side with distance ahead. Defaults to 2°.</summary>
    public Angle SpreadAngle { get; init; } = Angle.FromDegrees(2);

    /// <summary>Speed over ground below which a vessel is treated as stationary and no corridor is projected. Defaults to 0.5 kn.</summary>
    public Speed MinimumSpeed { get; init; } = Speed.FromKnots(0.5);

    /// <summary>Target longitudinal spacing between depth sample stations along the corridor. Defaults to 50 m.</summary>
    public Length SampleSpacing { get; init; } = Length.FromMetres(50);

    /// <summary>Maximum number of depth sample points evaluated along a vessel's look-ahead corridor. Defaults to 40.</summary>
    public int MaximumSamplesPerVessel { get; init; } = 40;

    /// <summary>Maximum number of merged findings returned per vessel, worst first. Defaults to 8.</summary>
    public int MaximumFindingsPerVessel { get; init; } = 8;

    /// <summary>Findings of the same <see cref="LiveUkcFindingKind"/> within this distance of a worse one are merged. Defaults to 50 m.</summary>
    public Length MergeDistance { get; init; } = Length.FromMetres(50);

    /// <summary>
    /// Minimum fixed required under-keel clearance when the vessel does not
    /// specify <see cref="LiveUkcVessel.RequiredUkc"/>. Effective required UKC
    /// is <c>max(RequiredUkc, draft × RequiredUkcDraftPercent)</c>. Defaults to 1.0 m.
    /// </summary>
    public Depth RequiredUkc { get; init; } = Depth.FromMetres(1.0);

    /// <summary>
    /// Fraction of the vessel's draught used as a floor for the effective
    /// required under-keel clearance when <see cref="LiveUkcVessel.RequiredUkc"/>
    /// is not set (for example <c>0.10</c> for 10% of draught). Defaults to 0.10.
    /// </summary>
    public double RequiredUkcDraftPercent { get; init; } = 0.10;

    /// <summary>
    /// Clearance margin above the effective required UKC within which water is
    /// classified as <see cref="ClearanceBand.Tight"/>. Defaults to 0.5 m.
    /// </summary>
    public Depth TightMargin { get; init; } = Depth.FromMetres(0.5);

    /// <summary>
    /// Optional fallback speed-based squat estimate applied when a vessel sets
    /// neither <see cref="LiveUkcVessel.SquatEstimate"/> nor a positive fixed
    /// <see cref="LiveUkcVessel.Squat"/>. Defaults to <see langword="null"/>.
    /// </summary>
    public SquatEstimate? DefaultSquatEstimate { get; init; }

    /// <summary>
    /// Whether a water level whose datum agreement with the charted depth is
    /// <see cref="DatumAgreement.Unknown"/> (one or both datums undeclared) is
    /// still added to the charted depth. Defaults to <see langword="false"/>
    /// for strict datum honesty; explicit datum mismatches
    /// (<see cref="DatumAgreement.Different"/>) are never applied.
    /// </summary>
    public bool ApplyUndeclaredWaterLevelDatum { get; init; }

    /// <summary>Whether to emit under-hull UKC breach and tight findings. Defaults to <see langword="true"/>.</summary>
    public bool CheckUnderHull { get; init; } = true;

    /// <summary>Whether to sample charted depth and water level along the look-ahead corridor. Defaults to <see langword="true"/>.</summary>
    public bool CheckLookAheadDepth { get; init; } = true;

    /// <summary>Whether to check charted land, safety contours, and dangers intersecting the look-ahead corridor. Defaults to <see langword="true"/>.</summary>
    public bool CheckLookAheadHazards { get; init; } = true;

    /// <summary>
    /// How long a finding kind must persist across vessel reports before
    /// <see cref="LiveUkcMonitor"/> raises an active alert. Defaults to 15 seconds.
    /// </summary>
    public TimeSpan DwellToRaise { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// How long an active alert must remain clear before
    /// <see cref="LiveUkcMonitor"/> drops it. Defaults to 15 seconds.
    /// </summary>
    public TimeSpan DwellToClear { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Maximum interval between consecutive vessel reports that counts as
    /// continuous observation toward <see cref="DwellToRaise"/>; longer gaps
    /// reset pending dwell. Defaults to 60 seconds.
    /// </summary>
    public TimeSpan MaximumGap { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long a silent vessel's cached assessment and active alerts are
    /// retained by <see cref="LiveUkcMonitor"/> before being pruned. Defaults to 5 minutes.
    /// </summary>
    public TimeSpan RememberFor { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Distance a vessel may move before <see cref="LiveUkcMonitor"/>
    /// invalidates its cached evaluation and re-samples sources. Defaults to 25 m.
    /// </summary>
    public Length MovementThreshold { get; init; } = Length.FromMetres(25);

    /// <summary>
    /// Course or heading change required before <see cref="LiveUkcMonitor"/>
    /// invalidates a vessel's cached evaluation. Defaults to 5°.
    /// </summary>
    public Angle CourseChangeThreshold { get; init; } = Angle.FromDegrees(5);

    /// <summary>
    /// Speed over ground change required before <see cref="LiveUkcMonitor"/>
    /// invalidates a vessel's cached evaluation. Defaults to 0.5 kn.
    /// </summary>
    public Speed SpeedChangeThreshold { get; init; } = Speed.FromKnots(0.5);

    /// <summary>
    /// Maximum age of a cached evaluation before <see cref="LiveUkcMonitor"/>
    /// re-samples to pick up changing water levels. Defaults to 60 seconds.
    /// </summary>
    public TimeSpan WaterLevelRefreshInterval { get; init; } = TimeSpan.FromSeconds(60);

    internal void Validate(string paramName)
    {
        if (LookAheadTime <= TimeSpan.Zero
            || !IsPositiveFinite(MinimumDistance.TotalMetres)
            || !IsPositiveFinite(MaximumDistance.TotalMetres)
            || MaximumDistance < MinimumDistance
            || !IsNonNegativeFinite(LateralMargin.TotalMetres)
            || !double.IsFinite(SpreadAngle.TotalDegrees)
            || SpreadAngle.TotalDegrees is < 0 or >= 90
            || !IsPositiveFinite(MinimumSpeed.TotalMetresPerSecond)
            || !IsPositiveFinite(SampleSpacing.TotalMetres)
            || MaximumSamplesPerVessel < 1
            || MaximumFindingsPerVessel < 1
            || !IsNonNegativeFinite(MergeDistance.TotalMetres)
            || !IsNonNegativeFinite(RequiredUkc.TotalMetres)
            || !IsNonNegativeFinite(RequiredUkcDraftPercent)
            || !IsNonNegativeFinite(TightMargin.TotalMetres)
            || DwellToRaise < TimeSpan.Zero
            || DwellToClear < TimeSpan.Zero
            || MaximumGap <= TimeSpan.Zero
            || RememberFor <= TimeSpan.Zero
            || !IsNonNegativeFinite(MovementThreshold.TotalMetres)
            || !IsNonNegativeFinite(CourseChangeThreshold.TotalDegrees)
            || !IsNonNegativeFinite(SpeedChangeThreshold.TotalKnots)
            || WaterLevelRefreshInterval < TimeSpan.Zero)
        {
            throw new ArgumentException("One or more live UKC options are out of range.", paramName);
        }
    }

    private static bool IsPositiveFinite(double value) => double.IsFinite(value) && value > 0;

    private static bool IsNonNegativeFinite(double value) => double.IsFinite(value) && value >= 0;
}
