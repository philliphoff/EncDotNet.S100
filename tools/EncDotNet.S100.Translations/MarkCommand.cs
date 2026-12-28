using System.ComponentModel;
using System.Globalization;
using System.IO.Enumeration;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Translations;

/// <summary>
/// The <c>mark</c> command: records that translations are made from today's
/// English, and whether a person approved them.
/// </summary>
internal sealed class MarkCommand : Command<MarkCommand.Settings>
{
    /// <summary>The options.</summary>
    internal sealed class Settings : LanguageSettings
    {
        [CommandArgument(0, "<KEY>")]
        [Description("The entries; * stands for any characters.")]
        public string[] Keys { get; set; } = [];

        [CommandOption("--reviewed")]
        [Description("A person wrote or approved them.")]
        public bool Reviewed { get; set; }

        [CommandOption("--machine")]
        [Description("A machine translated them.")]
        public bool Machine { get; set; }

        /// <inheritdoc />
        public override ValidationResult Validate()
            => Reviewed == Machine ? ValidationResult.Error("Pass either --reviewed or --machine.") : base.Validate();
    }

    /// <inheritdoc />
    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        var count = Run(settings.Tables(), settings.Language, settings.Keys,
            settings.Reviewed ? TranslationStatus.Reviewed : TranslationStatus.Machine);
        Console.WriteLine($"Marked {count} translations.");
        return count > 0 ? 0 : 1;
    }

    /// <summary>Marks entries, and returns how many.</summary>
    /// <param name="tables">The tables.</param>
    /// <param name="language">The language tag.</param>
    /// <param name="keys">The keys, with <c>*</c> for any characters.</param>
    /// <param name="status">Who is behind the translations.</param>
    internal static int Run(IReadOnlyList<ResourceTable> tables, string language, IReadOnlyCollection<string> keys, TranslationStatus status)
    {
        var count = 0;
        foreach (var table in tables)
        {
            if (table.Translations.GetValueOrDefault(language) is not { } path)
                continue;

            var file = ResourceFile.Load(path);
            var marked = TranslationCheck.Run(ResourceFile.Load(table.Path).Entries, file.Entries, CultureInfo.GetCultureInfo(language)).Entries
                .Where(e => e.Translation is not null && keys.Any(k => FileSystemName.MatchesSimpleExpression(k, e.Source.Key, ignoreCase: false)))
                .ToList();
            foreach (var entry in marked)
                file.SetComment(entry.Source.Key, new TranslationState(status, TranslationState.Hash(entry.Source.English)).ToString());
            if (marked.Count > 0)
                file.Save();
            count += marked.Count;
        }

        return count;
    }
}
