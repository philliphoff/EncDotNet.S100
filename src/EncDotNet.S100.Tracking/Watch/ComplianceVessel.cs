using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// Enriched vessel report supplied to <see cref="ComplianceMonitor.Update"/>,
/// carrying kinematics, vessel dimensions, AIS classification, operational
/// state, and optional fleet membership.
/// </summary>
public sealed class ComplianceVessel
{
    private readonly int[] _cargoCategories = [];
    private readonly int[] _dangerousCargoCategories = [];
    private readonly string[] _fleetIds = [];

    /// <summary>The vessel's tracking identifier.</summary>
    public required TargetId Id { get; init; }

    /// <summary>The vessel's name, or <see langword="null"/> when unknown.</summary>
    public string? Name { get; init; }

    /// <summary>The vessel's reported WGS-84 position.</summary>
    public required GeoPosition Position { get; init; }

    /// <summary>When the vessel reported <see cref="Position"/>.</summary>
    public required DateTimeOffset ReportedAt { get; init; }

    /// <summary>Speed over ground, or <see langword="null"/> when unknown.</summary>
    public Speed? SpeedOverGround { get; init; }

    /// <summary>Course over ground from true north, or <see langword="null"/> when unknown.</summary>
    public Angle? CourseOverGround { get; init; }

    /// <summary>True heading from true north, or <see langword="null"/> when unknown.</summary>
    public Angle? Heading { get; init; }

    /// <summary>Static or reported vessel draught, or <see langword="null"/> when unknown.</summary>
    public Depth? Draught { get; init; }

    /// <summary>Vessel beam (breadth), or <see langword="null"/> when unknown.</summary>
    public Length? Beam { get; init; }

    /// <summary>Vessel length overall, or <see langword="null"/> when unknown.</summary>
    public Length? Length { get; init; }

    /// <summary>Vessel gross tonnage, or <see langword="null"/> when unknown.</summary>
    public double? GrossTonnage { get; init; }

    /// <summary>
    /// AIS ship and cargo type code (ITU-R M.1371-5 Table 53, 0–99), or
    /// <see langword="null"/> when unknown.
    /// </summary>
    public int? ShipType { get; init; }

    /// <summary>
    /// AIS navigational status code (ITU-R M.1371-5 §3.3.7.2.1, 0–15), or
    /// <see langword="null"/> when unknown. Common values: 0 = under way using
    /// engine, 1 = at anchor, 2 = not under command, 3 = restricted in ability
    /// to manoeuvre, 4 = constrained by draught, 5 = moored, 6 = aground,
    /// 7 = engaged in fishing, 8 = under way sailing, 11 = towing astern,
    /// 12 = pushing ahead, 14 = AIS-SART, 15 = not defined.
    /// </summary>
    public int? NavigationStatus { get; init; }

    /// <summary>Whether the vessel is currently anchored (for example as determined by <see cref="AnchorWatch"/> or AIS status).</summary>
    public bool IsAnchored { get; init; }

    /// <summary>Whether the vessel is currently stopped (for example zero or negligible speed over ground).</summary>
    public bool IsStopped { get; init; }

    /// <summary>Whether the vessel is operating in ballast.</summary>
    public bool IsInBallast { get; init; }

    /// <summary>Optional S-100 <c>categoryOfCargo</c> codes carried by the vessel.</summary>
    public IReadOnlyList<int> CargoCategories
    {
        get => _cargoCategories;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _cargoCategories = value.Distinct().ToArray();
        }
    }

    /// <summary>Optional S-100 <c>categoryOfDangerousOrHazardousCargo</c> codes carried by the vessel.</summary>
    public IReadOnlyList<int> DangerousCargoCategories
    {
        get => _dangerousCargoCategories;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _dangerousCargoCategories = value.Distinct().ToArray();
        }
    }

    /// <summary>Optional identifiers of fleets the vessel belongs to.</summary>
    public IReadOnlyList<string> FleetIds
    {
        get => _fleetIds;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            foreach (var id in value)
            {
                ArgumentNullException.ThrowIfNull(id, nameof(value));
            }

            _fleetIds = value.ToArray();
        }
    }
}
