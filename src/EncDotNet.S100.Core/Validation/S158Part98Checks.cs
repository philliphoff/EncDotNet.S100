using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

namespace EncDotNet.S100.Validation;

/// <summary>
/// The live checks of IHO S-158:98 Ed 1.0.0 (February 2025), the checks on
/// data products used together, generated from the IHO check list by
/// <c>tools/s158-98-checks</c>.
/// </summary>
/// <remarks>
/// No rule implements them yet:
/// <c>docs/design/s158-98-interoperability-checks.md</c> proposes how.
/// </remarks>
internal static partial class S158Part98Checks
{
    /// <summary>The standard that publishes the checks.</summary>
    public const string Standard = "S-158:98";

    /// <summary>The S-158:98 edition the table was generated from.</summary>
    public const string Edition = "1.0.0";

    private static readonly S158Part98Check[] Entries = CreateEntries();

    private static readonly FrozenDictionary<string, S158Part98Check> EntriesById =
        Entries.ToFrozenDictionary(c => c.CheckId, StringComparer.Ordinal);

    /// <summary>Every live check, in check-id order.</summary>
    public static IReadOnlyList<S158Part98Check> All => Entries;

    /// <summary>Looks up a live check by its id, for example <c>98_7001</c>.</summary>
    /// <param name="checkId">The check id.</param>
    /// <param name="check">The check, when found.</param>
    /// <returns><see langword="true"/> when <paramref name="checkId"/> is a live check.</returns>
    public static bool TryGet(string checkId, [NotNullWhen(true)] out S158Part98Check? check)
    {
        ArgumentNullException.ThrowIfNull(checkId);
        return EntriesById.TryGetValue(checkId, out check);
    }

    /// <summary>Gets a live check by its id, for example <c>98_7001</c>.</summary>
    /// <param name="checkId">The check id.</param>
    /// <returns>The check.</returns>
    /// <exception cref="KeyNotFoundException"><paramref name="checkId"/> isn't a live check.</exception>
    public static S158Part98Check Get(string checkId) =>
        TryGet(checkId, out var check)
            ? check
            : throw new KeyNotFoundException($"'{checkId}' is not a live S-158:98 Ed {Edition} check.");
}
