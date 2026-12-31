using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// Configuration for <see cref="ComplianceMonitor"/> controlling enabled rules,
/// Schmitt-trigger dwell hysteresis, COLREGs Rule 10 angle tolerances and
/// exemptions, speed-limit tolerances, and S-124 warning severity handling.
/// </summary>
/// <remarks>
/// <para>
/// <b>TSS lane angle bands</b> (absolute deviation Δ between vessel heading —
/// or COG when heading is unavailable — and established lane
/// <see cref="ComplianceZone.Orientation"/>):
/// </para>
/// <list type="bullet">
/// <item><description><c>0° ≤ Δ ≤ TssLaneFollowToleranceDegrees</c> (default 0°–40°): legal lane-following or shallow joining/leaving.</description></item>
/// <item><description><c>|Δ − 90°| ≤ TssCrossingToleranceDegrees</c> (default 65°–115°): legal COLREGs Rule 10(c) right-angle crossing; never alerts.</description></item>
/// <item><description><c>Δ ≥ TssWrongWayMinDegrees</c> (default 120°–180°, outside crossing band): <see cref="ComplianceRuleKind.TssWrongWay"/> (<see cref="ComplianceSeverity.Critical"/>).</description></item>
/// <item><description>Remaining angles outside lane-following and right-angle crossing (default 40°–65° and 115°–120°): <see cref="ComplianceRuleKind.TssObliqueCrossing"/> (<see cref="ComplianceSeverity.Caution"/>).</description></item>
/// </list>
/// </remarks>
public sealed record ComplianceOptions
{
    private readonly TimeSpan _dwellToRaise = TimeSpan.FromSeconds(30);
    private readonly TimeSpan _dwellToClear = TimeSpan.FromSeconds(15);
    private readonly TimeSpan _maximumGap = TimeSpan.FromMinutes(10);
    private readonly TimeSpan _rememberFor = TimeSpan.FromHours(1);
    private readonly double _tssWrongWayMinDegrees = 120.0;
    private readonly double _tssCrossingToleranceDegrees = 25.0;
    private readonly double _tssLaneFollowToleranceDegrees = 40.0;
    private readonly Speed _tssMinimumSpeed = Speed.FromKnots(1.5);
    private readonly Speed _speedLimitMargin = Speed.FromKnots(0.5);
    private readonly Speed? _defaultMpaSpeedLimit;

    /// <summary>
    /// High-signal compliance rules enabled by default, including
    /// <see cref="ComplianceRuleKind.UnderKeelClearance"/> and
    /// <see cref="ComplianceRuleKind.GroundingAhead"/> (which only evaluate
    /// vessels with an explicit draught). Excludes
    /// <see cref="ComplianceRuleKind.EntryRestricted"/> (noisy S-101
    /// <c>restriction=8</c> / Regulated Navigation Areas) and generic
    /// <see cref="ComplianceRuleKind.RestrictedArea"/> advisories unless
    /// explicitly enabled.
    /// </summary>
    public const ComplianceRuleKind DefaultEnabledRules =
        ComplianceRuleKind.TssWrongWay
        | ComplianceRuleKind.TssObliqueCrossing
        | ComplianceRuleKind.SeparationZoneIncursion
        | ComplianceRuleKind.SpeedLimit
        | ComplianceRuleKind.EntryProhibited
        | ComplianceRuleKind.AnchoringOrStoppingProhibited
        | ComplianceRuleKind.FishingProhibited
        | ComplianceRuleKind.NavigationalWarning
        | ComplianceRuleKind.DimensionLimit
        | ComplianceRuleKind.UnderKeelClearance
        | ComplianceRuleKind.GroundingAhead;

    /// <summary>The default compliance monitoring options.</summary>
    public static ComplianceOptions Default { get; } = new();

    /// <summary>Bitmask of compliance rules to evaluate. Defaults to <see cref="DefaultEnabledRules"/>.</summary>
    public ComplianceRuleKind EnabledRules { get; init; } = DefaultEnabledRules;

    /// <summary>
    /// How long a vessel must continuously satisfy a violation condition across
    /// position reports before the violation is raised. Defaults to 30 seconds.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Value is negative.</exception>
    public TimeSpan DwellToRaise
    {
        get => _dwellToRaise;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero, nameof(value));
            _dwellToRaise = value;
        }
    }

    /// <summary>
    /// How long an active violation must remain non-violating before clearing.
    /// Tolerates brief sensor dropouts without flickering. Defaults to 15 seconds.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Value is negative.</exception>
    public TimeSpan DwellToClear
    {
        get => _dwellToClear;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero, nameof(value));
            _dwellToClear = value;
        }
    }

    /// <summary>
    /// Longest interval between consecutive vessel reports that still counts as
    /// continuous observation toward <see cref="DwellToRaise"/>. A longer silent
    /// gap resets pending dwell rather than falsely triggering on resume.
    /// Defaults to 10 minutes.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Value is zero or negative.</exception>
    public TimeSpan MaximumGap
    {
        get => _maximumGap;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero, nameof(value));
            _maximumGap = value;
        }
    }

    /// <summary>
    /// How long a silent vessel's active violations are retained before the
    /// vessel is forgotten and its violations clear. Defaults to 1 hour.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Value is zero or negative.</exception>
    public TimeSpan RememberFor
    {
        get => _rememberFor;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero, nameof(value));
            _rememberFor = value;
        }
    }

    /// <summary>
    /// Minimum angular deviation (degrees, in <c>(0, 180]</c>) from a TSS lane's
    /// established orientation to classify as <see cref="ComplianceRuleKind.TssWrongWay"/>.
    /// Defaults to 120°.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Value is not finite or outside <c>(0, 180]</c>.</exception>
    public double TssWrongWayMinDegrees
    {
        get => _tssWrongWayMinDegrees;
        init
        {
            if (!double.IsFinite(value) || value <= 0.0 || value > 180.0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "TSS wrong-way minimum deviation must be in (0, 180] degrees.");
            }

            _tssWrongWayMinDegrees = value;
        }
    }

    /// <summary>
    /// Half-width tolerance (degrees, in <c>[0, 90)</c>) around 90° for a legal
    /// COLREGs Rule 10(c) right-angle TSS crossing. With the default of 25°,
    /// headings 65°–115° from lane orientation never trigger a TSS alert.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Value is not finite or outside <c>[0, 90)</c>.</exception>
    public double TssCrossingToleranceDegrees
    {
        get => _tssCrossingToleranceDegrees;
        init
        {
            if (!double.IsFinite(value) || value < 0.0 || value >= 90.0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "TSS crossing tolerance must be in [0, 90) degrees.");
            }

            _tssCrossingToleranceDegrees = value;
        }
    }

    /// <summary>
    /// Maximum angular deviation (degrees, in <c>[0, 90)</c>) from a TSS lane's
    /// established orientation still considered legal lane-following (including
    /// shallow joining or leaving per COLREGs Rule 10(b)(iii)). Defaults to 40°.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Value is not finite or outside <c>[0, 90)</c>.</exception>
    public double TssLaneFollowToleranceDegrees
    {
        get => _tssLaneFollowToleranceDegrees;
        init
        {
            if (!double.IsFinite(value) || value < 0.0 || value >= 90.0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "TSS lane-follow tolerance must be in [0, 90) degrees.");
            }

            _tssLaneFollowToleranceDegrees = value;
        }
    }

    /// <summary>
    /// Minimum speed over ground required before evaluating TSS directional rules
    /// (suppresses course/heading jitter on stationary or drifting vessels).
    /// Defaults to 1.5 knots.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Value is negative or non-finite.</exception>
    public Speed TssMinimumSpeed
    {
        get => _tssMinimumSpeed;
        init
        {
            ValidateNonNegativeSpeed(value, nameof(value));
            _tssMinimumSpeed = value;
        }
    }

    /// <summary>
    /// Whether service craft (AIS ship types 50–58: pilot, SAR, tug, port tender,
    /// anti-pollution, law enforcement, local, medical transport) are exempt from
    /// TSS directional and separation-zone incursion rules. Defaults to <see langword="true"/>.
    /// </summary>
    public bool ExemptServiceCraft { get; init; } = true;

    /// <summary>
    /// Whether vessels with COLREGs Rule 10 exempt navigational statuses are
    /// exempt from TSS rules: sailing (8), fishing (7), restricted in ability to
    /// manoeuvre (3), not under command (2), and aground (6) for TSS lanes; and
    /// NUC (2), RAM (3), aground (6), and fishing (7) for separation zones.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool ExemptColregsRule10Statuses { get; init; } = true;

    /// <summary>
    /// Additive speed margin above a zone's charted speed limit before triggering
    /// <see cref="ComplianceRuleKind.SpeedLimit"/>. Defaults to 0.5 knots.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Value is negative or non-finite.</exception>
    public Speed SpeedLimitMargin
    {
        get => _speedLimitMargin;
        init
        {
            ValidateNonNegativeSpeed(value, nameof(value));
            _speedLimitMargin = value;
        }
    }

    /// <summary>
    /// Optional operator-configured speed limit applied to speed-restricted zones
    /// (S-122 MPAs or S-101 areas with <c>restriction=27</c>) that carry no numeric
    /// <see cref="ComplianceZone.SpeedLimits"/>. Defaults to <see langword="null"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Value is negative or non-finite.</exception>
    public Speed? DefaultMpaSpeedLimit
    {
        get => _defaultMpaSpeedLimit;
        init
        {
            if (value is { } speed)
            {
                ValidateNonNegativeSpeed(speed, nameof(value));
            }

            _defaultMpaSpeedLimit = value;
        }
    }

    /// <summary>
    /// Whether non-closure S-124 navigational warnings raise
    /// <see cref="ComplianceSeverity.Caution"/> alerts. Closure and
    /// entry-prohibited warnings always raise <see cref="ComplianceSeverity.Warning"/>
    /// while <see cref="ComplianceRuleKind.NavigationalWarning"/> is enabled.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool AlertCautionWarnings { get; init; } = true;

    private static void ValidateNonNegativeSpeed(Speed speed, string paramName)
    {
        var mps = speed.TotalMetresPerSecond;
        if (mps < 0.0 || !double.IsFinite(mps))
        {
            throw new ArgumentOutOfRangeException(paramName, speed, "Speed must be finite and non-negative.");
        }
    }
}
