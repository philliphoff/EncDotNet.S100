using System.Collections;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace EncDotNet.S100.Features;

/// <summary>
/// The attributes of one feature, information type or complex attribute, in
/// encoded order, keeping every value of a multi-valued attribute and every
/// level of nested complex attributes (S-100 Part 3 §3-5.3).
/// </summary>
/// <remarks>
/// <para>
/// The set is the lossless form: enumerate it, or use
/// <see cref="GetValues(string)"/> and <see cref="GetComplex(string)"/>, to
/// read multiplicity and nesting. The "first value of code X" accessors
/// (<see cref="TryGetValue"/>, <see cref="GetValueOrDefault"/>,
/// <see cref="Contains"/> and <see cref="FirstValues"/>) look only at the
/// top-level simple attributes and skip empty values, so a present-but-empty
/// attribute reads as absent through them.
/// </para>
/// <para>
/// Lookups compare codes ordinally (case-sensitive), as attribute codes are
/// case-sensitive in the Feature Catalogue (S-100 Part 5).
/// </para>
/// </remarks>
public sealed class S100AttributeSet : IReadOnlyList<S100Attribute>
{
    private readonly S100Attribute[] _items;
    private IReadOnlyDictionary<string, string>? _firstValues;
    private IReadOnlyList<S100Attribute>? _complex;

    /// <summary>
    /// Creates a set over <paramref name="attributes"/>, in the order given.
    /// </summary>
    /// <param name="attributes">The attribute instances.</param>
    public S100AttributeSet(IEnumerable<S100Attribute> attributes)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        _items = [.. attributes];
    }

    private S100AttributeSet(S100Attribute[] items) => _items = items;

    /// <summary>A set with no attributes.</summary>
    public static S100AttributeSet Empty { get; } = new(Array.Empty<S100Attribute>());

    /// <summary>
    /// Creates a set of simple attributes, one per pair, in the order given.
    /// For sources that have no complex attributes or multiplicity.
    /// </summary>
    /// <param name="values">Attribute code and value pairs.</param>
    public static S100AttributeSet FromValues(IEnumerable<KeyValuePair<string, string>> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var items = values.Select(kv => S100Attribute.CreateSimple(kv.Key, kv.Value)).ToArray();
        return items.Length == 0 ? Empty : new S100AttributeSet(items);
    }

    /// <inheritdoc/>
    public int Count => _items.Length;

    /// <inheritdoc/>
    public S100Attribute this[int index] => _items[index];

    /// <summary>
    /// The top-level complex attributes, in encoded order.
    /// </summary>
    public IReadOnlyList<S100Attribute> Complex =>
        _complex ??= Array.FindAll(_items, a => a.IsComplex);

    /// <summary>
    /// The first non-empty value of each top-level simple attribute, keyed by
    /// code in encoded order. A convenience view for callers that show or
    /// match one value per code; it drops repeated values.
    /// </summary>
    public IReadOnlyDictionary<string, string> FirstValues => _firstValues ??= BuildFirstValues();

    /// <summary>
    /// Gets the first non-empty value of the top-level simple attribute
    /// <paramref name="code"/>.
    /// </summary>
    /// <param name="code">The attribute code.</param>
    /// <param name="value">The value, when found.</param>
    /// <returns><c>true</c> when the attribute has a non-empty value.</returns>
    public bool TryGetValue(string code, [NotNullWhen(true)] out string? value)
    {
        ArgumentNullException.ThrowIfNull(code);
        foreach (var attribute in _items)
        {
            if (!attribute.IsComplex
                && attribute.Value is { Length: > 0 } v
                && string.Equals(attribute.Code, code, StringComparison.Ordinal))
            {
                value = v;
                return true;
            }
        }

        value = null;
        return false;
    }

    /// <summary>
    /// The first non-empty value of the top-level simple attribute
    /// <paramref name="code"/>, or <c>null</c>.
    /// </summary>
    /// <param name="code">The attribute code.</param>
    public string? GetValueOrDefault(string code) => TryGetValue(code, out var value) ? value : null;

    /// <summary>
    /// The text of the first non-empty value of the top-level simple attribute
    /// <paramref name="code"/>: its <see cref="S100Attribute.Label"/> when the
    /// encoding gives the listed value's label next to its code (S-100 Part 10b
    /// §10b-8.2.4), otherwise its <see cref="S100Attribute.Value"/>; or
    /// <c>null</c>.
    /// </summary>
    /// <param name="code">The attribute code.</param>
    public string? GetLabelOrValue(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        foreach (var attribute in _items)
        {
            if (!attribute.IsComplex
                && attribute.Value is { Length: > 0 } value
                && string.Equals(attribute.Code, code, StringComparison.Ordinal))
            {
                return string.IsNullOrEmpty(attribute.Label) ? value : attribute.Label;
            }
        }

        return null;
    }

    /// <summary>
    /// <c>true</c> when the top-level simple attribute <paramref name="code"/>
    /// has a non-empty value.
    /// </summary>
    /// <param name="code">The attribute code.</param>
    public bool Contains(string code) => TryGetValue(code, out _);

    /// <summary>
    /// Every non-empty value of the top-level simple attribute
    /// <paramref name="code"/>, in encoded order: one per value of a
    /// multi-valued attribute.
    /// </summary>
    /// <param name="code">The attribute code.</param>
    public IReadOnlyList<string> GetValues(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        List<string>? values = null;
        foreach (var attribute in _items)
        {
            if (!attribute.IsComplex
                && attribute.Value is { Length: > 0 } v
                && string.Equals(attribute.Code, code, StringComparison.Ordinal))
            {
                (values ??= []).Add(v);
            }
        }

        return (IReadOnlyList<string>?)values ?? [];
    }

    /// <summary>
    /// Every instance of the top-level complex attribute
    /// <paramref name="code"/>, in encoded order.
    /// </summary>
    /// <param name="code">The complex attribute code.</param>
    public IReadOnlyList<S100Attribute> GetComplex(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        List<S100Attribute>? result = null;
        foreach (var attribute in _items)
        {
            if (attribute.IsComplex && string.Equals(attribute.Code, code, StringComparison.Ordinal))
                (result ??= []).Add(attribute);
        }

        return (IReadOnlyList<S100Attribute>?)result ?? [];
    }

    /// <summary>
    /// The first instance of the top-level complex attribute
    /// <paramref name="code"/>, or <c>null</c>.
    /// </summary>
    /// <param name="code">The complex attribute code.</param>
    public S100Attribute? FirstComplex(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        foreach (var attribute in _items)
        {
            if (attribute.IsComplex && string.Equals(attribute.Code, code, StringComparison.Ordinal))
                return attribute;
        }

        return null;
    }

    /// <summary>
    /// The sub-attributes of the complex attribute instance an attribute path
    /// addresses, or this set for an empty path (S-100 Part 13 §13-6.2).
    /// </summary>
    /// <param name="attributePath">
    /// A path of <c>code:index</c> steps separated by <c>;</c>, with 1-based
    /// instance indices, such as <c>sectorCharacteristics:2;lightSector:1</c>.
    /// </param>
    /// <returns>
    /// The addressed sub-attributes, or <c>null</c> when the path is malformed
    /// or names an instance that doesn't exist.
    /// </returns>
    public S100AttributeSet? ResolvePath(string? attributePath)
    {
        if (string.IsNullOrEmpty(attributePath))
            return this;

        var current = this;
        foreach (var step in attributePath.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = step.IndexOf(':');
            if (colon <= 0
                || !int.TryParse(step.AsSpan(colon + 1), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var index)
                || index < 1)
            {
                return null;
            }

            var code = step[..colon];
            S100AttributeSet? next = null;
            var found = 0;
            foreach (var attribute in current._items)
            {
                if (attribute.IsComplex
                    && string.Equals(attribute.Code, code, StringComparison.Ordinal)
                    && ++found == index)
                {
                    next = attribute.SubAttributes;
                    break;
                }
            }

            if (next is null)
                return null;
            current = next;
        }

        return current;
    }

    /// <inheritdoc/>
    public IEnumerator<S100Attribute> GetEnumerator() => ((IEnumerable<S100Attribute>)_items).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();

    private ReadOnlyDictionary<string, string> BuildFirstValues()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var attribute in _items)
        {
            if (!attribute.IsComplex && attribute.Value is { Length: > 0 } v)
                values.TryAdd(attribute.Code, v);
        }

        return new ReadOnlyDictionary<string, string>(values);
    }
}
