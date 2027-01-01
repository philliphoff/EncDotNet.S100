using System.Globalization;
using EncDotNet.S100.Core;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.ProtectedData;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services;

// Protected datasets (S-100 Part 15, #518): which stay closed and why, permits
// that expire soon, and opening a set again once more of it may open
// (docs/design/protected-data-ux.md, D12 to D16).
internal sealed partial class ExchangeSetService
{
    /// <summary>How long a notification with a button to the fix stays: there's more to read and do than in a plain warning.</summary>
    private static readonly TimeSpan FixDelay = TimeSpan.FromSeconds(20);

    // Sets that opened nothing, so they have no header, but may open once a system or permit is added.
    private readonly List<ProtectedSet> _unopened = [];

    // The permits this run has already said expire soon (D13).
    private readonly HashSet<(string? Server, DateOnly? Issued, string? UserPermit)> _expiryTold = [];

    private CancellationTokenSource? _reopenDebounce;

    private DateOnly Today => DateOnly.FromDateTime(_time.GetLocalNow().DateTime);

    private void SubscribeToProtectedData()
    {
        if (_protectedData is null)
            return;
        _protectedData.Changed += OnProtectedDataChanged;
        if (_permits is not null)
            _permits.Changed += OnProtectedDataChanged;
        if (_schemeAdministrators is not null)
            _schemeAdministrators.Changed += OnProtectedDataChanged;
    }

    private void UnsubscribeFromProtectedData()
    {
        _reopenDebounce?.Cancel();
        if (_protectedData is null)
            return;
        _protectedData.Changed -= OnProtectedDataChanged;
        if (_permits is not null)
            _permits.Changed -= OnProtectedDataChanged;
        if (_schemeAdministrators is not null)
            _schemeAdministrators.Changed -= OnProtectedDataChanged;
    }

    /// <summary>Tells of a protected dataset that stays closed, with the button that leads to the fix (D14).</summary>
    private void NotifyClosed(ProtectedDataProblem problem, string message) =>
        ShowWithAction(NotificationSeverity.Warning, Strings.Toast_Warning, message, _guide?.ActionFor(problem), ProtectedDataProblems.CodeOf(problem));

    private void ShowWithAction(NotificationSeverity severity, string title, string message, (string Label, Action Invoke)? action, ErrorCode? code = null)
    {
        var notification = _notifications.Create(title).WithSeverity(severity).WithContent(message).WithErrorCode(code);
        if (action is { } button)
            notification = notification.WithAction(button.Label, button.Invoke).AutoDismiss(FixDelay);
        notification.Show();
    }

    /// <summary>
    /// Follows a set's problems found while its datasets load later, as you
    /// pan. They're found on the loading thread, so without a UI context to
    /// return to, the header waits for the next update.
    /// </summary>
    private void FollowProblems(ProtectedAssetSource source)
    {
        if (SynchronizationContext.Current is not { } context)
            return;
        var pending = 0;
        source.ProblemFound += (_, _) =>
        {
            if (Interlocked.Exchange(ref pending, 1) == 1)
                return;
            context.Post(_ =>
            {
                Volatile.Write(ref pending, 0);
                if (!_disposed && _tracked.FirstOrDefault(t => ReferenceEquals(t.Source, source))?.Header is { } header)
                    UpdateProtection(header);
            }, null);
        };
    }

    /// <summary>After a set's datasets are listed: updates its header, and tells of permits that expire soon.</summary>
    private async Task SettleProtectionAsync(TrackedExchangeSet tracked)
    {
        if (tracked.Protected is not { } set)
            return;
        // Matching every dataset with every permit adds up in a large set; the source keeps the answers.
        var paths = ProtectedEntries(tracked, set).Select(e => e.RelativePath!).ToArray();
        var expiring = await Task.Run(() => ExpiringPermits(set.Source, paths, Today)).ConfigureAwait(true);
        if (_disposed)
            return;
        foreach (var (header, expiry) in expiring)
        {
            if (!_expiryTold.Add((header.DataServerIdentifier ?? header.DataServerName, header.IssueDate, header.UserPermit)))
                continue;
            ShowWithAction(
                NotificationSeverity.Warning,
                Strings.ProtectedData_ExpiringTitle,
                string.Format(
                    CultureInfo.CurrentCulture, Strings.ProtectedData_ExpiringFormat,
                    header.DataServerName ?? header.DataServerIdentifier ?? Strings.Keys_Permit_NotStated,
                    ViewModels.Keys.PermitText.Date(expiry)),
                _guide?.AddPermit);
        }

        if (tracked.Header is { } setHeader)
            UpdateProtection(setHeader);
    }

    // The permits that open these datasets and expire soon, each with the first date.
    private static IReadOnlyList<(PermitHeader Header, DateOnly Expiry)> ExpiringPermits(
        ProtectedAssetSource source, IReadOnlyList<string> paths, DateOnly today) =>
        [.. paths
            .Where(p => source.ProblemOf(p) is null)
            .Select(source.PermitFor)
            .OfType<StoredPermit>()
            .Where(p => p.GetExpiryStatus(today) == PermitExpiryStatus.ExpiringSoon)
            .GroupBy(p => p.Header)
            .Select(g => (g.Key, g.Min(p => p.Permit.Expiry)))];

    private static IEnumerable<DatasetEntry> ProtectedEntries(TrackedExchangeSet tracked, ProtectedSet set) =>
        tracked.Entries.Where(e => e.RelativePath is { } path && set.Source.IsDecrypted(path));

    /// <summary>Sets the inspector's Protection line from every set under a header (D16).</summary>
    private void UpdateProtection(ExchangeSetHeader header)
    {
        var open = 0;
        var problems = new List<ProtectedDataProblem>();
        var isProtected = false;
        foreach (var tracked in _tracked.Where(t => ReferenceEquals(t.Header, header)))
        {
            if (tracked.Protected is not { } set)
                continue;
            isProtected = true;
            var closed = ClosedIn(set, tracked.Entries);
            problems.AddRange(closed.Select(c => c.Problem));
            open += ProtectedEntries(tracked, set).Count() - closed.Count(c => c.Entry is not null);
        }

        header.Protection = isProtected && open + problems.Count > 0 ? ProtectionSummary.Of(open, problems) : null;
    }

    /// <summary>
    /// A set's datasets that stay closed: those left out of the list, and
    /// those in it that can't be read. <c>Path</c> is the file with the problem,
    /// which can be an update of the dataset.
    /// </summary>
    private static IReadOnlyList<(DatasetEntry? Entry, string Path, ProtectedDataProblem Problem)> ClosedIn(
        ProtectedSet set, IReadOnlyList<DatasetEntry> entries)
    {
        var closed = new List<(DatasetEntry?, string, ProtectedDataProblem)>();
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (entry.RelativePath is not { } path)
                continue;
            listed.Add(path);
            if (FailedPathOf(set.Source, entry) is { } failed && set.Source.ProblemOf(failed) is { } problem)
                closed.Add((entry, failed, problem));
        }

        closed.AddRange(set.LeftOut.Where(p => !listed.Contains(p.Key)).Select(p => ((DatasetEntry?)null, p.Value.Path, p.Value.Problem)));
        return closed;
    }

    // The base file when that has a problem, else an update that kept the dataset from loading.
    private static string? FailedPathOf(ProtectedAssetSource source, DatasetEntry entry) =>
        entry.RelativePath is { } path && source.ProblemOf(path) is not null ? path
        : entry.IsLoaded ? null
        : entry.UpdateRelativePaths.FirstOrDefault(source.Problems.ContainsKey);

    // ── Open again (D15) ────────────────────────────────────────────────

    /// <summary>A system, permit or scheme administrator changed: offers to open sets again, once the changes settle.</summary>
    private void OnProtectedDataChanged(object? sender, EventArgs e)
    {
        _reopenDebounce?.Cancel();
        var debounce = _reopenDebounce = new CancellationTokenSource();
        OffersUpdated = OfferToOpenAgainAsync(debounce.Token);
    }

    /// <summary>The latest check for sets to open again, for tests.</summary>
    internal Task OffersUpdated { get; private set; } = Task.CompletedTask;

    private async Task OfferToOpenAgainAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(300), cancellationToken).ConfigureAwait(true);
            foreach (var set in _tracked.Select(t => t.Protected).OfType<ProtectedSet>().Concat(_unopened).ToArray())
            {
                var closed = ClosedIn(set, EntriesOf(set));
                var openable = closed.Count == 0 ? [] : await OpenableAsync(set, closed, cancellationToken).ConfigureAwait(true);
                cancellationToken.ThrowIfCancellationRequested();
                // The set may have been closed meanwhile.
                if (!_disposed && (TrackedOf(set) is not null || _unopened.Contains(set)))
                    Offer(set, openable);
            }
        }
        catch (OperationCanceledException)
        {
            // A later change checks again.
        }
    }

    private async Task<HashSet<string>> OpenableAsync(
        ProtectedSet set, IReadOnlyList<(DatasetEntry? Entry, string Path, ProtectedDataProblem Problem)> closed, CancellationToken cancellationToken)
    {
        if (await ReadKeysAgainAsync(set, cancellationToken).ConfigureAwait(true) is not { } keys)
            return [];
        var earlier = set.Source.Keys;
        return await Task.Run(() => closed
            .Where(c => set.Source.CataloguePathOf(c.Path) is { } path && keys.MayOpen(earlier, c.Problem, path))
            .Select(c => c.Path)
            .ToHashSet(StringComparer.OrdinalIgnoreCase), cancellationToken).ConfigureAwait(true);
    }

    /// <summary>The set's keys with today's systems and permits, or <see langword="null"/> when its files are gone.</summary>
    private async Task<ProtectedDataKeys?> ReadKeysAgainAsync(ProtectedSet set, CancellationToken cancellationToken)
    {
        if (_protectedData is null)
            return null;
        try
        {
            using var stored = OpenSource(set.Path, atExchangeSetRoot: set.Folder.Length == 0);
            return await _protectedData.ReadKeysAsync(
                set.Folder.Length == 0 ? stored : new SubfolderAssetSource(stored, set.Folder), set.Catalogue, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>
    /// Shows, keeps or withdraws a set's offer. One the user dismissed comes
    /// back only when something else may open.
    /// </summary>
    private void Offer(ProtectedSet set, HashSet<string> openable)
    {
        var isNew = !openable.IsSubsetOf(set.Offered);
        set.Offered = openable;
        if (openable.Count == 0)
        {
            set.Withdraw();
        }
        else if (isNew && set.Offer is not { IsDismissed: false })
        {
            set.Offer = _notifications.Create(Strings.Keys_Tab_ProtectedData)
                .WithSeverity(NotificationSeverity.Info)
                .WithContent(string.Format(CultureInfo.CurrentCulture, Strings.ProtectedData_ReopenFormat, NotificationFormat.ShortenPath(set.Path)))
                .WithAction(Strings.ProtectedData_OpenAgain, () => OpenedAgain = OpenAgainAsync(set))
                .Persistent()
                .Show();
        }
    }

    /// <summary>The latest Open again, for tests.</summary>
    internal Task OpenedAgain { get; private set; } = Task.CompletedTask;

    private async Task OpenAgainAsync(ProtectedSet set)
    {
        var tracked = TrackedOf(set);
        if (tracked is null && !_unopened.Contains(set))
            return;

        // The Library lists each dataset it opens, closed or not, so those load
        // in place. A set from the File menu left some out: it opens anew.
        if (tracked is not null && ClosedIn(set, tracked.Entries).All(c => c.Entry is not null))
        {
            await LoadClosedAsync(tracked, set).ConfigureAwait(true);
            return;
        }

        // Keep what's open when the files have gone; opening then says so.
        if (tracked is not null && (Directory.Exists(set.Path) || File.Exists(set.Path)))
            CloseEntries([.. tracked.Entries]);
        if (_guide?.OpenExchangeSet is { } open)
            await open(set.Path).ConfigureAwait(true);
        else
            await OpenAsync(set.Path).ConfigureAwait(true);
    }

    private async Task LoadClosedAsync(TrackedExchangeSet tracked, ProtectedSet set)
    {
        var closed = ClosedIn(set, tracked.Entries).Select(c => c.Entry).OfType<DatasetEntry>().Where(e => !e.IsLoaded).ToArray();
        if (await ReadKeysAgainAsync(set, CancellationToken.None).ConfigureAwait(true) is not { } keys || TrackedOf(set) is null)
            return;

        set.Source.Use(keys);
        set.Offered = [];
        // Those that load as you pan do so again; the lazy loader took the failure for a load.
        var deferred = closed.Where(e => e.IsDeferred && _lazyCoordinator is not null).ToArray();
        _lazyCoordinator?.Unregister(deferred);
        _lazyCoordinator?.Register(deferred);
        using (var gate = new SemaphoreSlim(_maxConcurrentLoads))
            await Task.WhenAll(closed.Except(deferred).Select(e => LoadEntryAsync(e, gate))).ConfigureAwait(true);
        await SettleProtectionAsync(tracked).ConfigureAwait(true);
        _ = VerifySignaturesAsync(tracked);
    }

    private TrackedExchangeSet? TrackedOf(ProtectedSet set) => _tracked.FirstOrDefault(t => ReferenceEquals(t.Protected, set));

    private IReadOnlyList<DatasetEntry> EntriesOf(ProtectedSet set) => TrackedOf(set)?.Entries ?? [];

    /// <summary>Remembers a set that opened nothing, so it can be opened again.</summary>
    private void RememberUnopened(ProtectedSet set)
    {
        if (set.LeftOut.Count > 0)
            _unopened.Add(set);
    }

    /// <summary>Forgets a set that opened nothing: it's being opened again.</summary>
    private void ForgetUnopened(string path)
    {
        var root = NormalizeRoot(path);
        foreach (var set in _unopened.Where(s => string.Equals(NormalizeRoot(s.Path), root, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            set.Withdraw();
            _unopened.Remove(set);
        }
    }

    /// <summary>An exchange set with protected datasets.</summary>
    /// <param name="path">The folder or archive that was opened.</param>
    /// <param name="folder">The catalogue's folder in it, with a trailing <c>/</c>, or empty.</param>
    /// <param name="catalogue">Its catalogue.</param>
    /// <param name="source">What its datasets are read from.</param>
    private sealed class ProtectedSet(string path, string folder, ExchangeCatalogue catalogue, ProtectedAssetSource source)
    {
        public string Path { get; } = path;
        public string Folder { get; } = folder;
        public ExchangeCatalogue Catalogue { get; } = catalogue;
        public ProtectedAssetSource Source { get; } = source;

        /// <summary>The datasets left out of the list: why, and the file with the problem.</summary>
        public Dictionary<string, (ProtectedDataProblem Problem, string Path)> LeftOut { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The Open again notification, once shown.</summary>
        public INotificationHandle? Offer { get; set; }

        /// <summary>The files that could open at the last check.</summary>
        public HashSet<string> Offered { get; set; } = [];

        public void Withdraw()
        {
            Offer?.Dismiss();
            Offer = null;
        }
    }
}
