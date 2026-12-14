using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// Which vessels must report when they cross a <see cref="ReportingLine"/>:
/// all vessels, or vessels of at least a given length plus vessels of the
/// included AIS ship types.
/// </summary>
/// <remarks>
/// <para>
/// The "who must report" rule of the shore watch design (design note
/// <c>vts-watch-ux.md</c>, P4). A rule made from a chart starts from the
/// calling-in point's <c>categoryOfVessel</c> and <c>categoryOfCargo</c>
/// (S-127 FC 2.0.0), mapped to AIS ship types by
/// <c>ChartReportingRules</c> in <c>EncDotNet.S100.Datasets.Pipelines</c>;
/// the operator can edit it.
/// </para>
/// <para>
/// Ship types are the "type of ship and cargo type" codes of ITU-R M.1371-5
/// (message 5, Table 53), 0–99. A vessel must report when it meets either
/// part of the rule. An unknown length or ship type (not broadcast, or AIS
/// code 0) meets that part: the operator can mark a report not required,
/// while a report never asked for is missed.
/// </para>
/// </remarks>
public sealed class ReportingRule
{
    private readonly int[] _shipTypes;
    private readonly IReadOnlySet<int> _shipTypeSet;

    /// <summary>A rule by length and ship type.</summary>
    /// <param name="minimumLength">The length from which vessels must report, or <see langword="null"/> for no length part.</param>
    /// <param name="shipTypes">The AIS ship types (ITU-R M.1371-5 Table 53, 0–99) that must report whatever their length.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="minimumLength"/> is negative, or a ship type is outside 0–99.</exception>
    public ReportingRule(Length? minimumLength, IEnumerable<int> shipTypes)
    {
        ArgumentNullException.ThrowIfNull(shipTypes);
        if (minimumLength is { } length && length.TotalMetres < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumLength), "The minimum length can't be negative.");
        }

        var set = new SortedSet<int>();
        foreach (var type in shipTypes)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(type, nameof(shipTypes));
            ArgumentOutOfRangeException.ThrowIfGreaterThan(type, 99, nameof(shipTypes));
            set.Add(type);
        }

        MinimumLength = minimumLength;
        _shipTypes = [.. set];
        _shipTypeSet = new HashSet<int>(_shipTypes);
    }

    /// <summary>Every vessel must report.</summary>
    public static ReportingRule All { get; } = new(null, []);

    /// <summary>The length from which vessels must report, or <see langword="null"/> when length doesn't count.</summary>
    public Length? MinimumLength { get; }

    /// <summary>The AIS ship types that must report whatever their length, in ascending order.</summary>
    public IReadOnlyList<int> ShipTypes => _shipTypes;

    /// <summary>Whether every vessel must report: the rule has neither a length nor a ship type.</summary>
    public bool IsAll => MinimumLength is null && _shipTypes.Length == 0;

    /// <summary>Whether a vessel must report under this rule.</summary>
    /// <param name="length">The vessel's length overall, or <see langword="null"/> when unknown.</param>
    /// <param name="shipType">The vessel's AIS ship type, or <see langword="null"/> when unknown.</param>
    /// <returns><see langword="true"/> when the vessel must report.</returns>
    public bool Applies(Length? length, int? shipType)
    {
        if (IsAll)
        {
            return true;
        }

        if (MinimumLength is { } minimum && (length is not { } known || known >= minimum))
        {
            return true;
        }

        return _shipTypes.Length > 0 && (shipType is null or 0 || _shipTypeSet.Contains(shipType.Value));
    }

    /// <inheritdoc/>
    public override string ToString() =>
        IsAll ? "All vessels" : $"Length ≥ {MinimumLength?.TotalMetres.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"} m; types {string.Join(",", _shipTypes)}";
}
