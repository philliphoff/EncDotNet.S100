using System.Globalization;

namespace EncDotNet.S100.Translations;

/// <summary>How far an entry of a translation is.</summary>
internal enum EntryState
{
    /// <summary>There is no translation, so English is shown.</summary>
    Missing,

    /// <summary>The English changed since it was translated.</summary>
    Outdated,

    /// <summary>It is up to date, but only a machine has seen it.</summary>
    Machine,

    /// <summary>It is up to date and a person wrote or approved it.</summary>
    Reviewed,
}

/// <summary>An entry a translation should have.</summary>
/// <param name="Source">What it is made from.</param>
/// <param name="Translation">The translated entry, if there is one.</param>
/// <param name="State">How far it is.</param>
internal sealed record TranslationEntry(SourceText Source, ResourceEntry? Translation, EntryState State);

/// <summary>Something in a translated file that would show wrong text or fail.</summary>
/// <param name="Key">The entry.</param>
/// <param name="Line">Its line.</param>
/// <param name="Message">What is wrong.</param>
/// <param name="CanPrune">Whether removing the entry, so that English is shown, is a way out that loses nothing current.</param>
internal sealed record TranslationProblem(string Key, int Line, string Message, bool CanPrune = false);

/// <summary>The state of one table in one language.</summary>
/// <param name="Entries">The entries it should have.</param>
/// <param name="Problems">What is wrong with those it has.</param>
internal sealed record TranslationCheck(IReadOnlyList<TranslationEntry> Entries, IReadOnlyList<TranslationProblem> Problems)
{
    /// <summary>Compares a translation with the English.</summary>
    /// <param name="english">The English entries.</param>
    /// <param name="translation">The translated entries.</param>
    /// <param name="culture">The language.</param>
    public static TranslationCheck Run(IEnumerable<ResourceEntry> english, IEnumerable<ResourceEntry> translation, CultureInfo culture)
    {
        var sources = SourceText.For(english, new PluralForms(culture)).ToList();
        var byKey = translation.ToLookup(e => e.Key, StringComparer.Ordinal);
        var known = sources.Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        var problems = new List<TranslationProblem>();
        var entries = new List<TranslationEntry>();

        foreach (var orphan in byKey.Where(g => !known.Contains(g.Key)))
        {
            problems.Add(new(orphan.Key, orphan.First().Line,
                "There is no such English string, or the language has no such plural form.", CanPrune: true));
        }

        foreach (var source in sources)
        {
            var found = byKey[source.Key].ToList();
            if (found is not [var entry, ..])
            {
                if (!source.IsOptional)
                    entries.Add(new(source, null, EntryState.Missing));
                continue;
            }

            if (found.Count > 1)
                problems.Add(new(source.Key, found[1].Line, "It is in the file more than once."));

            var recorded = TranslationState.Parse(entry.Comment);
            var state = recorded switch
            {
                null => EntryState.Outdated,
                _ when recorded.SourceHash != TranslationState.Hash(source.English) => EntryState.Outdated,
                { Status: TranslationStatus.Reviewed } => EntryState.Reviewed,
                _ => EntryState.Machine,
            };
            entries.Add(new(source, entry, state));

            if (recorded is null)
            {
                problems.Add(new(source.Key, entry.Line,
                    "Its comment doesn't say who translated it from which English text; set it with the mark command."));
            }

            if (Mismatch(source, entry.Value) is { } mismatch)
                problems.Add(new(source.Key, entry.Line, mismatch, CanPrune: recorded is not null && state == EntryState.Outdated));
        }

        return new(entries, problems);
    }

    /// <summary>How many entries are in <paramref name="state"/>.</summary>
    /// <param name="state">The state.</param>
    public int Count(EntryState state) => Entries.Count(e => e.State == state);

    /// <summary>How many safety-relevant translations no person has approved for the current English.</summary>
    public int UnapprovedSafety => Entries.Count(e => e.Source.IsSafety && e.State is (EntryState.Machine or EntryState.Outdated));

    /// <summary>What would be wrong with <paramref name="translated"/>, or <see langword="null"/>.</summary>
    /// <param name="source">What it is made from.</param>
    /// <param name="translated">The translation.</param>
    internal static string? Mismatch(SourceText source, string translated)
    {
        if (string.IsNullOrWhiteSpace(translated))
            return string.IsNullOrWhiteSpace(source.English) ? null : "It is empty.";
        if (source.Allowed is null)
            return null;
        if (Placeholders.Find(translated) is not { } items)
            return "Its braces don't form a valid composite format.";

        var missing = source.Required.Except(items).ToList();
        var extra = items.Except(source.Allowed).ToList();
        if (missing.Count == 0 && source.NeedsNumber && !items.Any(Placeholders.IsNumber))
            missing.AddRange(source.Allowed.Where(Placeholders.IsNumber).Take(1));
        if (missing.Count == 0 && extra.Count == 0)
            return null;

        return string.Join(' ', new[]
        {
            missing.Count > 0 ? $"It lacks {string.Join(", ", missing)}." : null,
            extra.Count > 0 ? $"It has {string.Join(", ", extra)}, which the English doesn't." : null,
        }.OfType<string>());
    }
}
