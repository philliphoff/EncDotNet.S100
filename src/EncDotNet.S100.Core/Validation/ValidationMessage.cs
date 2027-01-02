using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Validation;

/// <summary>
/// The message of a finding as a sentence with its values apart, so a host can
/// give it in another language. A rule writes it as an interpolated string:
/// <c>$"{feature} crosses {other}."</c>.
/// </summary>
/// <remarks>
/// <para>
/// The sentence is the rule's own English, and <see cref="ToString"/> gives
/// the message in English. There's no conversion from <see cref="string"/>:
/// a text put together beforehand couldn't be translated.
/// </para>
/// <para>
/// Write whole sentences. A value is a number, an identifier or a name from
/// the data or a catalogue, or another message or a <see cref="LocalizableText"/>. Words that are part of the sentence belong in the
/// sentence, so a message with two wordings is two interpolated strings. Give
/// numbers as numbers, with a format (<c>{depth:0.#} m</c>), so they're written
/// as the reader's language writes them.
/// </para>
/// </remarks>
[InterpolatedStringHandler]
public sealed class ValidationMessage : IEquatable<ValidationMessage>
{
    private StringBuilder? _writing;
    private readonly ImmutableArray<object>.Builder _values;
    private string? _finished;

    /// <summary>Called by the compiler for an interpolated string.</summary>
    /// <param name="literalLength">The number of characters outside the values.</param>
    /// <param name="formattedCount">The number of values.</param>
    public ValidationMessage(int literalLength, int formattedCount)
    {
        _writing = new StringBuilder(literalLength + (3 * formattedCount));
        _values = ImmutableArray.CreateBuilder<object>(formattedCount);
    }

    /// <summary>
    /// What's between the <see cref="Values"/> when the message is a list made
    /// with <see cref="Join"/>, otherwise <see langword="null"/>.
    /// </summary>
    public string? Separator { get; private init; }

    /// <summary>
    /// A list of messages, such as the problems a sentence ends with. Each part
    /// is put into the reader's language by itself.
    /// </summary>
    /// <param name="separator">What goes between the parts. It isn't translated, so it has no words.</param>
    /// <param name="parts">The parts.</param>
    public static ValidationMessage Join(string separator, IEnumerable<ValidationMessage> parts)
    {
        ArgumentNullException.ThrowIfNull(separator);
        ArgumentNullException.ThrowIfNull(parts);
        var list = new ValidationMessage(0, 0) { Separator = separator };
        foreach (var part in parts)
        {
            if (list._values.Count > 0)
                list.AppendLiteral(separator);
            list.AppendFormatted(part);
        }

        return list.Finished();
    }

    /// <summary>Text that is the same in every language: names, codes or a format.</summary>
    /// <param name="text">The text.</param>
    public static ValidationMessage Literal(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var literal = new ValidationMessage(0, 1);
        literal.AppendFormatted(text);
        return literal.Finished();
    }

    /// <summary>The choices a sentence gives: <c>1, 2 or 3</c>.</summary>
    /// <typeparam name="T">The type of a choice: a name, a number or a message.</typeparam>
    /// <param name="choices">The choices.</param>
    public static ValidationMessage AnyOf<T>(IEnumerable<T> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ValidationMessage[] all = [.. choices.Select(c => c as ValidationMessage ?? Literal(string.Create(CultureInfo.InvariantCulture, $"{c}")))];
        return all.Length > 1 ? $"{Join(", ", all[..^1])} or {all[^1]}" : Join(", ", all);
    }

    /// <summary>
    /// The sentence in English, with <c>{0}</c> and so on where
    /// <see cref="Values"/> go: a composite format string.
    /// </summary>
    public string Sentence => _finished ?? Finish();

    /// <summary>The values, in order: numbers, dates, <see cref="LocalizableText"/>s and other messages as they are, anything else as text.</summary>
    public ImmutableArray<object> Values => _values.ToImmutable();

    /// <summary>Called by the compiler for the text between values.</summary>
    /// <param name="value">The text.</param>
    public void AppendLiteral(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Writing.Append(value.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal));
    }

    /// <summary>Called by the compiler for a value.</summary>
    /// <typeparam name="T">The value's type.</typeparam>
    /// <param name="value">The value.</param>
    public void AppendFormatted<T>(T value) => AppendFormatted(value, null);

    /// <summary>Called by the compiler for a value with a format.</summary>
    /// <typeparam name="T">The value's type.</typeparam>
    /// <param name="value">The value.</param>
    /// <param name="format">How to write it, such as <c>0.#</c>.</param>
    public void AppendFormatted<T>(T value, string? format)
    {
        var sentence = Writing;
        sentence.Append('{').Append(_values.Count.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrEmpty(format))
            sentence.Append(':').Append(format);
        sentence.Append('}');
        // Only values that don't change are kept: a finding outlives the data it's about.
        _values.Add(value switch
        {
            null => string.Empty,
            ValidationMessage message => message.Finished(),
            LocalizableText text => text,
            IFormattable and ValueType => value,
            _ => value.ToString() ?? string.Empty,
        });
    }

    /// <summary>The message in English.</summary>
    /// <returns>The sentence with its values.</returns>
    public override string ToString() => string.Format(CultureInfo.InvariantCulture, Sentence, [.. _values]);

    private ValidationMessage Finished()
    {
        _ = Sentence;
        return this;
    }

    private StringBuilder Writing => _writing ?? throw new InvalidOperationException("The message is finished.");

    // A cell can have thousands of findings with the same sentence, so they
    // share one and none keeps its builder.
    private string Finish()
    {
        _finished = string.Intern(Writing.ToString());
        _writing = null;
        return _finished;
    }

    /// <inheritdoc />
    public bool Equals(ValidationMessage? other) =>
        other is not null && Sentence == other.Sentence && _values.SequenceEqual(other._values);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as ValidationMessage);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Sentence, _values.Count);
}
