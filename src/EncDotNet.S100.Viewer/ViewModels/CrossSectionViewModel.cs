using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.CrossSections;
using EncDotNet.S100.Viewer.Services.Depth;
using EncDotNet.S100.Viewer.Tools;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The Cross section tab (cross-section design note D4–D10, D16–D20): the
/// navigable width and the depth it's measured against, the plot, what isn't
/// known in words, and the line's ends.
/// </summary>
internal sealed class CrossSectionViewModel : ViewModelBase
{
    /// <summary>How many other stretches are listed before "and n more".</summary>
    private const int MaxOthers = 4;

    /// <summary>How many datasets the source line names before "and n more".</summary>
    private const int MaxNamedDatasets = 2;

    /// <summary>A water level that varies by less than this along the line reads as one value.</summary>
    private const double LevelSpreadMetres = 0.1;

    private readonly CrossSectionState _state;
    private readonly CrossSectionService _service;
    private readonly IMarinerSettingsProvider? _mariner;
    private readonly ITimeFormatProvider? _timeFormat;
    private readonly HashSet<Field> _editing = [];
    private readonly Dictionary<Field, string> _shown = [];
    private readonly Dictionary<Field, string> _texts = [];
    private readonly Dictionary<Field, string?> _errors = [];

    public CrossSectionViewModel(
        CrossSectionService service,
        CrossSectionChartViewModel chart,
        IMarinerSettingsProvider? mariner,
        ITimeFormatProvider? timeFormat)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(chart);
        Chart = chart;
        _service = service;
        _state = service.State;
        _mariner = mariner;
        _timeFormat = timeFormat;
        Tide = new CrossSectionTideViewModel(service, mariner, timeFormat);
        SwapCommand = new RelayCommand(() => _state.Swap(LengthMetres), () => _state.Phase == CrossSectionState.CrossSectionPhase.Placed);
        CloseCommand = new RelayCommand(_state.Close);
        ResetCommand = new RelayCommand(Reset);
        GoToDataCommand = new RelayCommand(_service.GoToNearestData);

        _service.Changed += (_, _) => Refresh();
        _state.Changed += (_, _) => Refresh();
        _state.CursorChanged += (_, _) => RefreshReadout();
        _service.OverDay.Changed += (_, _) => Refresh();
        Refresh();
    }

    /// <summary>The tab's text fields.</summary>
    public enum Field
    {
        A,
        B,
        Draft,
        Squat,
        Ukc,
        Needed,
        NeededWidth,
    }

    /// <summary>The tide curve, the width over the day and the needed width's times (D11, D13).</summary>
    public CrossSectionTideViewModel Tide { get; }

    /// <summary>How the chart differs from the section, and which map it's for (D3, D14, D15).</summary>
    public CrossSectionChartViewModel Chart { get; }

    // ── The width (D7) ──────────────────────────────────────────────

    /// <summary>Whether there's a finished section to show.</summary>
    public bool HasSection { get; private set; }

    /// <summary>What to show instead of a plot: the work, or why there's none.</summary>
    public string? EmptyText { get; private set; }

    /// <summary>Dims the tab while it shows an earlier line or earlier data.</summary>
    public double ContentOpacity { get; private set; } = 1;

    /// <summary>The headline width.</summary>
    public string WidthText { get; private set; } = Strings.CrossSection_WidthUnknown;

    /// <summary>The headline with its label, for assistive technology.</summary>
    public string WidthAccessibleName { get; private set; } = string.Empty;

    /// <summary>Whether any of the line is deep enough.</summary>
    public bool IsNavigable { get; private set; }

    /// <summary>Whether none of it is.</summary>
    public bool IsTooShallow { get; private set; }

    /// <summary>What the width leaves out (D7, D9, D10).</summary>
    public string WidthTooltip { get; private set; } = string.Empty;

    /// <summary>The needed depth the width is measured against (D8), always shown.</summary>
    public string NeedText { get; private set; } = string.Empty;

    /// <summary>What the needed depth is made of.</summary>
    public string? NeedDetail { get; private set; }

    /// <summary>Where the needed depth comes from.</summary>
    public string? NeedSource { get; private set; }

    /// <summary>The other stretches, one line each, never added up.</summary>
    public IReadOnlyList<string> Others { get; private set; } = [];

    /// <summary>What's missing or weak, in words (D16–D20).</summary>
    public IReadOnlyList<string> Notes { get; private set; } = [];

    /// <summary>Whether the width rests on tide predictions (D20).</summary>
    public bool IsPredicted { get; private set; }

    /// <summary>The button to the nearest time with data (D19), or <c>null</c>.</summary>
    public string? GoToDataText { get; private set; }

    // ── The plot (D5, D6) ───────────────────────────────────────────

    /// <summary>What to draw, or <c>null</c>.</summary>
    public CrossSectionPlot? Plot { get; private set; }

    /// <summary>The marked point's distance from A in metres, or <c>null</c>.</summary>
    public double? Cursor => _state.Cursor;

    /// <summary>The depth at the marked point, or at the deepest one.</summary>
    public string Readout { get; private set; } = string.Empty;

    /// <summary>The time and water level.</summary>
    public string TimeText { get; private set; } = string.Empty;

    /// <summary>Where the depths and water level come from.</summary>
    public string SourceText { get; private set; } = string.Empty;

    /// <summary>The line's length and bearing.</summary>
    public string LineText { get; private set; } = string.Empty;

    // ── Fields (D2, D8) ─────────────────────────────────────────────

    /// <summary>Whether the needed depth is made of a draft: the route's fields show.</summary>
    public bool HasDraft { get; private set; }

    /// <summary>Whether a typed value applies to this section.</summary>
    public bool IsNeedEdited { get; private set; }

    public string AText { get => Text(Field.A); set => Typed(Field.A, value); }

    public string BText { get => Text(Field.B); set => Typed(Field.B, value); }

    public string DraftText { get => Text(Field.Draft); set => Typed(Field.Draft, value); }

    public string SquatText { get => Text(Field.Squat); set => Typed(Field.Squat, value); }

    public string UkcText { get => Text(Field.Ukc); set => Typed(Field.Ukc, value); }

    public string NeededText { get => Text(Field.Needed); set => Typed(Field.Needed, value); }

    /// <summary>The optional needed width (D11); empty without one.</summary>
    public string NeededWidthText { get => Text(Field.NeededWidth); set => Typed(Field.NeededWidth, value); }

    public string? NeededWidthError => Error(Field.NeededWidth);

    public string? AError => Error(Field.A);

    public string? BError => Error(Field.B);

    /// <summary>The first refused depth's reason.</summary>
    public string? NeedError => Error(Field.Draft) ?? Error(Field.Squat) ?? Error(Field.Ukc) ?? Error(Field.Needed);

    public ICommand SwapCommand { get; }

    public ICommand CloseCommand { get; }

    /// <summary>Drops the typed values (D8).</summary>
    public ICommand ResetCommand { get; }

    /// <summary>Goes to the nearest time with data (D19).</summary>
    public ICommand GoToDataCommand { get; }

    private DepthUnit DepthUnit => (_mariner?.Current ?? new MarinerSettings()).DepthUnit;

    private TimeFormat TimeFormat => _timeFormat?.Current ?? TimeFormat.Local;

    private double? LengthMetres => _service.Current is { } c && !_service.IsStale ? c.Section.Length.TotalMetres : null;

    /// <summary>Marks a point on the line, from the plot.</summary>
    public void SetCursor(double? metres) => _state.SetCursor(_service.IsStale ? null : metres);

    /// <summary>The view says a field has focus: its text isn't overwritten until it's committed or reverted.</summary>
    public void BeginEdit(Field field) => _editing.Add(field);

    /// <summary>Whether <paramref name="field"/> holds typing that Esc would drop, or a refused value.</summary>
    public bool HasPendingEdit(Field field) =>
        Error(field) is not null || !string.Equals(Text(field).Trim(), _shown.GetValueOrDefault(field, string.Empty), StringComparison.Ordinal);

    /// <summary>Esc in a field: drops the typing and shows the current value again.</summary>
    public void Revert(Field field)
    {
        _editing.Remove(field);
        SetError(field, null);
        Refresh();
    }

    /// <summary>Enter or leaving the field: applies its text when it changed. A refused value stays, with the reason.</summary>
    public void Commit(Field field)
    {
        var changed = HasPendingEdit(field);
        _editing.Remove(field);
        if (!changed)
        {
            Refresh();
            return;
        }

        var error = field switch
        {
            Field.A or Field.B => CommitEnd(field),
            Field.NeededWidth => CommitWidth(),
            _ => CommitDepth(field),
        };
        SetError(field, error);
        if (error is not null)
            _editing.Add(field); // keep what was typed
        Refresh();
    }

    private string? CommitEnd(Field field)
    {
        if (!LatLonFormatter.TryParse(Text(field), out var latitude, out var longitude))
            return Strings.CrossSection_InvalidPosition;
        return _state.SetEnd(field == Field.A, new GeoPosition(latitude, longitude)) ? null : Strings.CrossSection_SamePosition;
    }

    private string? CommitWidth()
    {
        var text = Text(Field.NeededWidth).Trim();
        if (text.EndsWith('m'))
            text = text[..^1].TrimEnd();
        if (text.Length == 0)
        {
            _service.OverDay.SetNeededWidth(null);
            return null;
        }

        if (!double.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out var metres) || !(metres > 0) || !double.IsFinite(metres))
            return Strings.CrossSection_InvalidNeededWidth;
        _service.OverDay.SetNeededWidth(Length.FromMetres(metres));
        return null;
    }

    private string? CommitDepth(Field field)
    {
        if (!PassageFormatting.TryParse(Text(field), PassageQuantity.Depth, DepthUnit, out var metres))
            return Strings.CrossSection_InvalidDepth;
        if (metres == 0 && field is Field.Needed or Field.Draft)
            return Strings.CrossSection_InvalidNeeded;

        // An emptied field goes back to the route's value or the Safety Depth.
        Depth? value = metres is { } m ? Depth.FromMetres(m) : null;
        _service.SetEdits(field switch
        {
            Field.Draft => _service.Edits with { Draft = value },
            Field.Squat => _service.Edits with { Squat = value },
            Field.Ukc => _service.Edits with { RequiredUkc = value },
            _ => _service.Edits with { Needed = value },
        });
        return null;
    }

    private void Reset()
    {
        foreach (var field in new[] { Field.Draft, Field.Squat, Field.Ukc, Field.Needed })
        {
            _editing.Remove(field);
            SetError(field, null);
        }

        _service.SetEdits(CrossSectionEdits.None);
        Refresh();
    }

    private string Text(Field field) => _texts.GetValueOrDefault(field, string.Empty);

    // From the view. Enter ends an edit but keeps the focus, so typing on starts one again.
    private void Typed(Field field, string? value)
    {
        if (Text(field) != (value ?? string.Empty))
            _editing.Add(field);
        SetText(field, value);
    }

    private void SetText(Field field, string? value)
    {
        if (Text(field) == (value ?? string.Empty))
            return;
        _texts[field] = value ?? string.Empty;
        OnPropertyChanged(field + "Text");
    }

    private string? Error(Field field) => _errors.GetValueOrDefault(field);

    private void SetError(Field field, string? error) => _errors[field] = error;

    private void Show(Field field, string value)
    {
        _shown[field] = value;
        if (!_editing.Contains(field))
            SetText(field, value);
    }

    private void Refresh()
    {
        if (!_state.HasSection)
        {
            // Closed: the next section starts clean.
            _editing.Clear();
            _errors.Clear();
        }

        var unit = DepthUnit;
        var current = _service.Current;
        HasSection = current is not null;
        ContentOpacity = _service.IsStale ? 0.45 : 1;
        EmptyText = current is not null
            ? null
            : _service.Error is { } error
                ? string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_NoteErrorFormat, error)
                : Strings.CrossSection_Building;

        var need = _service.Need;
        HasDraft = need?.Draft is not null;
        IsNeedEdited = need?.IsEdited ?? false;
        Show(Field.A, _state.A is { } a ? LatLonFormatter.Format(a.Latitude, a.Longitude) : string.Empty);
        Show(Field.B, _state.B is { } b ? LatLonFormatter.Format(b.Latitude, b.Longitude) : string.Empty);
        Show(Field.Draft, need?.Draft is { } draft ? Depths(draft) : string.Empty);
        Show(Field.Squat, need is not null ? Depths(need.Squat) : string.Empty);
        Show(Field.Ukc, need?.RequiredUkc is { } ukc ? Depths(ukc) : string.Empty);
        Show(Field.Needed, need is not null ? Depths(need.Needed) : string.Empty);
        Show(Field.NeededWidth, _service.OverDay.NeededWidth is { } width ? CrossSectionTideViewModel.WidthText(width) : string.Empty);
        LineText = _state.Line is { } line ? CrossSectionTool.LineText(line.A, line.B) : string.Empty;

        if (current is not null)
            ShowSection(current, unit);
        else
            Plot = null;
        ShowReadout(unit);
        ((RelayCommand)SwapCommand).NotifyCanExecuteChanged();
        OnPropertyChanged(string.Empty); // all of it: they change together

        string Depths(Depth depth) => PassageFormatting.Format(depth.TotalMetres, PassageQuantity.Depth, unit);
    }

    private void RefreshReadout()
    {
        ShowReadout(DepthUnit);
        OnPropertyChanged(nameof(Cursor));
        OnPropertyChanged(nameof(Readout));
    }

    private void ShowSection(CrossSectionSnapshot current, DepthUnit unit)
    {
        var section = current.Section;
        var evaluation = current.Active;
        var widest = CrossSectionText.Widest(evaluation);
        var width = CrossSectionText.Width(evaluation);
        WidthText = width ?? Strings.CrossSection_WidthUnknown;
        WidthAccessibleName = string.Format(
            CultureInfo.CurrentCulture,
            Strings.CrossSection_WidthAccessibleFormat,
            evaluation.NavigableWidth is not { } metres
                ? Strings.CrossSection_WidthUnknownAccessible
                : widest is { IsAtLeast: true }
                    ? string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_WidthAtLeastAccessibleFormat, CrossSectionText.Metres(metres.TotalMetres))
                    : width);
        IsNavigable = widest is not null && widest.Width.TotalMetres >= 1;
        IsTooShallow = width is not null && !IsNavigable;

        ShowNeed(current.Need, evaluation, unit);
        ShowTooltip(evaluation);
        Others = OtherStretches(evaluation, widest);
        IsPredicted = evaluation.IsPredicted;
        Notes = BuildNotes(section, evaluation, current.Unread, unit);
        GoToDataText = _service.NearestDataTime is { } nearest
            ? string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_GoToTimeFormat, TimeFormatting.Format(nearest, TimeFormat))
            : null;
        TimeText = LevelText(evaluation) is { } level
            ? string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_LevelAtFormat, TimeFormatting.Format(evaluation.Time, TimeFormat), level)
            : string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_NoLevelAtFormat, TimeFormatting.Format(evaluation.Time, TimeFormat));
        SourceText = BuildSources(section, evaluation, unit);
        Plot = BuildPlot(current, widest, unit) with { DayLevels = Tide.Levels };

        string? LevelText(CrossSectionEvaluation e)
        {
            var levels = e.Points.Where(p => p.WaterLevelHeight is not null).Select(p => p.WaterLevelHeight!.Value.TotalMetres).ToList();
            if (levels.Count == 0)
                return null;
            var (low, high) = (levels.Min(), levels.Max());
            return high - low < LevelSpreadMetres
                ? CrossSectionText.Height(levels[levels.Count / 2], unit)
                : string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_LevelRangeFormat, CrossSectionText.Height(low, unit), CrossSectionText.Height(high, unit));
        }
    }

    private void ShowNeed(CrossSectionNeed need, CrossSectionEvaluation evaluation, DepthUnit unit)
    {
        var needed = Format(need.Needed);
        NeedText = evaluation switch
        {
            { NavigableWidth: null } => string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_NeedUnknownFormat, needed),
            { Stretches.Count: > 0 } => string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_NeedMetFormat, needed),
            // A shortfall is rounded up, so it never reads as less than it is.
            { Shortfall: { TotalMetres: > 0 } shortfall } => string.Format(
                CultureInfo.CurrentCulture,
                Strings.CrossSection_NeedNotMetFormat,
                needed,
                PassageFormatting.Format(Math.Ceiling((shortfall.TotalMetres * 10) - 1e-6) / 10, PassageQuantity.Depth, unit)),
            _ => string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_NeedNotMetNoDepthFormat, needed),
        };
        NeedDetail = need.Draft is { } draft
            ? need.RequiredUkc is { } ukc
                ? string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_NeedRouteFormat, Format(draft), Format(need.Squat), Format(ukc))
                : string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_NeedNoUkcFormat, Format(draft), Format(need.Squat))
            : null;
        NeedSource = need.Source switch
        {
            CrossSectionNeedSource.CrossedLeg => string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_NeedCrossedLegFormat, need.LegName),
            CrossSectionNeedSource.DeepestLeg => string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_NeedDeepestLegFormat, need.LegName),
            // A typed depth isn't the Safety Depth.
            _ => need.IsEdited ? null : Strings.CrossSection_NeedSafetyDepth,
        };

        string Format(Depth depth) => PassageFormatting.Format(depth.TotalMetres, PassageQuantity.Depth, unit);
    }

    private void ShowTooltip(CrossSectionEvaluation evaluation)
    {
        var lines = new List<string> { Strings.CrossSection_WidthTooltip };
        if (evaluation.NavigableWidthLessUncertainty is { } less && less != evaluation.NavigableWidth)
        {
            lines.Add(string.Format(
                CultureInfo.CurrentCulture,
                Strings.CrossSection_WidthTooltipUncertaintyFormat,
                string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_WidthFormat, CrossSectionText.Metres(less.TotalMetres))));
        }

        lines.Add(string.Format(
            CultureInfo.CurrentCulture,
            Strings.CrossSection_WidthTooltipDangersFormat,
            CrossSectionText.Metres(CrossSection.DangerReach.TotalMetres)));
        WidthTooltip = string.Join("\n\n", lines);
    }

    private static IReadOnlyList<string> OtherStretches(CrossSectionEvaluation evaluation, CrossSectionStretch? widest)
    {
        var others = CrossSectionText.Shown(evaluation).Where(s => !ReferenceEquals(s, widest)).ToList();
        var lines = others.Take(MaxOthers).Select(s => string.Format(
            CultureInfo.CurrentCulture,
            Strings.CrossSection_OtherFormat,
            CrossSectionText.Width(s),
            CrossSectionText.Metres(s.Start.TotalMetres),
            CrossSectionText.Metres(s.End.TotalMetres))).ToList();
        if (others.Count > MaxOthers)
            lines.Add(string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_OtherMoreFormat, others.Count - MaxOthers));
        return lines;
    }

    private IReadOnlyList<string> BuildNotes(CrossSection section, CrossSectionEvaluation evaluation, IReadOnlyList<string> unread, DepthUnit unit)
    {
        var notes = new List<string>();
        if (unread.Count > 0)
            notes.Add(Strings.CrossSection_NoteNotRead.Format(unread.Count));

        var isDepthless = section.Samples.All(s => s.Depth is null or { Kind: ChartedDepthKind.Sounding });
        if (isDepthless)
            notes.Add(Strings.CrossSection_NoteNoDepthAtAll);

        if (evaluation.IsOutsideWaterLevelTime)
        {
            // D19: which way the data lies, and its nearest end.
            if (section.WaterLevelTimeRange() is { } range)
            {
                var before = evaluation.Time.UtcDateTime < range.Start;
                notes.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    before ? Strings.CrossSection_NoteOutsideBeforeFormat : Strings.CrossSection_NoteOutsideAfterFormat,
                    TimeFormatting.Format(before ? range.Start : range.End, TimeFormat)));
            }
        }
        else if (!isDepthless)
        {
            AddLevelNotes(notes, evaluation);
        }

        if (evaluation.IsPredicted)
        {
            foreach (var source in evaluation.WaterLevelSources.Where(s => s.IsPredicted))
            {
                notes.Add(source.DistanceMeters is { } away
                    ? string.Format(
                        CultureInfo.CurrentCulture,
                        Strings.CrossSection_NotePredictedStationFormat,
                        source.StationLabel ?? source.DatasetId,
                        Geodesy.MeasureFormat.Distance(away, DistanceUnit.NauticalMiles))
                    : Strings.CrossSection_NotePredicted);
            }

            notes.Add(Strings.CrossSection_NotePredictedCaveat);
        }

        if (evaluation.IsDatumUnconfirmed)
            notes.Add(Strings.CrossSection_NoteDatumUnconfirmed);
        if (section.Samples.Any(s => s.Depth is { Kind: ChartedDepthKind.DepthArea or ChartedDepthKind.DredgedArea }))
            notes.Add(Strings.CrossSection_NoteDepthAreas);
        if (!isDepthless && section.Samples.Any(s => s.Depth is null or { Kind: ChartedDepthKind.Sounding }))
            notes.Add(Strings.CrossSection_NoteNoDepth);
        if (section.IsSpacingLimited)
        {
            notes.Add(string.Format(
                CultureInfo.CurrentCulture,
                Strings.CrossSection_NoteSpacingFormat,
                section.SampleSpacing.TotalMetres.ToString("0.0", CultureInfo.CurrentCulture)));
        }

        return notes;
    }

    // D18: why the water level isn't applied, on all or part of the line.
    private static void AddLevelNotes(List<string> notes, CrossSectionEvaluation evaluation)
    {
        var reasons = evaluation.WaterLevelReasons;
        if (reasons.Count == 0)
            return;
        if (evaluation.HasSurface)
        {
            notes.Add(reasons.Contains(WaterLevelStatus.DatumMismatch)
                ? Strings.CrossSection_NoteLevelPartDatum
                : Strings.CrossSection_NoteLevelPart);
            return;
        }

        notes.Add(
            reasons.Contains(WaterLevelStatus.DatumMismatch) ? Strings.CrossSection_NoteLevelDatum
            : reasons.Contains(WaterLevelStatus.NoData) ? Strings.CrossSection_NoteLevelNoData
            : Strings.CrossSection_NoteLevelNone);
    }

    private static string BuildSources(CrossSection section, CrossSectionEvaluation evaluation, DepthUnit unit)
    {
        var parts = new List<string>();
        if (section.DepthDatasets.Count > 0)
        {
            var depth = string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_SourceDepthFormat, Names(section.DepthDatasets));
            var uncertainty = section.Samples.Max(s => s.Depth?.UncertaintyMeters);
            parts.Add(uncertainty is { } u
                ? string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_SourceUncertaintyFormat, depth, PassageFormatting.Format(u, PassageQuantity.Depth, unit))
                : depth);
        }

        var levels = evaluation.WaterLevelSources.Select(s => s switch
        {
            { IsPredicted: true } => string.Format(CultureInfo.CurrentCulture, Strings.Clearance_PredictedStationFormat, s.StationLabel ?? s.DatasetId),
            { StationId: { } station } => string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_SourceStationFormat, s.DatasetId, station),
            _ => s.DatasetId,
        }).Distinct(StringComparer.Ordinal).ToList();
        if (levels.Count > 0)
            parts.Add(string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_SourceLevelFormat, Names(levels)));

        var depths = section.Samples.Where(s => s.Depth is not null).ToList();
        if (depths.Count > 0)
        {
            var datums = depths.Select(s => s.Depth!.VerticalDatum).Distinct()
                .Select(d => d is { } code ? DepthBasisText.DatumLabel(code) : Strings.Clearance_DatumUnknown);
            parts.Add(string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_SourceDatumFormat, string.Join(", ", datums)));
        }

        return string.Join(" · ", parts);

        static string Names(IReadOnlyList<string> names) => names.Count <= MaxNamedDatasets
            ? string.Join(", ", names)
            : string.Format(
                CultureInfo.CurrentCulture,
                Strings.CrossSection_SourceMoreFormat,
                string.Join(", ", names.Take(MaxNamedDatasets)),
                names.Count - MaxNamedDatasets);
    }

    private static CrossSectionPlot BuildPlot(CrossSectionSnapshot current, CrossSectionStretch? widest, DepthUnit unit)
    {
        var section = current.Section;
        var evaluation = current.Active;
        var points = new CrossSectionPlotPoint[section.Samples.Count];
        for (var i = 0; i < points.Length; i++)
        {
            var sample = section.Samples[i];
            var depth = sample.Depth is { Kind: ChartedDepthKind.Sounding } ? null : sample.Depth;
            var isSurvey = depth?.Kind == ChartedDepthKind.Bathymetry;
            points[i] = new CrossSectionPlotPoint(
                sample.Distance.TotalMetres,
                depth is null ? sample.IsLand ? CrossSectionSeabed.Land : CrossSectionSeabed.None
                    : isSurvey ? CrossSectionSeabed.Surveyed : CrossSectionSeabed.Area,
                -(depth?.DepthMeters ?? 0),
                !isSurvey && depth?.DepthRangeMaximumMeters is { } deepest && deepest > depth.DepthMeters ? -deepest : null,
                isSurvey ? depth?.UncertaintyMeters : null,
                evaluation.IsOutsideWaterLevelTime ? null : evaluation.Points[i].WaterLevelHeight?.TotalMetres);
        }

        // The lines' own values are at B, where their labels are.
        var surface = points.Where(p => p.WaterLevel is not null).Select(p => p.WaterLevel).LastOrDefault();
        var need = current.Need;
        var keel = (need.Draft?.TotalMetres ?? 0) + need.Squat.TotalMetres;
        return new CrossSectionPlot
        {
            Length = section.Length.TotalMetres,
            Points = points,
            Stretches = [.. CrossSectionText.Shown(evaluation).Select(s => new CrossSectionPlotStretch(
                s.Start.TotalMetres, s.End.TotalMetres, CrossSectionText.Width(s), ReferenceEquals(s, widest)))],
            Gaps = PlotGaps(points),
            Dangers = [.. section.Dangers.Select((d, i) => PlotDanger(d, i))],
            SurfaceLabel = surface is { } level
                ? string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_SurfaceFormat, CrossSectionText.Height(level, unit))
                : null,
            IsPredicted = evaluation.IsPredicted,
            HighWater = DayLevel(current.HighWater, Strings.CrossSection_HighWaterFormat),
            LowWater = DayLevel(current.LowWater, Strings.CrossSection_LowWaterFormat),
            // Outside the data there's no surface to hang them from (D19).
            Keel = need.Draft is null || evaluation.IsOutsideWaterLevelTime ? null : BelowSurface(keel, Strings.CrossSection_KeelFormat),
            Needed = evaluation.IsOutsideWaterLevelTime ? null : BelowSurface(need.Needed.TotalMetres, Strings.CrossSection_NeededLineFormat),
            UnitsPerMetre = unit == DepthUnit.Metres ? 1 : DepthFormatting.ToDisplay(1, DepthUnit.Feet),
        };

        CrossSectionPlotLevel BelowSurface(double depth, string format) => new(
            depth,
            string.Format(CultureInfo.CurrentCulture, format, CrossSectionText.Height((surface ?? 0) - depth, unit)));

        CrossSectionPlotLevel? DayLevel(CrossSectionDayTide? tide, string format) => tide is null
            ? null
            : new CrossSectionPlotLevel(
                tide.Height.TotalMetres,
                string.Format(CultureInfo.CurrentCulture, format, CrossSectionText.Height(tide.Height.TotalMetres, unit)));

        CrossSectionPlotDanger PlotDanger(CrossSectionDanger danger, int index)
        {
            var state = evaluation.IsOutsideWaterLevelTime ? null : evaluation.Dangers[index];
            var name = CrossSectionText.DangerName(danger.Feature.FeatureType);
            return new CrossSectionPlotDanger(
                danger.Distance.TotalMetres,
                danger.StartDistance.TotalMetres,
                danger.EndDistance.TotalMetres,
                danger.ChartedDepth is { } charted ? -charted.TotalMetres : null,
                state is not null ? state.Judgement != CrossSectionDangerJudgement.DeepEnough : danger.ChartedDepth is null,
                danger.ChartedDepth is { } d
                    ? string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_DangerDepthFormat, name, CrossSectionText.Depth(d.TotalMetres, unit))
                    : string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_DangerUnknownFormat, name));
        }
    }

    private static List<CrossSectionPlotGap> PlotGaps(CrossSectionPlotPoint[] points)
    {
        var gaps = new List<CrossSectionPlotGap>();
        for (var i = 0; i < points.Length; i++)
        {
            var kind = points[i].Seabed;
            if (kind is not (CrossSectionSeabed.None or CrossSectionSeabed.Land))
                continue;
            var first = i;
            while (i + 1 < points.Length && points[i + 1].Seabed == kind)
                i++;
            gaps.Add(new CrossSectionPlotGap(
                points[first].Distance,
                points[i].Distance,
                kind == CrossSectionSeabed.Land ? Strings.CrossSection_PlotLand : Strings.CrossSection_PlotNoDepth));
        }

        return gaps;
    }

    private void ShowReadout(DepthUnit unit)
    {
        if (_service.Current is not { } current)
        {
            Readout = string.Empty;
            return;
        }

        var section = current.Section;
        if (_state.Cursor is { } cursor && !_service.IsStale)
        {
            Readout = At(CrossSectionText.SampleAt(section, cursor), Strings.CrossSection_ReadoutAtFormat);
            return;
        }

        var deepest = section.Samples.Where(s => s.Depth is { Kind: not ChartedDepthKind.Sounding }).MaxBy(s => s.Depth!.DepthMeters);
        Readout = deepest is null ? string.Empty : At(deepest, Strings.CrossSection_ReadoutDeepestFormat);

        string At(CrossSectionSample sample, string format) => string.Format(
            CultureInfo.CurrentCulture,
            format,
            CrossSectionText.Metres(sample.Distance.TotalMetres),
            DepthAt(sample.Depth, sample.IsLand, current.Active.IsOutsideWaterLevelTime ? null : current.Active.Points[sample.Index].WaterLevelHeight, unit));
    }

    /// <summary>
    /// "charted 9.6 m + level 4.9 m = 14.5 m". The sum is of the values as
    /// they're printed, so it always adds up.
    /// </summary>
    internal static string DepthAt(ChartedDepth? charted, bool isLand, Length? level, DepthUnit unit)
    {
        if (charted is not { } depth)
            return isLand ? Strings.CrossSection_ReadoutLand : Strings.CrossSection_ReadoutNoDepth;
        if (depth.Kind == ChartedDepthKind.Sounding)
            return isLand ? Strings.CrossSection_ReadoutLand : Strings.CrossSection_ReadoutSounding;

        string text;
        if (level is { } l)
        {
            var printed = Printed(depth.DepthMeters);
            var height = Printed(l.TotalMetres);
            text = string.Format(
                CultureInfo.CurrentCulture,
                height < 0 ? Strings.CrossSection_ReadoutSumBelowFormat : Strings.CrossSection_ReadoutSumFormat,
                CrossSectionText.Depth(printed, unit),
                CrossSectionText.Depth(Math.Abs(height), unit),
                CrossSectionText.Depth(printed + height, unit));
        }
        else
        {
            text = string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_ReadoutChartedFormat, CrossSectionText.Depth(depth.DepthMeters, unit));
        }

        return depth.Kind == ChartedDepthKind.Bathymetry
            ? text
            : string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_ReadoutAreaFormat, text);

        // To a tenth of the unit shown, and back to metres.
        double Printed(double metres)
        {
            if (unit == DepthUnit.Metres)
                return Math.Round(metres, 1, MidpointRounding.AwayFromZero);
            var feet = DepthFormatting.ToDisplay(metres, DepthUnit.Feet);
            return DepthFormatting.ToMetres(Math.Round(feet, 1, MidpointRounding.AwayFromZero), DepthUnit.Feet);
        }
    }
}
