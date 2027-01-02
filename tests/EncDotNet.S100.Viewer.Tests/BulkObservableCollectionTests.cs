using System.Collections.Specialized;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>Tests for <see cref="BulkObservableCollection{T}.SynchronizeTo"/>.</summary>
public sealed class BulkObservableCollectionTests
{
    [Theory]
    [InlineData("abc", "abc", "")]
    [InlineData("", "abc", "Add abc@0")]
    [InlineData("abc", "", "Remove abc@0")]
    [InlineData("bc", "abc", "Add a@0")]
    [InlineData("ab", "abcd", "Add cd@2")]
    [InlineData("abcd", "ad", "Remove bc@1")]
    [InlineData("abcd", "axyd", "Remove bc@1; Add xy@1")]
    [InlineData("aba", "aa", "Remove b@1")]
    [InlineData("aa", "aaa", "Add a@2")]
    public void SynchronizeTo_changes_only_the_run_that_differs(string before, string after, string events)
    {
        // Interned, so the same letter is the same item.
        static List<string> Items(string letters) => [.. letters.Select(c => string.Intern(c.ToString()))];
        var collection = new BulkObservableCollection<string>();
        collection.ReplaceAll(Items(before));
        var raised = new List<string>();
        collection.CollectionChanged += (_, e) => raised.Add(e.Action == NotifyCollectionChangedAction.Remove
            ? $"Remove {string.Concat(e.OldItems!.Cast<string>())}@{e.OldStartingIndex}"
            : $"{e.Action} {string.Concat(e.NewItems!.Cast<string>())}@{e.NewStartingIndex}");

        collection.SynchronizeTo(Items(after));

        Assert.Equal(after, string.Concat(collection));
        Assert.Equal(events, string.Join("; ", raised));
    }
}
