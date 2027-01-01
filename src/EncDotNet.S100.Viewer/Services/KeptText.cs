using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// A text that is kept after what it was made from is gone, such as why a
/// catalogue failed to load: in the UI language for the screen, and in English
/// for logs and the MCP tools.
/// </summary>
/// <param name="Shown">The text in the UI language.</param>
/// <param name="English">The text in English.</param>
internal sealed record KeptText(string Shown, string English)
{
    /// <summary>Makes a text in both languages.</summary>
    /// <param name="make">Makes the text from <see cref="Strings"/>. It may run twice.</param>
    public static KeptText Of(Func<string> make)
    {
        ArgumentNullException.ThrowIfNull(make);
        return new KeptText(Strings.InUiLanguage(make), Strings.InEnglish(make));
    }
}
