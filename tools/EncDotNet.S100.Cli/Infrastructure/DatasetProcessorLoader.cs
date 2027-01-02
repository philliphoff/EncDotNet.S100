using EncDotNet.S100.Cli.Commands;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.S101;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// Builds an <see cref="IDatasetProcessor"/> for a command's dataset path,
/// applying sibling S-101 sequential updates (<c>….001</c>, <c>….002</c>, …)
/// when the path is an <c>….000</c> base cell and <c>--no-updates</c> was not
/// supplied. The apply outcome is summarised to the console so the operator
/// can see how many updates were folded in and whether any failed. Updates are
/// applied best-effort and never block rendering. S-101 / S-100 Part 10a.
/// </summary>
internal static class DatasetProcessorLoader
{
    /// <summary>
    /// Creates a processor for <paramref name="settings"/>, applying discovered
    /// S-101 updates unless suppressed.
    /// </summary>
    /// <param name="factory">The configured pipeline factory.</param>
    /// <param name="spec">The detected product specification (e.g. <c>"S-101"</c>).</param>
    /// <param name="settings">The dataset command settings.</param>
    /// <param name="console">Where the update outcome is reported; defaults to <see cref="AnsiConsole.Console"/>.</param>
    public static IDatasetProcessor Create(
        DatasetPipelineFactory factory,
        string spec,
        DatasetOptionsSettings settings,
        IAnsiConsole? console = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Create(factory, spec, settings.DatasetPath, settings.NoUpdates, console);
    }

    /// <summary>
    /// Creates a processor for <paramref name="datasetPath"/>, applying discovered
    /// S-101 updates unless <paramref name="noUpdates"/> is set.
    /// </summary>
    /// <param name="factory">The configured pipeline factory.</param>
    /// <param name="spec">The detected product specification (e.g. <c>"S-101"</c>).</param>
    /// <param name="datasetPath">Path to the dataset file.</param>
    /// <param name="noUpdates">When <see langword="true"/>, sibling S-101 updates are not applied.</param>
    /// <param name="console">Where the update outcome is reported; defaults to <see cref="AnsiConsole.Console"/>.</param>
    public static IDatasetProcessor Create(
        DatasetPipelineFactory factory,
        string spec,
        string datasetPath,
        bool noUpdates,
        IAnsiConsole? console = null)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentException.ThrowIfNullOrEmpty(datasetPath);

        if (spec == "S-101" && !noUpdates)
        {
            var updates = S101FilesystemUpdateDiscovery.FindSequentialUpdates(datasetPath);
            if (updates.Count > 0)
            {
                var processor = factory.CreateS101ProcessorWithUpdates(datasetPath, updates);
                if (processor is S101DatasetProcessor { UpdateReport: { } report })
                    ReportUpdateOutcome(report, console ?? AnsiConsole.Console);
                return processor;
            }
        }

        return factory.CreateProcessor(datasetPath);
    }

    private static void ReportUpdateOutcome(S101UpdateReport report, IAnsiConsole console)
    {
        var applied = report.AppliedThroughUpdateNumber - report.BaseUpdateNumber;
        if (applied > 0)
        {
            console.MarkupLineInterpolated(
                $"[grey]Applied {applied} S-101 update(s) through update {report.AppliedThroughUpdateNumber} (+{report.Inserted}/~{report.Modified}/-{report.Deleted} records).[/]");
        }

        foreach (var message in report.Messages)
        {
            var colour = message.Severity switch
            {
                S101UpdateSeverity.Error => "red",
                S101UpdateSeverity.Warning => "yellow",
                _ => "grey",
            };
            console.MarkupLine($"[{colour}]{Markup.Escape(message.Text.ToString())}[/]");
        }
    }
}
