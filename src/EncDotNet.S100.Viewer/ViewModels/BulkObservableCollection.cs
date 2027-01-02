using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// An <see cref="ObservableCollection{T}"/> that adds bulk operations raising one
/// event (or two) instead of one per item. This keeps
/// registering a very large exchange set (thousands of cells) from triggering
/// O(N²) work in every collection subscriber (grouping rebuilds, extent-overlay
/// rebuilds, etc.) — the pathology that froze the UI when opening a 7,000-cell
/// S-57 set. See issue #458.
/// </summary>
/// <typeparam name="T">The element type.</typeparam>
internal sealed class BulkObservableCollection<T> : ObservableCollection<T>
{
    /// <summary>
    /// Inserts every item in <paramref name="items"/> at
    /// <paramref name="index"/> (preserving their order), then raises a single
    /// collection-changed <see cref="NotifyCollectionChangedAction.Reset"/> plus
    /// the <c>Count</c>/indexer property notifications. Subscribers that handle
    /// Reset by resynchronising therefore run once for the whole batch rather
    /// than once per item. No event is raised for an empty batch.
    /// </summary>
    /// <param name="index">Zero-based insert position.</param>
    /// <param name="items">The items to insert.</param>
    public void InsertRange(int index, IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var list = items as IReadOnlyList<T> ?? items.ToList();
        if (list.Count == 0)
            return;

        CheckReentrancy();

        for (var i = 0; i < list.Count; i++)
            Items.Insert(index + i, list[i]);

        RaiseChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>
    /// Removes every item in <paramref name="items"/>, then raises a single
    /// <see cref="NotifyCollectionChangedAction.Reset"/>. No event is raised when
    /// none of them is in the collection.
    /// </summary>
    /// <param name="items">The items to remove.</param>
    public void RemoveRange(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        CheckReentrancy();
        var gone = items.ToHashSet();
        var kept = Items.Where(item => !gone.Contains(item)).ToList();
        if (kept.Count == Items.Count)
            return;

        Items.Clear();
        foreach (var item in kept)
            Items.Add(item);
        RaiseChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>
    /// Replaces every item, then raises a single
    /// <see cref="NotifyCollectionChangedAction.Reset"/>.
    /// </summary>
    /// <param name="items">The new items, in order.</param>
    public void ReplaceAll(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var list = items.ToList();
        CheckReentrancy();
        Items.Clear();
        foreach (var item in list)
            Items.Add(item);
        RaiseChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>
    /// Appends the items and raises a single
    /// <see cref="NotifyCollectionChangedAction.Add"/> with all of them, so a
    /// list keeps its selection, focus and scroll position. No event is raised
    /// for an empty batch.
    /// </summary>
    /// <param name="items">The items to append.</param>
    public void AddRange(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var list = items.ToList();
        if (list.Count == 0)
            return;
        CheckReentrancy();
        var index = Count;
        foreach (var item in list)
            Items.Add(item);
        RaiseChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, list, index));
    }

    /// <summary>
    /// Makes the collection hold exactly <paramref name="items"/>, in order, by
    /// replacing only the run that differs: at most one
    /// <see cref="NotifyCollectionChangedAction.Remove"/> and one
    /// <see cref="NotifyCollectionChangedAction.Add"/>, each naming its items, so
    /// a list keeps the rows, selection and expansion of everything else. No
    /// event is raised when nothing differs. Items are compared by reference.
    /// </summary>
    /// <param name="items">The items to hold, in order.</param>
    public void SynchronizeTo(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        CheckReentrancy();

        var start = 0;
        while (start < Count && start < items.Count && ReferenceEquals(Items[start], items[start]))
            start++;
        var end = 0;
        while (end < Count - start && end < items.Count - start && ReferenceEquals(Items[Count - 1 - end], items[items.Count - 1 - end]))
            end++;

        var removed = Items.Skip(start).Take(Count - start - end).ToList();
        if (removed.Count > 0)
        {
            for (var i = removed.Count - 1; i >= 0; i--)
                Items.RemoveAt(start + i);
            RaiseChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, removed, start));
        }

        var added = items.Skip(start).Take(items.Count - start - end).ToList();
        if (added.Count > 0)
        {
            for (var i = 0; i < added.Count; i++)
                Items.Insert(start + i, added[i]);
            RaiseChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, added, start));
        }
    }

    private void RaiseChanged(NotifyCollectionChangedEventArgs change)
    {
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(change);
    }
}
