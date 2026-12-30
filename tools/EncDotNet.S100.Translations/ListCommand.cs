using System.ComponentModel;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Translations;

/// <summary>An entry as the <c>list</c> command gives it.</summary>
/// <param name="Table">The table, such as <c>Strings</c>.</param>
/// <param name="Key">The resource name in the translated file.</param>
/// <param name="State">How far it is.</param>
/// <param name="Safety">Whether a person should approve it, because a wrong translation could endanger a vessel.</param>
/// <param name="English">The text to translate.</param>
/// <param name="Comment">The note to translators, if there is one.</param>
/// <param name="Translation">The translation there is, if there is one.</param>
/// <param name="Terms">The glossary terms in the English text.</param>
/// <param name="Keep">The text in it that isn't translated.</param>
internal sealed record ListedEntry(
    string Table, string Key, EntryState State, bool Safety, string English, string? Comment, string? Translation,
    IReadOnlyList<ListedTerm> Terms, IReadOnlyList<string> Keep);

/// <summary>The JSON of the <c>list</c> command.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    WriteIndented = true)]
[JsonSerializable(typeof(IReadOnlyList<ListedEntry>))]
internal sealed partial class ListJson : JsonSerializerContext
{
    private static ListJson? _readable;

    /// <summary>JSON that keeps accents and arrows readable. It is written to files and terminals, never into HTML.</summary>
    public static ListJson Readable
        => _readable ??= new(new JsonSerializerOptions(Default.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
}

/// <summary>The <c>list</c> command: the entries of a language that need work.</summary>
internal sealed class ListCommand : Command<ListCommand.Settings>
{
    /// <summary>The options.</summary>
    internal sealed class Settings : LanguageSettings
    {
        [CommandOption("-s|--state <STATE>")]
        [Description("Which entries: missing, outdated, machine or reviewed. Repeat it for more. Default: missing and outdated.")]
        public EntryState[] States { get; set; } = [];

        [CommandOption("--safety")]
        [Description("Only safety-relevant entries, whose translations a person should approve.")]
        public bool Safety { get; set; }

        [CommandOption("--json")]
        [Description("Write JSON, with the English text, the note to translators, the glossary terms and the translation there is.")]
        public bool Json { get; set; }
    }

    /// <inheritdoc />
    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        var states = settings.States is { Length: > 0 } chosen ? chosen : [EntryState.Missing, EntryState.Outdated];
        var entries = Find(settings.Tables(), Glossary.Load(settings.Root ?? ""), settings.Language, states, settings.Safety);
        if (settings.Json)
        {
            Console.WriteLine(JsonSerializer.Serialize(entries, ListJson.Readable.IReadOnlyListListedEntry));
            return 0;
        }

        foreach (var entry in entries)
            Console.WriteLine($"{entry.State}\t{entry.Table}\t{entry.Key}\t{(entry.Safety ? "[safety] " : "")}{entry.English.ReplaceLineEndings(" ")}");
        return 0;
    }

    /// <summary>Finds the entries of a language in some states.</summary>
    /// <param name="tables">The tables.</param>
    /// <param name="glossary">The glossary.</param>
    /// <param name="language">The language tag.</param>
    /// <param name="states">The states.</param>
    /// <param name="safetyOnly">Whether to leave out entries that aren't safety-relevant.</param>
    internal static IReadOnlyList<ListedEntry> Find(
        IReadOnlyList<ResourceTable> tables, Glossary glossary, string language, IReadOnlyCollection<EntryState> states, bool safetyOnly)
        =>
        [
            .. from table in tables
               let file = table.Translations.GetValueOrDefault(language)
               let check = TranslationCheck.Run(
                   ResourceFile.Load(table.Path).Entries,
                   file is null ? [] : ResourceFile.Load(file).Entries,
                   CultureInfo.GetCultureInfo(language))
               from entry in check.Entries
               where states.Contains(entry.State) && (entry.Source.IsSafety || !safetyOnly)
               select new ListedEntry(
                   table.Name, entry.Source.Key, entry.State, entry.Source.IsSafety,
                   entry.Source.English, entry.Source.Comment, entry.Translation?.Value,
                   glossary.FindTerms(entry.Source.English, language), glossary.FindKept(entry.Source.English)),
        ];
}
