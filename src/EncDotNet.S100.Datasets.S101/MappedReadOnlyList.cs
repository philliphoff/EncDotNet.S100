using System.Collections;

namespace EncDotNet.S100.Datasets.S101;

/// <summary>
/// A read-only list that maps each element of a source list on access, so a
/// portrayal data view can present ISO 8211 record fields in the neutral form
/// without copying them.
/// </summary>
/// <typeparam name="TSource">The source element type.</typeparam>
/// <typeparam name="TResult">The presented element type.</typeparam>
internal sealed class MappedReadOnlyList<TSource, TResult>(IReadOnlyList<TSource> source, Func<TSource, TResult> map)
    : IReadOnlyList<TResult>
{
    public int Count => source.Count;

    public TResult this[int index] => map(source[index]);

    public IEnumerator<TResult> GetEnumerator()
    {
        for (var i = 0; i < source.Count; i++)
            yield return map(source[i]);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
