using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.Tools;

namespace EncDotNet.S100.Viewer.ViewModels.Watch;

/// <summary>
/// One watch area in the Watch panel's Areas tab (mock B4): its name, where
/// it came from, its limits, its sectors with My sectors ticks, and Edit,
/// Draw a sector, Show on chart and Stop watching.
/// </summary>
internal sealed class WatchAreaRowViewModel : ViewModelBase
{
    private readonly WatchAreaState _state;
    private readonly WatchPanelActions _actions;
    private WatchAreaEntry _entry;
    private int? _warnings;

    /// <summary>Creates the row.</summary>
    /// <param name="entry">The area and its colour.</param>
    /// <param name="mySectors">The ticked sectors.</param>
    /// <param name="state">The watch areas, which the row's controls change.</param>
    /// <param name="actions">What the row's buttons do outside the panel.</param>
    public WatchAreaRowViewModel(WatchAreaEntry entry, WatchSectorSelection mySectors, WatchAreaState state, WatchPanelActions actions)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(actions);
        _entry = entry;
        _state = state;
        _actions = actions;
        Limits = new WatchLimitsChoice(entry.Area.Limits, limits =>
            _state.Put(new WatchArea(_entry.Area) { Limits = limits }, _entry.Colour));
        EditCommand = new RelayCommand(() => actions.Editor.BeginEditArea(Id), () => CanEdit);
        DrawSectorCommand = new RelayCommand(() => actions.Editor.BeginNewSector(Id));
        DrawLineCommand = new RelayCommand(() => actions.Editor.BeginNewLine(Id));
        FindLinesCommand = new RelayCommand(FindLines);
        ShowCommand = new RelayCommand(() => actions.ShowArea(_entry.Area));
        RemoveCommand = new RelayCommand(() => _state.Remove(Id));
        ShowWarningsCommand = new RelayCommand(() => actions.Warnings?.ShowInArea(Id));
        Update(entry, mySectors);
    }

    /// <summary>The area's id.</summary>
    public string Id => _entry.Area.Id;

    /// <summary>Its name.</summary>
    public string Name => _entry.Area.Name;

    /// <summary>Where it came from: "From the chart · VTS area in US4KS10M", or "Drawn".</summary>
    public string SourceText => _entry.Area.Source is { } source
        ? string.Format(CultureInfo.CurrentCulture, Strings.Watch_FromChartFormat, FeatureKind(source.FeatureType), source.DatasetId)
        : Strings.Watch_Drawn;

    /// <summary>Whether the navigational warnings in force here are counted, so the line shows.</summary>
    public bool AreWarningsCounted => _warnings is not null;

    /// <summary>Whether any navigational warning is in force here, so the line is a link.</summary>
    public bool HasWarningsInForce => _warnings > 0;

    /// <summary>Whether none is in force here, so the line is plain text.</summary>
    public bool HasNoWarningsInForce => _warnings == 0;

    /// <summary>"2 navigational warnings in force here", or "No navigational warnings in force here".</summary>
    public string WarningsText => _warnings switch
    {
        null or 0 => Strings.Watch_NoWarningsInArea,
        1 => Strings.Watch_OneWarningInArea,
        { } count => string.Format(CultureInfo.CurrentCulture, Strings.Watch_WarningsInAreaFormat, count),
    };

    /// <summary>The link's accessible name: "Show the navigational warnings in force in Kestrel Sound VTS".</summary>
    public string ShowWarningsName => string.Format(CultureInfo.CurrentCulture, Strings.Label_Watch_ShowWarningsFormat, Name);

    /// <summary>Opens Navigational warnings, filtered to this area.</summary>
    public IRelayCommand ShowWarningsCommand { get; }

    /// <summary>Counts the navigational warnings in force here again, at the warnings panel's time.</summary>
    public void RefreshWarnings()
    {
        var count = _actions.Warnings?.CountInForce(_entry.Area);
        if (count == _warnings)
            return;
        _warnings = count;
        OnPropertyChanged(nameof(AreWarningsCounted));
        OnPropertyChanged(nameof(HasWarningsInForce));
        OnPropertyChanged(nameof(HasNoWarningsInForce));
        OnPropertyChanged(nameof(WarningsText));
    }

    /// <summary>Its colour, as the panel shows it.</summary>
    public IBrush ColourBrush => Brush(_entry.Colour);

    /// <summary>Its colour.</summary>
    public WatchAreaColour Colour => _entry.Colour;

    /// <summary>Its limits.</summary>
    public WatchLimitsChoice Limits { get; }

    /// <summary>Its sectors.</summary>
    public ObservableCollection<WatchSectorRowViewModel> Sectors { get; } = [];

    /// <summary>Whether it has sectors.</summary>
    public bool HasSectors => Sectors.Count > 0;

    /// <summary>What having no sector means: the whole area is the operator's.</summary>
    public string NoSectorsText => Strings.Watch_NoSectors;

    /// <summary>Its reporting lines.</summary>
    public ObservableCollection<WatchLineRowViewModel> Lines { get; } = [];

    /// <summary>Whether it has reporting lines.</summary>
    public bool HasLines => Lines.Count > 0;

    /// <summary>What the last look for calling-in points found, or <see langword="null"/>.</summary>
    public string? FindLinesResult { get; private set; }

    /// <summary>Whether it can be reshaped: one with several surfaces can't.</summary>
    public bool CanEdit => _entry.Area.Surfaces.Count == 1;

    /// <summary>Reshapes the area, and opens its name, colour and limits.</summary>
    public IRelayCommand EditCommand { get; }

    /// <summary>Draws a sector inside it.</summary>
    public IRelayCommand DrawSectorCommand { get; }

    /// <summary>Draws a reporting line.</summary>
    public IRelayCommand DrawLineCommand { get; }

    /// <summary>Adds the reporting lines of the loaded charts' calling-in points in it.</summary>
    public IRelayCommand FindLinesCommand { get; }

    /// <summary>The Find on charts button's accessible name.</summary>
    public string FindLinesName => string.Format(CultureInfo.CurrentCulture, Strings.Label_Watch_FindLinesFormat, Name);

    /// <summary>The Draw a line button's accessible name.</summary>
    public string DrawLineName => string.Format(CultureInfo.CurrentCulture, Strings.Label_Watch_DrawLineFormat, Name);

    /// <summary>Shows the whole area on the map.</summary>
    public IRelayCommand ShowCommand { get; }

    /// <summary>Stops watching it.</summary>
    public IRelayCommand RemoveCommand { get; }

    /// <summary>The Edit button's accessible name: "Edit Kestrel Sound VTS".</summary>
    public string EditName => string.Format(CultureInfo.CurrentCulture, Strings.Watch_EditAreaNameFormat, Name);

    /// <summary>The Stop watching button's accessible name.</summary>
    public string RemoveName => string.Format(CultureInfo.CurrentCulture, Strings.Watch_RemoveAreaNameFormat, Name);

    /// <summary>The Show on chart button's accessible name.</summary>
    public string ShowName => string.Format(CultureInfo.CurrentCulture, Strings.Watch_ShowAreaNameFormat, Name);

    /// <summary>The limits list's accessible name.</summary>
    public string LimitsName => string.Format(CultureInfo.CurrentCulture, Strings.Watch_LimitsNameFormat, Name);

    /// <summary>Shows the area as it is now, keeping the row (and what has focus in it).</summary>
    /// <param name="entry">The area and its colour.</param>
    /// <param name="mySectors">The ticked sectors.</param>
    public void Update(WatchAreaEntry entry, WatchSectorSelection mySectors)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(mySectors);
        _entry = entry;
        Limits.Show(entry.Area.Limits);
        RefreshWarnings();
        OnPropertyChanged(nameof(ShowWarningsName));

        var area = entry.Area;
        var anyTicked = mySectors.HasTicksIn(area);
        if (Sectors.Select(s => s.Id).SequenceEqual(area.Sectors.Select(s => s.Id)))
        {
            for (var i = 0; i < area.Sectors.Count; i++)
                Sectors[i].Update(area.Sectors[i], mySectors.IsTicked(area, area.Sectors[i]), anyTicked);
        }
        else
        {
            Sectors.Clear();
            foreach (var sector in area.Sectors)
                Sectors.Add(new WatchSectorRowViewModel(area, sector, mySectors.IsTicked(area, sector), anyTicked, _state));
        }

        var lines = Lines.ToDictionary(l => l.Id, StringComparer.Ordinal);
        WatchVessels.Arrange(Lines, [.. area.ReportingLines.Select(line =>
        {
            if (!lines.TryGetValue(line.Id, out var row))
                return new WatchLineRowViewModel(area.Id, line, _state, _actions);
            row.Update(line);
            return row;
        })]);

        OnPropertyChanged(nameof(HasLines));
        OnPropertyChanged(nameof(FindLinesName));
        OnPropertyChanged(nameof(DrawLineName));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(SourceText));
        OnPropertyChanged(nameof(ColourBrush));
        OnPropertyChanged(nameof(Colour));
        OnPropertyChanged(nameof(HasSectors));
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(EditName));
        OnPropertyChanged(nameof(RemoveName));
        OnPropertyChanged(nameof(ShowName));
        OnPropertyChanged(nameof(LimitsName));
        EditCommand.NotifyCanExecuteChanged();
    }

    private void FindLines()
    {
        var before = _entry.Area.ReportingLines.Count;
        var area = _actions.AddChartLines(_entry.Area);
        var added = area.ReportingLines.Count - before;
        FindLinesResult = added == 0 ? Strings.Watch_FindLines_None
            : added == 1 ? Strings.Watch_FindLines_One
            : string.Format(CultureInfo.CurrentCulture, Strings.Watch_FindLines_AddedFormat, added);
        OnPropertyChanged(nameof(FindLinesResult));
        if (added > 0)
            _state.Put(area, _entry.Colour);
    }

    /// <summary>A colour as the panels show it, for the current theme.</summary>
    /// <param name="colour">The colour.</param>
    public static IBrush Brush(WatchAreaColour colour)
    {
        var dark = Avalonia.Application.Current?.ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
        var c = WatchAreaColours.ForChrome(colour, dark);
        return new SolidColorBrush(Color.FromRgb(c.Red, c.Green, c.Blue));
    }

    private static string FeatureKind(string featureType) => featureType switch
    {
        "VesselTrafficServiceArea" => Strings.Watch_Kind_Vts,
        "ShipReportingService" => Strings.Watch_Kind_ShipReporting,
        "AnchorageArea" => Strings.Watch_Kind_Anchorage,
        _ => featureType,
    };
}

/// <summary>One sector of a watch area, with its My sectors tick.</summary>
internal sealed class WatchSectorRowViewModel : ViewModelBase
{
    private readonly WatchArea _area;
    private readonly WatchAreaState _state;
    private WatchSector _sector;
    private bool _isMine;
    private bool _anyTicked;

    /// <summary>Creates the row.</summary>
    /// <param name="area">Its area.</param>
    /// <param name="sector">The sector.</param>
    /// <param name="isMine">Whether it's ticked.</param>
    /// <param name="anyTicked">Whether any sector of the area is ticked.</param>
    /// <param name="state">The watch areas, which the tick changes.</param>
    public WatchSectorRowViewModel(WatchArea area, WatchSector sector, bool isMine, bool anyTicked, WatchAreaState state)
    {
        _area = area;
        _sector = sector;
        _isMine = isMine;
        _anyTicked = anyTicked;
        _state = state;
        RemoveCommand = new RelayCommand(Remove);
    }

    /// <summary>The sector's id.</summary>
    public string Id => _sector.Id;

    /// <summary>Its name.</summary>
    public string Name => _sector.Name;

    /// <summary>Whether the operator covers it (My sectors).</summary>
    public bool IsMine
    {
        get => _isMine;
        set
        {
            if (_isMine == value)
                return;
            _isMine = value;
            OnPropertyChanged();
            _state.SetMine(new WatchSectorKey(_area.Id, _sector.Id), value);
        }
    }

    /// <summary>Whether its items count: ticked, or no sector of the area is.</summary>
    public bool Counts => _isMine || !_anyTicked;

    /// <summary>The name's opacity: a sector not counted is shown faded, as on the map.</summary>
    public double CountsOpacity => Counts ? 1.0 : 0.6;

    /// <summary>"Counted and alerted", or "Shown in grey, not counted".</summary>
    public string StatusText => Counts ? Strings.Watch_SectorCounted : Strings.Watch_SectorNotCounted;

    /// <summary>The remove button's accessible name.</summary>
    public string RemoveName => string.Format(CultureInfo.CurrentCulture, Strings.Watch_RemoveSectorNameFormat, Name);

    /// <summary>Removes the sector from its area.</summary>
    public IRelayCommand RemoveCommand { get; }

    /// <summary>Shows the sector as it is now.</summary>
    /// <param name="sector">The sector.</param>
    /// <param name="isMine">Whether it's ticked.</param>
    /// <param name="anyTicked">Whether any sector of the area is ticked.</param>
    public void Update(WatchSector sector, bool isMine, bool anyTicked)
    {
        _sector = sector;
        _isMine = isMine;
        _anyTicked = anyTicked;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(IsMine));
        OnPropertyChanged(nameof(Counts));
        OnPropertyChanged(nameof(CountsOpacity));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(RemoveName));
    }

    private void Remove()
    {
        if (_state.Current.Find(_area.Id) is not { } entry)
            return;
        var area = entry.Area;
        _state.Put(new WatchArea(area) { Sectors = [.. area.Sectors.Where(s => s.Id != _sector.Id)] }, entry.Colour);
    }
}
