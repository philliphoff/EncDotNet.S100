using System.ComponentModel;

namespace EncDotNet.S100.Datasets.Pipelines.Query;

/// <summary>
/// The datasets an answer would have used and couldn't: the host has them open
/// but hasn't read them, because reading failed, because the area holds more
/// than it reads at once, or because the request has no area to read. What they
/// hold isn't in the answer.
/// </summary>
/// <param name="Count">How many there are.</param>
/// <param name="Names">The first <see cref="MaxNames"/> names, in order.</param>
[Description("Datasets the host has open that aren't in the answer, because it couldn't read them, the area holds more than it reads at once (the same request again reads more), or the request has no area. 'Nothing there' doesn't cover them.")]
public sealed record UnreadDatasets(
    [property: Description("How many datasets weren't read.")] int Count,
    [property: Description("Their names, in order; at most 20.")] IReadOnlyList<string> Names)
{
    /// <summary>The most names listed.</summary>
    public const int MaxNames = 20;

    /// <summary>What an answer reports for the datasets it lacks.</summary>
    /// <param name="names">Their names, in order.</param>
    /// <returns>The report, or <c>null</c> when it lacks none.</returns>
    public static UnreadDatasets? From(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return names.Count == 0 ? null : new UnreadDatasets(names.Count, [.. names.Take(MaxNames)]);
    }
}
