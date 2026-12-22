using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>One choice of a <see cref="VesselTagFilterViewModel"/>: any vessel, one tag, or one fleet.</summary>
internal sealed class VesselTagFilterOption : ViewModelBase
{
    private bool _isChosen;

    /// <summary>Creates an "any" or tag filter choice.</summary>
    /// <param name="definition">The tag, or <see langword="null"/> for any.</param>
    /// <param name="choose">Chooses it.</param>
    public VesselTagFilterOption(VesselTagDefinition? definition, Action<VesselTagFilterOption> choose)
    {
        ArgumentNullException.ThrowIfNull(choose);
        Definition = definition;
        ChooseCommand = new RelayCommand(() => choose(this));
    }

    /// <summary>Creates a managed-fleet filter choice.</summary>
    /// <param name="fleet">The fleet to filter by.</param>
    /// <param name="choose">Chooses it.</param>
    public VesselTagFilterOption(FleetDefinition fleet, Action<VesselTagFilterOption> choose)
    {
        ArgumentNullException.ThrowIfNull(fleet);
        ArgumentNullException.ThrowIfNull(choose);
        FleetId = fleet.Id;
        FleetName = fleet.Name;
        ChooseCommand = new RelayCommand(() => choose(this));
    }

    /// <summary>The tag, or <see langword="null"/> for any or a fleet option.</summary>
    public VesselTagDefinition? Definition { get; }

    /// <summary>The fleet id, or <see langword="null"/> for any or a tag option.</summary>
    public string? FleetId { get; }

    /// <summary>The fleet display name, when <see cref="IsFleet"/> is <see langword="true"/>.</summary>
    public string? FleetName { get; }

    /// <summary>Whether this option filters by a managed fleet.</summary>
    public bool IsFleet => FleetId is not null;

    /// <summary>The menu item's text.</summary>
    public string Name => Definition?.Name ?? FleetName ?? Strings.VesselTag_Filter_Any;

    /// <summary>Whether it's the choice in use.</summary>
    public bool IsChosen
    {
        get => _isChosen;
        set => SetProperty(ref _isChosen, value);
    }

    /// <summary>Makes it the choice in use.</summary>
    public RelayCommand ChooseCommand { get; }
}

/// <summary>
/// Limits a list of vessels to those with one tag or belonging to one managed
/// fleet. The Vessels panel has one, and the Watch panel can have its own: a
/// list asks <see cref="Matches(IReadOnlyList{VesselTag})"/> or
/// <see cref="Matches(IReadOnlyList{VesselTag}, IReadOnlyList{string})"/> and
/// listens to <see cref="Changed"/>.
/// </summary>
internal sealed class VesselTagFilterViewModel : ViewModelBase
{
    private readonly VesselTagState _state;
    private readonly FleetState? _fleets;
    private readonly Action<Action>? _dispatch;
    private IReadOnlyList<VesselTagFilterOption> _options = [];
    private string? _chosenId;
    private string? _chosenFleetId;

    /// <summary>Creates the filter, letting every vessel through.</summary>
    /// <param name="state">The tags.</param>
    /// <param name="fleets">Optional managed fleets to append after tags.</param>
    /// <param name="dispatch">Optional UI thread dispatcher for background fleet updates.</param>
    public VesselTagFilterViewModel(VesselTagState state, FleetState? fleets = null, Action<Action>? dispatch = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        _state = state;
        _fleets = fleets;
        _dispatch = dispatch;
        _state.Changed += (_, _) => DispatchRebuild();
        if (_fleets is not null)
            _fleets.Changed += (_, _) => DispatchRebuild();
        Rebuild();
    }

    private void DispatchRebuild()
    {
        if (_dispatch is { } dispatch)
            dispatch(Rebuild);
        else
            Rebuild();
    }

    /// <summary>Raised when the choice changes, on the UI thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Any tag, then each tag in order of importance, then each managed fleet.</summary>
    public IReadOnlyList<VesselTagFilterOption> Options
    {
        get => _options;
        private set => SetProperty(ref _options, value);
    }

    /// <summary>The id of the tag vessels must carry, or <see langword="null"/> when not filtering by a tag.</summary>
    public string? ChosenId
    {
        get => _chosenId;
        set
        {
            if (value == _chosenId && (value is null || _chosenFleetId is null))
                return;
            _chosenId = value;
            if (value is not null && _chosenFleetId is not null)
            {
                _chosenFleetId = null;
                OnPropertyChanged(nameof(ChosenFleetId));
            }

            OnPropertyChanged();
            SyncChosenFlags();
        }
    }

    /// <summary>The id of the managed fleet vessels must belong to, or <see langword="null"/> when not filtering by a fleet.</summary>
    public string? ChosenFleetId
    {
        get => _chosenFleetId;
        set
        {
            if (value == _chosenFleetId && (value is null || _chosenId is null))
                return;
            _chosenFleetId = value;
            if (value is not null && _chosenId is not null)
            {
                _chosenId = null;
                OnPropertyChanged(nameof(ChosenId));
            }

            OnPropertyChanged();
            SyncChosenFlags();
        }
    }

    /// <summary>Whether it hides any vessel.</summary>
    public bool IsActive => ChosenId is not null || ChosenFleetId is not null;

    /// <summary>"Tag: any", "Tag: Dangerous cargo", or "Fleet: Pacific Tankers".</summary>
    public string Text
    {
        get
        {
            if (ChosenFleetId is { } fleetId
                && _fleets?.Monitor.GetFleet(fleetId) is { } fleet)
            {
                return string.Format(CultureInfo.CurrentCulture, Strings.Fleet_TagFilterFormat, fleet.Name);
            }

            return string.Format(
                CultureInfo.CurrentCulture,
                Strings.VesselTag_FilterFormat,
                ChosenId is { } id && _state.Current.Definition(id) is { } tag ? tag.Name : Strings.VesselTag_Filter_Any);
        }
    }

    /// <summary>Whether a vessel with these tags is let through.</summary>
    /// <param name="tags">The vessel's tags.</param>
    public bool Matches(IReadOnlyList<VesselTag> tags) => Matches(tags, []);

    /// <summary>Whether a vessel with these tags and fleet memberships is let through.</summary>
    /// <param name="tags">The vessel's operational tags.</param>
    /// <param name="fleetIds">The ids of the managed fleets the vessel belongs to.</param>
    public bool Matches(IReadOnlyList<VesselTag> tags, IReadOnlyList<string> fleetIds)
    {
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(fleetIds);
        if (ChosenFleetId is { } fleetId)
            return fleetIds.Contains(fleetId, StringComparer.Ordinal);
        return ChosenId is not { } id || tags.Any(t => t.Definition.Id == id);
    }

    /// <summary>Lets every vessel through.</summary>
    public void Clear()
    {
        if (!IsActive)
            return;
        _chosenId = null;
        _chosenFleetId = null;
        OnPropertyChanged(nameof(ChosenId));
        OnPropertyChanged(nameof(ChosenFleetId));
        SyncChosenFlags();
    }

    private void SyncChosenFlags()
    {
        foreach (var option in Options)
        {
            option.IsChosen = option.IsFleet
                ? option.FleetId == _chosenFleetId
                : option.Definition is null
                    ? _chosenId is null && _chosenFleetId is null
                    : option.Definition.Id == _chosenId;
        }

        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(Text));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Rebuild()
    {
        var selectionReset = false;
        if (_chosenId is { } id && _state.Current.Definition(id) is null)
        {
            _chosenId = null;
            OnPropertyChanged(nameof(ChosenId));
            selectionReset = true;
        }

        if (_chosenFleetId is { } fleetId && _fleets?.Monitor.GetFleet(fleetId) is null)
        {
            _chosenFleetId = null;
            OnPropertyChanged(nameof(ChosenFleetId));
            selectionReset = true;
        }

        var options = new List<VesselTagFilterOption>
        {
            new(definition: null, Choose) { IsChosen = _chosenId is null && _chosenFleetId is null },
        };

        foreach (var definition in _state.Current.Definitions)
        {
            options.Add(new VesselTagFilterOption(definition, Choose) { IsChosen = definition.Id == _chosenId });
        }

        if (_fleets is not null)
        {
            foreach (var fleet in _fleets.Fleets)
            {
                options.Add(new VesselTagFilterOption(fleet, Choose) { IsChosen = fleet.Id == _chosenFleetId });
            }
        }

        Options = options;
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(Text));
        if (selectionReset)
            Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Choose(VesselTagFilterOption option)
    {
        if (option.IsFleet)
            ChosenFleetId = option.FleetId;
        else if (option.Definition is { } def)
            ChosenId = def.Id;
        else
            Clear();
    }
}
