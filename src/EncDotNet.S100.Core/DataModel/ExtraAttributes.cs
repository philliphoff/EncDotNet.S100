namespace EncDotNet.S100.DataModel;

/// <summary>
/// Helpers for the <c>ExtraAttributes</c> dictionary that every typed object
/// exposes — a verbatim preservation of any attribute the typed projection did
/// not consume.
/// </summary>
/// <remarks>
/// Typed-model authors collect every attribute they consume into a known-keys
/// list, then call <see cref="ExcludeKnown(IReadOnlyDictionary{string, string}, string[])"/> to obtain the
/// <see cref="IReadOnlyDictionary{TKey,TValue}"/> exposed on the typed object.
/// This preserves round-trip fidelity for extension and future-edition
/// attributes that the typed model does not yet model.
/// </remarks>
public static class ExtraAttributes
{
    /// <summary>
    /// Returns a copy of <paramref name="source"/> with every key in
    /// <paramref name="knownKeys"/> removed. Comparison is
    /// case-insensitive.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ExcludeKnown(
        IReadOnlyDictionary<string, string> source, params string[] knownKeys)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(knownKeys);

        var known = new HashSet<string>(knownKeys, StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string, string>();
        foreach (var (k, v) in source)
            if (!known.Contains(k)) result[k] = v;
        return result;
    }

    /// <summary>
    /// Returns the first non-empty value of each top-level simple attribute
    /// of <paramref name="source"/> (<see cref="Features.S100AttributeSet.FirstValues"/>)
    /// whose code is not in <paramref name="knownKeys"/>. Comparison is
    /// case-insensitive.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ExcludeKnown(
        Features.S100AttributeSet source, params string[] knownKeys)
    {
        ArgumentNullException.ThrowIfNull(source);
        return ExcludeKnown(source.FirstValues, knownKeys);
    }
}
