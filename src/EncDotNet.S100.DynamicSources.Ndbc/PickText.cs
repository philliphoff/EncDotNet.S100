using System.Resources;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.DynamicSources.Ndbc;

/// <summary>The texts of this source's pick report: <c>PickText.resx</c>.</summary>
internal static class PickText
{
    private static readonly ResourceManager Text = new("EncDotNet.S100.DynamicSources.Ndbc.PickText", typeof(PickText).Assembly);

    /// <summary>A text.</summary>
    /// <param name="key">Its name in the file.</param>
    /// <param name="values">The values to put in it, each a text of its own or written as it's shown.</param>
    public static LocalizableText Of(string key, params IEnumerable<object> values) => new(Text, key, values);
}
