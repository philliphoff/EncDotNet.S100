using System.Collections;
using System.Globalization;
using System.Resources;
using EncDotNet.S100.Core;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.Pipelines.Validation;

/// <summary>
/// The messages of the libraries' validation findings as texts a host can show
/// in its user's language (#2253), from <c>FindingMessages.resx</c>.
/// </summary>
/// <remarks>
/// A rule writes its message in English as a <see cref="ValidationMessage"/>,
/// and <see cref="ValidationFinding.Message"/>, logs, <c>s100</c> and MCP stay
/// in English. The sentences are here once each, whichever rules use them; a
/// test keeps them the same as the rules'.
/// </remarks>
public static class FindingMessages
{
    private static readonly ResourceManager Text = new(typeof(FindingMessages));

    private static readonly Lazy<Dictionary<string, string>> KeysBySentence = new(() =>
        Text.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: false)!
            .Cast<DictionaryEntry>()
            .ToDictionary(e => (string)e.Value!, e => (string)e.Key, StringComparer.Ordinal));

    /// <summary>
    /// The message of a finding. It's a <see cref="LocalizableText.Literal"/>
    /// in English when it can't be translated: a rule of the host's own, or
    /// one that doesn't give a <see cref="ValidationFinding.LocalizableMessage"/>.
    /// </summary>
    /// <param name="finding">The finding.</param>
    public static LocalizableText Of(ValidationFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return finding.LocalizableMessage is { } message ? Of(message) : LocalizableText.Literal(finding.Message);
    }

    /// <summary>
    /// A message that isn't in a finding, such as an
    /// <see cref="EncDotNet.S100.DataModel.AxisOrderAssessment.BuildMessage"/>. It's a
    /// <see cref="LocalizableText.Literal"/> in English when it can't be translated.
    /// </summary>
    /// <param name="message">The message.</param>
    public static LocalizableText Of(ValidationMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return TextOf(message) ?? LocalizableText.Literal(message.ToString());
    }

    private static LocalizableText? TextOf(ValidationMessage message)
    {
        if (message.Separator is { } separator)
            return LocalizableText.Join(separator, ValuesOf(message));
        return KeysBySentence.Value.TryGetValue(message.Sentence, out var key) ? new LocalizableText(Text, key, ValuesOf(message)) : null;
    }

    private static IEnumerable<object> ValuesOf(ValidationMessage message) =>
        message.Values.Select(v => v is ValidationMessage part ? Of(part) : v);
}
