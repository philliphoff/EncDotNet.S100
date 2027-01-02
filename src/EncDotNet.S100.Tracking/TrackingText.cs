using System.Resources;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Tracking;

/// <summary>The texts of <c>TrackingText.resx</c>, English and translated.</summary>
internal static class TrackingText
{
    private static readonly ResourceManager Resources = new("EncDotNet.S100.Tracking.TrackingText", typeof(TrackingText).Assembly);

    /// <summary>A text.</summary>
    /// <param name="key">Its name in the <c>.resx</c> file.</param>
    /// <param name="values">The values to put in it, in order.</param>
    public static LocalizableText Of(string key, params IEnumerable<object> values) => new(Resources, key, values);
}
