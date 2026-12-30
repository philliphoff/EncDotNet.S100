using System.Globalization;
using EncDotNet.S100.Collections.Library;

namespace EncDotNet.S100.Translations;

/// <summary>The plural forms a language has, and the numbers each stands for.</summary>
internal sealed class PluralForms
{
    private readonly Dictionary<string, List<int>> _numbers;

    /// <summary>Finds the forms of <paramref name="culture"/>'s language.</summary>
    /// <param name="culture">The language.</param>
    public PluralForms(CultureInfo culture)
        // The rules depend on small numbers and the last two digits.
        => _numbers = Enumerable.Range(0, 1000)
            .GroupBy(n => PluralRules.Category(n, culture), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

    /// <summary>The categories, such as <c>one</c> and <c>other</c>.</summary>
    public IReadOnlyCollection<string> Categories => _numbers.Keys;

    /// <summary>Whether <paramref name="category"/> is for one number only, so its text needn't say which.</summary>
    /// <param name="category">The category.</param>
    public bool IsOneNumber(string category) => _numbers.GetValueOrDefault(category) is { Count: 1 };

    /// <summary>The first few numbers that take <paramref name="category"/>.</summary>
    /// <param name="category">The category.</param>
    public IEnumerable<int> Examples(string category) => (_numbers.GetValueOrDefault(category) ?? []).Take(5);
}
