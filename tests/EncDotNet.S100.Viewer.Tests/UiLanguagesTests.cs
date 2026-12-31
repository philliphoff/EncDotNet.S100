using System.Globalization;
using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.PassageCheck;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Views.Settings;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>The UI language setting (#2248): which language a run uses, and Settings → General's list.</summary>
public sealed class UiLanguagesTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_path);

    private static UiLanguages Languages(string system = "en-US", params string[] translations) =>
        new((translations.Length == 0 ? ["fr", "pt-BR", "de"] : translations).Select(CultureInfo.GetCultureInfo), CultureInfo.GetCultureInfo(system));

    private ViewerSettingsService Settings(string? language = null, bool fromCommandLine = false) =>
        new(new ViewerSettings { SettingsFilePath = _path, UiLanguage = language, UiLanguageFromCommandLine = fromCommandLine });

    [Fact]
    public void English_comes_first_then_translations_by_their_own_names()
        => Assert.Equal(["English", "Deutsch", "Français", "Português (Brasil)"], Languages().Shipped.Select(UiLanguages.NativeName));

    [Theory]
    [InlineData("fr", "fr")]
    [InlineData("FR", "fr")]
    [InlineData("fr-CA", "fr")]
    [InlineData("pt-BR", "pt-BR")]
    [InlineData("en-GB", "en")]
    [InlineData("pt", "pt-BR")]
    [InlineData("pt-PT", "pt-BR")]
    [InlineData("nb", null)]
    [InlineData("not a language", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_tag_finds_its_shipped_language(string? tag, string? expected)
        => Assert.Equal(expected, Languages().Find(tag)?.Name);

    [Theory]
    [InlineData(null, "fr-CA", "fr")]
    [InlineData(null, "nb-NO", "en")]
    [InlineData("de", "fr-FR", "de")]
    [InlineData("en", "fr-FR", "en")]
    [InlineData("nb", "fr-FR", "fr")]
    public void The_setting_falls_back_to_the_system_then_English(string? tag, string system, string expected)
        => Assert.Equal(expected, Languages(system).Resolve(tag).Name);

    [Theory]
    [InlineData("nb-NO", "nb")]
    [InlineData("no", "nb")]
    [InlineData("nn", "nb")]
    [InlineData("nn-NO", "nb")]
    [InlineData("da-DK", "en")]
    public void Norwegian_systems_get_Bokmal(string system, string expected)
        => Assert.Equal(expected, Languages(system, "fr", "nb").Resolve(null).Name);

    [Fact]
    public void A_European_Portuguese_translation_comes_before_Brazilian()
        => Assert.Equal("pt-PT", Languages("pt-PT", "pt-BR", "pt-PT").Resolve(null).Name);

    [Theory]
    [InlineData("pt-PT", "pt-BR")]
    [InlineData("pt-AO", "pt-BR")]
    [InlineData("pt-BR", null)]
    public void Startup_switches_other_Portuguese_systems_to_Brazilian(string system, string? expected)
        => Assert.Equal(expected, Languages(system, "fr", "pt-BR").SwitchFor(null)?.Name);

    [Fact]
    public void A_Nynorsk_translation_comes_before_Bokmal()
        => Assert.Equal("nn", Languages("nn-NO", "nb", "nn").Resolve(null).Name);

    [Theory]
    [InlineData(null, "nn-NO", "nb")]
    [InlineData(null, "no", "nb")]
    [InlineData("fr", "nn-NO", "fr")]
    [InlineData("nn", "fr-FR", "nb")]
    [InlineData(null, "nb-NO", null)]
    [InlineData(null, "fr-CA", null)]
    [InlineData(null, "da-DK", null)]
    public void Startup_switches_only_when_dotnet_would_not_find_the_strings(string? tag, string system, string? expected)
        => Assert.Equal(expected, Languages(system, "fr", "nb").SwitchFor(tag)?.Name);

    [Fact]
    public void Every_translation_file_is_a_shipped_language()
    {
        var files = Directory.GetFiles(Path.Combine(RepositoryRoot(), "src", "EncDotNet.S100.Viewer", "Resources"), "Strings.*.resx")
            .Select(f => Path.GetFileNameWithoutExtension(f)["Strings.".Length..]);

        Assert.Equal(files.Append("en").Order(StringComparer.Ordinal), UiLanguages.Installed.Shipped.Select(l => l.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_choice_is_saved_and_needs_a_restart()
    {
        var settings = Settings();
        var calls = new List<string>();
        var page = TestSettings.General(settings, Languages(), calls);
        var changed = new List<string?>();
        page.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Equal("Same as the system (English)", page.SelectedLanguage.Name);
        Assert.False(page.NeedsLanguageRestart);

        page.SelectedLanguage = page.AvailableLanguages.Single(l => l.Tag == "fr");

        Assert.True(page.NeedsLanguageRestart);
        Assert.Contains(nameof(page.NeedsLanguageRestart), changed);
        Assert.Equal("fr", ViewerSettings.Load(_path).UiLanguage);
        page.RestartCommand.Execute(null);
        Assert.Equal(["Restart"], calls);

        // The same language as before, chosen by name: nothing to restart for.
        page.SelectedLanguage = page.AvailableLanguages.Single(l => l.Tag == "en");
        Assert.False(page.NeedsLanguageRestart);
    }

    [Fact]
    public void A_language_no_longer_shipped_shows_as_the_systems()
        => Assert.Null(TestSettings.General(Settings("nb"), Languages()).SelectedLanguage.Tag);

    [Fact]
    public void The_command_line_locks_the_choice_and_leaves_the_setting()
    {
        var options = new ViewerCommandSettings { SettingsPath = _path, Language = "en" };
        new ViewerSettings { SettingsFilePath = _path, UiLanguage = "fr" }.Save();

        var settings = StartupSettingsFactory.Create(options);

        Assert.True(settings.UiLanguageFromCommandLine);
        Assert.Equal("fr", settings.UiLanguage);
        Assert.False(StartupSettingsFactory.Create(new ViewerCommandSettings { SettingsPath = _path }).UiLanguageFromCommandLine);
        Assert.False(TestSettings.General(Settings("fr", fromCommandLine: true), Languages()).IsLanguageEditable);
    }

    [Fact]
    public void The_language_option_takes_a_shipped_language()
    {
        Assert.True(new ViewerCommandSettings { Language = "en-GB" }.Validate().Successful);
        Assert.False(new ViewerCommandSettings { Language = "tlh" }.Validate().Successful);
    }

    [Fact]
    public void The_language_option_also_takes_the_made_up_language()
    {
        Assert.True(new ViewerCommandSettings { Language = "qps-ploc" }.Validate().Successful);
        Assert.Equal("qps-ploc", Languages().FindForRun("QPS-ploc")?.Name, ignoreCase: true);
        Assert.Equal("fr", Languages().FindForRun("fr-CA")?.Name);
        Assert.Null(Languages().FindForRun("tlh"));

        // It's for one run: neither the list nor a saved setting has it.
        Assert.Null(Languages().Find("qps-ploc"));
    }

    [AvaloniaFact]
    public void The_list_is_hidden_while_English_is_the_only_language()
    {
        var only = new UiLanguages([], CultureInfo.GetCultureInfo("en-US"));
        using var host = ViewHost.Show(new GeneralSettingsPage { DataContext = TestSettings.General(Settings(), only) });
        Assert.DoesNotContain("Settings.Language", Visible<ComboBox>(host));
    }

    [AvaloniaFact]
    public void The_restart_button_shows_once_another_language_is_chosen()
    {
        using var host = ViewHost.Show(new GeneralSettingsPage { DataContext = TestSettings.General(Settings(), Languages()) });
        Assert.DoesNotContain("Settings.Language.Restart", Visible<Button>(host));
        var list = host.Find<ComboBox>(c => AutomationProperties.GetAutomationId(c) == "Settings.Language");

        list.SelectedIndex = 2;

        Assert.Contains("Settings.Language.Restart", Visible<Button>(host));
    }

    [Fact]
    public void Route_findings_have_no_wording_of_the_librarys_own()
    {
        // "—" is the same in every language.
        const string sameEverywhere = "NoValue";
        var missing = typeof(RouteFindingFormatter)
            .GetProperties(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(p => p.PropertyType == typeof(string) && p.GetMethod is { IsVirtual: true } && p.Name != sameEverywhere)
            .Where(p => typeof(ViewerFindingFormatter).GetProperty(p.Name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.DeclaringType != typeof(ViewerFindingFormatter))
            .Select(p => p.Name);

        Assert.Empty(missing);
    }

    private static IEnumerable<string?> Visible<T>(ViewHost host) where T : Control =>
        host.All<T>().Where(c => c.IsEffectivelyVisible).Select(AutomationProperties.GetAutomationId);

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "EncDotNet.S100.slnx")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("The repository root wasn't found.");
    }
}
