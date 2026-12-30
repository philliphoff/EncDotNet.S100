using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>Settings → General: UI language, units and time format (#845, #1398, #2248).</summary>
internal sealed class GeneralSettingsPageViewModel : SettingsPageViewModel
{
    private readonly UiLanguages _languages;
    private readonly CultureInfo _startedIn;

    /// <summary>Creates the page.</summary>
    /// <param name="settings">The settings it shows and edits.</param>
    /// <param name="languages">The languages the UI can be shown in.</param>
    /// <param name="application">Restarts the viewer in a newly chosen language.</param>
    public GeneralSettingsPageViewModel(ViewerSettingsService settings, UiLanguages languages, IApplicationControlService application)
        : base(settings)
    {
        ArgumentNullException.ThrowIfNull(languages);
        ArgumentNullException.ThrowIfNull(application);
        _languages = languages;
        _startedIn = languages.Resolve(settings.UiLanguage);
        AvailableLanguages =
        [
            new(null, string.Format(CultureInfo.CurrentCulture, Strings.Settings_Language_SystemFormat, UiLanguages.NativeName(languages.Resolve(null)))),
            .. languages.Shipped.Select(l => new UiLanguageOption(l.Name, UiLanguages.NativeName(l))),
        ];
        RestartCommand = new RelayCommand(application.Restart);
    }

    /// <inheritdoc />
    public override SettingsCategory Category => SettingsCategory.General;

    /// <inheritdoc />
    public override string Title => Strings.Settings_Category_General;

    /// <inheritdoc />
    public override int Order => 10;

    /// <inheritdoc />
    public override string AutomationId => "Settings.Category.General";

    /// <summary>The language choices: the system's, then each shipped language by its own name.</summary>
    public IReadOnlyList<UiLanguageOption> AvailableLanguages { get; }

    /// <summary>Whether there is a language to choose: the setting is hidden while English is the only one.</summary>
    public bool HasLanguageChoice => _languages.Shipped.Count > 1;

    /// <summary>The chosen language. A stored one that isn't shipped shows as the system's, which is what it gets.</summary>
    public UiLanguageOption SelectedLanguage
    {
        get
        {
            var tag = _languages.Find(Settings.UiLanguage)?.Name;
            return AvailableLanguages.First(l => l.Tag == tag);
        }
        set
        {
            // The list clears its selection while its items change.
            if (value is not null)
                Settings.UiLanguage = value.Tag;
        }
    }

    /// <summary>Whether the setting applies: not when the command line chose this run's language.</summary>
    public bool IsLanguageEditable => !Settings.UiLanguageFromCommandLine;

    /// <summary>Whether the chosen language isn't the one the viewer started in.</summary>
    public bool NeedsLanguageRestart => IsLanguageEditable && _languages.Resolve(Settings.UiLanguage).Name != _startedIn.Name;

    /// <summary>Restarts the viewer in the chosen language.</summary>
    public ICommand RestartCommand { get; }

    /// <inheritdoc />
    protected override void OnSettingChanged(string? propertyName)
    {
        if (propertyName != nameof(ViewerSettingsService.UiLanguage))
            return;
        OnPropertyChanged(nameof(SelectedLanguage));
        OnPropertyChanged(nameof(NeedsLanguageRestart));
    }

    /// <summary>The distance units offered.</summary>
    public static DistanceUnit[] AvailableDistanceUnits { get; } =
    [
        EncDotNet.S100.Viewer.DistanceUnit.NauticalMiles,
        EncDotNet.S100.Viewer.DistanceUnit.Metric,
        EncDotNet.S100.Viewer.DistanceUnit.Miles,
    ];

    /// <summary>The time formats offered.</summary>
    public static TimeFormat[] AvailableTimeFormats { get; } =
    [
        EncDotNet.S100.Viewer.TimeFormat.Local,
        EncDotNet.S100.Viewer.TimeFormat.Utc,
    ];

    /// <inheritdoc cref="ViewerSettingsService.DistanceUnit" />
    public DistanceUnit DistanceUnit
    {
        get => Settings.DistanceUnit;
        set => Settings.DistanceUnit = value;
    }

    /// <inheritdoc cref="ViewerSettingsService.SelectedTimeFormat" />
    public TimeFormat SelectedTimeFormat
    {
        get => Settings.SelectedTimeFormat;
        set => Settings.SelectedTimeFormat = value;
    }
}
