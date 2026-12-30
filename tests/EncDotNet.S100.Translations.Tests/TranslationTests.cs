using System.Globalization;
using System.Text.Json;

namespace EncDotNet.S100.Translations.Tests;

/// <summary>The translation tool (#2250), run on a small repository of its own.</summary>
public sealed class TranslationTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("translations-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Without_translations_there_is_nothing_to_fail()
    {
        Write("Strings.resx", ("Close", "Close", null));

        var (report, problems) = Check();

        Assert.Empty(problems);
        Assert.Contains("There are no translations yet.", report);
    }

    [Fact]
    public void Missing_and_outdated_translations_are_reported_but_do_not_fail()
    {
        Write("Strings.resx", ("Close", "Close", null), ("Open", "Open", null), ("Save", "Save as", null), ("Undo", "Undo", null));
        Write("Strings.fr.resx",
            ("Close", "Fermer", Reviewed("Close")), ("Open", "Ouvrir", Machine("Open")), ("Save", "Enregistrer", Reviewed("Save")));

        var (report, problems) = Check();

        Assert.Empty(problems);
        Assert.Contains("| fr | 4 | 75% | 1 | 1 | 1 | 1 | 0 | 0 |", report);
    }

    [Theory]
    [InlineData("{0:0.0} m", "{0:0.0} m", null)]
    [InlineData("{0} of {1}", "{1}: {0}", null)]
    [InlineData("{0} of {1}", "{0}", "lacks {1}")]
    [InlineData("{0:0.0} m", "{0} m", "lacks {0:0.0}")]
    [InlineData("{0} m", "{0} {1}", "has {1}")]
    [InlineData("{0} m", "{0 m", "composite format")]
    [InlineData("Close", "Fermer {0}", "has {0}")]
    [InlineData("Close", " ", "empty")]
    [InlineData("A { brace", "Une { accolade", null)]
    public void Placeholders_have_to_match_the_English(string english, string french, string? problem)
    {
        Write("Strings.resx", ("Text", english, null));
        Write("Strings.fr.resx", ("Text", french, Reviewed(english)));

        AssertProblem(problem);
    }

    [Theory]
    [InlineData("fr", "one", "{0} navire", null)]
    // French also uses this form for 0, and Russian for 21.
    [InlineData("fr", "one", "Un navire", "lacks {0}")]
    [InlineData("ru", "one", "Судно", "lacks {0}")]
    [InlineData("de", "one", "Ein Schiff", null)]
    [InlineData("ar", "two", "سفينتان", null)]
    [InlineData("pl", "few", "{0:N0} statki", null)]
    [InlineData("pl", "few", "statki", "lacks {0:N0}")]
    // The form PluralText falls back to, though no whole number takes it.
    [InlineData("pl", "other", "{0:N0} statku", null)]
    [InlineData("fr", "few", "{0:N0} navires", "no such plural form")]
    [InlineData("ja", "one", "{0:N0}隻", "no such plural form")]
    public void Plural_forms_are_those_of_the_language(string language, string category, string text, string? problem)
    {
        Write("Strings.resx", ("Ships_one", "{0} ship", null), ("Ships_other", "{0:N0} ships", null));
        Write($"Strings.{language}.resx", ($"Ships_{category}", text, Reviewed(category == "one" ? "{0} ship" : "{0:N0} ships")));

        AssertProblem(problem);
    }

    [Fact]
    public void Each_plural_form_of_the_language_is_listed()
    {
        Write("Strings.resx", ("Ships_one", "{0} ship", "Vessels."), ("Ships_other", "{0} ships", null), ("Any_other", "Any other", null));

        var entries = ListCommand.Find(ResourceTable.Find(_root), Glossary.Empty, "pl", [EntryState.Missing], safetyOnly: false);

        Assert.Equal(["Any_other", "Ships_few", "Ships_many", "Ships_one"], entries.Select(e => e.Key).Order(StringComparer.Ordinal));
        Assert.Equal("{0} ship", entries.Single(e => e.Key == "Ships_one").English);
        Assert.Equal("{0} ships", entries.Single(e => e.Key == "Ships_few").English);
        Assert.All(entries.Where(e => e.Key != "Any_other"), e => Assert.Equal("Vessels.", e.Comment));
    }

    [Fact]
    public void Orphaned_and_repeated_and_unmarked_entries_fail()
    {
        Write("Strings.resx", ("Close", "Close", null), ("Open", "Open", null));
        Write("Strings.fr.resx",
            ("Gone", "Parti", Reviewed("Gone")), ("Open", "Ouvrir", Reviewed("Open")), ("Open", "Ouvre", Reviewed("Open")), ("Close", "Fermer", "Button"));

        var (_, problems) = Check();

        Assert.Equal(3, problems.Count);
        Assert.Contains(problems, p => p.StartsWith("src/Strings.fr.resx:3: Gone: There is no such English string", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("Open: It is in the file more than once.", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("Close: Its comment doesn't say", StringComparison.Ordinal));
    }

    [Fact]
    public void Safety_wording_nobody_approved_is_counted_and_listed_but_kept()
    {
        Write("Strings.resx",
            ("A", "Too shallow", "Safety: a verdict."), ("B", "No danger found", "Safety: a verdict."), ("C", "Alarm", "Safety: a title."),
            ("D", "Alert", "Safety: a title."), ("E", "Close", null));
        Write("Strings.fr.resx",
            ("A", "Trop peu profond", Machine("Too shallow")), ("B", "Aucun danger", Reviewed("No danger")), ("C", "Alarme", Reviewed("Alarm")),
            ("E", "Fermer", Machine("Close")));

        var (report, problems) = Check();

        Assert.Empty(problems);
        Assert.Contains("| fr | 5 | 80% | 1 | 2 | 1 | 1 | 2 | 0 |", report);
        Assert.Empty(PruneCommand.Run(ResourceTable.Find(_root), "fr"));
        var toApprove = ListCommand.Find(ResourceTable.Find(_root), Glossary.Empty, "fr", [EntryState.Machine, EntryState.Outdated], safetyOnly: true);
        Assert.Equal(["A", "B"], toApprove.Select(e => e.Key));
        Assert.All(toApprove, e => Assert.True(e.Safety));
    }

    [Fact]
    public void Prune_removes_only_what_a_change_to_the_English_broke()
    {
        Write("Strings.resx", ("Kept", "Kept", null), ("Old", "New words", null), ("Lost", "Depth", null), ("Typo", "{0} m", null));
        Write("Strings.fr.resx",
            ("Kept", "Gardé", Reviewed("Kept")),
            ("Old", "Anciens mots", Reviewed("Old words")),
            ("Lost", "Profondeur {0}", Reviewed("Depth {0}")),
            ("Gone", "Parti", Reviewed("Gone")),
            // A mistake in a current translation is for its author to fix.
            ("Typo", "{1} m", Reviewed("{0} m")));

        Assert.Contains("prune --language fr", Check().Report);
        Assert.Equal(["Gone", "Lost"], PruneCommand.Run(ResourceTable.Find(_root), "fr").Order(StringComparer.Ordinal));

        Assert.Equal(Resx(
            ("Kept", "Gardé", Reviewed("Kept")), ("Old", "Anciens mots", Reviewed("Old words")), ("Typo", "{1} m", Reviewed("{0} m"))), Read("Strings.fr.resx"));
        Assert.Contains("Typo", Assert.Single(Check().Problems));
    }

    [Fact]
    public void Mark_records_the_English_and_changes_nothing_else()
    {
        Write("Strings.resx", ("Menu_Open", "Open", null), ("Menu_Save", "Save", null), ("Title", "Charts", null));
        Write("Strings.fr.resx", ("Menu_Open", "Ouvrir", null), ("Menu_Save", "Enregistrer", Machine("Save")), ("Title", "Cartes", Machine("Charts")));

        Assert.Equal(2, MarkCommand.Run(ResourceTable.Find(_root), "fr", ["Menu_*"], TranslationStatus.Reviewed));

        Assert.Equal(Resx(
            ("Menu_Open", "Ouvrir", Reviewed("Open")), ("Menu_Save", "Enregistrer", Reviewed("Save")), ("Title", "Cartes", Machine("Charts"))), Read("Strings.fr.resx"));
    }

    [Fact]
    public void Every_table_counts_and_built_copies_do_not()
    {
        Write("A/Strings.resx", ("Close", "Close", null));
        Write("A/Strings.fr.resx", ("Close", "Fermer", Reviewed("Close")));
        Write("A/obj/Copy.resx", ("Close", "Close", null));
        Write("B/Text.resx", ("Open", "Open", null));

        Assert.Contains("| fr | 2 | 50% | 1 | 0 | 0 | 1 | 0 | 0 |", Check().Report);
    }

    [Theory]
    [InlineData("fr-ca")]
    [InlineData("french")]
    public void A_file_for_a_language_that_would_never_load_fails(string tag)
    {
        Write("Strings.resx", ("Close", "Close", null));
        Write($"Strings.{tag}.resx", ("Close", "Fermer", Reviewed("Close")));

        Assert.Contains($"'{tag}' isn't a language tag", Assert.Single(Check().Problems));
    }

    [Fact]
    public void Annotations_name_the_file_and_line()
    {
        Write("Strings.resx", ("Close", "100%", null));
        Write("Strings.fr.resx", ("Close", "100% {0}", Reviewed("100%")));

        var (_, problems) = CheckCommand.Run(_root, ResourceTable.Find(_root), annotate: true);

        Assert.Equal("::error file=src/Strings.fr.resx,line=3::Close: It has {0}, which the English doesn't.", Assert.Single(problems));
    }

    [Fact]
    public void The_list_is_JSON_a_translator_can_read()
    {
        Write("Strings.resx", ("Depth", "Depth — “{0}”", "Safety: a heading."));

        var entries = ListCommand.Find(ResourceTable.Find(_root), Glossary.Empty, "fr", [EntryState.Missing], safetyOnly: false);
        var json = JsonSerializer.Serialize(entries, ListJson.Readable.IReadOnlyListListedEntry);

        Assert.Contains("\"english\": \"Depth — “{0}”\"", json);
        Assert.Contains("\"state\": \"Missing\"", json);
        Assert.Contains("\"safety\": true", json);
        Assert.DoesNotContain("\"translation\"", json);
    }

    [Theory]
    [InlineData("machine 1a2b3c4d", true)]
    [InlineData(" reviewed  1a2b3c4d\n", true)]
    [InlineData("reviewed", false)]
    [InlineData("reviewed 1A2B3C4D", false)]
    [InlineData("approved 1a2b3c4d", false)]
    [InlineData(null, false)]
    public void States_are_read_from_comments(string? comment, bool valid)
        => Assert.Equal(valid, TranslationState.Parse(comment) is not null);

    [Fact]
    public void The_list_gives_the_terms_and_the_text_to_keep()
    {
        Write("Strings.resx", ("A", "Own ships on S-101: {0:N0} m, the ship's draught", null));
        var glossary = new Glossary(new(
            [new("ship", "A vessel."), new("own ship", "The user's."), new("draft", "Depth.", ["draught"])],
            [new("Names", ["N0"]), new("Numbers", Pattern: @"S-\d+"), new("Units", Pattern: @"(?<=\} )m")]));
        glossary.SetTranslations("fr", new Dictionary<string, string> { ["draft"] = "tirant d'eau" });

        var entry = Assert.Single(ListCommand.Find(ResourceTable.Find(_root), glossary, "fr", [EntryState.Missing], safetyOnly: false));

        Assert.Equal(["own ship", "ship", "draft"], entry.Terms.Select(t => t.Term));
        Assert.Equal([null, null, "tirant d'eau"], entry.Terms.Select(t => t.Translation));
        Assert.Equal(["S-101", "m"], entry.Keep);
    }

    [Fact]
    public void A_term_is_in_the_glossary_once()
        => Assert.Throws<InvalidDataException>(() => new Glossary(new([new("draft", "Depth."), new("draught", "Depth.", ["Draft"])], [])));

    [Fact]
    public void The_repositorys_own_glossary_is_valid()
    {
        var root = ResourceTable.FindRoot(AppContext.BaseDirectory);
        Assert.NotNull(root);
        var glossary = Glossary.Load(root);

        Assert.NotEmpty(glossary.Content.Terms);
        Assert.All(glossary.Content.Terms, t => Assert.False(string.IsNullOrWhiteSpace(t.Meaning), t.Term));
        Assert.All(glossary.Content.Keep, k => Assert.True(k.Words is { Count: > 0 } ^ k.Pattern is not null, k.Reason));
        Assert.Equal(["SoundCharts", "S-101", "NM", "UKC"], glossary.FindKept("SoundCharts: S-101, {0:0.0} NM, UKC"));
        Assert.Equal(["draft", "own ship"], glossary.FindTerms("Draught of own ship", "fr").Select(t => t.Term));
        Assert.Equal(["tide station"], glossary.FindTerms("The station list is up to date.", "fr").Select(t => t.Term));
        Assert.Equal(["route check"], glossary.FindTerms("Your check settings", "fr").Select(t => t.Term));
    }

    [Fact]
    public void The_repositorys_own_translations_are_valid()
    {
        var root = ResourceTable.FindRoot(AppContext.BaseDirectory);
        Assert.NotNull(root);
        var tables = ResourceTable.Find(root);

        Assert.Contains(tables, t => t.Name == "Strings");
        Assert.Contains(tables, t => t.Name == "LibraryText");
        Assert.Empty(CheckCommand.Run(root, tables, annotate: false).Problems);
        // Every English text can be translated: none has braces that can't be checked.
        Assert.All(tables, t => Assert.All(
            SourceText.For(ResourceFile.Load(t.Path).Entries, new PluralForms(CultureInfo.GetCultureInfo("ar"))), s => Assert.NotNull(s.Allowed)));
    }

    private static string Reviewed(string english) => $"reviewed {TranslationState.Hash(english)}";

    private static string Machine(string english) => $"machine {TranslationState.Hash(english)}";

    private static string Resx(params (string Key, string Value, string? Comment)[] entries)
        => "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<root>\n"
            + string.Concat(entries.Select(e =>
                $"  <data name=\"{e.Key}\" xml:space=\"preserve\">\n    <value>{e.Value}</value>\n"
                + (e.Comment is null ? "" : $"    <comment>{e.Comment}</comment>\n")
                + "  </data>\n"))
            + "</root>\n";

    private (string Report, IReadOnlyList<string> Problems) Check()
        => CheckCommand.Run(_root, ResourceTable.Find(_root), annotate: false);

    private void AssertProblem(string? problem)
    {
        var problems = Check().Problems;
        if (problem is null)
            Assert.Empty(problems);
        else
            Assert.Contains(problem, Assert.Single(problems));
    }

    private void Write(string name, params (string Key, string Value, string? Comment)[] entries)
    {
        var path = Path.Combine(_root, "src", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Resx(entries));
    }

    private string Read(string name) => File.ReadAllText(Path.Combine(_root, "src", name));
}
