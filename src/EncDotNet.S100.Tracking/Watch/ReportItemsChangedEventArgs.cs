namespace EncDotNet.S100.Tracking.Watch;

/// <summary>The report items a <see cref="ReportingMonitor"/> added or changed, from <see cref="ReportingMonitor.ItemsChanged"/>.</summary>
public sealed class ReportItemsChangedEventArgs : EventArgs
{
    /// <summary>The change.</summary>
    /// <param name="added">The new items.</param>
    /// <param name="changed">The items whose state changed, as they now are.</param>
    /// <param name="removed">The ids of the items taken off the list.</param>
    public ReportItemsChangedEventArgs(IReadOnlyList<ReportItem> added, IReadOnlyList<ReportItem> changed, IReadOnlyList<string> removed)
    {
        ArgumentNullException.ThrowIfNull(added);
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentNullException.ThrowIfNull(removed);
        Added = added;
        Changed = changed;
        Removed = removed;
    }

    /// <summary>The new items.</summary>
    public IReadOnlyList<ReportItem> Added { get; }

    /// <summary>The items whose state changed, as they now are.</summary>
    public IReadOnlyList<ReportItem> Changed { get; }

    /// <summary>The ids of the items taken off the list.</summary>
    public IReadOnlyList<string> Removed { get; }
}
