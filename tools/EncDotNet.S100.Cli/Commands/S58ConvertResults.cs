using System.Text.Json.Nodes;
using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// Runs the S-58 checks (<see cref="S58Rules"/>) on a cell a convert command
/// wrote, and prints the results or adds them to the JSON report.
/// </summary>
internal static class S58ConvertResults
{
    /// <summary>The most findings listed per check in the console summary.</summary>
    private const int MaxListedPerRule = 3;

    /// <summary>Checks <paramref name="document"/>, marking <paramref name="expected"/> findings as expected.</summary>
    public static ValidationReport Check(S57Document document, S58ExpectedFindings expected)
        => S58Rules.For(expected).Run(document);

    /// <summary>Prints one row per check that fired, with its counts and first messages.</summary>
    public static void Print(ValidationReport report)
    {
        var counts = report.Counts;
        AnsiConsole.MarkupLineInterpolated(
            $"[grey]S-58 Ed {S58Rules.Edition} checks ({report.RulesEvaluated} run):[/] [maroon]{counts.Critical} critical[/], [red]{counts.Error} error(s)[/], [yellow]{counts.Warning} warning(s)[/], [grey]{counts.Expected} expected[/].");
        if (report.Findings.Count == 0)
            return;

        var table = new Table().Border(TableBorder.Rounded);
        table.AddColumn("Check");
        table.AddColumn("Severity");
        table.AddColumn(new TableColumn("Count").RightAligned());
        table.AddColumn("Example");
        foreach (var group in report.Findings
            .GroupBy(f => (f.RuleId, f.Severity, f.IsExpected))
            .OrderBy(g => g.Key.IsExpected)
            .ThenByDescending(g => g.Key.Severity)
            .ThenBy(g => g.Key.RuleId, StringComparer.Ordinal))
        {
            var first = group.Take(MaxListedPerRule).Select(f => f.ExpectedBy is { } by ? $"{f.Message} (expected: {by})" : f.Message);
            table.AddRow(
                Markup.Escape(group.Key.RuleId),
                group.Key.IsExpected ? "[grey]expected[/]" : SeverityMarkup(group.Key.Severity),
                group.Count().ToString(),
                Markup.Escape(string.Join(Environment.NewLine, first)));
        }
        AnsiConsole.Write(table);
    }

    /// <summary>The report as JSON: the counts and every finding.</summary>
    public static JsonObject ToJson(ValidationReport report)
    {
        var counts = report.Counts;
        return new JsonObject
        {
            ["standard"] = S58Rules.Standard,
            ["edition"] = S58Rules.Edition,
            ["rulesEvaluated"] = report.RulesEvaluated,
            ["counts"] = new JsonObject
            {
                ["critical"] = counts.Critical,
                ["error"] = counts.Error,
                ["warning"] = counts.Warning,
                ["info"] = counts.Info,
                ["expected"] = counts.Expected,
            },
            ["findings"] = new JsonArray(report.Findings
                .Select(f => (JsonNode?)new JsonObject
                {
                    ["ruleId"] = f.RuleId,
                    ["severity"] = f.Severity.ToString(),
                    ["message"] = f.Message,
                    ["featureId"] = f.RelatedFeatureId,
                    ["expectedBy"] = f.ExpectedBy,
                })
                .ToArray()),
        };
    }

    private static string SeverityMarkup(ValidationSeverity severity) => severity switch
    {
        ValidationSeverity.Critical => "[maroon]critical[/]",
        ValidationSeverity.Error => "[red]error[/]",
        ValidationSeverity.Warning => "[yellow]warning[/]",
        _ => "[blue]info[/]",
    };
}
