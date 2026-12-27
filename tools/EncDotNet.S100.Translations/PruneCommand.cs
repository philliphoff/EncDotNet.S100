using System.Globalization;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Translations;

/// <summary>
/// The <c>prune</c> command: removes translations that a change to the English
/// broke, so that English is shown until they are translated again.
/// </summary>
internal sealed class PruneCommand : Command<PruneCommand.Settings>
{
    /// <summary>The options.</summary>
    internal sealed class Settings : LanguageSettings;

    /// <inheritdoc />
    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        var removed = Run(settings.Tables(), settings.Language);
        foreach (var key in removed)
            Console.WriteLine(key);
        Console.WriteLine($"Removed {removed.Count} translations.");
        return 0;
    }

    /// <summary>Removes the entries, and returns their keys.</summary>
    /// <param name="tables">The tables.</param>
    /// <param name="language">The language tag.</param>
    internal static IReadOnlyList<string> Run(IReadOnlyList<ResourceTable> tables, string language)
    {
        var removed = new List<string>();
        foreach (var table in tables)
        {
            if (table.Translations.GetValueOrDefault(language) is not { } path)
                continue;

            var file = ResourceFile.Load(path);
            var keys = TranslationCheck.Run(ResourceFile.Load(table.Path).Entries, file.Entries, CultureInfo.GetCultureInfo(language)).Problems
                .Where(p => p.CanPrune)
                .Select(p => p.Key)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            foreach (var key in keys)
                file.Remove(key);
            if (keys.Count > 0)
                file.Save();
            removed.AddRange(keys);
        }

        return removed;
    }
}
