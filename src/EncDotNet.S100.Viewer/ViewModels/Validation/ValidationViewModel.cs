using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Validation;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.ViewModels.Activities;
using Mapsui;

namespace EncDotNet.S100.Viewer.ViewModels.Validation;

/// <summary>
/// The Validation tab in the bottom dock (validation-findings-ux.md): the
/// selected dataset's findings, one row per kind, with severity toggles, search
/// tokens, a details pane and Zoom to. It follows
/// <see cref="DatasetsViewModel.SelectedEntry"/> (D2), keeping the filters and
/// which groups are open and clearing the selection.
/// </summary>
/// <remarks>
/// The list is flat (D18): group rows, and the finding rows of open groups.
/// Grouping happens once per report; filtering only recomputes which findings
/// each group shows. While the tab is shown, <see cref="Markers"/> says which
/// findings the map draws and which are emphasised (D12).
/// </remarks>
internal sealed class ValidationViewModel : ViewModelBase, IActivityTabShown
{
    private readonly DatasetsViewModel _datasets;
    private readonly HashSet<ValidationGroupKey> _expanded = [];
    private IReadOnlyList<ValidationGroupRowViewModel> _groups = [];
    private DatasetEntry? _entry;
    private ValidationRowViewModel? _selectedRow;
    private ValidationDetailsViewModel? _details;
    private string _searchText = string.Empty;
    private bool _isTabShown;
    private bool _replacingRows;
    private int _shownKinds;
    private int _shownFindings;
    private int _totalFindings;

    public ValidationViewModel(DatasetsViewModel datasets)
    {
        ArgumentNullException.ThrowIfNull(datasets);
        _datasets = datasets;
        Toggles = Enum.GetValues<ValidationSeverityKind>()
            .Select(kind => new ValidationSeverityToggle(kind, Refilter))
            .ToArray();
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        CopyAllCommand = new RelayCommand(CopyAll, () => _shownFindings > 0);
        CopySelectedCommand = new RelayCommand(CopySelected, () => _selectedRow is not null);
        ZoomSelectedCommand = new RelayCommand(ZoomSelected, () => _details is { CanZoom: true });
        CloseDetailsCommand = new RelayCommand(() => SelectedRow = null);
        ShowOnlyRuleCommand = new RelayCommand(() => AddToken(ValidationTokenKind.Rule, SelectedGroup?.Key.RuleId, true), () => SelectedGroup is not null);
        HideRuleCommand = new RelayCommand(() => AddToken(ValidationTokenKind.Rule, SelectedGroup?.Key.RuleId, false), () => SelectedGroup is not null);
        HideClassCommand = new RelayCommand(() => AddToken(ValidationTokenKind.Class, SelectedGroup?.Key.FeatureType, false), () => SelectedGroupHasClass);
        _datasets.PropertyChanged += OnDatasetsPropertyChanged;
        Follow(_datasets.SelectedEntry);
    }

    /// <summary>The rows: groups, and the findings of open groups.</summary>
    public BulkObservableCollection<ValidationRowViewModel> Rows { get; } = [];

    /// <summary>Critical, Error, Warning, Info and Expected (D7).</summary>
    public IReadOnlyList<ValidationSeverityToggle> Toggles { get; }

    /// <summary>The dataset whose findings are listed, or null.</summary>
    public DatasetEntry? Entry => _entry;

    /// <summary>The toolbar's dataset name (D2).</summary>
    public string DatasetName => _entry?.DisplayName ?? string.Empty;

    /// <summary>True while a dataset is followed.</summary>
    public bool HasDataset => _entry is not null;

    /// <summary>True when the dataset has findings (whatever the filters).</summary>
    public bool HasFindings => _totalFindings > 0;

    /// <summary>The empty state's text (§4 States); empty while rows are shown.</summary>
    public string StateText => _entry is null
        ? Strings.Validation_SelectDataset
        : _totalFindings == 0
            ? _entry.ValidationEmptyStateMessage
            : _shownFindings == 0 ? Strings.Validation_NoMatches : string.Empty;

    /// <summary>True when <see cref="StateText"/> is shown in place of the list.</summary>
    public bool IsEmptyState => StateText.Length > 0;

    /// <summary>True when the filters hide everything, so the empty state offers Clear filters.</summary>
    public bool IsFilteredToNothing => _totalFindings > 0 && _shownFindings == 0;

    /// <summary>The search box: plain text and rule:, class:, attribute: tokens (D8).</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
                Refilter();
        }
    }

    /// <summary>True while a toggle is off or the search has text (D9).</summary>
    public bool IsFiltered => _searchText.Trim().Length > 0 || Toggles.Any(t => t.IsVisible && !t.IsOn);

    /// <summary>"Showing 7 of 8 kinds, 90 of 104 findings" (D9); empty when nothing is filtered.</summary>
    public string ShowingText => IsFiltered && _totalFindings > 0
        ? string.Format(CultureInfo.CurrentCulture, Strings.Validation_ShowingFormat, _shownKinds, _groups.Count, _shownFindings, _totalFindings)
        : string.Empty;

    /// <summary>True when <see cref="ShowingText"/> is shown.</summary>
    public bool HasShowingText => ShowingText.Length > 0;

    /// <summary>The selected row; selecting doesn't zoom (D10).</summary>
    public ValidationRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            // The list writes null while its items are replaced; keep the selection.
            if (_replacingRows || ReferenceEquals(_selectedRow, value))
                return;
            _selectedRow = value;
            _details = ValidationDetailsViewModel.For(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelectedRow));
            OnPropertyChanged(nameof(Details));
            OnPropertyChanged(nameof(SelectedGroup));
            OnPropertyChanged(nameof(ShowOnlyRuleText));
            OnPropertyChanged(nameof(HideRuleText));
            OnPropertyChanged(nameof(HideClassText));
            OnPropertyChanged(nameof(SelectedGroupHasClass));
            CopySelectedCommand.NotifyCanExecuteChanged();
            ZoomSelectedCommand.NotifyCanExecuteChanged();
            ShowOnlyRuleCommand.NotifyCanExecuteChanged();
            HideRuleCommand.NotifyCanExecuteChanged();
            HideClassCommand.NotifyCanExecuteChanged();
            RaiseMarkersChanged();
        }
    }

    public bool HasSelectedRow => _selectedRow is not null;

    /// <summary>The details pane's content (D13), or null with nothing selected.</summary>
    public ValidationDetailsViewModel? Details => _details;

    /// <summary>The group of the selected row.</summary>
    public ValidationGroup? SelectedGroup => _selectedRow switch
    {
        ValidationGroupRowViewModel g => g.Group,
        ValidationFindingRowViewModel f => f.Group.Group,
        _ => null,
    };

    /// <summary>True when the selected group has an object class to hide.</summary>
    public bool SelectedGroupHasClass => SelectedGroup?.Key.FeatureType is { Length: > 0 };

    /// <summary>"Show only S58-507" (D8).</summary>
    public string ShowOnlyRuleText => string.Format(CultureInfo.CurrentCulture, Strings.Validation_Menu_ShowOnlyFormat, SelectedGroup?.Key.RuleId);

    /// <summary>"Hide S58-507" (D8).</summary>
    public string HideRuleText => string.Format(CultureInfo.CurrentCulture, Strings.Validation_Menu_HideFormat, SelectedGroup?.Key.RuleId);

    /// <summary>"Hide LNDRGN" (D8).</summary>
    public string HideClassText => string.Format(CultureInfo.CurrentCulture, Strings.Validation_Menu_HideFormat, SelectedGroup?.Key.FeatureType);

    public IRelayCommand ClearFiltersCommand { get; }

    /// <summary>Copies what's shown (D19).</summary>
    public IRelayCommand CopyAllCommand { get; }

    /// <summary>Copies the selected finding or group (D19).</summary>
    public IRelayCommand CopySelectedCommand { get; }

    /// <summary>Zoom to, or Zoom to all for a group (D10).</summary>
    public IRelayCommand ZoomSelectedCommand { get; }

    public IRelayCommand CloseDetailsCommand { get; }

    public IRelayCommand ShowOnlyRuleCommand { get; }

    public IRelayCommand HideRuleCommand { get; }

    public IRelayCommand HideClassCommand { get; }

    /// <summary>Raised with text for the clipboard.</summary>
    public event EventHandler<string>? CopyRequested;

    /// <summary>Raised when <see cref="Markers"/> changes.</summary>
    public event EventHandler? MarkersChanged;

    /// <inheritdoc />
    public bool IsTabShown
    {
        get => _isTabShown;
        set
        {
            if (SetProperty(ref _isTabShown, value))
                RaiseMarkersChanged();
        }
    }

    /// <summary>
    /// What the map draws for the followed dataset while the tab is shown
    /// (D12): the findings that pass the filters, with the selected finding,
    /// or every finding of the selected group, marked. Null while the tab
    /// isn't shown, when the map draws every finding.
    /// </summary>
    public IReadOnlyList<(ValidationFinding Finding, bool Selected)>? Markers
    {
        get
        {
            if (!_isTabShown || _entry is null)
                return null;
            var selectedGroup = _selectedRow is ValidationGroupRowViewModel { IsSingle: false } g ? g : null;
            var selectedFinding = _selectedRow switch
            {
                ValidationFindingRowViewModel f => f.Finding,
                ValidationGroupRowViewModel { Single: { } single } => single,
                _ => null,
            };
            List<(ValidationFinding, bool)> markers = [];
            foreach (var group in _groups)
            {
                var inSelectedGroup = ReferenceEquals(group, selectedGroup);
                foreach (var finding in group.VisibleFindings)
                {
                    if (finding.HasSpatialLocation)
                        markers.Add((finding.Finding, inSelectedGroup || ReferenceEquals(finding, selectedFinding)));
                }
            }
            return markers;
        }
    }

    /// <summary>Selects the next (+1) or previous (−1) row (↑/↓, D17). False when there's nowhere to go.</summary>
    public bool MoveSelection(int delta)
    {
        if (Rows.Count == 0)
            return false;
        var index = _selectedRow is null ? -1 : Rows.IndexOf(_selectedRow);
        var next = index < 0 ? (delta > 0 ? 0 : Rows.Count - 1) : Math.Clamp(index + delta, 0, Rows.Count - 1);
        if (next == index)
            return false;
        SelectedRow = Rows[next];
        return true;
    }

    /// <summary>Right (D17): opens the selected group. False when it doesn't apply.</summary>
    public bool ExpandSelected()
    {
        if (_selectedRow is ValidationGroupRowViewModel { IsExpandable: true, IsExpanded: false } group)
        {
            SetExpanded(group, true);
            return true;
        }
        return false;
    }

    /// <summary>Left (D17): closes the selected group, or goes from a finding to its group.</summary>
    public bool CollapseSelected()
    {
        switch (_selectedRow)
        {
            case ValidationGroupRowViewModel { IsExpanded: true } group:
                SetExpanded(group, false);
                return true;
            case ValidationFindingRowViewModel finding:
                SelectedRow = finding.Group;
                return true;
            default:
                return false;
        }
    }

    /// <summary>Esc (D17): clears the selection, then the search. False when there was neither.</summary>
    public bool ClearSelectionOrSearch()
    {
        if (_selectedRow is not null)
        {
            SelectedRow = null;
            return true;
        }
        if (_searchText.Length > 0)
        {
            SearchText = string.Empty;
            return true;
        }
        return false;
    }

    /// <summary>The finding the selection stands for: the selected finding, or a group of one's finding; null otherwise.</summary>
    public ValidationFinding? SelectedFinding => _selectedRow switch
    {
        ValidationFindingRowViewModel f => f.Finding.Finding,
        ValidationGroupRowViewModel { Single: { } single } => single.Finding,
        _ => null,
    };

    /// <summary>
    /// Selects <paramref name="finding"/>, as a click on its map marker does
    /// (validation-findings-ux D20): opens its group and selects its row,
    /// clearing the filters first when they hide it. Doesn't move the map.
    /// False when the followed dataset has no such finding.
    /// </summary>
    public bool SelectFinding(ValidationFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        foreach (var group in _groups)
        {
            foreach (var item in group.Group.Findings)
            {
                if (!ReferenceEquals(item.Finding, finding))
                    continue;
                if (!group.VisibleFindings.Contains(item))
                    ClearFilters();
                if (group.IsSingle)
                {
                    SelectedRow = group;
                }
                else
                {
                    SetExpanded(group, true);
                    SelectedRow = group.RowFor(item);
                }
                return true;
            }
        }
        return false;
    }

    /// <summary>Opens or closes <paramref name="group"/>, keeping it open across datasets (D2).</summary>
    internal void SetExpanded(ValidationGroupRowViewModel group, bool expanded)
    {
        if (!group.IsExpandable || group.IsExpanded == expanded)
            return;
        group.IsExpanded = expanded;
        if (expanded)
            _expanded.Add(group.Group.Key);
        else
            _expanded.Remove(group.Group.Key);

        var index = Rows.IndexOf(group);
        if (index < 0)
            return;
        var rows = group.VisibleFindings;
        if (rows.Count > IncrementalLimit)
        {
            if (!expanded && _selectedRow is ValidationFindingRowViewModel f && ReferenceEquals(f.Group, group))
                SelectedRow = group;
            Refilter();
            return;
        }
        if (expanded)
        {
            for (var i = 0; i < rows.Count; i++)
                Rows.Insert(index + 1 + i, group.RowFor(rows[i]));
        }
        else
        {
            if (_selectedRow is ValidationFindingRowViewModel f && ReferenceEquals(f.Group, group))
                SelectedRow = group;
            while (index + 1 < Rows.Count && Rows[index + 1] is ValidationFindingRowViewModel child && ReferenceEquals(child.Group, group))
                Rows.RemoveAt(index + 1);
        }
    }

    /// <summary>Above this many findings, opening or closing a group rebuilds the list in one change.</summary>
    internal const int IncrementalLimit = 200;

    private void OnDatasetsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DatasetsViewModel.SelectedEntry))
            Follow(_datasets.SelectedEntry);
    }

    private void Follow(DatasetEntry? entry)
    {
        if (entry is { IsFile: false })
            entry = null;
        if (ReferenceEquals(_entry, entry))
            return;
        if (_entry is not null)
            _entry.PropertyChanged -= OnEntryPropertyChanged;
        _entry = entry;
        if (_entry is not null)
            _entry.PropertyChanged += OnEntryPropertyChanged;
        OnPropertyChanged(nameof(Entry));
        OnPropertyChanged(nameof(DatasetName));
        OnPropertyChanged(nameof(HasDataset));
        Regroup();
    }

    private void OnEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DatasetEntry.Findings):
                Regroup();
                break;
            case nameof(DatasetEntry.ValidationEmptyStateMessage):
                RaiseState();
                break;
        }
    }

    /// <summary>Groups the followed dataset's findings: once per report (D18).</summary>
    private void Regroup()
    {
        var findings = _entry?.Findings ?? [];
        var groups = ValidationGroup.Build(findings, _entry?.Validation?.Rules ?? []);
        if (groups.Count == 1)
            _expanded.Add(groups[0].Key);
        _groups = groups.Select(g => new ValidationGroupRowViewModel(g, SetExpanded)
        {
            IsExpanded = _expanded.Contains(g.Key),
        }).ToArray();
        _totalFindings = findings.Count;

        foreach (var toggle in Toggles)
            toggle.Count = 0;
        foreach (var group in groups)
            Toggles[(int)group.Kind].Count += group.Findings.Count;

        SelectedRow = null;
        OnPropertyChanged(nameof(HasFindings));
        Refilter();
    }

    /// <summary>Applies the toggles and the search: which findings each group shows (D18).</summary>
    private void Refilter()
    {
        var query = ValidationSearchQuery.Parse(_searchText);
        List<ValidationRowViewModel> rows = [];
        var kinds = 0;
        var shown = 0;
        foreach (var group in _groups)
        {
            IReadOnlyList<ValidationFindingViewModel> visible;
            if (!Toggles[(int)group.Group.Kind].IsOn)
                visible = [];
            else if (query.IsEmpty)
                visible = group.Group.Findings;
            else
                visible = group.Group.Findings.Where(f => query.Matches(f.Finding, group.Group.Title)).ToArray();
            group.SetVisible(visible);
            if (visible.Count == 0)
                continue;
            kinds++;
            shown += visible.Count;
            rows.Add(group);
            if (group.IsExpanded && group.IsExpandable)
            {
                foreach (var finding in visible)
                    rows.Add(group.RowFor(finding));
            }
        }
        _shownKinds = kinds;
        _shownFindings = shown;

        var selected = _selectedRow;
        _replacingRows = true;
        try
        {
            Rows.Clear();
            Rows.InsertRange(0, rows);
        }
        finally
        {
            _replacingRows = false;
        }
        if (selected is not null && !rows.Contains(selected))
            SelectedRow = null;
        else
            OnPropertyChanged(nameof(SelectedRow));

        CopyAllCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsFiltered));
        OnPropertyChanged(nameof(ShowingText));
        OnPropertyChanged(nameof(HasShowingText));
        RaiseState();
        RaiseMarkersChanged();
    }

    private void RaiseState()
    {
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(IsEmptyState));
        OnPropertyChanged(nameof(IsFilteredToNothing));
    }

    private void RaiseMarkersChanged() => MarkersChanged?.Invoke(this, EventArgs.Empty);

    private void ClearFilters()
    {
        foreach (var toggle in Toggles)
            toggle.Reset();
        if (_searchText.Length > 0)
        {
            _searchText = string.Empty;
            OnPropertyChanged(nameof(SearchText));
        }
        Refilter();
    }

    private void AddToken(ValidationTokenKind kind, string? value, bool showOnly)
    {
        if (string.IsNullOrEmpty(value))
            return;
        SearchText = ValidationSearchQuery.WithToken(_searchText, kind, value, showOnly);
    }

    private void CopyAll() =>
        CopyRequested?.Invoke(this, ValidationCopyText.Of(_groups.SelectMany(g => g.VisibleFindings)));

    private void CopySelected()
    {
        IEnumerable<ValidationFindingViewModel>? findings = _selectedRow switch
        {
            ValidationFindingRowViewModel f => [f.Finding],
            ValidationGroupRowViewModel g => g.VisibleFindings,
            _ => null,
        };
        if (findings is not null)
            CopyRequested?.Invoke(this, ValidationCopyText.Of(findings));
    }

    private void ZoomSelected()
    {
        IEnumerable<ValidationFindingViewModel> findings = _selectedRow switch
        {
            ValidationFindingRowViewModel f => [f.Finding],
            ValidationGroupRowViewModel g => g.VisibleFindings,
            _ => [],
        };
        if (ExtentOf(findings) is not { } extent)
            return;
        // No closer than the cell's compilation scale (D21).
        if (_datasets.FindingZoomDispatcher is { } zoom && _entry is { } entry)
            zoom(extent, entry);
        else
            _datasets.ZoomDispatcher?.Invoke(extent);
    }

    /// <summary>The extent covering every located finding in <paramref name="findings"/>, or null.</summary>
    internal static MRect? ExtentOf(IEnumerable<ValidationFindingViewModel> findings)
    {
        MRect? extent = null;
        foreach (var finding in findings)
        {
            if (finding.ResolveZoomExtent() is { } rect)
                extent = extent is null ? rect : extent.Join(rect);
        }
        return extent;
    }
}
