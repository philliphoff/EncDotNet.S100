using System.Resources;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>The texts of <c>FileText.resx</c>, English and translated.</summary>
internal static class FileText
{
    private static readonly ResourceManager Resources = new("EncDotNet.S100.Datasets.Pipelines.FileText", typeof(FileText).Assembly);

    /// <summary>A text.</summary>
    /// <param name="key">Its name in the <c>.resx</c> file.</param>
    /// <param name="values">The values to put in it, in order.</param>
    public static LocalizableText Of(string key, params IEnumerable<object> values) => new(Resources, key, values);
}
