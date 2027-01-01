using System.Resources;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Datasets.S104;

/// <summary>The texts this library words itself: <c>S104Text.resx</c>.</summary>
internal static class S104Text
{
    private static readonly ResourceManager Text = new("EncDotNet.S100.Datasets.S104.S104Text", typeof(S104Text).Assembly);

    /// <summary>A text.</summary>
    /// <param name="key">Its name in the file.</param>
    /// <param name="values">What goes in its <c>{0}</c> and so on.</param>
    public static LocalizableText Of(string key, params IEnumerable<object> values) => new(Text, key, values);
}
