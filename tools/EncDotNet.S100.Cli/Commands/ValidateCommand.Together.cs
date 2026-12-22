using System.Text.Json;
using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Validation;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Validation;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Commands;

// Several dataset files: each is checked, then they're compared (S-158:98).
// Also what the reports of a set of datasets have that one dataset's doesn't.
internal sealed partial class ValidateCommand
{
    // The most dataset names a text report lists for a check that wasn't made.
    private const int MaxListedDatasets = 5;

    /// <summary>
    /// Runs each file's rule pack, then compares the datasets
    /// (<see cref="S158Part98Rules"/>). A file that can't be read ends the
    /// command, as for a single file, with its name in the message.
    /// </summary>
    private static int ValidateTogether(
        Settings settings, DatasetPipelineFactory factory, List<IDatasetProcessor> processors, IAnsiConsole updateConsole,
        OutputFormat format, ReportOutput output, string[] patterns)
    {
        var transforms = new ProjNetCrsTransformFactory();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var datasets = new List<InteroperabilityDataset>();
        var unread = new List<UnreadInteroperabilityDataset>();
        var checkedFiles = new List<(string Id, SpecRef Spec, ValidationReport? Report)>();
        foreach (var path in settings.Paths)
        {
            var name = Path.GetFileName(path);
            var id = ids.Add(name) ? name : path;
            ids.Add(id);

            // Read errors don't always name the file.
            if (format == OutputFormat.Text)
                output.Console.MarkupLineInterpolated($"[grey]Checking {id}[/]");
            else
                Console.Error.WriteLine($"Checking {id}");

            var (processor, report) = ValidateFile(factory, path, settings.NoUpdates, updateConsole);
            processors.Add(processor);
            checkedFiles.Add((id, processor.Spec, report is null ? null : NameFile(report, id, path)));
            if (LoadedDatasetProjector.Project(new DatasetId(id), processor, transforms: transforms) is { } dataset)
                datasets.Add(new InteroperabilityDataset { Dataset = dataset });
            else
                unread.Add(new UnreadInteroperabilityDataset(id, processor.Spec.Name, "its product can't be compared"));
        }

        // A pack counts once, however many files it checked.
        var packs = checkedFiles.Where(f => f.Report is not null)
            .GroupBy(f => f.Spec.Name, StringComparer.Ordinal)
            .Select(g => Combine([.. g.Select(f => f.Report).OfType<ValidationReport>()]) is var all
                ? all with { RulesEvaluated = g.Max(f => f.Report?.RulesEvaluated ?? 0), RulesWithFindings = all.Findings.Select(f => f.RuleId).Distinct(StringComparer.Ordinal).Count() }
                : all);
        var together = S158Part98Rules.Default.Run(
            new InteroperabilityDatasetSet { Datasets = datasets, Unread = unread },
            new ValidationContext { CrsTransformFactory = transforms });
        var combined = Combine([.. packs, together]);

        if (format == OutputFormat.Json)
        {
            var payload = BuildValidatePayload(new SpecRef("S-100", default), combined, patterns, out var counts) with
            {
                // Each dataset has its own.
                Edition = null,
                Datasets = [.. checkedFiles.Select(f => new DatasetPayload(f.Id, f.Spec.Name, f.Spec.Edition.ToString(), f.Report is not null))],
            };
            output.Json.WriteLine(JsonSerializer.Serialize(payload, Json.ValidatePayload));
            return ExitCodeFor(counts, settings.Strict);
        }

        foreach (var file in checkedFiles.Where(f => f.Report is null))
            output.Console.MarkupLineInterpolated($"[grey]No validation rules are available for {file.Id} ({file.Spec.Name}).[/]");
        return EmitText(output.Console, $"{checkedFiles.Count} datasets", combined, settings.Strict, patterns);
    }

    /// <summary>Names the file in each finding, unless the finding names one of its update files.</summary>
    private static ValidationReport NameFile(ValidationReport report, string id, string path)
    {
        var updates = S101FilesystemUpdateDiscovery.FindSequentialUpdates(path)
            .Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return report with { Findings = [.. report.Findings.Select(f => updates.Contains(f.DatasetId) ? f : f with { DatasetId = id })] };
    }

    /// <summary>One report of several rule packs' reports, in order.</summary>
    private static ValidationReport Combine(IReadOnlyList<ValidationReport> reports) => new(
        [.. reports.SelectMany(r => r.Findings)],
        reports.Sum(r => r.RulesEvaluated),
        reports.Sum(r => r.RulesWithFindings))
    {
        Rules = [.. reports.SelectMany(r => r.Rules).DistinctBy(r => r.RuleId, StringComparer.Ordinal)],
        NotChecked = [.. reports.SelectMany(r => r.NotChecked)],
    };

    /// <summary>The checks that couldn't be made, without those of suppressed rules.</summary>
    private static IEnumerable<ValidationNotChecked> KeptNotChecked(ValidationReport report, IReadOnlyList<string> suppressPatterns) =>
        report.NotChecked.Where(n => !IsSuppressed(n.RuleId, suppressPatterns));

    private static void WriteNotChecked(IAnsiConsole console, ValidationReport report, IReadOnlyList<string> suppressPatterns)
    {
        var groups = KeptNotChecked(report, suppressPatterns)
            .GroupBy(n => n.Reason, StringComparer.Ordinal)
            .ToList();
        if (groups.Count == 0)
            return;

        console.WriteLine();
        console.MarkupLine("[yellow]Not checked[/] — the data don't have what these rules need:");
        foreach (var group in groups)
        {
            var rules = string.Join(", ", group.Select(n => n.RuleId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
            var ids = group.SelectMany(n => n.DatasetIds).Distinct(StringComparer.Ordinal).ToList();
            var files = ids.Count == 0 ? string.Empty
                : $" ({string.Join(", ", ids.Take(MaxListedDatasets))}{(ids.Count > MaxListedDatasets ? $" and {ids.Count - MaxListedDatasets} more" : string.Empty)})";
            console.MarkupLineInterpolated($"  {rules}: {group.Key}{files}");
        }
    }
}
