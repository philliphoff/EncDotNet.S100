using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// Optional vessel, dimension, tonnage, cargo, and ballast constraints that
/// scope which vessels a <see cref="ComplianceZone"/> applies to (such as
/// constraints projected from an S-122 <c>Applicability</c> information type).
/// </summary>
/// <remarks>
/// A <see langword="null"/> scalar bound or empty list means that dimension is
/// unconstrained. When every constraint is unset (<see cref="IsUnconstrained"/>),
/// the rule applies to all vessels.
/// </remarks>
public sealed class ComplianceApplicability
{
    private readonly int[] _shipTypes = [];
    private readonly int[] _cargoCategories = [];
    private readonly int[] _dangerousCargoCategories = [];

    /// <summary>An unconstrained applicability matching every vessel.</summary>
    public static ComplianceApplicability All { get; } = new();

    /// <summary>Minimum vessel length to which the zone applies, or <see langword="null"/> when unconstrained.</summary>
    public Length? MinimumLength { get; init; }

    /// <summary>Maximum vessel length to which the zone applies, or <see langword="null"/> when unconstrained.</summary>
    public Length? MaximumLength { get; init; }

    /// <summary>Minimum vessel draught to which the zone applies, or <see langword="null"/> when unconstrained.</summary>
    public Depth? MinimumDraught { get; init; }

    /// <summary>Maximum vessel draught to which the zone applies, or <see langword="null"/> when unconstrained.</summary>
    public Depth? MaximumDraught { get; init; }

    /// <summary>Minimum vessel gross tonnage to which the zone applies, or <see langword="null"/> when unconstrained.</summary>
    public double? MinimumGrossTonnage { get; init; }

    /// <summary>Maximum vessel gross tonnage to which the zone applies, or <see langword="null"/> when unconstrained.</summary>
    public double? MaximumGrossTonnage { get; init; }

    /// <summary>
    /// AIS ship type codes (ITU-R M.1371-5 Table 53, 0–99) to which the zone
    /// applies, in ascending order; empty when unconstrained.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A ship type code is outside 0–99.</exception>
    public IReadOnlyList<int> ShipTypes
    {
        get => _shipTypes;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            var set = new SortedSet<int>();
            foreach (var code in value)
            {
                ArgumentOutOfRangeException.ThrowIfNegative(code, nameof(value));
                ArgumentOutOfRangeException.ThrowIfGreaterThan(code, 99, nameof(value));
                set.Add(code);
            }

            _shipTypes = [.. set];
        }
    }

    /// <summary>S-100 <c>categoryOfCargo</c> codes to which the zone applies; empty when unconstrained.</summary>
    public IReadOnlyList<int> CargoCategories
    {
        get => _cargoCategories;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _cargoCategories = value.Distinct().ToArray();
        }
    }

    /// <summary>S-100 <c>categoryOfDangerousOrHazardousCargo</c> codes to which the zone applies; empty when unconstrained.</summary>
    public IReadOnlyList<int> DangerousCargoCategories
    {
        get => _dangerousCargoCategories;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _dangerousCargoCategories = value.Distinct().ToArray();
        }
    }

    /// <summary>
    /// Ballast condition constraint: <see langword="true"/> for vessels in
    /// ballast only, <see langword="false"/> for loaded vessels only, or
    /// <see langword="null"/> when unconstrained.
    /// </summary>
    public bool? InBallast { get; init; }

    /// <summary>Whether no vessel, cargo, dimension, tonnage, or ballast constraints are set.</summary>
    public bool IsUnconstrained =>
        MinimumLength is null
        && MaximumLength is null
        && MinimumDraught is null
        && MaximumDraught is null
        && MinimumGrossTonnage is null
        && MaximumGrossTonnage is null
        && _shipTypes.Length == 0
        && _cargoCategories.Length == 0
        && _dangerousCargoCategories.Length == 0
        && InBallast is null;
}
