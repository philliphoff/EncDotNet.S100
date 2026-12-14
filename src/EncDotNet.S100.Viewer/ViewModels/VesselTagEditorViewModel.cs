using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>A tag's check box in the Tags and note editor.</summary>
/// <param name="definition">The tag.</param>
/// <param name="automaticSource">Why AIS gives it, or <see langword="null"/> when it doesn't.</param>
/// <param name="isChecked">Whether the vessel carries it.</param>
internal sealed class VesselTagOption(VesselTagDefinition definition, string? automaticSource, bool isChecked) : ViewModelBase
{
    private bool _isChecked = isChecked;

    /// <summary>The tag.</summary>
    public VesselTagDefinition Definition { get; } = definition;

    /// <summary>Its name.</summary>
    public string Name => Definition.Name;

    /// <summary>Its colour.</summary>
    public VesselMarkColour Colour => Definition.Colour;

    /// <summary>"automatic · type 81" when AIS gives it; unchecking turns it off for this vessel.</summary>
    public string? AutomaticSource { get; } = automaticSource;

    /// <summary>Whether AIS gives it.</summary>
    public bool IsAutomatic => AutomaticSource is not null;

    /// <summary>Whether the vessel carries it.</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set => SetProperty(ref _isChecked, value);
    }
}

/// <summary>
/// Tags and note (shore watch design C2): the tags of one vessel, automatic
/// ones included, its note and when they're forgotten. Nothing changes until
/// <see cref="SaveCommand"/>.
/// </summary>
internal sealed class VesselTagEditorViewModel : ViewModelBase
{
    private readonly VesselTagState _state;
    private readonly uint _mmsi;
    private string _newTagName = string.Empty;
    private string _note;
    private VesselTagExpiry _expiry;

    /// <summary>Opens the editor on a vessel's tags as they are now.</summary>
    /// <param name="state">The tags.</param>
    /// <param name="mmsi">The vessel.</param>
    /// <param name="name">Its name, for the title.</param>
    /// <param name="facts">What AIS says about it, for the automatic tags.</param>
    public VesselTagEditorViewModel(VesselTagState state, uint mmsi, string name, VesselTagFacts facts)
    {
        ArgumentNullException.ThrowIfNull(state);
        _state = state;
        _mmsi = mmsi;
        Title = string.Format(CultureInfo.CurrentCulture, Strings.VesselTag_EditorTitleFormat, name);

        var snapshot = state.Current;
        var entry = state.Entry(mmsi);
        var automatic = snapshot.Automatic(facts).ToDictionary(t => t.Definition.Id, t => t.AutomaticSource, StringComparer.Ordinal);
        var given = entry?.Tags.ToHashSet(StringComparer.Ordinal) ?? [];
        var off = entry?.AutomaticOff.ToHashSet(StringComparer.Ordinal) ?? [];
        foreach (var definition in snapshot.Definitions)
        {
            var source = automatic.GetValueOrDefault(definition.Id);
            var isChecked = given.Contains(definition.Id) || (source is not null && !off.Contains(definition.Id));
            Options.Add(new VesselTagOption(definition, source, isChecked));
        }

        _note = entry?.Note ?? string.Empty;
        _expiry = entry?.Expiry ?? VesselTagExpiry.EndOfShift;
        AddTagCommand = new RelayCommand(AddTag, () => !string.IsNullOrWhiteSpace(NewTagName));
        SaveCommand = new RelayCommand(Save);
        CancelCommand = new RelayCommand(() => Closed?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>Raised when the editor is done, saved or not.</summary>
    public event EventHandler? Closed;

    /// <summary>"Tags and note · NORDIC STAR".</summary>
    public string Title { get; }

    /// <summary>Every tag, in order of importance, checked when the vessel carries it.</summary>
    public ObservableCollection<VesselTagOption> Options { get; } = [];

    /// <summary>The name of a tag to make.</summary>
    public string NewTagName
    {
        get => _newTagName;
        set
        {
            if (SetProperty(ref _newTagName, value ?? string.Empty))
                AddTagCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>The note.</summary>
    public string Note
    {
        get => _note;
        set => SetProperty(ref _note, value ?? string.Empty);
    }

    /// <summary>When the tags and note are forgotten.</summary>
    public VesselTagExpiry Expiry
    {
        get => _expiry;
        set
        {
            if (!SetProperty(ref _expiry, value))
                return;
            OnPropertyChanged(nameof(IsEndOfShift));
            OnPropertyChanged(nameof(IsTwelveHours));
            OnPropertyChanged(nameof(IsNever));
        }
    }

    /// <summary>Whether they're forgotten at the end of the shift.</summary>
    public bool IsEndOfShift
    {
        get => Expiry == VesselTagExpiry.EndOfShift;
        set => Choose(value, VesselTagExpiry.EndOfShift);
    }

    /// <summary>Whether they're forgotten after twelve hours.</summary>
    public bool IsTwelveHours
    {
        get => Expiry == VesselTagExpiry.TwelveHours;
        set => Choose(value, VesselTagExpiry.TwelveHours);
    }

    /// <summary>Whether they're kept.</summary>
    public bool IsNever
    {
        get => Expiry == VesselTagExpiry.Never;
        set => Choose(value, VesselTagExpiry.Never);
    }

    /// <summary>Makes a tag of <see cref="NewTagName"/> and checks it.</summary>
    public RelayCommand AddTagCommand { get; }

    /// <summary>Saves the tags and note and closes.</summary>
    public RelayCommand SaveCommand { get; }

    /// <summary>Closes without saving.</summary>
    public RelayCommand CancelCommand { get; }

    private void AddTag()
    {
        if (string.IsNullOrWhiteSpace(NewTagName))
            return;

        // Making a tag saves it at once, but no vessel carries it until Save.
        var definition = _state.AddCustomTag(NewTagName);
        if (Options.FirstOrDefault(o => o.Definition.Id == definition.Id) is { } existing)
            existing.IsChecked = true;
        else
            Options.Add(new VesselTagOption(definition, null, isChecked: true));
        NewTagName = string.Empty;
    }

    private void Save()
    {
        _state.SetVessel(
            _mmsi,
            Options.Where(o => o.IsChecked && !o.IsAutomatic).Select(o => o.Definition.Id),
            Options.Where(o => !o.IsChecked && o.IsAutomatic).Select(o => o.Definition.Id),
            Note,
            Expiry);
        Closed?.Invoke(this, EventArgs.Empty);
    }

    private void Choose(bool isChosen, VesselTagExpiry expiry)
    {
        if (isChosen)
            Expiry = expiry;
    }
}
