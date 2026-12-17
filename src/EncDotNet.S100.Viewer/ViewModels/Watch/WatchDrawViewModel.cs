using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.ViewModels.Watch;

/// <summary>A colour to choose for a watch area in the drawing popover.</summary>
internal sealed class WatchColourOption : ViewModelBase
{
    private bool _isSelected;

    /// <summary>Creates the option.</summary>
    /// <param name="colour">The colour.</param>
    /// <param name="choose">Chooses it.</param>
    public WatchColourOption(WatchAreaColour colour, Action<WatchAreaColour> choose)
    {
        Colour = colour;
        ChooseCommand = new RelayCommand(() => choose(colour));
    }

    /// <summary>The colour.</summary>
    public WatchAreaColour Colour { get; }

    /// <summary>The colour as the panels show it.</summary>
    public IBrush Brush => WatchAreaRowViewModel.Brush(Colour);

    /// <summary>Its name: "Indigo".</summary>
    public string Name => Colour switch
    {
        WatchAreaColour.Magenta => Strings.Watch_Colour_Magenta,
        WatchAreaColour.Brown => Strings.Watch_Colour_Brown,
        WatchAreaColour.Rose => Strings.Watch_Colour_Rose,
        _ => Strings.Watch_Colour_Indigo,
    };

    /// <summary>Whether it's the area's colour.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>Chooses the colour.</summary>
    public IRelayCommand ChooseCommand { get; }
}

/// <summary>
/// The Done / Cancel strip over the map while a watch area or sector is drawn
/// (mocks A4, A5), and its popover with the area's name, colour and limits.
/// </summary>
internal sealed class WatchDrawViewModel : ViewModelBase
{
    private readonly WatchAreaEditor _editor;
    private WatchLimitsChoice? _limits;

    /// <summary>Creates the strip over an editor.</summary>
    /// <param name="editor">The drawing.</param>
    public WatchDrawViewModel(WatchAreaEditor editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        _editor = editor;
        Colours = [.. Enum.GetValues<WatchAreaColour>().Select(c => new WatchColourOption(c, _editor.SetColour))];
        DoneCommand = new RelayCommand(() => _editor.Finish(), () => _editor.CanFinish);
        CancelCommand = new RelayCommand(_editor.Cancel);
        _editor.Changed += (_, _) => Refresh();
        Refresh();
    }

    /// <summary>Whether a drawing is open: the strip shows.</summary>
    public bool IsActive => _editor.IsActive;

    /// <summary>Whether the popover shows: an area's name, colour and limits (not a sector's).</summary>
    public bool ShowsDetails => _editor.IsArea;

    /// <summary>Whether a sector's name shows instead.</summary>
    public bool ShowsSectorName => _editor.Mode == WatchDrawMode.NewSector;

    /// <summary>"Draw watch area", "Edit Kestrel inner", "Draw a sector" or "Draw a reporting line".</summary>
    public string Title => _editor.Mode switch
    {
        WatchDrawMode.EditArea or WatchDrawMode.EditLine => string.Format(CultureInfo.CurrentCulture, Strings.Watch_Draw_EditTitleFormat, _editor.Name),
        WatchDrawMode.NewSector => Strings.Watch_Draw_SectorTitle,
        WatchDrawMode.NewLine => Strings.Watch_Draw_LineTitle,
        _ => Strings.Watch_Draw_NewTitle,
    };

    /// <summary>What to do next.</summary>
    public string Hint => _editor.Mode switch
    {
        WatchDrawMode.EditArea => Strings.Watch_Draw_EditHint,
        WatchDrawMode.NewLine => Strings.Watch_Draw_LineHint,
        WatchDrawMode.EditLine => Strings.Watch_Draw_EditLineHint,
        _ => Strings.Watch_Draw_NewHint,
    };

    /// <summary>What Done does, and from how many points.</summary>
    public string DoneTooltip => _editor.IsLine ? Strings.Tooltip_Watch_DrawLineDone : Strings.Tooltip_Watch_DrawDone;

    /// <summary>The name.</summary>
    public string Name
    {
        get => _editor.Name;
        set => _editor.SetName(value ?? string.Empty);
    }

    /// <summary>The colours to choose from.</summary>
    public IReadOnlyList<WatchColourOption> Colours { get; }

    /// <summary>The limits, while an area is drawn.</summary>
    public WatchLimitsChoice? Limits => _limits;

    /// <summary>Why the limits are what they are, when they came from what the area overlaps.</summary>
    public string? LimitsHint => _editor.LimitsSuggested
        ? string.Format(CultureInfo.CurrentCulture, Strings.Watch_LimitsSuggestedFormat, WatchLimitsOption.Of(_editor.Limits.Preset).Label)
        : null;

    /// <summary>Whether <see cref="LimitsHint"/> shows.</summary>
    public bool HasLimitsHint => LimitsHint is not null;

    /// <summary>Done: puts the area in the watch. Enabled from three corners, or two points of a line.</summary>
    public IRelayCommand DoneCommand { get; }

    /// <summary>Cancel: closes the drawing and changes nothing.</summary>
    public IRelayCommand CancelCommand { get; }

    private void Refresh()
    {
        foreach (var option in Colours)
            option.IsSelected = option.Colour == _editor.Colour;
        if (!_editor.IsArea)
        {
            _limits = null;
        }
        else if (_limits is null)
        {
            _limits = new WatchLimitsChoice(_editor.Limits, _editor.SetLimits);
        }
        else
        {
            _limits.Show(_editor.Limits);
        }

        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(ShowsDetails));
        OnPropertyChanged(nameof(ShowsSectorName));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Hint));
        OnPropertyChanged(nameof(DoneTooltip));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Limits));
        OnPropertyChanged(nameof(LimitsHint));
        OnPropertyChanged(nameof(HasLimitsHint));
        DoneCommand.NotifyCanExecuteChanged();
    }
}
