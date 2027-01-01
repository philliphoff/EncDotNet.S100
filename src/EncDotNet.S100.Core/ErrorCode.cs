using System.Globalization;
using System.Resources;

namespace EncDotNet.S100.Core;

/// <summary>
/// A kind of error, with a short code that never changes, such as
/// <c>SND2102</c>, so the same problem can be found in any language.
/// </summary>
/// <remarks>
/// <para>
/// The first digit is the area: 1 for files, 2 for permits and data protection,
/// 3 for connections and add-ins, 9 for anything else. A code is never given to
/// another error, and keeps its number when its text changes. Each has an entry in <c>docs/error-codes.md</c>.
/// </para>
/// <para>
/// The text is an entry named by the code in a <c>.resx</c> file of the library
/// that raises the error. <see cref="Message"/> is English whatever the culture
/// of the thread, for logs and tools; an app that shows its user another
/// language asks for it with <see cref="GetMessage"/>.
/// </para>
/// </remarks>
public sealed class ErrorCode
{
    private readonly ResourceManager _text;

    /// <summary>Defines an error.</summary>
    /// <param name="number">The number after <c>SND</c>, from 1000 to 9999.</param>
    /// <param name="text">The library's error text, with an entry named by the code.</param>
    /// <param name="saysEnough">Whether the text says all that a user needs, so an app can leave out the technical reason.</param>
    public ErrorCode(int number, ResourceManager text, bool saysEnough = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(number, 9999);
        ArgumentNullException.ThrowIfNull(text);
        Id = string.Create(CultureInfo.InvariantCulture, $"SND{number}");
        _text = text;
        SaysEnough = saysEnough;
    }

    /// <summary>The code, such as <c>SND2102</c>.</summary>
    public string Id { get; }

    /// <summary>Whether the text says all that a user needs, so an app can leave out the technical reason.</summary>
    public bool SaysEnough { get; }

    /// <summary>
    /// What's wrong, as an English sentence. Some have placeholders such as
    /// <c>{0}</c>, which <see cref="CodedError"/> fills in.
    /// </summary>
    public string Message => GetMessage(CultureInfo.InvariantCulture);

    /// <summary>What's wrong, in a language, or in English when it isn't translated.</summary>
    /// <param name="language">The language.</param>
    /// <exception cref="InvalidOperationException">The library has no text for the code.</exception>
    public string GetMessage(CultureInfo language)
    {
        ArgumentNullException.ThrowIfNull(language);
        return _text.GetString(Id, language) ?? throw new InvalidOperationException($"{Id} has no text.");
    }

    /// <summary>The code.</summary>
    public override string ToString() => Id;
}
