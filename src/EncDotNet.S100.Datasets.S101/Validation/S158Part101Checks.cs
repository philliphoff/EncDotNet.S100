using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

namespace EncDotNet.S100.Datasets.S101.Validation;

/// <summary>
/// The live checks of IHO S-158:101 Ed 1.1.0 (February 2026), the S-101
/// Ed 2.0.0 ENC validation checks, generated from the IHO check list by
/// <c>tools/s158-101-checks</c>. Deleted checks are left out.
/// </summary>
/// <remarks>
/// Rules take a check's class and message from here, so they can't drift
/// from the catalogue, and the catalogue gives the denominator of a
/// coverage report.
/// </remarks>
internal static partial class S158Part101Checks
{
    /// <summary>The S-158:101 edition the table was generated from.</summary>
    public const string Edition = "1.1.0";

    private static readonly S158Part101Check[] Entries = CreateEntries();

    private static readonly FrozenDictionary<string, S158Part101Check> EntriesById =
        Entries.ToFrozenDictionary(c => c.CheckId, StringComparer.Ordinal);

    /// <summary>Every live check, in check-id order.</summary>
    public static IReadOnlyList<S158Part101Check> All => Entries;

    /// <summary>Looks up a live check by its id, for example <c>101_0001</c>.</summary>
    /// <param name="checkId">The check id.</param>
    /// <param name="check">The check, when found.</param>
    /// <returns><see langword="true"/> when <paramref name="checkId"/> is a live check.</returns>
    public static bool TryGet(string checkId, [NotNullWhen(true)] out S158Part101Check? check)
    {
        ArgumentNullException.ThrowIfNull(checkId);
        return EntriesById.TryGetValue(checkId, out check);
    }

    /// <summary>Gets a live check by its id, for example <c>101_0001</c>.</summary>
    /// <param name="checkId">The check id.</param>
    /// <returns>The check.</returns>
    /// <exception cref="KeyNotFoundException"><paramref name="checkId"/> isn't a live check.</exception>
    public static S158Part101Check Get(string checkId) =>
        TryGet(checkId, out var check)
            ? check
            : throw new KeyNotFoundException($"'{checkId}' is not a live S-158:101 Ed {Edition} check.");
}
