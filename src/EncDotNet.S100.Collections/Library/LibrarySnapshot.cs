using EncDotNet.S100.Core;

namespace EncDotNet.S100.Collections.Library;

/// <summary>
/// An immutable view of one collection in the library, with the current
/// indexing state of each of its sources.
/// </summary>
/// <param name="Definition">The persisted collection definition.</param>
/// <param name="Sources">The collection's sources, in definition order.</param>
/// <param name="IsSession">
/// True for the transient "Session" collection holding S-128 datasets loaded
/// this session; it is never persisted.
/// </param>
public sealed record LibraryCollection(
    DatasetCollection Definition,
    IReadOnlyList<LibrarySource> Sources,
    bool IsSession = false)
{
    /// <summary>The collection's id.</summary>
    public Guid Id => Definition.Id;

    /// <summary>The number of indexed items across every source.</summary>
    public int ItemCount => Sources.Sum(s => s.Index?.Items.Count ?? 0);

    /// <summary>True while any source is being indexed.</summary>
    public bool IsIndexing => Sources.Any(s => s.State == LibrarySourceState.Indexing);
}

/// <summary>An immutable view of one collection source and its index.</summary>
/// <param name="Definition">The persisted source definition.</param>
/// <param name="Index">The latest index, or <see langword="null"/> before the first one completes.</param>
/// <param name="State">The indexing state.</param>
/// <param name="Error">Why the last indexing attempt failed, when <see cref="State"/> is <see cref="LibrarySourceState.Failed"/>.</param>
public sealed record LibrarySource(
    CollectionSource Definition,
    SourceIndex? Index,
    LibrarySourceState State,
    CodedError? Error = null)
{
    /// <summary>The source's id.</summary>
    public Guid Id => Definition.Id;
}

/// <summary>Describes a <see cref="CollectionLibrary.SourceIndexed"/> event.</summary>
/// <param name="Source">The indexed source's definition.</param>
/// <param name="Index">The source's index now (the same instance as <paramref name="Previous"/> when it was still current).</param>
/// <param name="Previous">The index before, or <see langword="null"/> for a first index.</param>
public sealed class LibrarySourceIndexedEventArgs(CollectionSource Source, SourceIndex Index, SourceIndex? Previous) : EventArgs
{
    /// <summary>The indexed source's definition.</summary>
    public CollectionSource Source { get; } = Source;

    /// <summary>The source's index now.</summary>
    public SourceIndex Index { get; } = Index;

    /// <summary>The index before, or <see langword="null"/> for a first index.</summary>
    public SourceIndex? Previous { get; } = Previous;
}

/// <summary>The indexing state of a <see cref="LibrarySource"/>.</summary>
public enum LibrarySourceState
{
    /// <summary>Waiting for its first index.</summary>
    Pending,

    /// <summary>Being indexed now.</summary>
    Indexing,

    /// <summary>Indexed (possibly with diagnostics).</summary>
    Ready,

    /// <summary>The last indexing attempt threw; any previous index is kept.</summary>
    Failed,
}
