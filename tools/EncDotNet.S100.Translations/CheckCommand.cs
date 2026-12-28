using System.ComponentModel;
using System.Globalization;
using System.Text;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Translations;

/// <summary>
/// The <c>check</c> command: fails on translations that would show wrong text
/// or throw, and reports how much of each language is done.
/// </summary>
internal sealed class CheckCommand : Command<CheckCommand.Settings>
{
    /// <summary>The exit code when a translation has a problem.</summary>
    internal const int ExitCodeProblems = 2;

    /// <summary>The options.</summary>
    internal sealed class Settings : TranslationSettings
    {
        [CommandOption("--summary <PATH>")]
        [Description("Also append the report to this Markdown file, such as $GITHUB_STEP_SUMMARY.")]
        public string? Summary { get; set; }

        [CommandOption("--github")]
        [Description("Write problems as GitHub Actions annotations.")]
        public bool GitHub { get; set; }
    }

    /// <inheritdoc />
    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        var (report, problems) = Run(settings.Root ?? "", settings.Tables(), settings.GitHub);
        foreach (var problem in problems)
            Console.WriteLine(problem);
        Console.Write(report);
        if (settings.Summary is { } path)
            File.AppendAllText(path, report);
        return problems.Count > 0 ? ExitCodeProblems : 0;
    }

    /// <summary>Checks every language.</summary>
    /// <param name="root">The repository, which problems give their file relative to.</param>
    /// <param name="tables">The tables.</param>
    /// <param name="annotate">Whether to write problems as GitHub Actions annotations.</param>
    internal static (string Report, IReadOnlyList<string> Problems) Run(string root, IReadOnlyList<ResourceTable> tables, bool annotate)
    {
        var problems = new List<string>();
        var canPrune = new SortedSet<string>(StringComparer.Ordinal);
        var report = new StringBuilder("## Translations\n\n");
        var languages = tables.SelectMany(t => t.Translations.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (languages.Count == 0)
        {
            report.Append("There are no translations yet.\n");
            return (report.ToString(), problems);
        }

        report.Append("| Language | Strings | Translated | Reviewed | Machine | Outdated | Missing | Safety to approve | Problems |\n");
        report.Append("|---|--:|--:|--:|--:|--:|--:|--:|--:|\n");
        foreach (var tag in languages)
        {
            if (ResourceTable.Language(tag) is not { } culture)
            {
                foreach (var file in tables.Select(t => t.Translations.GetValueOrDefault(tag)).OfType<string>())
                    Add(file, 1, $"'{tag}' isn't a language tag .NET knows, or isn't written as .NET writes it.");
                continue;
            }

            var checks = new List<TranslationCheck>();
            foreach (var table in tables)
            {
                var file = table.Translations.GetValueOrDefault(tag);
                var check = TranslationCheck.Run(
                    ResourceFile.Load(table.Path).Entries, file is null ? [] : ResourceFile.Load(file).Entries, culture);
                checks.Add(check);
                foreach (var problem in check.Problems)
                {
                    Add(file ?? table.Path, problem.Line, $"{problem.Key}: {problem.Message}");
                    if (problem.CanPrune)
                        canPrune.Add(tag);
                }
            }

            var total = checks.Sum(c => c.Entries.Count);
            var missing = Count(EntryState.Missing);
            report.Append(CultureInfo.InvariantCulture,
                $"| {tag} | {total} | {Percent(total - missing, total)}% | {Count(EntryState.Reviewed)} | {Count(EntryState.Machine)} | {Count(EntryState.Outdated)} | {missing} | {checks.Sum(c => c.UnapprovedSafety)} | {checks.Sum(c => c.Problems.Count)} |\n");

            int Count(EntryState state) => checks.Sum(c => c.Count(state));
        }

        if (canPrune.Count > 0)
        {
            report.Append("\nTo show English where the English string changed or went away, until it is translated again:\n\n```bash\n");
            foreach (var tag in canPrune)
                report.Append(CultureInfo.InvariantCulture, $"dotnet run --project tools/EncDotNet.S100.Translations -- prune --language {tag}\n");
            report.Append("```\n");
        }

        return (report.ToString(), problems);

        void Add(string file, int line, string message)
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            problems.Add(annotate ? $"::error file={relative},line={line}::{Escape(message)}" : $"{relative}:{line}: {message}");
        }
    }

    // Rounded down, so that 100% means all of them.
    private static int Percent(int part, int total) => total == 0 ? 100 : (int)(100L * part / total);

    // https://docs.github.com/actions/reference/workflow-commands-for-github-actions
    private static string Escape(string message) => message
        .Replace("%", "%25", StringComparison.Ordinal)
        .Replace("\r", "%0D", StringComparison.Ordinal)
        .Replace("\n", "%0A", StringComparison.Ordinal);
}
