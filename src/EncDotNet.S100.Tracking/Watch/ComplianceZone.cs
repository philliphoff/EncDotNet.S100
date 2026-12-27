using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// A chart-neutral, immutable regulatory or traffic compliance zone extracted
/// from ENC (S-101/S-57), Marine Protected Area (S-122), or Navigational
/// Warning (S-124) datasets.
/// </summary>
/// <remarks>
/// Carries polygon geometry with interior holes, bounding box, directional
/// metadata (for TSS lanes and fairways), vessel speed and dimension limits,
/// restriction/category codes, temporal validity (<c>fixedDateRange</c> and
/// <c>periodicDateRange</c>), vessel applicability constraints, and warning
/// classification without depending on any product-specific dataset library.
/// </remarks>
public sealed class ComplianceZone
{
    private readonly ComplianceSpeedLimit[] _speedLimits = [];
    private readonly int[] _restrictions = [];
    private readonly int[] _categories = [];
    private readonly S100DateRange[] _fixedDateRanges = [];
    private readonly S100DateRange[] _periodicDateRanges = [];

    /// <summary>Creates a compliance zone over one or more surfaces.</summary>
    /// <param name="id">Unique identifier for the zone within a <see cref="ComplianceZoneSet"/>.</param>
    /// <param name="kind">The kind of compliance zone.</param>
    /// <param name="surfaces">The zone's WGS-84 surfaces, each with its holes; at least one.</param>
    /// <exception cref="ArgumentException"><paramref name="id"/> is empty, or a surface has fewer than three exterior vertices.</exception>
    public ComplianceZone(string id, ComplianceZoneKind kind, IReadOnlyList<SurfacePart> surfaces)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id = id;
        Kind = kind;
        Surfaces = WatchShape.Check(surfaces, nameof(surfaces));
        Bounds = WatchShape.Bounds(Surfaces);
    }

    /// <summary>Unique identifier for the zone.</summary>
    public string Id { get; }

    /// <summary>The kind of compliance zone.</summary>
    public ComplianceZoneKind Kind { get; }

    /// <summary>The zone's WGS-84 surfaces, each carrying its exterior ring and interior holes.</summary>
    public IReadOnlyList<SurfacePart> Surfaces { get; }

    /// <summary>The WGS-84 bounding box enclosing <see cref="Surfaces"/>.</summary>
    public BoundingBox Bounds { get; }

    /// <summary>The product specification identifier the zone came from (e.g. <c>"S-101"</c>, <c>"S-122"</c>, <c>"S-124"</c>), when known.</summary>
    public string? SourceProduct { get; init; }

    /// <summary>The chart or warning feature this zone was extracted from, when known.</summary>
    public WatchFeatureLink? Source { get; init; }

    /// <summary>The feature's name or warning title, when present.</summary>
    public string? Name { get; init; }

    /// <summary>
    /// Established traffic direction from true north (S-101 <c>orientationValue</c> /
    /// S-57 <c>ORIENT</c>), or <see langword="null"/> when omitted or not directional.
    /// </summary>
    public Angle? Orientation { get; init; }

    /// <summary>
    /// Whether this zone permits traffic in any direction — notably an S-101
    /// <c>TrafficSeparationSchemeLanePart</c> whose <c>orientationValue</c> is omitted.
    /// </summary>
    public bool IsOmnidirectional { get; init; }

    /// <summary>Traffic flow direction code (S-101 <c>trafficFlow</c> / S-57 <c>TRAFIC</c>), when charted.</summary>
    public TrafficFlow? TrafficFlow { get; init; }

    /// <summary>Charted vessel speed limits applicable inside the zone (S-101 <c>vesselSpeedLimit</c>).</summary>
    public IReadOnlyList<ComplianceSpeedLimit> SpeedLimits
    {
        get => _speedLimits;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            foreach (var limit in value)
            {
                ArgumentNullException.ThrowIfNull(limit, nameof(value));
            }

            _speedLimits = value.ToArray();
        }
    }

    /// <summary>Maximum permitted vessel draught (S-101 <c>maximumPermittedDraught</c>), when charted.</summary>
    public Depth? MaximumPermittedDraught { get; init; }

    /// <summary>Maximum permitted vessel length (S-101 <c>maximumPermittedVesselLength</c>), when charted.</summary>
    public Length? MaximumPermittedLength { get; init; }

    /// <summary>S-100 <c>restriction</c> codes on the zone, in document order.</summary>
    public IReadOnlyList<int> Restrictions
    {
        get => _restrictions;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _restrictions = value.ToArray();
        }
    }

    /// <summary>
    /// S-100 category codes on the zone (<c>categoryOfRestrictedArea</c>,
    /// <c>categoryOfMilitaryPracticeArea</c>, or <c>categoryOfAnchorage</c>),
    /// in document order.
    /// </summary>
    public IReadOnlyList<int> Categories
    {
        get => _categories;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _categories = value.ToArray();
        }
    }

    /// <summary>
    /// Fixed validity ranges (<c>fixedDateRange</c>), in document order. Empty
    /// when unbounded. Any matching range satisfies the fixed-date constraint.
    /// </summary>
    public IReadOnlyList<S100DateRange> FixedDateRanges
    {
        get => _fixedDateRanges;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            foreach (var range in value)
            {
                ArgumentNullException.ThrowIfNull(range, nameof(value));
            }

            _fixedDateRanges = value.ToArray();
        }
    }

    /// <summary>The first fixed validity range from <see cref="FixedDateRanges"/>, or <see langword="null"/> when unbounded.</summary>
    public S100DateRange? FixedDateRange => _fixedDateRanges.Length > 0 ? _fixedDateRanges[0] : null;

    /// <summary>
    /// Seasonal periodic validity ranges (<c>periodicDateRange</c>), in document
    /// order. Empty when active all year.
    /// </summary>
    public IReadOnlyList<S100DateRange> PeriodicDateRanges
    {
        get => _periodicDateRanges;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            foreach (var range in value)
            {
                ArgumentNullException.ThrowIfNull(range, nameof(value));
            }

            _periodicDateRanges = value.ToArray();
        }
    }

    /// <summary>Optional vessel/cargo applicability constraints (e.g. from S-122 <c>Applicability</c>), or <see langword="null"/> for all vessels.</summary>
    public ComplianceApplicability? Applicability { get; init; }

    /// <summary>
    /// For a <see cref="ComplianceZoneKind.NavigationalWarning"/>, whether the
    /// warning represents a closure, exclusion, or entry-prohibited hazard
    /// rather than a caution-only advisory.
    /// </summary>
    public bool IsClosureWarning { get; init; }

    /// <summary>For a <see cref="ComplianceZoneKind.NavigationalWarning"/>, the S-124 <c>navwarnTypeDetails</c> code, when present.</summary>
    public int? NavwarnTypeCode { get; init; }

    /// <summary>For a <see cref="ComplianceZoneKind.NavigationalWarning"/>, the mariner-facing series/number label (e.g. <c>"NAVAREA X 106/26"</c>), when present.</summary>
    public string? WarningLabel { get; init; }

    /// <summary>Human-readable summary of regulations, restrictions, or warning text, when available.</summary>
    public string? Summary { get; init; }

    /// <summary>Whether <paramref name="position"/> lies inside one of the zone's surfaces and outside its holes.</summary>
    /// <param name="position">The WGS-84 position to test.</param>
    /// <returns><see langword="true"/> when the zone contains <paramref name="position"/>.</returns>
    public bool Contains(GeoPosition position) =>
        WatchShape.InBounds(Bounds, position) && GeoGeometry.Contains(Surfaces, position);

    /// <summary>Whether the zone is temporally in force at <paramref name="time"/>.</summary>
    /// <param name="time">The instant to test.</param>
    /// <returns><see langword="true"/> when in force at <paramref name="time"/>.</returns>
    public bool IsInForceAt(DateTimeOffset time) =>
        S100TemporalValidity.InForceAt(_fixedDateRanges, _periodicDateRanges, time);

    /// <summary>Whether the zone is temporally in force at some time during the span from <paramref name="from"/> to <paramref name="until"/>.</summary>
    /// <param name="from">Start of the span.</param>
    /// <param name="until">End of the span.</param>
    /// <returns><see langword="true"/> when in force at some time in the span.</returns>
    public bool IsInForceOver(DateTimeOffset from, DateTimeOffset until) =>
        S100TemporalValidity.InForceOver(_fixedDateRanges, _periodicDateRanges, from, until);

    /// <summary>
    /// Infers the <see cref="ComplianceRuleKind"/> mask applicable to this zone
    /// from its <see cref="Kind"/>, <see cref="Restrictions"/>,
    /// <see cref="SpeedLimits"/>, and <see cref="IsClosureWarning"/>.
    /// </summary>
    /// <returns>The combined rule flags.</returns>
    public ComplianceRuleKind InferRules()
    {
        var rules = ComplianceRuleKind.None;

        switch (Kind)
        {
            case ComplianceZoneKind.TssLane:
                if (!IsOmnidirectional && Orientation is not null)
                {
                    rules |= ComplianceRuleKind.TssWrongWay | ComplianceRuleKind.TssObliqueCrossing;
                }
                break;
            case ComplianceZoneKind.SeparationZone:
                rules |= ComplianceRuleKind.SeparationZoneIncursion;
                break;
            case ComplianceZoneKind.SpeedZone:
                rules |= ComplianceRuleKind.SpeedLimit;
                break;
            case ComplianceZoneKind.NavigationalWarning:
                rules |= ComplianceRuleKind.NavigationalWarning;
                if (IsClosureWarning)
                {
                    rules |= ComplianceRuleKind.EntryProhibited;
                }
                break;
            case ComplianceZoneKind.RestrictedArea:
            case ComplianceZoneKind.MarineProtectedArea:
            case ComplianceZoneKind.PrecautionaryArea:
            case ComplianceZoneKind.InshoreTrafficZone:
            case ComplianceZoneKind.TssCrossing:
            case ComplianceZoneKind.TssRoundabout:
                rules |= ComplianceRuleKind.RestrictedArea;
                break;
        }

        if (_speedLimits.Length > 0)
        {
            rules |= ComplianceRuleKind.SpeedLimit;
        }

        if (MaximumPermittedDraught is not null || MaximumPermittedLength is not null)
        {
            rules |= ComplianceRuleKind.DimensionLimit;
        }

        foreach (var restriction in _restrictions)
        {
            switch (restriction)
            {
                case 1 or 25:
                    rules |= ComplianceRuleKind.AnchoringOrStoppingProhibited;
                    break;
                case 3 or 5:
                    rules |= ComplianceRuleKind.FishingProhibited;
                    break;
                case 7 or 14:
                    rules |= ComplianceRuleKind.EntryProhibited;
                    break;
                case 8:
                    rules |= ComplianceRuleKind.EntryRestricted;
                    break;
                case 27:
                    rules |= ComplianceRuleKind.SpeedLimit;
                    break;
            }
        }

        return rules;
    }

    /// <inheritdoc/>
    public override string ToString() => $"{Name ?? Kind.ToString()} ({Id})";
}
