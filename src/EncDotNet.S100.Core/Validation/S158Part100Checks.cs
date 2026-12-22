using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

namespace EncDotNet.S100.Validation;

/// <summary>
/// The live checks of IHO S-158:100 Ed 1.0.0 (February 2025), the generic
/// S-100 validation checks, generated from the IHO check list by
/// <c>tools/s158-100-checks</c>. Both collections are included; use
/// <see cref="S158Part100Check.Collection"/> to tell the data checks from the
/// product-specification checks.
/// </summary>
/// <remarks>
/// Every S-100 product's rule pack can take the generic checks from here.
/// S-158:101 §5 says which of them apply to S-101: see
/// <see cref="AppliesToS101"/>.
/// </remarks>
internal static partial class S158Part100Checks
{
    /// <summary>The standard that publishes the checks.</summary>
    public const string Standard = "S-158:100";

    /// <summary>The S-158:100 edition the table was generated from.</summary>
    public const string Edition = "1.0.0";

    /// <summary>
    /// The S-100 Parts whose data checks S-158:101 Ed 1.1.0 §5 applies to
    /// S-101: Part 4a (metadata), 5 and 5a (feature catalogue), 7 (spatial
    /// schema), 10a (ISO 8211 encoding), 11 (product specifications) and 17
    /// (discovery metadata and exchange sets). Parts 8, 10b and 10c are not
    /// used by S-101.
    /// </summary>
    private static readonly FrozenSet<string> S101Parts =
        FrozenSet.ToFrozenSet(["4a", "5", "5a", "7", "10a", "11", "17"], StringComparer.Ordinal);

    private static readonly S158Part100Check[] Entries = CreateEntries();

    private static readonly FrozenDictionary<string, S158Part100Check> EntriesById =
        Entries.ToFrozenDictionary(c => c.CheckId, StringComparer.Ordinal);

    private static readonly S158Part100Check[] S101Entries = [.. Entries.Where(AppliesToS101)];

    /// <summary>Every live check of both collections, in check-id order.</summary>
    public static IReadOnlyList<S158Part100Check> All => Entries;

    /// <summary>
    /// The live checks that S-158:101 Ed 1.1.0 §5 applies to S-101 data, in
    /// check-id order. See <see cref="AppliesToS101"/>.
    /// </summary>
    public static IReadOnlyList<S158Part100Check> ForS101 => S101Entries;

    /// <summary>
    /// Whether S-158:101 Ed 1.1.0 §5 applies a check to S-101 data: a data
    /// check (<see cref="S158Part100Collection.DataChecks"/>) that cites
    /// Part 4a, 5, 5a, 7, 10a, 11 or 17 and isn't about arcs, circles or
    /// splines, which S-101 doesn't use.
    /// </summary>
    /// <param name="check">The check.</param>
    /// <returns><see langword="true"/> when the check applies to S-101.</returns>
    /// <remarks>
    /// A check that cites more than one Part applies when any of them is in
    /// the list: <c>100_0261</c> (Parts 15 and 17) checks the signature
    /// algorithm an S-101 exchange set's catalogue names.
    /// </remarks>
    public static bool AppliesToS101(S158Part100Check check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return check.Collection == S158Part100Collection.DataChecks
            && !check.IsArcOrSplineCheck
            && check.Parts.Any(S101Parts.Contains);
    }

    /// <summary>
    /// The live data checks (<see cref="S158Part100Collection.DataChecks"/>)
    /// that cite any of the given S-100 Parts, in check-id order.
    /// </summary>
    /// <param name="parts">The Part numbers, for example <c>10c</c>.</param>
    /// <returns>The checks.</returns>
    public static IReadOnlyList<S158Part100Check> ForParts(params string[] parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        return [.. Entries.Where(c => c.Collection == S158Part100Collection.DataChecks
            && c.Parts.Any(p => parts.Contains(p, StringComparer.Ordinal)))];
    }

    /// <summary>
    /// How many of <paramref name="scope"/> a rule pack implements: the checks
    /// its rules cite as their source, and those it says another rule covers.
    /// </summary>
    /// <param name="rulePack">The rule pack's name, for example <c>S158Part100Rules</c>.</param>
    /// <param name="scope">The checks that apply to the pack's data.</param>
    /// <param name="sourceChecks">The source check of each of the pack's rules. Those of other standards are ignored.</param>
    /// <param name="coveredBy">The ids of checks that another rule in the pack already reports.</param>
    /// <returns>The coverage.</returns>
    public static ValidationCatalogueCoverage Coverage(
        string rulePack,
        IEnumerable<S158Part100Check> scope,
        IEnumerable<ValidationCheckReference?> sourceChecks,
        IEnumerable<string> coveredBy)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(sourceChecks);
        ArgumentNullException.ThrowIfNull(coveredBy);
        return new ValidationCatalogueCoverage(
            Standard,
            Edition,
            rulePack,
            scope.Select(c => (c.CheckId, c.Severity)),
            sourceChecks
                .OfType<ValidationCheckReference>()
                .Where(c => c.Standard == Standard)
                .Select(c => c.CheckId)
                .Concat(coveredBy));
    }

    /// <summary>Looks up a live check by its id, for example <c>100_0001</c>.</summary>
    /// <param name="checkId">The check id.</param>
    /// <param name="check">The check, when found.</param>
    /// <returns><see langword="true"/> when <paramref name="checkId"/> is a live check.</returns>
    public static bool TryGet(string checkId, [NotNullWhen(true)] out S158Part100Check? check)
    {
        ArgumentNullException.ThrowIfNull(checkId);
        return EntriesById.TryGetValue(checkId, out check);
    }

    /// <summary>Gets a live check by its id, for example <c>100_0001</c>.</summary>
    /// <param name="checkId">The check id.</param>
    /// <returns>The check.</returns>
    /// <exception cref="KeyNotFoundException"><paramref name="checkId"/> isn't a live check.</exception>
    public static S158Part100Check Get(string checkId) =>
        TryGet(checkId, out var check)
            ? check
            : throw new KeyNotFoundException($"'{checkId}' is not a live S-158:100 Ed {Edition} check.");
}
