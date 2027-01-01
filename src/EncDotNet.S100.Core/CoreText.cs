using System.Resources;

namespace EncDotNet.S100.Core;

/// <summary>The texts this library words itself: <c>CoreText.resx</c>.</summary>
internal static class CoreText
{
    private static readonly ResourceManager Text = new("EncDotNet.S100.Core.CoreText", typeof(CoreText).Assembly);

    /// <summary>A text.</summary>
    /// <param name="key">Its name in the file.</param>
    public static LocalizableText Of(string key) => new(Text, key);
}
