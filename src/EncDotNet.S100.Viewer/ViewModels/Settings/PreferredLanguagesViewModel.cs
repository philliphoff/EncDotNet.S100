using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The Preferred Languages list in Chart display › Mariner Settings (design
/// note <c>catalogue-versions-ux.md</c> D12–D14): an ordered list of chart
/// text languages with move and remove, an add box that takes a name or an
/// ISO 639-2 code, and a note when more than one language is listed.
/// </summary>
internal sealed class PreferredLanguagesViewModel : ViewModelBase, IDisposable
{
    // The languages offered without typing a code: common chart languages.
    private static readonly string[] Curated =
        ["eng", "fra", "spa", "deu", "ita", "nld", "nor", "swe", "fin", "dan", "rus", "jpn", "kor", "zho", "ara"];

    private readonly ViewerSettingsService _settings;
    private PreferredLanguageRowViewModel? _selectedRow;
    private string _addText = string.Empty;

    /// <summary>Creates the list over <paramref name="settings"/>.</summary>
    /// <param name="settings">Holds and saves the list.</param>
    public PreferredLanguagesViewModel(ViewerSettingsService settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        MoveUpCommand = new RelayCommand<PreferredLanguageRowViewModel>(r => Move(r, -1));
        MoveDownCommand = new RelayCommand<PreferredLanguageRowViewModel>(r => Move(r, +1));
        RemoveCommand = new RelayCommand<PreferredLanguageRowViewModel>(Remove);
        AddCommand = new RelayCommand(Add, () => CanAdd);
        _settings.PropertyChanged += OnSettingsChanged;
        Rebuild(select: null);
    }

    /// <summary>The rows, most preferred first.</summary>
    public ObservableCollection<PreferredLanguageRowViewModel> Rows { get; } = [];

    /// <summary>The selected row; it keeps the selection across a move.</summary>
    public PreferredLanguageRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set => SetProperty(ref _selectedRow, value);
    }

    /// <summary>
    /// Raised after a move or remove with the row that should take keyboard
    /// focus: the moved row, or the one after a removed row (the one before
    /// it at the end). The list's rows are rebuilt, so the view moves focus.
    /// </summary>
    public event Action<PreferredLanguageRowViewModel>? FocusRequested;

    /// <summary>Moves a row up one place (Alt+Up).</summary>
    public ICommand MoveUpCommand { get; }

    /// <summary>Moves a row down one place (Alt+Down).</summary>
    public ICommand MoveDownCommand { get; }

    /// <summary>Removes a row, unless it's the last (Delete).</summary>
    public ICommand RemoveCommand { get; }

    /// <summary>Adds the language in the add box to the end of the list (Enter).</summary>
    public IRelayCommand AddCommand { get; }

    /// <summary>The add box's text: a language name, a code or an offered item.</summary>
    public string AddText
    {
        get => _addText;
        set
        {
            if (!SetProperty(ref _addText, value ?? string.Empty))
                return;
            OnPropertyChanged(nameof(AddOptions));
            OnPropertyChanged(nameof(AddError));
            OnPropertyChanged(nameof(HasAddError));
            OnPropertyChanged(nameof(CanAdd));
            AddCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>
    /// What the add box offers for its text: the system language when it
    /// isn't listed, the curated languages not listed whose name or code
    /// matches, the terminology code for a bibliographic one ("French fra ·
    /// from fre") and "Use code" for another ISO 639-2 code.
    /// </summary>
    public IReadOnlyList<PreferredLanguageOption> AddOptions
    {
        get
        {
            var text = _addText.Trim();
            var options = new List<PreferredLanguageOption>();
            var listed = Listed();
            if (text.Length == 3 && LanguageCodes.TerminologyFor(text) is { } aliased && !listed.Contains(aliased))
            {
                options.Add(new(aliased, Format(Strings.Settings_PreferredLanguages_AliasFormat, LanguageName(aliased), aliased, text.ToLowerInvariant())));
            }

            foreach (var code in Candidates(listed))
            {
                var label = OptionLabel(code);
                if (options.Any(o => o.Code == code))
                    continue;
                if (text.Length == 0
                    || label.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                    || (code.Length > 0 && code.StartsWith(text, StringComparison.OrdinalIgnoreCase)))
                {
                    options.Add(new(code, label));
                }
            }

            if (options.Count == 0 && LanguageCodes.TryNormalize(text, out var typed) && !listed.Contains(typed) && LanguageCodes.IsKnown(typed))
                options.Add(new(typed, Format(Strings.Settings_PreferredLanguages_UseCodeFormat, typed)));
            return options;
        }
    }

    /// <summary>Why the add box's text can't be added; null when it can, or is still being typed.</summary>
    public string? AddError
    {
        get
        {
            var text = _addText.Trim();
            if (text.Length == 0 || Resolve(text) is not null)
                return null;
            if (Rows.FirstOrDefault(r => Matches(r, text)) is { } duplicate)
                return Format(Strings.Settings_PreferredLanguages_DuplicateFormat, duplicate.Name);
            if (AddOptions.Count > 0)
                return null;
            return text.Length < 3 && text.All(char.IsAsciiLetter)
                ? Strings.Settings_PreferredLanguages_NeedsThreeLetters
                : Format(Strings.Settings_PreferredLanguages_NotCodeFormat, text);
        }
    }

    /// <summary>Whether <see cref="AddError"/> shows.</summary>
    public bool HasAddError => AddError is not null;

    /// <summary>Whether the add box's text names a language that isn't listed.</summary>
    public bool CanAdd => Resolve(_addText.Trim()) is not null;

    /// <summary>
    /// "Charts drawn with S-101 2.0.0, and S-401 inland charts, use only the
    /// first language, French." when more than one is listed (D14); null otherwise.
    /// </summary>
    public string? FirstOnlyNote => Rows.Count > 1
        ? Format(Strings.Settings_PreferredLanguages_FirstOnlyFormat, Rows[0].Name)
        : null;

    /// <summary>Whether <see cref="FirstOnlyNote"/> shows.</summary>
    public bool HasFirstOnlyNote => Rows.Count > 1;

    /// <summary>The name of a language for its ISO 639-2/T code, in the UI language; the code when unknown.</summary>
    /// <param name="code">The code.</param>
    public static string LanguageName(string code)
    {
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.NeutralCultures))
        {
            if (string.Equals(culture.ThreeLetterISOLanguageName, code, StringComparison.OrdinalIgnoreCase))
                return culture.DisplayName;
        }

        return code;
    }

    /// <summary>"System language: English".</summary>
    public static string SystemName =>
        Format(Strings.Settings_PreferredLanguages_SystemFormat, CultureInfo.CurrentUICulture.Parent is { Name.Length: > 0 } parent
            ? parent.DisplayName
            : CultureInfo.CurrentUICulture.DisplayName);

    /// <inheritdoc />
    public void Dispose() => _settings.PropertyChanged -= OnSettingsChanged;

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewerSettingsService.PreferredLanguageCodes))
            Rebuild(select: _selectedRow?.Code);
    }

    private void Move(PreferredLanguageRowViewModel? row, int by)
    {
        if (row is null)
            return;
        var codes = Listed();
        var from = codes.IndexOf(row.Code);
        var to = from + by;
        if (from < 0 || to < 0 || to >= codes.Count)
            return;
        codes.RemoveAt(from);
        codes.Insert(to, row.Code);
        Save(codes, select: row.Code);
        RequestFocus();
    }

    private void Remove(PreferredLanguageRowViewModel? row)
    {
        var codes = Listed();
        if (row is null || codes.Count < 2)
            return;
        var index = codes.IndexOf(row.Code);
        if (index < 0)
            return;
        codes.RemoveAt(index);
        // Focus goes to the next row, or the previous one at the end (§4).
        Save(codes, select: codes[Math.Min(index, codes.Count - 1)]);
        RequestFocus();
    }

    private void RequestFocus()
    {
        if (_selectedRow is { } row)
            FocusRequested?.Invoke(row);
    }

    private void Add()
    {
        if (Resolve(_addText.Trim()) is not { } code)
            return;
        var codes = Listed();
        codes.Add(code);
        Save(codes, select: code);
        AddText = string.Empty;
    }

    private void Save(List<string> codes, string? select)
    {
        _settings.PreferredLanguageCodes = codes;
        // The settings raise a change that rebuilds; build again to select.
        Rebuild(select);
    }

    private void Rebuild(string? select)
    {
        var codes = _settings.PreferredLanguageCodes;
        Rows.Clear();
        for (var i = 0; i < codes.Count; i++)
            Rows.Add(new PreferredLanguageRowViewModel(codes[i], i + 1, codes.Count, NameOf(codes[i]), CodeOf(codes[i])));
        SelectedRow = select is null ? null : Rows.FirstOrDefault(r => r.Code == select);
        OnPropertyChanged(nameof(FirstOnlyNote));
        OnPropertyChanged(nameof(HasFirstOnlyNote));
        OnPropertyChanged(nameof(AddOptions));
        OnPropertyChanged(nameof(AddError));
        OnPropertyChanged(nameof(HasAddError));
        OnPropertyChanged(nameof(CanAdd));
        AddCommand.NotifyCanExecuteChanged();
    }

    // The add box's text as a code to add: an offered item, a language's
    // name, or a known three-letter code; null when it names nothing new.
    private string? Resolve(string text)
    {
        if (text.Length == 0)
            return null;
        var listed = Listed();
        var options = AddOptions;
        if (options.FirstOrDefault(o => string.Equals(o.Label, text, StringComparison.CurrentCultureIgnoreCase)) is { } offered)
            return offered.Code;
        if (Candidates(listed).FirstOrDefault(c => string.Equals(NameOf(c), text, StringComparison.CurrentCultureIgnoreCase)) is { } named)
            return named;
        return LanguageCodes.TryNormalize(text, out var code) && LanguageCodes.IsKnown(code) && !listed.Contains(code)
            ? code
            : null;
    }

    private static bool Matches(PreferredLanguageRowViewModel row, string text) =>
        string.Equals(row.Name, text, StringComparison.CurrentCultureIgnoreCase)
        || (LanguageCodes.TryNormalize(text, out var code) && row.Code == code);

    private List<string> Listed() => [.. _settings.PreferredLanguageCodes];

    private static IEnumerable<string> Candidates(List<string> listed) =>
        new[] { ViewerSettingsService.SystemLanguage }.Concat(Curated).Where(c => !listed.Contains(c));

    private static string NameOf(string code) =>
        code == ViewerSettingsService.SystemLanguage ? SystemName : LanguageName(code);

    private static string CodeOf(string code) =>
        code == ViewerSettingsService.SystemLanguage ? ViewerSettingsService.SystemLanguageCode ?? string.Empty : code;

    private static string OptionLabel(string code) =>
        code == ViewerSettingsService.SystemLanguage ? SystemName : $"{LanguageName(code)} {code}";

    private static string Format(string format, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, format, args);
}

/// <summary>One language in the Preferred Languages list.</summary>
/// <param name="Code">The stored code: ISO 639-2/T, or empty for the system language.</param>
/// <param name="Position">Its place in the list, from 1.</param>
/// <param name="Count">How many languages are listed.</param>
/// <param name="Name">"French", or "System language: English".</param>
/// <param name="CodeText">The code shown beside the name, e.g. "fra".</param>
internal sealed record PreferredLanguageRowViewModel(string Code, int Position, int Count, string Name, string CodeText)
{
    /// <summary>"1."</summary>
    public string PositionText => string.Format(CultureInfo.CurrentCulture, "{0}.", Position);

    /// <summary>The row's accessible name: "1, French fra".</summary>
    public string AccessibleName =>
        string.Format(CultureInfo.CurrentCulture, Strings.Settings_PreferredLanguages_RowNameFormat, Position, Name, CodeText).TrimEnd();

    /// <summary>False on the first row.</summary>
    public bool CanMoveUp => Position > 1;

    /// <summary>False on the last row.</summary>
    public bool CanMoveDown => Position < Count;

    /// <summary>False while it's the only row (D12).</summary>
    public bool CanRemove => Count > 1;

    /// <summary>"Move French up (Alt+Up)".</summary>
    public string MoveUpTooltip => string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_PreferredLanguagesMoveUpFormat, Name);

    /// <summary>"Move French down (Alt+Down)".</summary>
    public string MoveDownTooltip => string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_PreferredLanguagesMoveDownFormat, Name);

    /// <summary>"Remove French (Delete)".</summary>
    public string RemoveTooltip => string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_PreferredLanguagesRemoveFormat, Name);
}

/// <summary>An item the add box offers.</summary>
/// <param name="Code">The code it adds: ISO 639-2/T, or empty for the system language.</param>
/// <param name="Label">"French fra", "French fra · from fre" or "Use code "xxx"".</param>
internal sealed record PreferredLanguageOption(string Code, string Label)
{
    /// <summary>The label, which an editable combo box shows as its text when the item is picked.</summary>
    public override string ToString() => Label;
}
