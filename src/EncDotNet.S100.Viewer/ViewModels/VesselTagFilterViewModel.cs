using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>One choice of a <see cref="VesselTagFilterViewModel"/>: any tag, or one tag.</summary>
internal sealed class VesselTagFilterOption : ViewModelBase
{
    private bool _isChosen;

    /// <summary>Creates a choice.</summary>
    /// <param name="definition">The tag, or <see langword="null"/> for any.</param>
    /// <param name="choose">Chooses it.</param>
    public VesselTagFilterOption(VesselTagDefinition? definition, Action<VesselTagFilterOption> choose)
    {
        ArgumentNullException.ThrowIfNull(choose);
        Definition = definition;
        ChooseCommand = new RelayCommand(() => choose(this));
    }

    /// <summary>The tag, or <see langword="null"/> for any.</summary>
    public VesselTagDefinition? Definition { get; }

    /// <summary>The menu item's text.</summary>
    public string Name => Definition?.Name ?? Strings.VesselTag_Filter_Any;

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
/// Limits a list of vessels to those with one tag. The Vessels panel has one,
/// and the Watch panel can have its own: a list asks <see cref="Matches"/> and
/// listens to <see cref="Changed"/>.
/// </summary>
internal sealed class VesselTagFilterViewModel : ViewModelBase
{
    private readonly VesselTagState _state;
    private IReadOnlyList<VesselTagFilterOption> _options = [];
    private string? _chosenId;

    /// <summary>Creates the filter, letting every vessel through.</summary>
    /// <param name="state">The tags.</param>
    public VesselTagFilterViewModel(VesselTagState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _state = state;
        _state.Changed += (_, _) => Rebuild();
        Rebuild();
    }

    /// <summary>Raised when the choice changes, on the UI thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Any tag, then each tag in order of importance.</summary>
    public IReadOnlyList<VesselTagFilterOption> Options
    {
        get => _options;
        private set => SetProperty(ref _options, value);
    }

    /// <summary>The id of the tag vessels must carry, or <see langword="null"/> for any.</summary>
    public string? ChosenId
    {
        get => _chosenId;
        set
        {
            if (!SetProperty(ref _chosenId, value))
                return;
            foreach (var option in Options)
                option.IsChosen = option.Definition?.Id == value;
            OnPropertyChanged(nameof(IsActive));
            OnPropertyChanged(nameof(Text));
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Whether it hides any vessel.</summary>
    public bool IsActive => ChosenId is not null;

    /// <summary>"Tag: any", "Tag: Dangerous cargo".</summary>
    public string Text => string.Format(
        System.Globalization.CultureInfo.CurrentCulture,
        Strings.VesselTag_FilterFormat,
        ChosenId is { } id && _state.Current.Definition(id) is { } tag ? tag.Name : Strings.VesselTag_Filter_Any);

    /// <summary>Whether a vessel with these tags is let through.</summary>
    /// <param name="tags">The vessel's tags.</param>
    public bool Matches(IReadOnlyList<VesselTag> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        return ChosenId is not { } id || tags.Any(t => t.Definition.Id == id);
    }

    /// <summary>Lets every vessel through.</summary>
    public void Clear() => ChosenId = null;

    private void Rebuild()
    {
        // A custom tag can't go, but keep to what exists.
        if (ChosenId is { } id && _state.Current.Definition(id) is null)
            ChosenId = null;
        Options =
        [
            new VesselTagFilterOption(null, Choose) { IsChosen = ChosenId is null },
            .. _state.Current.Definitions.Select(d => new VesselTagFilterOption(d, Choose) { IsChosen = d.Id == ChosenId }),
        ];
        OnPropertyChanged(nameof(Text));
    }

    private void Choose(VesselTagFilterOption option) => ChosenId = option.Definition?.Id;
}
