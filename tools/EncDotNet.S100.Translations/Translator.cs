using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml;

namespace EncDotNet.S100.Translations;

/// <summary>What a translation service answers.</summary>
/// <param name="Translations">The translations.</param>
internal sealed record ServiceTranslations(IReadOnlyList<ServiceTranslation> Translations);

/// <summary>A translation in an answer.</summary>
/// <param name="Id">The number of the text in the question.</param>
/// <param name="Text">The translation.</param>
internal sealed record ServiceTranslation(int Id, string Text);

/// <summary>A glossary term to choose a translation for.</summary>
internal sealed record TermToTranslate(int Id, string Term, string Meaning, IReadOnlyList<string>? Forms = null);

/// <summary>A string near the ones to translate, for context.</summary>
internal sealed record NearbyText(string Key, string English, string? Translation = null);

/// <summary>A string to translate.</summary>
/// <param name="Id">Its number in the question.</param>
/// <param name="Key">The resource name.</param>
/// <param name="English">The text.</param>
/// <param name="Note">The note to translators.</param>
/// <param name="Plural">Which numbers this plural form is for.</param>
/// <param name="Previous">The translation of an earlier version of the English.</param>
internal sealed record TextToTranslate(int Id, string Key, string English, string? Note = null, string? Plural = null, string? Previous = null);

/// <summary>A question about strings.</summary>
internal sealed record StringQuestion(
    IReadOnlyList<ListedTerm> Terms, IReadOnlyList<string> Keep, IReadOnlyList<NearbyText> Nearby, IReadOnlyList<TextToTranslate> Strings);

/// <summary>The JSON sent to and read from a translation service.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(ServiceTranslations))]
[JsonSerializable(typeof(StringQuestion))]
[JsonSerializable(typeof(IReadOnlyList<TermToTranslate>))]
internal sealed partial class ServiceJson : JsonSerializerContext
{
    private static ServiceJson? _readable;

    /// <summary>JSON that keeps accents readable, which also takes fewer tokens.</summary>
    public static ServiceJson Readable
        => _readable ??= new(new JsonSerializerOptions(Default.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
}

/// <summary>What was done for one language.</summary>
/// <param name="Language">The language tag.</param>
/// <param name="Waiting">How many strings needed translating.</param>
internal sealed record LanguageResult(string Language, int Waiting)
{
    /// <summary>How many strings were sent.</summary>
    public int Asked { get; set; }

    /// <summary>How many translations were written.</summary>
    public int Translated { get; set; }

    /// <summary>The glossary terms that got a translation, with it.</summary>
    public List<(string Term, string Translation)> Terms { get; } = [];

    /// <summary>What didn't get a translation, and why.</summary>
    public List<string> Failures { get; } = [];
}

/// <summary>What a run did.</summary>
/// <param name="Languages">The languages.</param>
/// <param name="InputTokens">Tokens read.</param>
/// <param name="OutputTokens">Tokens written.</param>
internal sealed record TranslatorResult(IReadOnlyList<LanguageResult> Languages, long InputTokens, long OutputTokens)
{
    /// <summary>Whether there was something to translate and none of it was.</summary>
    public bool Failed => Languages.Any(l => l.Waiting > 0) && Languages.All(l => l.Translated == 0);
}

/// <summary>
/// Translates what is missing or outdated: first the glossary terms that have
/// no translation yet, so that every string uses the same ones, then the strings.
/// </summary>
internal sealed partial class Translator
{
    /// <summary>How many strings are in one question.</summary>
    internal const int StringsPerRequest = 40;

    private const int NearbyDistance = 2;

    private readonly string _root;
    private readonly ITranslationService _service;
    private readonly Glossary _glossary;
    private long _inputTokens;
    private long _outputTokens;

    /// <summary>Creates a translator.</summary>
    /// <param name="root">The repository.</param>
    /// <param name="service">What translates.</param>
    public Translator(string root, ITranslationService service)
    {
        _root = root;
        _service = service;
        _glossary = Glossary.Load(root);
    }

    /// <summary>Translates, and writes the files.</summary>
    /// <param name="languages">The language tags.</param>
    /// <param name="limit">The most strings to translate in each language. When more are waiting, they are taken from all parts of the program.</param>
    /// <param name="cancellationToken">Stops without writing what isn't done.</param>
    public async Task<TranslatorResult> RunAsync(IReadOnlyList<string> languages, int limit, CancellationToken cancellationToken)
    {
        var work = languages.Select(language => new LanguageWork(_root, language)).Where(w => w.Result.Waiting > 0).ToList();
        var ready = await ChooseTermsAsync(work, cancellationToken);
        await TranslateStringsAsync(ready, limit, cancellationToken);
        return new([.. work.Select(w => w.Result)], _inputTokens, _outputTokens);
    }

    /// <summary>What to tell people about a run, in Markdown.</summary>
    /// <param name="result">The run.</param>
    internal static string Report(TranslatorResult result)
    {
        const int maxListed = 50;
        if (result.Languages.Count == 0)
            return "## Translated now\n\nEverything was already translated.\n";

        var report = new StringBuilder("## Translated now\n\n| Language | Translated | Failed | Still waiting |\n|---|--:|--:|--:|\n");
        foreach (var l in result.Languages)
            report.Append(CultureInfo.InvariantCulture, $"| {l.Language} | {l.Translated} | {l.Asked - l.Translated} | {l.Waiting - l.Translated} |\n");
        report.Append(CultureInfo.InvariantCulture,
            $"\nClaude read {result.InputTokens:N0} tokens and wrote {result.OutputTokens:N0}, about ${ClaudeTranslationService.Cost(result.InputTokens, result.OutputTokens):0.00}.\n");

        foreach (var l in result.Languages)
        {
            if (l.Terms.Count > 0)
            {
                report.Append(CultureInfo.InvariantCulture,
                    $"\n### Glossary terms chosen for {l.Language}\n\nEvery later translation uses these, so check them first.\n\n<details><summary>{l.Terms.Count} terms</summary>\n\n");
                foreach (var (term, translation) in l.Terms)
                    report.Append(CultureInfo.InvariantCulture, $"- {term}: {translation}\n");
                report.Append("\n</details>\n");
            }

            if (l.Failures.Count > 0)
            {
                report.Append(CultureInfo.InvariantCulture, $"\n### Not translated into {l.Language}\n\nThe next run tries these again.\n\n");
                foreach (var failure in l.Failures.Take(maxListed))
                    report.Append(CultureInfo.InvariantCulture, $"- {failure}\n");
                if (l.Failures.Count > maxListed)
                    report.Append(CultureInfo.InvariantCulture, $"- and {l.Failures.Count - maxListed} more\n");
            }
        }

        return report.ToString();
    }

    private async Task<List<LanguageWork>> ChooseTermsAsync(List<LanguageWork> work, CancellationToken cancellationToken)
    {
        var questions = new Dictionary<string, (LanguageWork Work, List<GlossaryTerm> Terms)>(StringComparer.Ordinal);
        foreach (var w in work)
        {
            var terms = _glossary.Content.Terms.Where(t => _glossary.Translation(t.Term, w.Language) is null).ToList();
            if (terms.Count > 0)
                questions.Add($"terms_{w.Language}", (w, terms));
        }

        if (questions.Count == 0)
            return work;

        var answers = await AskAsync(
            [.. questions.Select(q => new ServiceRequest(q.Key, Prompts.Terms(q.Value.Work.Culture), JsonSerializer.Serialize(
                [.. q.Value.Terms.Select((t, i) => new TermToTranslate(i, t.Term, t.Meaning, t.Forms))], ServiceJson.Readable.IReadOnlyListTermToTranslate)))],
            cancellationToken);

        var ready = work.ToList();
        foreach (var (id, (w, terms)) in questions)
        {
            var (texts, error) = Read(answers, id);
            var chosen = _glossary.Content.Terms
                .Select(t => (t.Term, Translation: _glossary.Translation(t.Term, w.Language)))
                .Where(t => t.Translation is not null)
                .ToDictionary(t => t.Term, t => t.Translation ?? "", StringComparer.Ordinal);
            for (var i = 0; i < terms.Count; i++)
            {
                if (texts.GetValueOrDefault(i)?.Trim() is not { Length: > 0 } translation)
                    continue;
                chosen[terms[i].Term] = translation;
                w.Result.Terms.Add((terms[i].Term, translation));
            }

            if (w.Result.Terms.Count > 0)
            {
                _glossary.SetTranslations(w.Language, chosen);
                _glossary.SaveTranslations(_root, w.Language);
            }

            // Strings translated without the terms would each choose their own.
            if (w.Result.Terms.Count < terms.Count)
            {
                w.Result.Failures.Add($"All strings: {terms.Count - w.Result.Terms.Count} glossary terms have no translation. {error}".TrimEnd());
                ready.Remove(w);
            }
        }

        return ready;
    }

    private async Task TranslateStringsAsync(List<LanguageWork> work, int limit, CancellationToken cancellationToken)
    {
        var questions = new Dictionary<string, (LanguageWork Work, List<WaitingText> Texts)>(StringComparer.Ordinal);
        foreach (var w in work)
        {
            foreach (var texts in Chunk(Choose(w.Waiting, limit)))
            {
                questions.Add(string.Create(CultureInfo.InvariantCulture, $"{w.Language}_{questions.Count}"), (w, texts));
                w.Result.Asked += texts.Count;
            }
        }

        if (questions.Count == 0)
            return;

        var answers = await AskAsync(
            [.. questions.Select(q => new ServiceRequest(q.Key, Prompts.Strings(q.Value.Work.Culture, _glossary.Style(q.Value.Work.Language)), JsonSerializer.Serialize(
                Question(q.Value.Work, q.Value.Texts), ServiceJson.Readable.StringQuestion)))],
            cancellationToken);

        foreach (var (id, (w, texts)) in questions)
        {
            var (translations, error) = Read(answers, id);
            for (var i = 0; i < texts.Count; i++)
            {
                var source = texts[i].Entry.Source;
                var problem = error ?? "It wasn't in the answer.";
                if (translations.GetValueOrDefault(i) is { } text)
                {
                    var translation = WithPunctuationOf(w.Culture, WithEdgesOf(source.English, text));
                    problem = Problem(source, translation);
                    if (problem is null)
                    {
                        texts[i].Table.Changes[source.Key] =
                            (translation, new TranslationState(TranslationStatus.Machine, TranslationState.Hash(source.English)).ToString());
                        w.Result.Translated++;
                        continue;
                    }
                }

                w.Result.Failures.Add($"`{source.Key}`: {problem}");
            }
        }

        foreach (var table in work.SelectMany(w => w.Tables))
            table.Save();
    }

    private async Task<IReadOnlyDictionary<string, ServiceAnswer>> AskAsync(IReadOnlyList<ServiceRequest> requests, CancellationToken cancellationToken)
    {
        var answers = await _service.AskAsync(requests, cancellationToken);
        _inputTokens += answers.Values.Sum(a => a.InputTokens);
        _outputTokens += answers.Values.Sum(a => a.OutputTokens);
        return answers;
    }

    private static (Dictionary<int, string> Texts, string? Error) Read(IReadOnlyDictionary<string, ServiceAnswer> answers, string id)
    {
        if (answers.GetValueOrDefault(id) is not { } answer)
            return ([], "There was no answer.");
        if (answer.Text is null)
            return ([], answer.Error);
        try
        {
            var texts = new Dictionary<int, string>();
            foreach (var t in JsonSerializer.Deserialize(answer.Text, ServiceJson.Default.ServiceTranslations)?.Translations ?? [])
                texts.TryAdd(t.Id, t.Text);
            return (texts, null);
        }
        catch (JsonException)
        {
            return ([], "The answer wasn't the JSON asked for.");
        }
    }

    // The forms of a plural text are chosen and asked about together, so that they agree.
    private static List<List<WaitingText>> Choose(IReadOnlyList<WaitingText> waiting, int limit)
    {
        var groups = new List<List<WaitingText>>();
        foreach (var text in waiting)
        {
            if (groups is [.., [var first, ..] last] && first.Table == text.Table
                && first.Entry.Source.Plural is { } plural && plural.Name == text.Entry.Source.Plural?.Name)
                last.Add(text);
            else
                groups.Add([text]);
        }

        if (waiting.Count <= limit)
            return groups;

        // Every so many groups, so that a small limit is a sample of everything.
        var chosen = new List<List<WaitingText>>();
        var count = 0;
        var wanted = Math.Max(1, (long)limit * groups.Count / waiting.Count);
        for (var i = 0L; i < wanted; i++)
        {
            var group = groups[(int)(i * groups.Count / wanted)];
            if (count + group.Count > limit)
                break;
            count += group.Count;
            chosen.Add(group);
        }

        return chosen;
    }

    private static IEnumerable<List<WaitingText>> Chunk(List<List<WaitingText>> groups)
    {
        var chunk = new List<WaitingText>();
        foreach (var group in groups)
        {
            if (chunk.Count > 0 && chunk.Count + group.Count > StringsPerRequest)
            {
                yield return chunk;
                chunk = [];
            }

            chunk.AddRange(group);
        }

        if (chunk.Count > 0)
            yield return chunk;
    }

    private StringQuestion Question(LanguageWork work, List<WaitingText> texts)
    {
        var asked = texts.Select(t => t.Entry).ToHashSet();
        var nearby = texts
            .SelectMany(t => t.Table.Entries.Skip(t.Index - NearbyDistance).Take(Math.Min(t.Index, NearbyDistance) + 1 + NearbyDistance))
            .Distinct()
            .Where(e => !asked.Contains(e))
            .Select(e => new NearbyText(e.Source.Key, e.Source.English, e.State == EntryState.Outdated ? null : e.Translation?.Value));
        return new(
            [.. texts.SelectMany(t => _glossary.FindTerms(t.Entry.Source.English, work.Language)).Distinct()],
            [.. texts.SelectMany(t => _glossary.FindKept(t.Entry.Source.English)).Distinct(StringComparer.Ordinal)],
            [.. nearby],
            [.. texts.Select((t, i) => new TextToTranslate(
                i, t.Entry.Source.Key, t.Entry.Source.English, t.Entry.Source.Comment, PluralNote(work.Forms, t.Entry.Source), t.Entry.Translation?.Value))]);
    }

    private static string? PluralNote(PluralForms forms, SourceText source)
    {
        if (source.Plural is not { } plural)
            return null;
        var note = $"The \"{plural.Category}\" form, for numbers such as {string.Join(", ", forms.Examples(plural.Category))}.";
        return source.NeedsNumber
            ? $"{note} It has to show the number: {source.Allowed?.FirstOrDefault(Placeholders.IsNumber)}."
            : note;
    }

    private static string? Problem(SourceText source, string translation)
    {
        try
        {
            XmlConvert.VerifyXmlChars(translation);
        }
        catch (XmlException)
        {
            return "It has characters a .resx file can't have.";
        }

        return TranslationCheck.Mismatch(source, translation);
    }

    // Some texts are joined to others, so a space at either end matters.
    private static string WithEdgesOf(string english, string translation)
    {
        if (string.IsNullOrWhiteSpace(english) || string.IsNullOrWhiteSpace(translation))
            return translation;
        var start = english[..^english.TrimStart().Length];
        var end = english[english.TrimEnd().Length..];
        return start + translation.ReplaceLineEndings("\n").Trim() + end;
    }

    // Answers to separate questions differ in these, and they are hard to see.
    private static string WithPunctuationOf(CultureInfo culture, string translation) => culture.TwoLetterISOLanguageName switch
    {
        // A space before dots that stand for left-out words, as in "Laster inn …".
        "nb" or "nn" or "no" or "sv" or "da" => UnspacedDots().Replace(translation, " …"),
        // "Zones : {0}" mustn't wrap before the colon.
        "fr" => FrenchSpaces().Replace(StraightApostrophes().Replace(translation, "’"), "\u00A0"),
        "it" => StraightApostrophes().Replace(translation, "’"),
        "tr" => SuffixApostrophes().Replace(translation, "’"),
        _ => translation,
    };

    // Not the dots of a shortened address, "https://…".
    [GeneratedRegex(@"(?<=[\p{L}\p{N}}])…")]
    private static partial Regex UnspacedDots();

    // Those of "l'eau" and "l'{0}", but not quotes in a placeholder's format.
    [GeneratedRegex(@"(?<=\p{L})'(?=[\p{L}\p{N}{«])(?![^{}]*\})")]
    private static partial Regex StraightApostrophes();

    // Those before a suffix, as in "AIS'in" and "S-104'ün", but not the minutes of "42'N".
    [GeneratedRegex(@"(?<=[\p{L}\p{N}])'(?=\p{Ll})(?![^{}]*\})")]
    private static partial Regex SuffixApostrophes();

    // Only spaces that are there: "12:30" and "https:" have none.
    [GeneratedRegex(@"[ \u202F](?=[:;!?»])(?![^{}]*\})|(?<=«)[ \u202F]")]
    private static partial Regex FrenchSpaces();

    /// <summary>A string that needs translating.</summary>
    private sealed record WaitingText(TableWork Table, int Index, TranslationEntry Entry);

    /// <summary>A language and what it needs.</summary>
    private sealed class LanguageWork
    {
        public LanguageWork(string root, string language)
        {
            Language = language;
            Culture = CultureInfo.GetCultureInfo(language);
            Forms = new(Culture);
            Tables = [.. ResourceTable.Find(root).Select(t => new TableWork(t, language, Culture))];
            Waiting =
            [
                .. from table in Tables
                   from item in table.Entries.Index()
                   where item.Item.State is EntryState.Missing or EntryState.Outdated
                   select new WaitingText(table, item.Index, item.Item),
            ];
            Result = new(language, Waiting.Count);
        }

        public string Language { get; }

        public CultureInfo Culture { get; }

        public PluralForms Forms { get; }

        public IReadOnlyList<TableWork> Tables { get; }

        public IReadOnlyList<WaitingText> Waiting { get; }

        public LanguageResult Result { get; }
    }

    /// <summary>A table in one language.</summary>
    private sealed class TableWork
    {
        private readonly ResourceTable _table;
        private readonly string _language;

        public TableWork(ResourceTable table, string language, CultureInfo culture)
        {
            _table = table;
            _language = language;
            var file = table.Translations.GetValueOrDefault(language);
            Entries = TranslationCheck.Run(ResourceFile.Load(table.Path).Entries, file is null ? [] : ResourceFile.Load(file).Entries, culture).Entries;
        }

        public IReadOnlyList<TranslationEntry> Entries { get; }

        public Dictionary<string, (string Value, string Comment)> Changes { get; } = new(StringComparer.Ordinal);

        public void Save()
        {
            if (Changes.Count == 0)
                return;
            var file = _table.Translations.GetValueOrDefault(_language) is { } path
                ? ResourceFile.Load(path)
                : ResourceFile.Create(Path.ChangeExtension(_table.Path, $".{_language}.resx"), ResourceFile.Load(_table.Path));
            file.Set(Entries.Select(e => e.Source.Key), Changes);
            file.Save();
        }
    }
}
