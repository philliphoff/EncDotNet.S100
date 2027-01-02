using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Resources;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Navigation;

/// <summary>The texts of <c>NavigationText.resx</c>, English and translated.</summary>
internal static class NavigationText
{
    private static readonly ResourceManager Resources = new("EncDotNet.S100.Navigation.NavigationText", typeof(NavigationText).Assembly);

    /// <summary>A text.</summary>
    /// <param name="key">Its name in the <c>.resx</c> file.</param>
    /// <param name="values">The values to put in it, in order.</param>
    public static LocalizableText Of(string key, params IEnumerable<object> values) => new(Resources, key, values);

    /// <summary>A text whose name ends in a code from a dataset, which may be one the file doesn't have.</summary>
    /// <param name="key">Its name in the <c>.resx</c> file.</param>
    /// <param name="text">The text, or <c>null</c> when there is none.</param>
    /// <returns>Whether there is one.</returns>
    public static bool TryGet(string key, [NotNullWhen(true)] out LocalizableText? text)
    {
        text = Resources.GetString(key, CultureInfo.InvariantCulture) is null ? null : new LocalizableText(Resources, key);
        return text is not null;
    }
}
