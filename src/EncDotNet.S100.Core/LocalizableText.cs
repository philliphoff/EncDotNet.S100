using System.Collections.Immutable;
using System.Globalization;
using System.Resources;

namespace EncDotNet.S100.Core;

/// <summary>
/// A text a library words itself, such as the name of a row in a pick report:
/// English unless a language is asked for with <see cref="GetText"/>.
/// </summary>
/// <remarks>
/// The text stays in the library that owns it, as an entry of a <c>.resx</c>
/// file, with the values to put in it. Names and words that come from a
/// dataset or an official catalogue aren't localizable texts: they are passed
/// on as they are.
/// </remarks>
public sealed class LocalizableText : IEquatable<LocalizableText>
{
    private readonly ResourceManager? _resources;
    private readonly string _keyOrSeparator;

    /// <summary>A text of a library's resources.</summary>
    /// <param name="resources">The library's texts.</param>
    /// <param name="key">The text's name in them.</param>
    /// <param name="values">
    /// The values to put in it, in order. One that is a
    /// <see cref="LocalizableText"/> is given in the language of the whole text.
    /// </param>
    public LocalizableText(ResourceManager resources, string key, params IEnumerable<object> values)
    {
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(values);
        _resources = resources;
        _keyOrSeparator = key;
        Values = [.. values];
    }

    private LocalizableText(string separator, IEnumerable<object> parts)
    {
        _keyOrSeparator = separator;
        Values = [.. parts];
    }

    /// <summary>A list: texts and values one after another.</summary>
    /// <param name="separator">What's between them, the same in every language.</param>
    /// <param name="parts">The texts and values.</param>
    /// <returns>The list as one text.</returns>
    public static LocalizableText Join(string separator, IEnumerable<object> parts)
    {
        ArgumentNullException.ThrowIfNull(separator);
        ArgumentNullException.ThrowIfNull(parts);
        return new LocalizableText(separator, parts);
    }

    /// <summary>A text without words of its own, such as "3.1 mm/h": the same in every language.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The text.</returns>
    public static LocalizableText Literal(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new LocalizableText(string.Empty, [text]);
    }

    /// <summary>Whether this is a list (<see cref="Join"/>) or a <see cref="Literal"/>, which has no words of its own to translate.</summary>
    public bool IsList => _resources is null;

    /// <summary>The values put in the text.</summary>
    public ImmutableArray<object> Values { get; }

    /// <summary>The text in a language, with <c>{0}</c> and so on where <see cref="Values"/> go.</summary>
    /// <param name="language">The language. English is used when there's no translation.</param>
    /// <returns>The format string.</returns>
    public string GetFormat(CultureInfo language)
    {
        ArgumentNullException.ThrowIfNull(language);
        if (_resources is null)
        {
            var separator = _keyOrSeparator.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal);
            return string.Join(separator, Enumerable.Range(0, Values.Length).Select(i => string.Create(CultureInfo.InvariantCulture, $"{{{i}}}")));
        }

        return _resources.GetString(_keyOrSeparator, language)
            ?? throw new InvalidOperationException($"{_resources.BaseName} has no text '{_keyOrSeparator}'.");
    }

    /// <summary>The text in a language.</summary>
    /// <param name="language">The language. English is used when there's no translation.</param>
    /// <returns>The text with its values.</returns>
    public string GetText(CultureInfo language) => Values.IsEmpty
        ? GetFormat(language)
        : string.Format(language, GetFormat(language), [.. Values.Select(v => v is LocalizableText text ? text.GetText(language) : v)]);

    /// <summary>The text in English.</summary>
    /// <returns>The text with its values.</returns>
    public override string ToString() => GetText(CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public bool Equals(LocalizableText? other) =>
        other is not null
        && ReferenceEquals(_resources, other._resources)
        && _keyOrSeparator == other._keyOrSeparator
        && Values.SequenceEqual(other.Values);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as LocalizableText);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(_keyOrSeparator, Values.Length);
}
