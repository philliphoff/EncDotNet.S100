using Avalonia.Controls;
using Avalonia.Input;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views.Settings;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Safety Height and Preferred Languages in Settings › Chart display (design
/// note <c>catalogue-versions-ux.md</c> D11–D14).
/// </summary>
public sealed class MarinerLanguagesSettingsTests : IDisposable
{
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), "s100-languages-" + Guid.NewGuid().ToString("N") + ".json");

    public void Dispose()
    {
        if (File.Exists(_settingsFile))
            File.Delete(_settingsFile);
    }

    // ---- Safety Height ----

    [Fact]
    public void Safety_height_defaults_to_the_mariner_default_and_reaches_the_snapshot()
    {
        var settings = Service();

        Assert.Equal(MarinerSettings.Default.SafetyHeight.TotalMetres, settings.SafetyHeight);

        settings.SafetyHeight = 32.5;
        Assert.Equal(32.5, settings.BuildMarinerSettings().SafetyHeight.TotalMetres, 6);
        Assert.Equal(32.5, Reload().SafetyHeight);
    }

    [Fact]
    public void Safety_height_is_typed_in_metres_or_feet_and_a_bad_value_reverts()
    {
        var settings = Service();
        var page = Page(settings);
        var raised = new List<string?>();
        page.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        page.SafetyHeightDisplay = "25";
        Assert.Equal(25, settings.SafetyHeight, 6);

        // Not a positive number: the value stays and the box is told to show it again.
        raised.Clear();
        page.SafetyHeightDisplay = "-3";
        page.SafetyHeightDisplay = "high";
        Assert.Equal(25, settings.SafetyHeight, 6);
        Assert.Equal(2, raised.Count(n => n == nameof(ChartSettingsPageViewModel.SafetyHeightDisplay)));

        // With feet for depths, heights are in feet too (fathoms make no sense for a height).
        settings.SelectedDepthUnit = DepthUnit.FathomsFeet;
        Assert.Equal(DepthUnit.Feet, settings.HeightUnit);
        Assert.Contains(nameof(ChartSettingsPageViewModel.SafetyHeightDisplay), raised);
        page.SafetyHeightDisplay = "100";
        Assert.Equal(30.48, settings.SafetyHeight, 2);
    }

    // ---- The stored list ----

    [Fact]
    public void A_legacy_national_language_becomes_a_one_row_list()
    {
        var settings = new ViewerSettingsService(new ViewerSettings { SettingsFilePath = _settingsFile, NationalLanguage = "fre" });

        Assert.Equal(["fra"], settings.PreferredLanguageCodes);
        Assert.Equal(PreferredLanguages.Of("fra"), settings.BuildMarinerSettings().PreferredLanguages);
    }

    [Fact]
    public void No_stored_language_is_the_system_language()
    {
        var settings = Service();

        Assert.Equal([ViewerSettingsService.SystemLanguage], settings.PreferredLanguageCodes);
    }

    [Fact]
    public void Saving_the_list_normalises_it_and_drops_the_legacy_value()
    {
        var stored = new ViewerSettings { SettingsFilePath = _settingsFile, NationalLanguage = "eng" };
        var settings = new ViewerSettingsService(stored);
        var mariner = 0;
        settings.MarinerChanged += () => mariner++;

        settings.PreferredLanguageCodes = ["GER", "fra", "deu", "x1", ""];

        Assert.Equal(["deu", "fra", ViewerSettingsService.SystemLanguage], settings.PreferredLanguageCodes);
        Assert.Null(stored.NationalLanguage);
        Assert.Equal(1, mariner);
        Assert.Equal(["deu", "fra", ViewerSettingsService.SystemLanguage], Reload().PreferredLanguageCodes);

        // The system row becomes the UI language's code, or nothing for the invariant culture.
        var built = settings.BuildMarinerSettings().PreferredLanguages;
        Assert.Equal(["deu", "fra"], built.Take(2));
        Assert.Equal(ViewerSettingsService.SystemLanguageCode is null ? 2 : 3, built.Count);
    }

    // ---- The list view model ----

    [Fact]
    public void Rows_are_numbered_named_and_bounded()
    {
        var settings = Service();
        settings.PreferredLanguageCodes = ["fra", "eng"];
        var vm = new PreferredLanguagesViewModel(settings);

        Assert.Equal(["fra", "eng"], vm.Rows.Select(r => r.Code));
        var french = vm.Rows[0];
        Assert.Equal("1, " + Name("fra") + " fra", french.AccessibleName);
        Assert.False(french.CanMoveUp);
        Assert.True(french.CanMoveDown);
        Assert.True(french.CanRemove);
        Assert.False(vm.Rows[1].CanMoveDown);
        Assert.Equal("Move " + Name("fra") + " up (Alt+Up)", french.MoveUpTooltip);
        Assert.Equal(
            "Charts drawn with S-101 2.0.0, and S-401 inland charts, use only the first language, " + Name("fra") + ".",
            vm.FirstOnlyNote);
    }

    [Fact]
    public void Moving_and_removing_keep_the_selection_on_the_row_that_takes_focus()
    {
        var settings = Service();
        settings.PreferredLanguageCodes = ["fra", "eng", "deu"];
        var vm = new PreferredLanguagesViewModel(settings);
        var focused = new List<string>();
        vm.FocusRequested += row => focused.Add(row.Code);

        vm.MoveDownCommand.Execute(vm.Rows[0]);
        Assert.Equal(["eng", "fra", "deu"], settings.PreferredLanguageCodes);
        Assert.Equal("fra", vm.SelectedRow?.Code);

        vm.MoveUpCommand.Execute(vm.Rows[0]); // already first: nothing happens
        Assert.Equal(["eng", "fra", "deu"], settings.PreferredLanguageCodes);

        vm.RemoveCommand.Execute(vm.Rows[1]);
        Assert.Equal(["eng", "deu"], settings.PreferredLanguageCodes);
        Assert.Equal("deu", vm.SelectedRow?.Code);

        vm.RemoveCommand.Execute(vm.Rows[1]); // the last row: focus goes to the one before
        Assert.Equal("eng", vm.SelectedRow?.Code);

        // The only row stays.
        Assert.False(vm.Rows.Single().CanRemove);
        vm.RemoveCommand.Execute(vm.Rows[0]);
        Assert.Equal(["eng"], settings.PreferredLanguageCodes);
        Assert.Null(vm.FirstOnlyNote);
        Assert.Equal(["fra", "deu", "eng"], focused);
    }

    [Fact]
    public void The_add_box_takes_a_name_a_code_or_a_bibliographic_alias()
    {
        var settings = Service();
        settings.PreferredLanguageCodes = ["eng"];
        var vm = new PreferredLanguagesViewModel(settings);

        // A name from the offered languages.
        vm.AddText = Name("fra");
        Assert.True(vm.CanAdd);
        vm.AddCommand.Execute(null);
        Assert.Equal(["eng", "fra"], settings.PreferredLanguageCodes);
        Assert.Equal(string.Empty, vm.AddText);

        // A /B code offers its /T form.
        vm.AddText = "ger";
        Assert.Equal(Name("deu") + " deu · from ger", vm.AddOptions[0].Label);
        Assert.True(vm.CanAdd);
        vm.AddCommand.Execute(null);
        Assert.Equal("deu", settings.PreferredLanguageCodes[^1]);

        // A known code that isn't offered.
        vm.AddText = "cym";
        Assert.Contains(vm.AddOptions, o => o.Code == "cym");
        vm.AddCommand.Execute(null);
        Assert.Equal("cym", settings.PreferredLanguageCodes[^1]);
    }

    [Fact]
    public void The_add_box_explains_what_it_cannot_add()
    {
        var settings = Service();
        settings.PreferredLanguageCodes = ["deu"];
        var vm = new PreferredLanguagesViewModel(settings);

        vm.AddText = "fr";
        Assert.False(vm.CanAdd);
        Assert.Null(vm.AddError); // still a prefix of offered codes

        vm.AddText = "qx";
        Assert.Equal("Needs three letters", vm.AddError);

        vm.AddText = "qqq";
        Assert.Equal("\"qqq\" isn't an ISO 639-2 language code. Use three letters, such as fra or eng.", vm.AddError);

        vm.AddText = "ger";
        Assert.False(vm.CanAdd);
        Assert.Equal(Name("deu") + " is already in the list.", vm.AddError);
        Assert.True(vm.HasAddError);

        vm.AddText = string.Empty;
        Assert.False(vm.HasAddError);
    }

    [Fact]
    public void A_removed_system_language_is_offered_again()
    {
        var settings = Service();
        settings.PreferredLanguageCodes = ["eng"];
        var vm = new PreferredLanguagesViewModel(settings);

        var system = Assert.Single(vm.AddOptions, o => o.Code == ViewerSettingsService.SystemLanguage);
        vm.AddText = system.Label;
        vm.AddCommand.Execute(null);

        Assert.Equal(["eng", ViewerSettingsService.SystemLanguage], settings.PreferredLanguageCodes);
        Assert.Equal(PreferredLanguagesViewModel.SystemName, vm.Rows[1].Name);
    }

    // ---- The page ----

    [AvaloniaFact]
    public void The_page_lists_the_languages_and_drives_them_by_id()
    {
        var settings = Service();
        settings.PreferredLanguageCodes = ["fra", "eng"];
        var page = Page(settings);
        using var host = ViewHost.Show(new ChartSettingsPage { DataContext = page }, 700, 2600);

        Assert.True(host.IsShown("Settings.SafetyHeight"));
        Assert.False(host.IsShown("Settings.NationalLanguage"));
        var rows = host.FindAll<ListBoxItem>("Settings.PreferredLanguages.Row");
        Assert.Equal(2, rows.Count);
        Assert.Equal("1, " + Name("fra") + " fra", Avalonia.Automation.AutomationProperties.GetName(rows[0]));
        Assert.True(host.IsShown("Settings.PreferredLanguages.Note"));
        Assert.False(host.IsShown("Settings.PreferredLanguages.Error"));

        // Move English up with its row button.
        host.Click(host.Find<Button>("Settings.PreferredLanguages.Row.MoveUp", rows[1]));
        host.Settle();
        Assert.Equal(["eng", "fra"], settings.PreferredLanguageCodes);

        // Add German by its bibliographic code with the Add button.
        var box = host.Find<AutoCompleteBox>("Settings.PreferredLanguages.Add");
        box.Text = "ger";
        host.Settle();
        host.Click(host.Find<Button>("Settings.PreferredLanguages.AddButton"));
        host.Settle();
        Assert.Equal(["eng", "fra", "deu"], settings.PreferredLanguageCodes);

        // A code that isn't one shows the error line.
        box.Text = "qqq";
        host.Settle();
        Assert.True(host.IsShown("Settings.PreferredLanguages.Error"));

        // Delete on the selected row removes it.
        page.Languages.SelectedRow = page.Languages.Rows[2];
        host.Settle();
        var list = host.Find<ListBox>("Settings.PreferredLanguages");
        list.ContainerFromIndex(2)?.Focus();
        host.Press(PhysicalKey.Delete);
        host.Settle();
        Assert.Equal(["eng", "fra"], settings.PreferredLanguageCodes);

        // Down to one: its remove button is off and the note goes.
        host.Click(host.Find<Button>("Settings.PreferredLanguages.Row.Remove", host.FindAll<ListBoxItem>("Settings.PreferredLanguages.Row")[1]));
        host.Settle();
        var last = host.FindAll<ListBoxItem>("Settings.PreferredLanguages.Row").Single();
        Assert.False(host.Find<Button>("Settings.PreferredLanguages.Row.Remove", last).IsEnabled);
        Assert.False(host.IsShown("Settings.PreferredLanguages.Note"));
    }

    private ViewerSettingsService Service() => new(new ViewerSettings { SettingsFilePath = _settingsFile });

    private ViewerSettingsService Reload() => new(ViewerSettings.Load(_settingsFile));

    private static ChartSettingsPageViewModel Page(ViewerSettingsService settings) =>
        new(settings, new TideStationListViewModel(TideTestLists.Missing()));

    private static string Name(string code) => PreferredLanguagesViewModel.LanguageName(code);
}
