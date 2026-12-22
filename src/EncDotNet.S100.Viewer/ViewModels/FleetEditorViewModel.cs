using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>One colour option in the fleet editor.</summary>
internal sealed class FleetColourOption(VesselMarkColour colour, string name, bool isSelected, Action<VesselMarkColour> select) : ViewModelBase
{
    private bool _isSelected = isSelected;

    /// <summary>The mark colour.</summary>
    public VesselMarkColour Colour { get; } = colour;

    /// <summary>The localized colour name.</summary>
    public string Name { get; } = name;

    /// <summary>Whether this colour is selected.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value) && value)
                select(Colour);
        }
    }
}

/// <summary>Creates a new managed fleet or edits an existing fleet's name, short label, and colour.</summary>
internal sealed class FleetEditorViewModel : ViewModelBase
{
    private readonly FleetState _fleets;
    private readonly string? _editingFleetId;
    private string _name;
    private string _shortLabel;
    private VesselMarkColour _colour;
    private string? _errorText;

    /// <summary>Creates the editor for a new fleet or an existing fleet.</summary>
    /// <param name="fleets">The fleet state.</param>
    /// <param name="existing">The fleet to edit, or <see langword="null"/> to create a new fleet.</param>
    public FleetEditorViewModel(FleetState fleets, FleetDefinition? existing = null)
    {
        ArgumentNullException.ThrowIfNull(fleets);
        _fleets = fleets;
        _editingFleetId = existing?.Id;
        Title = existing is null ? Strings.Fleet_Editor_NewTitle : Strings.Fleet_Editor_EditTitle;
        _name = existing?.Name ?? string.Empty;
        _shortLabel = existing?.ShortLabel ?? string.Empty;
        _colour = existing is not null ? FleetState.ColourOf(existing) : VesselMarkColour.Blue;

        Colours =
        [
            new(VesselMarkColour.Blue, Strings.Fleet_Colour_Blue, _colour == VesselMarkColour.Blue, SelectColour),
            new(VesselMarkColour.Teal, Strings.Fleet_Colour_Teal, _colour == VesselMarkColour.Teal, SelectColour),
            new(VesselMarkColour.Violet, Strings.Fleet_Colour_Violet, _colour == VesselMarkColour.Violet, SelectColour),
            new(VesselMarkColour.Olive, Strings.Fleet_Colour_Olive, _colour == VesselMarkColour.Olive, SelectColour),
            new(VesselMarkColour.Sky, Strings.Fleet_Colour_Sky, _colour == VesselMarkColour.Sky, SelectColour),
            new(VesselMarkColour.Slate, Strings.Fleet_Colour_Slate, _colour == VesselMarkColour.Slate, SelectColour),
        ];

        SaveCommand = new RelayCommand(Save);
        CancelCommand = new RelayCommand(() => Closed?.Invoke(this, null));
    }

    /// <summary>Raised when the editor closes; carries the saved fleet, or <see langword="null"/> on cancel.</summary>
    public event EventHandler<FleetDefinition?>? Closed;

    /// <summary>The flyout heading.</summary>
    public string Title { get; }

    /// <summary>The fleet's display name.</summary>
    public string Name
    {
        get => _name;
        set
        {
            if (SetProperty(ref _name, value ?? string.Empty))
                ErrorText = null;
        }
    }

    /// <summary>Optional short label for badges and map marks.</summary>
    public string ShortLabel
    {
        get => _shortLabel;
        set => SetProperty(ref _shortLabel, value ?? string.Empty);
    }

    /// <summary>Selected badge and ring colour.</summary>
    public VesselMarkColour Colour
    {
        get => _colour;
        set
        {
            if (!SetProperty(ref _colour, value))
                return;
            foreach (var option in Colours)
                option.IsSelected = option.Colour == value;
        }
    }

    /// <summary>Available fleet colours.</summary>
    public IReadOnlyList<FleetColourOption> Colours { get; }

    /// <summary>Validation error text, if any.</summary>
    public string? ErrorText
    {
        get => _errorText;
        private set => SetProperty(ref _errorText, value);
    }

    /// <summary>Saves the fleet and closes.</summary>
    public RelayCommand SaveCommand { get; }

    /// <summary>Closes without saving.</summary>
    public RelayCommand CancelCommand { get; }

    private void SelectColour(VesselMarkColour colour) => Colour = colour;

    private void Save()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            ErrorText = Strings.Fleet_Validation_NameRequired;
            return;
        }

        var fleet = _editingFleetId is null
            ? _fleets.CreateFleet(Name, ShortLabel, Colour)
            : _fleets.UpdateFleet(_editingFleetId, Name, ShortLabel, Colour);
        Closed?.Invoke(this, fleet);
    }
}
