using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Datasets.Pipelines.Reference;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.ChartReference;

namespace EncDotNet.S100.Viewer.ViewModels.ChartReference;

/// <summary>
/// A display setting's entry (design note §4.4, C4; R7, #1650): what it
/// does, its default, its current state with <b>Change in Display
/// settings</b>, and the feature types it changes.
/// </summary>
/// <remarks>
/// With probe results (R13a), it also shows before/after pairs from the
/// rules that branch on it, grouped by feature type (R13c, #1722; see
/// <see cref="ReferencePairFinder"/>). Without them, it lists the feature
/// types alone.
/// </remarks>
internal sealed class DisplaySettingEntryViewModel : ReferenceEntryViewModel
{
    private readonly DisplaySettingEntry _setting;
    private readonly double? _probedAt;
    private string? _current;
    private string? _currentValue;

    /// <summary>Creates the entry view.</summary>
    /// <param name="setting">The display setting.</param>
    /// <param name="context">The host.</param>
    public DisplaySettingEntryViewModel(DisplaySettingEntry setting, ReferenceEntryContext context)
        : base(setting, context, lead: null)
    {
        _setting = setting;
        Default = string.Format(CultureInfo.CurrentCulture, Strings.Reference_Default, DefaultText(setting));
        Changes =
        [
            .. setting.ConditionedFeatureTypes
                .Select(code => LinkTo(new ReferenceKey(Index.Spec, ReferenceKind.FeatureType, code)))
                .OfType<ChartReferenceLinkViewModel>()
                .OrderBy(l => l.Name, StringComparer.CurrentCulture),
        ];
        ChangeCommand = new RelayCommand(() => context.ChangeSetting?.Invoke(setting.Code));
        IsToggle = Toggle(setting.Default) is not null;
        _probedAt = IsToggle ? null : ProbedAt(setting);
        BeforeAfter = PairsOf(setting);
        ReadCurrent();
    }

    /// <inheritdoc />
    public override string CodeLine => _setting.Code;

    /// <inheritdoc />
    public override string KindLabel => Strings.Reference_Kind_DisplaySetting;

    /// <summary>"Default: off".</summary>
    public string Default { get; }

    /// <summary>"Now: on", or <see langword="null"/> when the viewer doesn't set it, so its default holds.</summary>
    public string? Current
    {
        get => _current;
        private set
        {
            if (SetProperty(ref _current, value))
                OnPropertyChanged(nameof(HasCurrent));
        }
    }

    /// <summary>Whether the viewer sets it.</summary>
    public bool HasCurrent => _current is not null;

    /// <summary>Whether the entry offers Change in Display settings.</summary>
    public bool CanChange => Context.ChangeSetting is not null && _current is not null;

    /// <summary>Opens the settings where it is changed.</summary>
    public ICommand ChangeCommand { get; }

    /// <summary>The feature types whose rules branch on it.</summary>
    public IReadOnlyList<ChartReferenceLinkViewModel> Changes { get; }

    /// <summary>Whether a rule branches on it.</summary>
    public bool HasChanges => Changes.Count > 0;

    /// <summary>
    /// The before/after pairs from the rules that branch on it, grouped by
    /// feature type (R13c); empty without probe results.
    /// </summary>
    public IReadOnlyList<ReferencePairGroup> BeforeAfter { get; }

    /// <summary>Whether there are before/after pairs.</summary>
    public bool HasBeforeAfter => BeforeAfter.Count > 0;

    /// <summary>Whether it is on or off, rather than a number.</summary>
    public bool IsToggle { get; }

    /// <summary>
    /// "Off, then on", or "Either side of 40 m, the value it was probed at":
    /// how to read the pairs.
    /// </summary>
    public string BeforeAfterNote => IsToggle || _probedAt is not { } probedAt
        ? Strings.Reference_PairsOffOn
        : string.Format(CultureInfo.CurrentCulture, Strings.Reference_PairsEitherSide, Metres(probedAt));

    /// <inheritdoc />
    protected override IEnumerable<ReferenceGlyphTile> Tiles =>
        BeforeAfter.SelectMany(g => g.Visible).SelectMany(p => (ReferenceGlyphTile[])[p.Before, p.After]);

    /// <summary>Reads the current value again, after the settings changed.</summary>
    internal void ReadCurrent()
    {
        var mariner = Context.Settings?.BuildMarinerSettings();
        _currentValue = mariner is null ? null : ReferenceTargets.CurrentValue(mariner, _setting.Code);
        Current = _currentValue is { } value
            ? string.Format(CultureInfo.CurrentCulture, Strings.Reference_Current, value)
            : null;
        OnPropertyChanged(nameof(CanChange));
    }

    private static string Metres(double value) =>
        string.Format(CultureInfo.CurrentCulture, Strings.Reference_Metres, value.ToString("0.##", CultureInfo.CurrentCulture));

    // The value a number was held at when probed (#1788): apart from the
    // other numbers', so the pairs either side of it are its own. Results
    // that don't record it held it at its default.
    private double? ProbedAt(DisplaySettingEntry setting) =>
        Index.Probes?.SettingValue(setting.Code)
        ?? (ProbeParts.TryNumber(setting.Default, out var d) ? d : null);

    private List<ReferencePairGroup> PairsOf(DisplaySettingEntry setting)
    {
        if (Index.Probes is not { } probes)
            return [];
        var isToggle = IsToggle;
        if (!isToggle && _probedAt is null)
            return [];
        var branching = new HashSet<string>(setting.ConditionedFeatureTypes, StringComparer.OrdinalIgnoreCase);
        var groups = new List<ReferencePairGroup>();
        foreach (var probe in probes.FeatureTypes)
        {
            // A number's pairs are only from the rules that read it: another
            // rule's threshold may happen to equal its probed value.
            if (!isToggle && !branching.Contains(probe.Code))
                continue;
            if (LinkTo(new ReferenceKey(Index.Spec, ReferenceKind.FeatureType, probe.Code)) is not { } link)
                continue;
            List<ReferencePair> pairs = isToggle
                ?
                [
                    .. ReferencePairFinder.Toggle(probe, setting.Code)
                        .Select(p => new ReferencePair(link.Name, Tile(p.Before), Tile(p.After))),
                ]
                :
                [
                    .. ReferencePairFinder.Either(Index, probe, setting.Code)
                        .Select(p => new ReferencePair(link.Name, Tile(p.Before), Tile(p.After), Caption(p.Attribute, p.Below, p.Above))),
                ];
            if (pairs.Count > 0)
                groups.Add(new ReferencePairGroup(link, pairs, () => Context.Post(DrawMoreTiles)));
        }

        return [.. groups.OrderBy(g => g.Feature.Name, StringComparer.CurrentCulture)];

        ReferenceGlyphTile Tile(string part) => ReferenceGlyphTile.Of(part, Index.Spec, Index, Context.Open);
    }

    // The attribute that differs between the two glyphs, below then above the
    // value the setting was probed at, with that value (#1748, #1788). The
    // pair isn't moved to the value set now: the rule also compares the
    // attribute with the other depth settings, which were probed at their
    // own values, and moving one setting past another changes what it draws.
    private string Caption(string attribute, double below, double above) => string.Format(
        CultureInfo.CurrentCulture,
        Strings.Reference_PairCaption,
        AttributeName(attribute),
        Metres(below),
        Metres(above),
        ChartReferenceRowViewModel.NameOf(_setting),
        Metres(_probedAt ?? 0));

    private string AttributeName(string code) =>
        Index.TryGet(new ReferenceKey(Index.Spec, ReferenceKind.Attribute, code), out var entry)
            ? ChartReferenceRowViewModel.NameOf(entry)
            : code;

    private static bool? Toggle(string value) => value.Trim().ToLowerInvariant() switch
    {
        "true" => true,
        "false" => false,
        _ => null,
    };

    /// <inheritdoc />
    public override void Close()
    {
        if (Context.Settings is { } settings)
            settings.PropertyChanged -= OnSettingsChanged;
    }

    /// <inheritdoc />
    protected override void OnStart()
    {
        if (Context.Settings is { } settings)
            settings.PropertyChanged += OnSettingsChanged;
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e) => Context.Post(ReadCurrent);

    // Booleans read "On" and "Off", as the current value does.
    private static string DefaultText(DisplaySettingEntry setting) => setting.Default.Trim().ToLowerInvariant() switch
    {
        "true" => Strings.Reference_On,
        "false" => Strings.Reference_Off,
        _ => setting.Default,
    };
}
