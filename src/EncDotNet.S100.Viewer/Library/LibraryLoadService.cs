using System.Collections.Specialized;
using System.ComponentModel;
using EncDotNet.S100.Collections;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Core;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Library;

/// <summary>Opens library items in the viewer session.</summary>
internal interface ILibraryLoader
{
    /// <summary>Raised when any opened item's state changes.</summary>
    event EventHandler? Changed;

    /// <summary>The session state of <paramref name="item"/>.</summary>
    LibraryLoadState StateOf(CollectionItem item);

    /// <summary>
    /// Opens the local items among <paramref name="items"/>: loads them now,
    /// or with <paramref name="defer"/> registers them to load as they come
    /// into view.
    /// </summary>
    Task<LibraryLoadResult> LoadAsync(IReadOnlyList<CollectionItem> items, bool defer, CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens <paramref name="items"/> as <see cref="LoadAsync(IReadOnlyList{CollectionItem}, bool, CancellationToken)"/>
    /// does, showing each Library source's datasets under one Datasets row (#809).
    /// </summary>
    /// <param name="items">The items to open.</param>
    /// <param name="defer">True to load as the items come into view.</param>
    /// <param name="sourceOf">The Library source of an item.</param>
    /// <param name="cancellationToken">Cancels the load.</param>
    Task<LibraryLoadResult> LoadAsync(
        IReadOnlyList<CollectionItem> items, bool defer, Func<CollectionItem, LibrarySourceLabel?> sourceOf,
        CancellationToken cancellationToken = default) =>
        LoadAsync(items, defer, cancellationToken);

    /// <summary>Closes the opened (or deferred) datasets of <paramref name="items"/>; others are ignored (#809).</summary>
    /// <returns>How many were closed.</returns>
    int Close(IReadOnlyList<CollectionItem> items) => 0;

    /// <summary>The dataset <paramref name="item"/> was opened as, or <c>null</c> when it isn't open.</summary>
    /// <param name="item">A Library item.</param>
    /// <returns>Its Datasets-panel entry.</returns>
    DatasetEntry? EntryOf(CollectionItem item) => null;
}

/// <summary>
/// The viewer's <see cref="ILibraryLoader"/> (issue #655): the host-neutral
/// <see cref="LibraryLoader"/> (#792) opening through
/// <see cref="ExchangeSetOpener"/>, plus the viewer's warning and
/// load-as-you-pan notifications.
/// </summary>
internal sealed class LibraryLoadService : ILibraryLoader, IDisposable
{
    private readonly ExchangeSetOpener _opener;
    private readonly LibraryLoader _loader;
    private readonly INotificationService? _notifications;

    public LibraryLoadService(IExchangeSetService exchangeSets, DatasetsViewModel datasets, INotificationService? notifications)
    {
        _opener = new ExchangeSetOpener(exchangeSets, datasets);
        _loader = new LibraryLoader(_opener);
        _notifications = notifications;
    }

    public event EventHandler? Changed
    {
        add => _loader.Changed += value;
        remove => _loader.Changed -= value;
    }

    public LibraryLoadState StateOf(CollectionItem item) => _loader.StateOf(item);

    public Task<LibraryLoadResult> LoadAsync(
        IReadOnlyList<CollectionItem> items, bool defer, CancellationToken cancellationToken = default) =>
        LoadAsync(items, defer, _ => null, cancellationToken);

    public Task<LibraryLoadResult> LoadAsync(
        IReadOnlyList<CollectionItem> items, bool defer, Func<CollectionItem, LibrarySourceLabel?> sourceOf,
        CancellationToken cancellationToken = default) =>
        LoadAsync(items, defer, sourceOf, notify: true, cancellationToken);

    /// <summary>
    /// Opens <paramref name="items"/>; with <paramref name="notify"/> false, the
    /// "loading as you pan" notice is not shown (problems still are), for opens
    /// the viewer makes by itself, such as a source shown on the map (#809).
    /// </summary>
    internal async Task<LibraryLoadResult> LoadAsync(
        IReadOnlyList<CollectionItem> items, bool defer, Func<CollectionItem, LibrarySourceLabel?> sourceOf, bool notify,
        CancellationToken cancellationToken = default)
    {
        var result = await _loader.LoadAsync(items, defer, sourceOf, cancellationToken).ConfigureAwait(true);

        NotifyProblems(_notifications, result.Problems);

        if (notify && defer && _notifications is not null && result.Opened > 0)
        {
            _notifications.Create(Strings.Toast_LibraryDeferredTitle)
                .WithSeverity(NotificationSeverity.Info)
                .WithContent((result.Skipped > 0 ? Strings.Toast_LibraryDeferredSkipped : Strings.Toast_LibraryDeferred)
                .Format(result.Opened, result.Skipped))
                .Show();
        }

        return result;
    }

    internal static void NotifyProblems(INotificationService? notifications, IReadOnlyList<string>? problems)
    {
        if (notifications is null || problems is not { Count: > 0 })
            return;

        if (problems.Count == 1)
        {
            notifications.Create(Strings.Toast_Warning)
                .WithSeverity(NotificationSeverity.Warning)
                .WithContent(problems[0])
                .Show();
        }
        else
        {
            notifications.Create(Strings.Toast_LibraryLoadProblemsTitle.Format(problems.Count))
                .WithSeverity(NotificationSeverity.Warning)
                .WithContent(string.Join(Environment.NewLine, problems))
                .Show();
        }
    }

    public int Close(IReadOnlyList<CollectionItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var closed = _opener.Close(items.Select(i => i.Location).OfType<LocalItemLocation>().ToArray());
        return closed;
    }

    public DatasetEntry? EntryOf(CollectionItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Location is LocalItemLocation local ? _opener.EntryOf(local) : null;
    }

    public void Dispose()
    {
        _loader.Dispose();
        _opener.Dispose();
    }

    /// <summary>
    /// Opens a group through <see cref="IExchangeSetService.OpenSubsetAsync"/>,
    /// so each exchange set (or folder) gets one source and one Datasets-panel
    /// header, and remembers which entry each item became so the Library can
    /// show it as loaded or deferred.
    /// </summary>
    internal sealed class ExchangeSetOpener : ILibraryDatasetOpener, IDisposable
    {
        private readonly IExchangeSetService _exchangeSets;
        private readonly DatasetsViewModel _datasets;
        private readonly Dictionary<string, DatasetEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

        public ExchangeSetOpener(IExchangeSetService exchangeSets, DatasetsViewModel datasets)
        {
            ArgumentNullException.ThrowIfNull(exchangeSets);
            ArgumentNullException.ThrowIfNull(datasets);
            _exchangeSets = exchangeSets;
            _datasets = datasets;
            _datasets.Entries.CollectionChanged += OnEntriesChanged;
        }

        public event EventHandler? Changed;

        public LibraryLoadState StateOf(LocalItemLocation location)
        {
            if (!_entries.TryGetValue(Key(location.RootPath, location.RelativePath), out var entry))
                return LibraryLoadState.None;

            return entry.IsLoaded ? LibraryLoadState.Loaded
                : entry.IsDeferred ? LibraryLoadState.Deferred
                : LibraryLoadState.None;
        }

        /// <summary>The entry opened for <paramref name="location"/>, while it's in the Datasets panel.</summary>
        public DatasetEntry? EntryOf(LocalItemLocation location) =>
            _entries.TryGetValue(Key(location.RootPath, location.RelativePath), out var entry) && _datasets.Entries.Contains(entry)
                ? entry
                : null;

        public async Task<LibraryOpenOutcome> OpenAsync(LibraryOpenGroup group, bool defer, CancellationToken cancellationToken)
        {
            var entries = await _exchangeSets.OpenSubsetAsync(RequestOf(group), defer, cancellationToken).ConfigureAwait(true);
            Remember(group, entries);
            return new LibraryOpenOutcome(entries.Count, []);
        }

        /// <summary>Lists every group's datasets in one update of the Datasets panel.</summary>
        public async Task<LibraryOpenOutcome> OpenDeferredAsync(IReadOnlyList<LibraryOpenGroup> groups, CancellationToken cancellationToken)
        {
            var results = await _exchangeSets.OpenSubsetsDeferredAsync([.. groups.Select(RequestOf)], cancellationToken).ConfigureAwait(true);
            for (var i = 0; i < results.Count; i++)
                Remember(groups[i], results[i].Entries);
            return new LibraryOpenOutcome(
                results.Sum(r => r.Entries.Count),
                [.. results.Select(r => r.Error).OfType<Exception>().Select(e => CodedError.From(e).ToString())]);
        }

        private static ExchangeSetSubsetRequest RequestOf(LibraryOpenGroup group) => new(
            group.RootPath,
            group.CatalogueRelativePath,
            group.Items.Select(ToSubsetItem).ToArray(),
            group.Source);

        /// <summary>Remembers which entry each of the group's items became, and passes on its credit.</summary>
        private void Remember(LibraryOpenGroup group, IReadOnlyList<DatasetEntry> entries)
        {
            for (var i = 0; i < entries.Count && i < group.Items.Count; i++)
            {
                var local = LibraryOpenGroup.LocationOf(group.Items[i]);
                var key = Key(local.RootPath, local.RelativePath);
                if (_entries.TryGetValue(key, out var previous) && !ReferenceEquals(previous, entries[i]))
                    previous.PropertyChanged -= OnEntryChanged;
                if (!ReferenceEquals(previous, entries[i]))
                    entries[i].PropertyChanged += OnEntryChanged;
                _entries[key] = entries[i];
                // The source's credit (a weather service's attribution and licence, #1075) goes with the layer.
                if (EncDotNet.S100.Collections.Weather.WeatherRuns.CreditOf(group.Items[i]) is { } credit)
                    entries[i].Credit = credit;
            }
        }

        /// <summary>Closes the entries opened for <paramref name="locations"/>; returns how many.</summary>
        public int Close(IReadOnlyList<LocalItemLocation> locations)
        {
            var entries = locations
                .Select(l => _entries.TryGetValue(Key(l.RootPath, l.RelativePath), out var entry) ? entry : null)
                .OfType<DatasetEntry>()
                .Where(_datasets.Entries.Contains)
                .Distinct()
                .ToArray();
            if (entries.Length > 0)
                _exchangeSets.CloseEntries(entries);
            return entries.Length;
        }

        private static ExchangeSetSubsetItem ToSubsetItem(CollectionItem item)
        {
            var local = LibraryOpenGroup.LocationOf(item);
            return new ExchangeSetSubsetItem(
                local.RelativePath,
                local.UpdateRelativePaths,
                item.ProductSpec,
                item.Name,
                item.Bounds is { } b
                    ? new ExchangeSets.BoundingBox
                    {
                        WestBoundLongitude = b.West,
                        EastBoundLongitude = b.East,
                        SouthBoundLatitude = b.South,
                        NorthBoundLatitude = b.North,
                    }
                    : null,
                item.MinimumDisplayScale,
                item.MaximumDisplayScale,
                item.Properties.TryGetValue("notForNavigation", out var nfn)
                    && string.Equals(nfn, "true", StringComparison.OrdinalIgnoreCase),
                item.CompilationScale,
                item.Coverage);
        }

        private void OnEntryChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(DatasetEntry.IsLoaded) or nameof(DatasetEntry.IsDeferred))
                Changed?.Invoke(this, EventArgs.Empty);
        }

        private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action is not (NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Replace or NotifyCollectionChangedAction.Reset))
                return;

            var removed = _entries.Where(p => !_datasets.Entries.Contains(p.Value)).ToArray();
            foreach (var (key, entry) in removed)
            {
                entry.PropertyChanged -= OnEntryChanged;
                _entries.Remove(key);
            }

            if (removed.Length > 0)
                Changed?.Invoke(this, EventArgs.Empty);
        }

        private static string Key(string root, string relativePath) =>
            Path.TrimEndingDirectorySeparator(root) + "|" + relativePath.Replace('\\', '/');

        public void Dispose()
        {
            _datasets.Entries.CollectionChanged -= OnEntriesChanged;
            foreach (var entry in _entries.Values)
                entry.PropertyChanged -= OnEntryChanged;
            _entries.Clear();
        }
    }
}
