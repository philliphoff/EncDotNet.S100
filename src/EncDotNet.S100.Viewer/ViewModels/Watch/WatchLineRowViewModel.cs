using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.ViewModels.Watch;

/// <summary>A group of AIS ship types to include in a line's rule.</summary>
internal sealed class WatchShipTypeGroup : ViewModelBase
{
    private readonly Action<WatchShipTypeGroup, bool> _set;
    private bool _isIncluded;

    /// <summary>Creates the group.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="shipTypes">Its AIS ship types.</param>
    /// <param name="set">Includes the group, or not.</param>
    public WatchShipTypeGroup(string name, IReadOnlyList<int> shipTypes, Action<WatchShipTypeGroup, bool> set)
    {
        Name = name;
        ShipTypes = shipTypes;
        _set = set;
    }

    /// <summary>Its name: "Tankers".</summary>
    public string Name { get; }

    /// <summary>Its AIS ship types (ITU-R M.1371-5 Table 53).</summary>
    public IReadOnlyList<int> ShipTypes { get; }

    /// <summary>Whether all of its types must report.</summary>
    public bool IsIncluded
    {
        get => _isIncluded;
        set
        {
            if (_isIncluded == value)
                return;
            _set(this, value);
        }
    }

    /// <summary>Shows whether the group is in a rule.</summary>
    /// <param name="rule">The rule.</param>
    public void Show(ReportingRule rule) =>
        SetProperty(ref _isIncluded, ShipTypes.All(t => rule.ShipTypes.Contains(t)), nameof(IsIncluded));
}

/// <summary>
/// One reporting line of a watch area in the Areas tab (mock B4): its name,
/// where it came from, who must report and when a report is overdue, which
/// Edit changes.
/// </summary>
internal sealed class WatchLineRowViewModel : ViewModelBase
{
    private const double DefaultMinimumLengthMetres = 50;

    private readonly string _areaId;
    private readonly WatchAreaState _state;
    private ReportingLine _line;
    private bool _isEditing;

    /// <summary>Creates the row.</summary>
    /// <param name="areaId">The line's area.</param>
    /// <param name="line">The line.</param>
    /// <param name="state">The watch areas, which the row's controls change.</param>
    /// <param name="actions">What the row's buttons do outside the panel.</param>
    public WatchLineRowViewModel(string areaId, ReportingLine line, WatchAreaState state, WatchPanelActions actions)
    {
        ArgumentNullException.ThrowIfNull(areaId);
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(actions);
        _areaId = areaId;
        _line = line;
        _state = state;
        ShipTypeGroups =
        [
            new(Strings.Watch_ShipTypes_Passenger, [.. Enumerable.Range(60, 10)], Include),
            new(Strings.Watch_ShipTypes_Cargo, [.. Enumerable.Range(70, 10)], Include),
            new(Strings.Watch_ShipTypes_Tanker, [.. Enumerable.Range(80, 10)], Include),
            // The second digit 1 to 4 is an IMO hazard or pollutant category.
            new(Strings.Watch_ShipTypes_Dangerous,
                [.. new[] { 20, 40, 60, 70, 80, 90 }.SelectMany(tens => Enumerable.Range(tens + 1, 4))], Include),
            new(Strings.Watch_ShipTypes_Towing, [31, 32, 52], Include),
            new(Strings.Watch_ShipTypes_Fishing, [30], Include),
        ];
        MoveCommand = new RelayCommand(() => actions.Editor.BeginEditLine(_areaId, Id), () => CanMove);
        RemoveCommand = new RelayCommand(() => _state.RemoveLine(_areaId, Id));
        ShowShipTypes();
    }

    /// <summary>The line's id.</summary>
    public string Id => _line.Id;

    /// <summary>Its name, which can be changed.</summary>
    public string Name
    {
        get => _line.Name;
        set
        {
            var name = value?.Trim();
            if (!string.IsNullOrEmpty(name) && name != _line.Name)
                _state.PutLine(_areaId, new ReportingLine(_line) { Name = name });
        }
    }

    /// <summary>"From a point · from 50 m · overdue after 5 min".</summary>
    public string Summary => VesselText.Join(
        WatchReportText.Source(_line),
        WatchReportText.Rule(_line.Rule),
        VesselText.Format(Strings.Watch_Line_OverdueAfterFormat, _line.OverdueAfter.TotalMinutes));

    /// <summary>Whether its settings show.</summary>
    public bool IsEditing
    {
        get => _isEditing;
        set => SetProperty(ref _isEditing, value);
    }

    /// <summary>Whether every vessel must report.</summary>
    public bool IsForAll
    {
        get => _line.Rule.IsAll;
        set
        {
            if (value != _line.Rule.IsAll)
                SetRule(value ? ReportingRule.All : new ReportingRule(Length.FromMetres(DefaultMinimumLengthMetres), []));
        }
    }

    /// <summary>Whether only some vessels must.</summary>
    public bool IsForSome => !IsForAll;

    /// <summary>The length from which vessels must report, in metres, or <see langword="null"/> when length doesn't count.</summary>
    public decimal? MinimumLengthMetres
    {
        get => _line.Rule.MinimumLength is { } length ? (decimal)length.TotalMetres : null;
        set
        {
            if (value != MinimumLengthMetres)
                SetRule(new ReportingRule(value is { } metres ? Length.FromMetres((double)metres) : null, _line.Rule.ShipTypes));
        }
    }

    /// <summary>The kinds of ship that must report whatever their length.</summary>
    public IReadOnlyList<WatchShipTypeGroup> ShipTypeGroups { get; }

    /// <summary>The time after which a report is overdue, in minutes.</summary>
    public decimal? OverdueAfterMinutes
    {
        get => (decimal)_line.OverdueAfter.TotalMinutes;
        set
        {
            // An emptied box keeps the last time.
            if (value is { } minutes && value != OverdueAfterMinutes)
                _state.PutLine(_areaId, new ReportingLine(_line) { OverdueAfter = TimeSpan.FromMinutes((double)minutes) });
        }
    }

    /// <summary>The shortest overdue time.</summary>
    public decimal MinOverdue => (decimal)WatchAreaSettings.MinOverdueMinutes;

    /// <summary>The longest overdue time.</summary>
    public decimal MaxOverdue => (decimal)WatchAreaSettings.MaxOverdueMinutes;

    /// <summary>The largest length.</summary>
    public decimal MaxLength => (decimal)WatchAreaSettings.MaxReportLengthMetres;

    /// <summary>Whether its points can be moved: not a charted line's.</summary>
    public bool CanMove => WatchAreaEditor.CanMove(_line);

    /// <summary>The settings button's accessible name: "Settings of RP 2 Gull Point".</summary>
    public string EditName => VesselText.Format(Strings.Label_Watch_LineSettingsFormat, Name);

    /// <summary>The Move on map button's accessible name.</summary>
    public string MoveName => VesselText.Format(Strings.Label_Watch_MoveLineFormat, Name);

    /// <summary>The remove button's accessible name.</summary>
    public string RemoveName => VesselText.Format(Strings.Label_Watch_RemoveLineFormat, Name);

    /// <summary>Moves its points on the map.</summary>
    public IRelayCommand MoveCommand { get; }

    /// <summary>Removes it from the area.</summary>
    public IRelayCommand RemoveCommand { get; }

    /// <summary>Shows the line as it is now, keeping the row and what has focus in it.</summary>
    /// <param name="line">The line.</param>
    public void Update(ReportingLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (ReferenceEquals(line, _line))
            return;
        _line = line;
        ShowShipTypes();
        OnPropertyChanged(string.Empty);
        MoveCommand.NotifyCanExecuteChanged();
    }

    private void Include(WatchShipTypeGroup group, bool include)
    {
        // Dangerous cargo overlaps the others: what another included group has stays.
        var kept = ShipTypeGroups.Where(g => g != group && g.IsIncluded).SelectMany(g => g.ShipTypes).ToHashSet();
        SetRule(new ReportingRule(
            _line.Rule.MinimumLength,
            include
                ? _line.Rule.ShipTypes.Union(group.ShipTypes)
                : _line.Rule.ShipTypes.Where(t => !group.ShipTypes.Contains(t) || kept.Contains(t))));
    }

    private void SetRule(ReportingRule rule) => _state.PutLine(_areaId, new ReportingLine(_line) { Rule = rule });

    private void ShowShipTypes()
    {
        foreach (var group in ShipTypeGroups)
            group.Show(_line.Rule);
    }
}
