using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Collections;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Viewer.Library;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>Which datasets the Library list shows, by where their data is and what is new.</summary>
internal enum LibraryStateFilter
{
    /// <summary>Every dataset.</summary>
    All,

    /// <summary>On disk and current: local, loaded or loading on pan.</summary>
    Local,

    /// <summary>Downloadable, not yet downloaded.</summary>
    Online,

    /// <summary>Downloaded, with a newer edition or update available.</summary>
    Updates,
}

/// <summary>
/// The Library panel's dataset list (#1396): the tree's selected node's
/// datasets (or those at a map point), the filters over them, package, model
/// and AML grouping, and the bulk bar that loads or downloads what is listed.
/// </summary>
internal sealed class LibraryListViewModel : ViewModelBase, ILibraryTapList, IDisposable
{
    private readonly LibraryTreeViewModel _tree;
    private readonly ILibraryDownloader _downloader;
    private readonly LibraryRows _rows;
    private readonly OpenLibraryItemsWorkflow _open;
    private readonly DownloadLibraryItemsWorkflow _download;
    private readonly LibraryTapViewModel _tap;
    private bool _availabilityRefreshPosted;
    private bool _progressRefreshPosted;
    private readonly object _gate = new();
    private readonly HashSet<(Guid Source, string Package)> _expandedPackages = [];
    private readonly Dictionary<(Guid Source, string Package), LibraryItemViewModel> _packageHeaders = [];
    private readonly HashSet<Guid> _collapsedAml = [];
    private string? _amlFilter;
    private readonly Services.Notifications.IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private readonly ITimer? _clock;
    private readonly Services.ActiveViewTime? _viewTime;
    private readonly Func<TimeFormat> _runFormat;
    private bool _atViewTime;
    private IReadOnlyList<LibraryItemViewModel> _textMatched = [];

    private IReadOnlyList<SourceIndex?>? _itemsBasis;
    private IReadOnlyList<LibraryItemViewModel> _allItems = [];
    private IReadOnlyList<LibraryItemViewModel> _items = [];
    private LibraryItemViewModel? _selectedItem;
    private string _filterText = string.Empty;
    private bool _showCancelled;
    private LibraryStateFilter _stateFilter;
    private IReadOnlyList<LibraryItemViewModel> _textFiltered = [];
    private int _listedDatasets;
    private bool _showCoverage = true;

    /// <param name="tree">The collections and sources; the list shows the selected node's datasets.</param>
    /// <param name="rows">Builds the list's rows, and says when their state changes; its context gives the clock and the Local/UTC setting.</param>
    /// <param name="downloader">Says whether items can be downloaded, and how a bulk download goes.</param>
    /// <param name="open">Opens the listed items (Load as you pan).</param>
    /// <param name="download">Downloads the listed items (Download listed), and says which packages it unpacked.</param>
    /// <param name="ui">The UI thread: changes from other threads run there, and bursts of changes are coalesced into one refresh.</param>
    /// <param name="viewTime">The active map's time (D6); <see langword="null"/> without a timeline.</param>
    public LibraryListViewModel(
        LibraryTreeViewModel tree,
        LibraryRows rows,
        ILibraryDownloader downloader,
        OpenLibraryItemsWorkflow open,
        DownloadLibraryItemsWorkflow download,
        Services.Notifications.IUiDispatcher ui,
        Services.ActiveViewTime? viewTime)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(downloader);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(download);
        ArgumentNullException.ThrowIfNull(ui);
        _tree = tree;
        _rows = rows;
        _downloader = downloader;
        _open = open;
        _download = download;
        _ui = ui;
        _viewTime = viewTime;
        _time = rows.Context.Time;
        _runFormat = rows.Context.CurrentTimeFormat;
        _tap = new LibraryTapViewModel(this);
        if (rows.Context.TimeFormat is { } timeFormat)
            timeFormat.TimeFormatChanged += _ => Dispatch(OnTimeFormatChanged);

        SetAmlFilterCommand = new RelayCommand<string>(product => AmlFilter = product switch
        {
            null or AmlFilterOff => null,
            AmlFilterAllProducts => string.Empty,
            _ => product,
        });
        LoadAsYouPanCommand = new AsyncRelayCommand(LoadListedAsYouPanAsync, () => _items.Count > 0);
        DownloadListedCommand = new AsyncRelayCommand(DownloadListedAsync, () => DownloadableCount > 0);
        CancelDownloadsCommand = new RelayCommand(() => _downloader.CancelAll(), () => IsBulkDownloading);
        if (_viewTime is not null)
        {
            // The "At view time" facet follows the Timeline (#711, handoff G2).
            _viewTime.Changed += (_, _) => Dispatch(OnViewTimeChanged);
        }
        _rows.StateChanged += OnLoaderChanged;
        _rows.ProgressChanged += OnDownloadProgress;
        _download.PackagesUnpacked += OnPackagesUnpacked;
        _tree.SelectedNodeChanged += OnSelectedNodeChanged;
        _tree.Synced += OnTreeSynced;
        _tree.SecomPickerOpening += OnSecomPickerOpening;

        // Forecast runs age by the minute: time left, and Expired (#685).
        _clock = _time.CreateTimer(_ => Dispatch(OnClockTick), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        RebuildItems(force: true);
    }

    /// <summary>The map tap's banner and the list at a map location.</summary>
    public LibraryTapViewModel Tap => _tap;

    /// <summary>
    /// Raised after the rows' state or the view time changed and the list was
    /// brought up to date, so the details pane can refresh its actions.
    /// </summary>
    public event EventHandler? Refreshed;

    /// <summary>Runs <paramref name="action"/> now on the UI thread, else posts it there.</summary>
    private void Dispatch(Action action)
    {
        if (_ui.IsOnUiThread)
            action();
        else
            _ui.Post(action);
    }

    private void OnSelectedNodeChanged(object? sender, EventArgs e)
    {
        _tap.EndTap();
        if (_tap.HasLocation)
            _tap.SetLocation(null);
        else
            RebuildItems(force: true);
    }

    private void OnTreeSynced(object? sender, EventArgs e) => RebuildItems(force: false);

    private void OnSecomPickerOpening(object? sender, EventArgs e) => SelectedItem = null;

    /// <summary>The datasets of the tree's selected node passing the filters.</summary>
    public IReadOnlyList<LibraryItemViewModel> Items
    {
        get => _items;
        private set => SetProperty(ref _items, value);
    }

    /// <summary>The selected dataset.</summary>
    public LibraryItemViewModel? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (SetProperty(ref _selectedItem, value))
            {
                OnPropertyChanged(nameof(HasSelectedItem));
                _tap.OnSelectionChanged();
            }
        }
    }

    /// <summary>True when a dataset is selected.</summary>
    public bool HasSelectedItem => _selectedItem is not null;

    /// <summary>Free text matched against name, title, spec and properties.</summary>
    public string FilterText
    {
        get => _filterText;
        set
        {
            if (SetProperty(ref _filterText, value ?? string.Empty))
            {
                _tap.EndTap();
                ApplyFilter();
            }
        }
    }

    /// <summary>Whether cancelled datasets are listed.</summary>
    public bool ShowCancelled
    {
        get => _showCancelled;
        set
        {
            if (SetProperty(ref _showCancelled, value))
            {
                _tap.EndTap();
                ApplyFilter();
            }
        }
    }

    /// <summary>Which datasets are listed by state (the segments under the filter box).</summary>
    public LibraryStateFilter StateFilter
    {
        get => _stateFilter;
        set
        {
            if (SetProperty(ref _stateFilter, value))
            {
                OnPropertyChanged(nameof(IsStateAll));
                OnPropertyChanged(nameof(IsStateLocal));
                OnPropertyChanged(nameof(IsStateOnline));
                OnPropertyChanged(nameof(IsStateUpdates));
                _tap.EndTap();
                ApplyFilter();
            }
        }
    }

    public bool IsStateAll { get => _stateFilter == LibraryStateFilter.All; set { if (value) StateFilter = LibraryStateFilter.All; } }

    public bool IsStateLocal { get => _stateFilter == LibraryStateFilter.Local; set { if (value) StateFilter = LibraryStateFilter.Local; } }

    public bool IsStateOnline { get => _stateFilter == LibraryStateFilter.Online; set { if (value) StateFilter = LibraryStateFilter.Online; } }

    public bool IsStateUpdates { get => _stateFilter == LibraryStateFilter.Updates; set { if (value) StateFilter = LibraryStateFilter.Updates; } }

    /// <summary><see cref="SetAmlFilterCommand"/>'s parameter that turns the AML filter off.</summary>
    internal const string AmlFilterOff = "off";

    /// <summary><see cref="SetAmlFilterCommand"/>'s parameter for every AML product.</summary>
    internal const string AmlFilterAllProducts = "all";

    /// <summary>
    /// The AML filter (#1370, decision 5): <see langword="null"/> when off,
    /// empty for every AML product, else a product code or
    /// <see cref="AmlLibraryRows.Aml30"/>. While on, only AML cells are listed.
    /// </summary>
    internal string? AmlFilter
    {
        get => _amlFilter;
        set
        {
            if (string.Equals(_amlFilter, value, StringComparison.Ordinal))
                return;
            _amlFilter = value;
            RaiseAmlFilter();
            _tap.EndTap();
            ApplyFilter();
        }
    }

    /// <summary>Sets the AML filter: <see cref="AmlFilterOff"/>, <see cref="AmlFilterAllProducts"/> or a product.</summary>
    public ICommand SetAmlFilterCommand { get; }

    /// <summary>True when the listed node holds AML cells, so the AML chip shows (decision 5).</summary>
    public bool HasAml { get; private set; }

    /// <summary>True while the AML filter narrows the list.</summary>
    public bool IsAmlFilterActive => _amlFilter is not null;

    /// <summary>The AML chip: "AML", or "AML · All products" / "AML · CLB" while it filters.</summary>
    public string AmlFilterText => _amlFilter switch
    {
        null => Strings.Aml_Chip,
        "" => $"{Strings.Aml_Chip} · {Strings.Aml_Filter_AllProducts}",
        var product => $"{Strings.Aml_Chip} · {product}",
    };

    private void RaiseAmlFilter()
    {
        OnPropertyChanged(nameof(AmlFilter));
        OnPropertyChanged(nameof(IsAmlFilterActive));
        OnPropertyChanged(nameof(AmlFilterText));
    }

    /// <summary>Whether an item passes the AML filter (everything does while it is off).</summary>
    private bool PassesAml(LibraryItemViewModel item) =>
        _amlFilter is null
        || (item.Aml is { } aml && AmlLibraryRows.MatchesProduct(aml, _amlFilter.Length == 0 ? null : _amlFilter));

    /// <summary>
    /// Lists only data valid at the Timeline's view time (#711, handoff G2):
    /// a toggle beside the filter box that narrows whichever segment is chosen.
    /// </summary>
    public bool IsAtViewTime
    {
        get => _atViewTime;
        set
        {
            if (SetProperty(ref _atViewTime, value))
            {
                _tap.EndTap();
                ApplyFilter();
            }
        }
    }

    /// <summary>"Only data valid at the view time · 12".</summary>
    public string AtViewTimeTooltip => string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_LibraryAtViewTimeFormat, AtViewTimeCount);

    /// <summary>True when the Timeline has a view time, so "At view time" and the row's Timeline actions apply.</summary>
    public bool HasViewTime => _viewTime?.Time is not null && _viewTime.Range.IsActive;

    /// <summary>Of the datasets matching the text, how many hold data at the view time.</summary>
    public int AtViewTimeCount { get; private set; }

    /// <summary>Raised after <see cref="Reveal"/> selected a dataset, so the view can show the panel and scroll to it.</summary>
    public event EventHandler<LibraryItemViewModel>? Revealed;

    /// <summary>
    /// Selects a dataset by its source and key, as "Reveal in Library" does
    /// from the Timeline (#711, handoff G3): its source node, every state,
    /// no text filter, and its model's group opened.
    /// </summary>
    internal bool Reveal(Guid sourceId, string key)
    {
        var node = _tree.Nodes.SelectMany(n => n.SelfAndDescendants())
            .FirstOrDefault(n => !n.IsGroup && n.Source?.Id == sourceId && n.EnumerateItems().Any(p => p.Item.Key == key))
            ?? _tree.Nodes.FirstOrDefault(n => n.EnumerateItems().Any(p => p.Source.Id == sourceId && p.Item.Key == key));
        if (node is null)
            return false;
        if (_tap.HasLocation)
            _tap.SetLocation(null);
        _filterText = string.Empty;
        OnPropertyChanged(nameof(FilterText));
        _stateFilter = LibraryStateFilter.All;
        _atViewTime = false;
        _amlFilter = null;
        _collapsedAml.Remove(sourceId);
        RaiseAmlFilter();
        OnPropertyChanged(nameof(StateFilter));
        OnPropertyChanged(nameof(IsStateAll));
        OnPropertyChanged(nameof(IsStateLocal));
        OnPropertyChanged(nameof(IsStateOnline));
        OnPropertyChanged(nameof(IsStateUpdates));
        OnPropertyChanged(nameof(IsAtViewTime));
        if (_tree.SelectedNode != node)
            _tree.SelectedNode = node;
        else
            ApplyFilter();
        var row = _allItems.FirstOrDefault(i => i.Source.Id == sourceId && i.Item.Key == key);
        if (row is not null && PackageOf(row) is { } package && _expandedPackages.Add(package))
            ApplyFilter();
        SelectedItem = _items.FirstOrDefault(i => i.Source.Id == sourceId && i.Item.Key == key);
        if (_selectedItem is { } selected)
            Revealed?.Invoke(this, selected);
        return _selectedItem is not null;
    }

    private void OnViewTimeChanged()
    {
        OnPropertyChanged(nameof(HasViewTime));
        if (_atViewTime)
            ApplyFilter();
        else
            Recount();
        Refreshed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Datasets passing the text filter (the "All" segment's count).</summary>
    public int AllCount => _textFiltered.Count;

    /// <summary>Of those, how many are local and current (local, loaded or on pan).</summary>
    public int LocalCount { get; private set; }

    /// <summary>Of those, how many are online.</summary>
    public int OnlineCount { get; private set; }

    /// <summary>Of those, how many have an update available.</summary>
    public int UpdatesCount { get; private set; }

    /// <summary>
    /// True when the state segment strip (All / Local / Online / Updates) adds
    /// value: hidden when every item belongs to a single bucket (e.g., a purely
    /// local folder) unless the user is currently filtered to a non-All state.
    /// </summary>
    public bool ShowStateSegments =>
        _stateFilter != LibraryStateFilter.All
        || (AllCount > 0 && ((LocalCount > 0 ? 1 : 0) + (OnlineCount > 0 ? 1 : 0) + (UpdatesCount > 0 ? 1 : 0)) > 1);

    /// <summary>True when the Updates segment should appear (only when updates exist or it is selected).</summary>
    public bool ShowUpdatesSegment => UpdatesCount > 0 || _stateFilter == LibraryStateFilter.Updates;

    /// <summary>Whether the listed datasets' coverage is drawn on the map.</summary>
    public bool ShowCoverage
    {
        get => _showCoverage;
        set => SetProperty(ref _showCoverage, value);
    }

    /// <summary>"116", or "8 of 116" when filtered, shown inside the filter box.</summary>
    public string ItemsSummary =>
        ListedCount == _allItems.Count
            ? string.Format(CultureInfo.CurrentCulture, Strings.Library_ItemCountFormat, _allItems.Count)
            : string.Format(CultureInfo.CurrentCulture, Strings.Library_FilteredItemCountFormat, ListedCount, _allItems.Count);

    /// <summary>
    /// How many datasets pass the filters — including those inside a collapsed
    /// package group, and never the groups' header rows.
    /// </summary>
    public int ListedCount => _listedDatasets;

    /// <summary>Registers every listed local dataset to load as it comes into view.</summary>
    public ICommand LoadAsYouPanCommand { get; }

    /// <summary>Downloads every listed online (or outdated) dataset.</summary>
    public ICommand DownloadListedCommand { get; }

    /// <summary>Cancels the running bulk download.</summary>
    public ICommand CancelDownloadsCommand { get; }

    /// <summary>True while a bulk download runs (the bulk bar shows its progress and Cancel).</summary>
    public bool IsBulkDownloading => _downloader.Progress is not null;

    /// <summary>
    /// True when the slim contextual bulk bar should appear: when datasets can
    /// be downloaded or updated, a download is running, forecast runs have
    /// expired, or the remote catalogue is offline. Hidden for purely local
    /// sets with nothing to download.
    /// </summary>
    public bool HasBulkBar => IsBulkDownloading || HasDownloadable || IsCheckForRuns || IsBulkOffline;

    /// <summary>
    /// The bulk bar's first line: "6 to download · 16,4 MB" (or, while
    /// downloading, what is left).
    /// </summary>
    public string BulkSummary
    {
        get
        {
            if (_downloader.Progress is { } progress)
            {
                return string.Format(CultureInfo.CurrentCulture, Strings.Library_BulkToDownloadFormat,
                    progress.Remaining, LibraryItemViewModel.FormatBytes(progress.BytesLeft));
            }

            if (IsBulkOffline)
                return string.Format(CultureInfo.CurrentCulture, Strings.Library_BulkOfflineFormat, LocalListedCount());

            var c = CultureInfo.CurrentCulture;
            if (NewRunModels() is { Count: > 0 } newRuns)
            {
                var bytes = LibraryItemViewModel.FormatBytes(Downloadable().Sum(i => (i.Item.Location as RemoteItemLocation)?.SizeBytes ?? 0));
                return Strings.Library_BulkNewRuns.Format(newRuns.Count, bytes);
            }

            if (ExpiredModels() is { Count: > 0 } expired)
                return Strings.Library_BulkRunsExpired.Format(expired.Count);

            var downloadable = Downloadable().ToArray();
            if (IsUpdateMode)
            {
                return Strings.Library_BulkUpdates.Format(downloadable.Length, LibraryItemViewModel.FormatBytes(downloadable.Sum(i => (i.Item.Location as RemoteItemLocation)?.SizeBytes ?? 0)));
            }

            return downloadable.Length == 0
                ? Strings.Library_BulkListed.Format(ListedCount)
                : string.Format(CultureInfo.CurrentCulture, Strings.Library_BulkToDownloadFormat, downloadable.Length,
                    LibraryItemViewModel.FormatBytes(downloadable.Sum(i => (i.Item.Location as RemoteItemLocation)?.SizeBytes ?? 0)));
        }
    }

    /// <summary>
    /// The bulk bar's second line: what the buttons act on ("Filtered set · 2
    /// already local"), or the download's progress.
    /// </summary>
    public string BulkScope
    {
        get
        {
            if (_downloader.Progress is { } progress)
            {
                return string.Format(CultureInfo.CurrentCulture, Strings.Library_BulkDownloadingFormat,
                    Math.Min(progress.Total, progress.Completed + progress.Failed + 1), progress.Total, progress.Fraction);
            }

            if (IsBulkOffline)
                return Strings.Library_BulkOfflineScope;

            if (NewRunModels() is { Count: > 0 } newRuns)
            {
                // "cbofs 18:00Z replaces 12:00Z" for one model; the models otherwise.
                var first = ListedDatasets().First(i => i.IsForecast && i.Availability == LibraryAvailability.Outdated);
                return newRuns.Count == 1
                    && EncDotNet.S100.Collections.Indexing.S100ForecastFeedIndexer.RunOf(first.Item) is { } onlineRun
                    && _downloader.LocalPublishedAtOf(first.Item) is { } localRun
                    ? string.Format(CultureInfo.CurrentCulture, Strings.Library_BulkRunReplacesFormat, newRuns[0],
                        ShortRun(onlineRun),
                        ShortRun(localRun))
                    : string.Join(", ", newRuns);
            }

            if (ExpiredModels() is { Count: > 0 })
                return string.Format(CultureInfo.CurrentCulture, Strings.Library_BulkLastCheckedFormat, LastChecked());

            if (IsUpdateMode)
            {
                return string.Format(CultureInfo.CurrentCulture, Strings.Library_BulkUpdatesScopeFormat,
                    LocalListedCount(), _items.Count(i => !i.IsGroupHeader));
            }

            if (DownloadableCount == 0)
                return Strings.Library_BulkNothing;

            var scope = IsFiltered ? Strings.Library_BulkScopeFiltered : Strings.Library_BulkScopeAll;
            var local = ListedDatasets().Count(i => i.PrimaryAvailability == LibraryPrimaryAvailability.Local && !_downloader.IsOutdated(i.Item));
            return local == 0 ? scope : string.Format(CultureInfo.CurrentCulture, Strings.Library_BulkAlreadyLocalFormat, scope, local);
        }
    }

    /// <summary>True when the list is narrowed by text, state or a map tap.</summary>
    private bool IsFiltered => _filterText.Trim().Length > 0 || _stateFilter != LibraryStateFilter.All || _tap.HasLocation || _amlFilter is not null;

    /// <summary>How many listed datasets can be downloaded.</summary>
    public int DownloadableCount => Downloadable().Count();

    private IEnumerable<LibraryItemViewModel> Downloadable() =>
        IsBulkOffline ? []
        : NewRunModels().Count > 0
            ? ListedDatasets().Where(i => i.IsForecast && i.Availability == LibraryAvailability.Outdated && _downloader.CanDownload(i.Item))
        : ExpiredModels().Count > 0 ? []
        : IsUpdateMode ? ListedDatasets().Where(i => i.QuietUpdates && i.Availability == LibraryAvailability.Outdated && _downloader.CanDownload(i.Item))
        : ListedDatasets().Where(i => _downloader.CanDownload(i.Item) && (i.EffectiveItem.Location is RemoteItemLocation || _downloader.IsOutdated(i.Item)));

    /// <summary>
    /// The listed datasets, including the tiles under a collapsed forecast
    /// model's row (an unpacked package's rows are local already).
    /// </summary>
    private IEnumerable<LibraryItemViewModel> ListedDatasets() =>
        _items.SelectMany(i => i.IsModelHeader || i.IsAmlSection ? i.Members : i.IsGroupHeader ? [] : [i]).Distinct();

    /// <summary>The listed forecast models with a newer run than the one downloaded (#685).</summary>
    private IReadOnlyList<string> NewRunModels() => ForecastModelsIn(LibraryAvailability.Outdated);

    /// <summary>The listed forecast models whose downloaded run has ended, with nothing newer known.</summary>
    private IReadOnlyList<string> ExpiredModels() => ForecastModelsIn(LibraryAvailability.Expired);

    private IReadOnlyList<string> ForecastModelsIn(LibraryAvailability state) =>
        ListedDatasets()
            .Where(i => i.IsForecast && i.Availability == state)
            .Select(i => ForecastRuns.ModelOf(i.Item))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// True when listed forecast runs have ended and no newer run is known:
    /// the bulk bar offers "Check for new runs" (Refresh) instead of a download.
    /// </summary>
    public bool IsCheckForRuns => !IsBulkDownloading && !IsBulkOffline && NewRunModels().Count == 0 && ExpiredModels().Count > 0;

    /// <summary>When the selected node's catalogues were last checked ("21:04" today, else the date).</summary>
    private string LastChecked()
    {
        var sources = _tree.SelectedNode is { } node ? node.Source is { } s ? [s] : node.Collection.Sources : [];
        var checkedAt = sources
            .Select(x => _tree.HealthOf(x.Definition)?.CheckedAt ?? x.Index?.IndexedAt)
            .OfType<DateTimeOffset>()
            .DefaultIfEmpty(_time.GetUtcNow())
            .Max()
            .ToLocalTime();
        return checkedAt.Date == _time.GetLocalNow().Date
            ? checkedAt.ToString("t", CultureInfo.CurrentCulture)
            : checkedAt.ToString("d", CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// True when listed remote-catalogue datasets have newer editions online:
    /// the bulk bar then offers "Update downloaded (N)" for those alone (#685),
    /// rather than mixing updates into a download of everything listed.
    /// </summary>
    public bool IsUpdateMode => ListedDatasets().Any(i => i.QuietUpdates && !i.IsForecast && i.Availability == LibraryAvailability.Outdated);

    /// <summary>
    /// True when the selected node is remote catalogues whose server could not
    /// be reached: the cached index still lists and loads, but nothing downloads.
    /// </summary>
    public bool IsBulkOffline =>
        !IsBulkDownloading
        && _tree.SelectedNode is { } node
        && (node.Source is { } source ? [source] : node.Collection.Sources) is { Count: > 0 } sources
        && sources.All(s => s.Definition is S100CatalogueFeedSource or S100ForecastFeedSource
            && _tree.HealthOf(s.Definition) is { IsReachable: false });

    /// <summary>How many listed datasets have a copy on disk (current or not).</summary>
    private int LocalListedCount() =>
        ListedDatasets().Count(i => i.PrimaryAvailability is LibraryPrimaryAvailability.Local
            or LibraryPrimaryAvailability.Update or LibraryPrimaryAvailability.Expired);

    /// <summary>True when some listed dataset can be downloaded (and no bulk download is running).</summary>
    public bool HasDownloadable => !IsBulkDownloading && DownloadableCount > 0;

    /// <summary>"Download 1,193 (203 MB)" for the bulk download button.</summary>
    public string DownloadListedText
    {
        get
        {
            if (NewRunModels() is { Count: > 0 } newRuns)
                return string.Format(CultureInfo.CurrentCulture, Strings.Library_UpdateDownloadedFormat, newRuns.Count);
            return string.Format(CultureInfo.CurrentCulture,
                IsUpdateMode ? Strings.Library_UpdateDownloadedFormat : Strings.Library_DownloadListedFormat, DownloadableCount);
        }
    }

    public void Dispose()
    {
        _clock?.Dispose();
        _tree.SelectedNodeChanged -= OnSelectedNodeChanged;
        _tree.Synced -= OnTreeSynced;
        _tree.SecomPickerOpening -= OnSecomPickerOpening;
        _rows.StateChanged -= OnLoaderChanged;
        _rows.ProgressChanged -= OnDownloadProgress;
        _download.PackagesUnpacked -= OnPackagesUnpacked;
    }

    private void OnDownloadProgress(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            if (_progressRefreshPosted)
                return;
            _progressRefreshPosted = true;
        }

        Dispatch(() =>
        {
            lock (_gate)
                _progressRefreshPosted = false;
            RefreshDownloadProgress();
        });
    }

    /// <summary>Updates rows, the bulk bar and the tree's download lines — without re-resolving availability.</summary>
    private void RefreshDownloadProgress()
    {
        foreach (var item in _items)
            item.RefreshDownload();
        OnPropertyChanged(nameof(IsBulkDownloading));
        OnPropertyChanged(nameof(HasDownloadable));
        OnPropertyChanged(nameof(HasBulkBar));
        OnPropertyChanged(nameof(BulkSummary));
        OnPropertyChanged(nameof(BulkScope));
        OnPropertyChanged(nameof(IsBulkOffline));
        OnPropertyChanged(nameof(IsCheckForRuns));
        OnPropertyChanged(nameof(DownloadListedText));
        ((RelayCommand)CancelDownloadsCommand).NotifyCanExecuteChanged();
        _tree.RefreshDownloadStatus();
    }

    /// <summary>
    /// Every minute: forecast runs lose time and may expire (#685), so their
    /// rows, the counts, the status lines and the bulk bar are re-evaluated.
    /// </summary>
    private void OnClockTick()
    {
        var forecasts = _allItems.Where(i => i.IsForecast).ToArray();
        if (forecasts.Length == 0)
            return;

        foreach (var item in forecasts)
            item.RefreshClock();
        foreach (var header in _packageHeaders.Values.Where(h => h.IsModelHeader))
            header.Members = header.Members;
        _tree.RefreshStatus();
        if (_stateFilter == LibraryStateFilter.All)
            Recount();
        else
            ApplyFilter();
        RefreshDownloadProgress();
        ((AsyncRelayCommand)DownloadListedCommand).NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(HasDownloadable));
    }

    private void OnLoaderChanged(object? sender, EventArgs e)
    {
        // Coalesce bursts (e.g. one notification per downloaded cell).
        lock (_gate)
        {
            if (_availabilityRefreshPosted)
                return;
            _availabilityRefreshPosted = true;
        }

        // Always posted, even from the UI thread, so a burst of changes raised
        // there (a pass that evicts or loads many cells) refreshes once.
        _ui.Post(() =>
        {
            lock (_gate)
                _availabilityRefreshPosted = false;
            // Every row, not only the listed ones: the state segments count them all.
            // (A row whose availability was never resolved returns at once.)
            foreach (var item in _allItems)
                item.RefreshAvailability();
            foreach (var header in _packageHeaders.Values.Where(h => h.IsModelHeader))
                header.Members = header.Members;
            _tree.RefreshStatus();
            RefreshDownloadProgress();
            // A dataset whose state changed may now belong to another segment.
            if (_stateFilter == LibraryStateFilter.All)
                Recount();
            else
                ApplyFilter();
            ((AsyncRelayCommand)DownloadListedCommand).NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(DownloadListedText));
            OnPropertyChanged(nameof(HasDownloadable));
            OnPropertyChanged(nameof(BulkSummary));
            OnPropertyChanged(nameof(BulkScope));
            // The coverage overlay styles by availability; let it redraw.
            OnPropertyChanged(nameof(Items));
            Refreshed?.Invoke(this, EventArgs.Empty);
        });
    }

    private Task LoadListedAsYouPanAsync() =>
        LoadRowsAsync(ListedDatasets().ToArray(), defer: true);

    /// <summary>Opens <paramref name="rows"/> now, or as the map pans to them when <paramref name="defer"/> is true.</summary>
    private Task<LibraryLoadResult> LoadRowsAsync(IReadOnlyList<LibraryItemViewModel> rows, bool defer) =>
        _open.RunAsync([.. rows.Select(row => row.State)], defer);

    private Task DownloadListedAsync() =>
        _download.RunAsync([.. Downloadable().Select(row => (row.Item, row.Source))], load: false);

    /// <summary>Opens the groups of packages whose datasets the Library now lists (once).</summary>
    private void OnPackagesUnpacked(object? sender, IReadOnlyList<(Guid Source, string Package)> packages)
    {
        foreach (var package in packages)
            _expandedPackages.Add(package);
        Dispatch(() => RebuildItems(force: true));
    }

    /// <inheritdoc/>
    public void ListAt(GeoPosition? position)
    {
        var selected = _selectedItem;
        _itemsBasis = null;
        _allItems = position is { } p ? HitsAt(p) : BuildNodeItems(_tree.SelectedNode);
        UpdateHasAml();
        ApplyFilter();
        SelectedItem = selected is null ? null : _items.FirstOrDefault(i => LibraryTapViewModel.SameItem(i, selected));
    }

    /// <summary>
    /// Every library dataset covering <paramref name="position"/>, most
    /// detailed (highest usage band, then smallest extent) first.
    /// </summary>
    internal List<LibraryItemViewModel> HitsAt(GeoPosition position) =>
        LibraryQuery.HitsAt(_rows.Collections, position)
            .Select(p => _rows.Create(p.Item, p.Source))
            .ToList();

    /// <summary>The collections the Library holds now, sources and indexes included.</summary>
    internal IReadOnlyList<LibraryCollection> Collections => _rows.Collections;

    private IReadOnlyList<LibraryItemViewModel> BuildNodeItems(LibraryNodeViewModel? node) =>
        node is null
            ? []
            : node.EnumerateItems()
                .Select(p => _rows.Create(p.Item, p.Source, node.Collection.Definition.Name))
                .ToArray();

    private void RebuildItems(bool force)
    {
        if (_tap.Location is { } location)
        {
            // Listing datasets at a map location: refresh the hits only when
            // the library itself changed.
            if (force)
                return;
            ListAt(location);
            return;
        }

        var node = _tree.SelectedNode;
        var basis = node?.ItemIndexes;
        if (!force && basis is not null && _itemsBasis is not null
            && basis.Count == _itemsBasis.Count && basis.Zip(_itemsBasis).All(p => ReferenceEquals(p.First, p.Second)))
        {
            return;
        }

        _itemsBasis = basis;
        var selectedKey = _selectedItem is { } sel ? (sel.Source.Id, sel.Item.Key) : default;
        _allItems = BuildNodeItems(node);
        UpdateHasAml();
        ApplyFilter();

        SelectedItem = selectedKey == default
            ? null
            : _items.FirstOrDefault(i => i.Source.Id == selectedKey.Id && i.Item.Key == selectedKey.Key);
    }

    private void ApplyFilter()
    {
        var filter = _filterText.Trim();
        _textMatched = _allItems
            .Where(i => _showCancelled || !i.IsCancelled)
            .Where(i => filter.Length == 0 || i.Matches(filter))
            .Where(PassesAml)
            .ToArray();
        var viewTime = ViewTime;
        _textFiltered = _atViewTime ? [.. _textMatched.Where(i => IsValidAt(i, viewTime))] : _textMatched;
        var listed = _textFiltered.Where(i => InState(i, _stateFilter)).ToArray();
        _listedDatasets = listed.Length;
        Items = SectionAml(GroupPackages(listed, expandAll: filter.Length > 0), expandAll: filter.Length > 0);
        Recount();
        _tap.OnListChanged();
        OnPropertyChanged(nameof(ItemsSummary));
        OnPropertyChanged(nameof(HasBulkBar));
        OnPropertyChanged(nameof(IsBulkOffline));
        OnPropertyChanged(nameof(IsUpdateMode));
        OnPropertyChanged(nameof(IsCheckForRuns));
        OnPropertyChanged(nameof(BulkSummary));
        OnPropertyChanged(nameof(BulkScope));
        ((AsyncRelayCommand)LoadAsYouPanCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)DownloadListedCommand).NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(DownloadListedText));
        OnPropertyChanged(nameof(HasDownloadable));

        if (_selectedItem is not null && !_items.Contains(_selectedItem))
            SelectedItem = null;
    }

    /// <summary>
    /// Lists the datasets an unpacked community-list package holds under a
    /// header row named by the package (collapsed unless it was just
    /// unpacked, or the text filter matched inside it), so the entry the user
    /// downloaded does not simply disappear.
    /// </summary>
    private IReadOnlyList<LibraryItemViewModel> GroupPackages(IEnumerable<LibraryItemViewModel> items, bool expandAll)
    {
        var rows = new List<LibraryItemViewModel>();
        var groups = new Dictionary<(Guid, string), List<LibraryItemViewModel>>();
        foreach (var item in items)
        {
            if (PackageOf(item) is { } key)
            {
                if (!groups.TryGetValue(key, out var members))
                {
                    groups[key] = members = [];
                    rows.Add(item);  // the group's place in the list
                }

                members.Add(item);
            }
            else
            {
                rows.Add(item);
            }
        }

        if (groups.Count == 0)
            return rows;

        var result = new List<LibraryItemViewModel>(rows.Count + groups.Count);
        foreach (var row in rows)
        {
            if (PackageOf(row) is not { } key)
            {
                result.Add(row);
                continue;
            }

            var members = groups[key];
            var expanded = expandAll || _expandedPackages.Contains(key);
            if (row.IsForecast)
            {
                if (!_packageHeaders.TryGetValue(key, out var model) || !ReferenceEquals(model.Source, row.Source))
                {
                    _packageHeaders[key] = model = LibraryItemViewModel.ForModelGroup(
                        row.Source, members, expanded, TogglePackage, _rows.Context);
                }
                else
                {
                    model.Members = members;
                }

                model.IsExpanded = expanded;
                result.Add(model);
                if (expanded)
                {
                    foreach (var member in members)
                        member.IsGroupChild = true;
                    result.AddRange(members);
                }

                continue;
            }

            if (!_packageHeaders.TryGetValue(key, out var header) || !ReferenceEquals(header.Source, row.Source))
            {
                _packageHeaders[key] = header = LibraryItemViewModel.ForPackageGroup(
                    row.Source, key.Item2, row.Item.Properties.GetValueOrDefault("packageTitle"), members.Count, expanded, TogglePackage, _time,
                    members.Select(m => (m.Item.Location as RemoteItemLocation)?.LastModified).Max(),
                    members.Select(m => m.Item.ProductSpec).Distinct(StringComparer.Ordinal).SingleOrDefault() ?? "S-57");
            }

            header.GroupCount = members.Count;
            header.IsExpanded = expanded;
            result.Add(header);
            if (expanded)
            {
                foreach (var member in members)
                    member.IsGroupChild = true;
                result.AddRange(members);
            }
        }

        return result;
    }

    /// <summary>
    /// Lists each source's NATO Additional Military Layers cells under a
    /// header of their own, below the source's charts (#1370, decision 5), so
    /// an ENC and an AML cell of the same area are never neighbours by
    /// accident. Rows inside a package stay where they are.
    /// </summary>
    private IReadOnlyList<LibraryItemViewModel> SectionAml(IReadOnlyList<LibraryItemViewModel> rows, bool expandAll)
    {
        if (!rows.Any(IsSectionedAml))
            return rows;

        var result = new List<LibraryItemViewModel>(rows.Count + 1);
        foreach (var bySource in rows.GroupBy(r => r.Source.Id))
        {
            var aml = bySource.Where(IsSectionedAml).ToArray();
            result.AddRange(aml.Length == 0 ? bySource : bySource.Where(r => !IsSectionedAml(r)));
            if (aml.Length == 0)
                continue;

            var key = (bySource.Key, LibraryItemViewModel.AmlSectionKey);
            var expanded = expandAll || !_collapsedAml.Contains(bySource.Key);
            if (!_packageHeaders.TryGetValue(key, out var header) || !ReferenceEquals(header.Source, aml[0].Source))
            {
                _packageHeaders[key] = header = LibraryItemViewModel.ForAmlSection(aml[0].Source, aml, expanded, ToggleAmlSection, _time);
            }
            else
            {
                header.GroupCount = aml.Length;
                header.Members = aml;
            }

            header.IsExpanded = expanded;
            result.Add(header);
            if (expanded)
                result.AddRange(aml);
        }

        return result;

        static bool IsSectionedAml(LibraryItemViewModel row) => row.IsAml && !row.IsGroupChild;
    }

    /// <summary>
    /// Shows the AML chip only while the listed datasets hold AML cells; with
    /// none, its filter is turned off so it can't empty the list unseen.
    /// </summary>
    private void UpdateHasAml()
    {
        var hasAml = _allItems.Any(i => i.IsAml);
        if (hasAml != HasAml)
        {
            HasAml = hasAml;
            OnPropertyChanged(nameof(HasAml));
        }

        if (!hasAml && _amlFilter is not null)
        {
            _amlFilter = null;
            RaiseAmlFilter();
        }
    }

    private void ToggleAmlSection(LibraryItemViewModel header)
    {
        if (!_collapsedAml.Remove(header.Source.Id))
            _collapsedAml.Add(header.Source.Id);
        var selected = _selectedItem;
        ApplyFilter();
        SelectedItem = selected is null ? null : _items.FirstOrDefault(i => LibraryTapViewModel.SameItem(i, selected));
    }

    /// <summary>
    /// The row a dataset is listed under: the unpacked package a community-list
    /// dataset or a SECOM exchange-set dataset (#916) came from, or the model of
    /// a forecast run's tile (#685); else <see langword="null"/>.
    /// </summary>
    private static (Guid, string)? PackageOf(LibraryItemViewModel item) =>
        item.IsForecast && item.Source.Definition is S100ForecastFeedSource { Shape: ForecastShape.Tiles }
            && ForecastRuns.ModelOf(item.Item) is { } model
            ? (item.Source.Id, "model:" + model)
        : item.Source.Definition is ChartCatalogsFeedSource or SecomSource
        && item.Item.Properties.TryGetValue("package", out var package)
        && !LibraryItemText.IsPackageEntry(item.Item)
            ? (item.Source.Id, package)
            : null;

    private void TogglePackage(LibraryItemViewModel header)
    {
        if (!_expandedPackages.Remove(header.GroupKey))
            _expandedPackages.Add(header.GroupKey);
        var selected = _selectedItem;
        ApplyFilter();
        SelectedItem = selected is null ? null : _items.FirstOrDefault(i => LibraryTapViewModel.SameItem(i, selected));
    }

    /// <summary>"18:00Z", or the local short time, as the user reads runs (#730).</summary>
    private string ShortRun(DateTimeOffset run) =>
        Services.ForecastRunNames.FormatRun(run.UtcDateTime, _runFormat(), _time.LocalTimeZone, _time.GetUtcNow().UtcDateTime);

    /// <summary>The user switched Local/UTC: re-read every run time shown (#730).</summary>
    private void OnTimeFormatChanged()
    {
        foreach (var item in _items)
            item.RefreshTimeFormat();
        foreach (var header in _packageHeaders.Values)
            header.RefreshTimeFormat();
        OnPropertyChanged(nameof(BulkScope));
    }

    private DateTime? ViewTime => _viewTime?.Range.IsActive == true ? _viewTime.Time : null;

    /// <summary>The Timeline's view time, while it has one (for the MCP <c>validAt</c> filter).</summary>
    internal DateTime? CurrentViewTime => ViewTime;

    /// <summary>True when the item's data covers <paramref name="viewTime"/>.</summary>
    private static bool IsValidAt(LibraryItemViewModel item, DateTime? viewTime) =>
        viewTime is { } at && item.ValidWindow is { } window && at >= window.Start && at <= window.End;

    private static bool InState(LibraryItemViewModel item, LibraryStateFilter state) => state switch
    {
        LibraryStateFilter.Local => item.Availability is LibraryAvailability.Local or LibraryAvailability.Loaded or LibraryAvailability.Deferred,
        LibraryStateFilter.Updates when item.IsForecast => item.Availability is LibraryAvailability.Outdated or LibraryAvailability.Expired,
        LibraryStateFilter.Online => item.Availability == LibraryAvailability.Online,
        LibraryStateFilter.Updates => item.Availability == LibraryAvailability.Outdated,
        _ => true,
    };

    /// <summary>Updates the segment counts (availability can change without the list changing).</summary>
    private void Recount()
    {
        LocalCount = _textFiltered.Count(i => InState(i, LibraryStateFilter.Local));
        OnlineCount = _textFiltered.Count(i => InState(i, LibraryStateFilter.Online));
        UpdatesCount = _textFiltered.Count(i => InState(i, LibraryStateFilter.Updates));
        var viewTime = ViewTime;
        AtViewTimeCount = viewTime is null ? 0 : _textMatched.Count(i => IsValidAt(i, viewTime));
        OnPropertyChanged(nameof(AtViewTimeCount));
        OnPropertyChanged(nameof(AtViewTimeTooltip));
        OnPropertyChanged(nameof(AllCount));
        OnPropertyChanged(nameof(LocalCount));
        OnPropertyChanged(nameof(OnlineCount));
        OnPropertyChanged(nameof(UpdatesCount));
        OnPropertyChanged(nameof(ShowStateSegments));
        OnPropertyChanged(nameof(ShowUpdatesSegment));
    }

}
