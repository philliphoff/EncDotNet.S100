using System.Text.Json;
using System.Text.Json.Nodes;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S57;
using EncDotNet.S100.Pipelines;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// <c>s100 s57 convert -o &lt;output&gt; &lt;source&gt;</c> — converts an S-57 base
/// cell to an S-101 dataset (or, for an inland ENC, an S-401 dataset) by
/// translating it with <see cref="S57ToS101Translator"/> and encoding the result
/// with <see cref="S101DocumentWriter"/> (ISO/IEC 8211; S-100 Part 10a).
/// </summary>
/// <remarks>
/// <para>
/// This command is a thin driver over the existing translation and encoding
/// libraries; it deliberately does not alter conversion semantics, which are
/// owned by <see cref="S57ToS101Translator"/>.
/// </para>
/// <para>
/// Sibling sequential update files (<c>.001</c>, <c>.002</c>, …) that sit next
/// to the base cell are auto-discovered and folded in via
/// <see cref="S57Dataset.Open(Stream, IReadOnlyList{Stream})"/> before
/// translation, so a converted cell reflects its up-to-date state (S-57 Part 3
/// §8, updating). Pass <c>--no-updates</c> to convert the bare base cell.
/// </para>
/// <para>
/// The <c>--report</c> JSON's <c>updates</c> object comes from
/// <see cref="S57Dataset.UpdateReport"/>: what each discovered file's outcome
/// was, not just which files were found (issue #1934). With
/// <c>--strict-updates</c>, an update that isn't held or a cancelled cell
/// exits with <see cref="StrictUpdatesExitCode"/> after writing the output and
/// report.
/// </para>
/// <para>
/// The product written follows <see cref="S57Dataset.TranslationTarget"/> of the
/// update-folded cell: S-401 for an inland ENC (DSID <c>PRSP</c> = 10), S-101
/// otherwise (issue #608). <c>--target s101|s401</c> overrides that choice.
/// </para>
/// </remarks>
internal sealed class S57ConvertCommand : Command<S57ConvertCommandSettings>
{
    /// <summary>
    /// Exit code for <c>--strict-updates</c> when a discovered update wasn't
    /// applied or the cell was cancelled.
    /// </summary>
    internal const int StrictUpdatesExitCode = 10;

    public override int Execute(CommandContext context, S57ConvertCommandSettings settings, CancellationToken cancellationToken)
    {
        using var activity = CliTelemetry.ActivitySource.StartActivity("s100.cli.s57.convert");
        activity?.SetTag("s100.cli.input", settings.SourcePath);
        activity?.SetTag("s100.cli.output", settings.OutputPath);
        try
        {
            var updates = settings.NoUpdates
                ? Array.Empty<string>()
                : S101FilesystemUpdateDiscovery.FindSequentialUpdates(settings.SourcePath);
            activity?.SetTag("s100.s57.update.count", updates.Count);

            S57Dataset dataset;
            using (CliTelemetry.ActivitySource.StartActivity("s100.cli.s57.open"))
            {
                dataset = OpenDataset(settings.SourcePath, updates);
            }

            if (dataset.UpdateReport is { } updateReport)
                ReportUpdateOutcome(updateReport);

            // Chosen from the update-folded document: an update could in principle
            // change the DSID product specification.
            var detected = dataset.TranslationTarget;
            S57ConvertCommandSettings.TryParseTarget(settings.Target, out var forced);
            var target = forced ?? detected;
            WarnOnTargetOverride(target, detected);
            activity?.SetTag("s100.cli.target", $"{target.Spec} {target.Edition}");

            var translator = S57ToS101Translator.ForTarget(target);
            var diagnostics = new S57TranslationDiagnostics();
            var nationalLanguage = LanguageCodes.TryNormalize(settings.NationalLanguage, out var language)
                ? language
                : S57NationalLanguage.For(dataset.Document);
            var document = translator.Translate(dataset, diagnostics, nationalLanguage);

            using (CliTelemetry.ActivitySource.StartActivity("s100.cli.s101.write"))
            {
                S101DocumentWriter.WriteToFile(settings.OutputPath, document);
            }
            activity?.SetTag("s100.s101.feature.count", document.Features.Count);

            AnsiConsole.MarkupLineInterpolated(
                $"[green]Converted[/] {settings.SourcePath} [green]→[/] {settings.OutputPath} as {target.Spec} {target.Edition} ({document.Features.Count} features).");

            PrintDiagnosticsSummary(diagnostics);

            if (!string.IsNullOrWhiteSpace(settings.ReportPath))
            {
                WriteReport(settings.ReportPath, settings.SourcePath, settings.OutputPath, settings.NoUpdates, updates, dataset, target, detected, nationalLanguage, diagnostics);
                AnsiConsole.MarkupLineInterpolated($"[grey]Diagnostics report written to[/] {settings.ReportPath}.");
            }

            if (settings.StrictUpdates && dataset.UpdateReport is { Success: false })
            {
                AnsiConsole.MarkupLine(
                    "[red]Not every update file applied[/] (--strict-updates); the converted cell isn't up to date.");
                return StrictUpdatesExitCode;
            }

            return 0;
        }
        catch (NotSupportedException ex)
        {
            CliTelemetry.RecordException(activity, ex);
            AnsiConsole.MarkupLineInterpolated($"[red]Not supported:[/] {CodedError.From(ex)}");
            if (settings.Debug)
                AnsiConsole.WriteException(ex);
            return 4;
        }
        catch (Exception ex)
        {
            CliTelemetry.RecordException(activity, ex);
            AnsiConsole.MarkupLineInterpolated($"[red]Error:[/] {CodedError.From(ex)}");
            if (settings.Debug)
                AnsiConsole.WriteException(ex);
            return 1;
        }
    }

    // The updates applied, and why the rest weren't: an update for another
    // edition, a gap, or a cancellation (S57UpdateApplicator).
    private static void ReportUpdateOutcome(S57UpdateReport report)
    {
        var applied = report.AppliedThroughUpdateNumber - report.BaseUpdateNumber;
        if (applied > 0 && !report.IsCancelled)
        {
            AnsiConsole.MarkupLineInterpolated(
                $"[grey]Applied {applied} update(s) through update {report.AppliedThroughUpdateNumber}.[/]");
        }

        foreach (var message in report.Messages.Where(m => m.Severity >= S57UpdateSeverity.Warning))
        {
            var colour = message.Severity == S57UpdateSeverity.Error ? "red" : "yellow";
            AnsiConsole.MarkupLine($"[{colour}]{Markup.Escape(message.Text.ToString())}[/]");
        }
    }

    private static S57Dataset OpenDataset(string sourcePath, IReadOnlyList<string> updates)
    {
        if (updates.Count == 0)
            return S57Dataset.Open(sourcePath);

        var updateStreams = new List<Stream>(updates.Count);
        var baseStream = File.OpenRead(sourcePath);
        try
        {
            foreach (var updatePath in updates)
                updateStreams.Add(File.OpenRead(updatePath));

            return S57Dataset.Open(baseStream, updateStreams);
        }
        finally
        {
            baseStream.Dispose();
            foreach (var stream in updateStreams)
                stream.Dispose();
        }
    }

    private static void WarnOnTargetOverride(S57TranslationTarget target, S57TranslationTarget detected)
    {
        if (target == detected)
            return;

        if (target == S57TranslationTarget.S401)
        {
            CliLog.Warn(
                LogCategories.Convert,
                $"The cell does not declare the inland ENC product specification (DSID PRSP = 10); writing {target.Spec} as requested by --target. Maritime content without an S-401 equivalent is dropped.");
        }
        else
        {
            AnsiConsole.MarkupLineInterpolated(
                $"[grey]The cell is an inland ENC (DSID PRSP = 10); writing {target.Spec} as requested by --target. Inland object classes and attributes without an S-101 equivalent are dropped.[/]");
        }
    }

    /// <summary>Prints the S-57 → S-101 translation summary table (also used by <c>nis convert --to s101</c>).</summary>
    internal static void PrintDiagnosticsSummary(S57TranslationDiagnostics diagnostics)
    {
        var table = new Table().Border(TableBorder.Rounded);
        table.AddColumn("Coverage");
        table.AddColumn(new TableColumn("Count").RightAligned());

        table.AddRow("Feature records read", diagnostics.FeatureRecordsRead.ToString());
        table.AddRow("Features emitted", diagnostics.FeaturesEmitted.ToString());
        table.AddRow("Soundings read / emitted",
            $"{diagnostics.SoundingFeaturesRead} / {diagnostics.SoundingFeaturesEmitted}");
        table.AddRow("Sounding points emitted", diagnostics.SoundingPointsEmitted.ToString());

        if (diagnostics.SectorLightsMerged > 0)
            table.AddRow("Sector lights merged", diagnostics.SectorLightsMerged.ToString());
        if (diagnostics.TopmarksAbsorbed > 0)
            table.AddRow("Topmarks absorbed", diagnostics.TopmarksAbsorbed.ToString());
        if (diagnostics.TopmarksDropped > 0)
            table.AddRow("Topmarks not converted", diagnostics.TopmarksDropped.ToString());
        if (diagnostics.NauticalInformationTypesEmitted > 0)
            table.AddRow("NauticalInformation records", diagnostics.NauticalInformationTypesEmitted.ToString());
        if (diagnostics.RangeSystemsEmitted > 0)
            table.AddRow("RangeSystem collections", diagnostics.RangeSystemsEmitted.ToString());
        if (diagnostics.TimeSchedulesEmitted > 0)
            table.AddRow("TimeScheduleInGeneral records", diagnostics.TimeSchedulesEmitted.ToString());
        if (diagnostics.BridgeSpansEmitted > 0)
            table.AddRow("Bridge spans", diagnostics.BridgeSpansEmitted.ToString());
        if (diagnostics.BridgeAggregationsEmitted > 0)
            table.AddRow("Aggregated bridges", diagnostics.BridgeAggregationsEmitted.ToString());
        if (diagnostics.BridgeEquipmentLinked > 0)
            table.AddRow("Bridge equipment linked", diagnostics.BridgeEquipmentLinked.ToString());
        if (diagnostics.BridgeCollectionsUnjoined > 0)
            table.AddRow("Bridge collections not joined", diagnostics.BridgeCollectionsUnjoined.ToString());
        if (diagnostics.DerivedFeatureIdentifiersAssigned > 0)
            table.AddRow("Derived feature identifiers", diagnostics.DerivedFeatureIdentifiersAssigned.ToString());

        table.AddRow(
            "[yellow]Unmapped object classes[/]",
            Distinct(diagnostics.UnmappedObjectClasses.Count, Total(diagnostics.UnmappedObjectClasses.Values)));
        table.AddRow(
            "[yellow]Rule-dropped object classes[/]",
            Distinct(diagnostics.RuleDroppedObjectClasses.Count, Total(diagnostics.RuleDroppedObjectClasses.Values)));
        table.AddRow(
            "[yellow]Unmapped attributes[/]",
            Distinct(diagnostics.UnmappedAttributes.Count, Total(diagnostics.UnmappedAttributes.Values)));
        table.AddRow(
            "[yellow]Rule-dropped attributes[/]",
            Distinct(diagnostics.RuleDroppedAttributes.Count, Total(diagnostics.RuleDroppedAttributes.Values)));
        table.AddRow(
            "[yellow]FC-rejected enum values[/]",
            Distinct(diagnostics.DroppedEnumValues.Count, Total(diagnostics.DroppedEnumValues.Values)));
        table.AddRow(
            "[yellow]Features dropped (no geometry)[/]",
            Distinct(diagnostics.FeaturesDroppedForNoGeometry.Count, Total(diagnostics.FeaturesDroppedForNoGeometry.Values)));

        AnsiConsole.Write(table);

        static int Total(IEnumerable<int> values) => values.Sum();

        static string Distinct(int distinct, int total) =>
            distinct == 0 ? "0" : $"{total} ({distinct} distinct)";
    }

    private static void WriteReport(
        string reportPath,
        string sourcePath,
        string outputPath,
        bool noUpdates,
        IReadOnlyList<string> updates,
        S57Dataset dataset,
        S57TranslationTarget target,
        S57TranslationTarget detected,
        string nationalLanguage,
        S57TranslationDiagnostics diagnostics)
    {
        var report = new JsonObject
        {
            ["source"] = sourcePath,
            ["output"] = outputPath,
            ["product"] = target.Spec,
            ["productEdition"] = target.Edition,
            ["detectedProduct"] = detected.Spec,
            ["nationalLanguage"] = nationalLanguage,
            ["updates"] = UpdatesJson(noUpdates, updates, dataset),
            ["featureRecordsRead"] = diagnostics.FeatureRecordsRead,
            ["featuresEmitted"] = diagnostics.FeaturesEmitted,
            ["soundingFeaturesRead"] = diagnostics.SoundingFeaturesRead,
            ["soundingFeaturesEmitted"] = diagnostics.SoundingFeaturesEmitted,
            ["soundingPointsEmitted"] = diagnostics.SoundingPointsEmitted,
            ["soundingFeaturesWithoutPoints"] = diagnostics.SoundingFeaturesWithoutPoints,
            ["sectorLightsMerged"] = diagnostics.SectorLightsMerged,
            ["topmarksAbsorbed"] = diagnostics.TopmarksAbsorbed,
            ["topmarksDropped"] = diagnostics.TopmarksDropped,
            ["nauticalInformationTypesEmitted"] = diagnostics.NauticalInformationTypesEmitted,
            ["rangeSystemsEmitted"] = diagnostics.RangeSystemsEmitted,
            ["timeSchedulesEmitted"] = diagnostics.TimeSchedulesEmitted,
            ["bridgeSpansEmitted"] = diagnostics.BridgeSpansEmitted,
            ["bridgeAggregationsEmitted"] = diagnostics.BridgeAggregationsEmitted,
            ["bridgeEquipmentLinked"] = diagnostics.BridgeEquipmentLinked,
            ["bridgeCollectionsUnjoined"] = diagnostics.BridgeCollectionsUnjoined,
            ["derivedFeatureIdentifiersAssigned"] = diagnostics.DerivedFeatureIdentifiersAssigned,
            ["unmappedObjectClasses"] = Counts(diagnostics.UnmappedObjectClasses.Select(p => (p.Key.ToString(), p.Value))),
            ["ruleDroppedObjectClasses"] = Counts(diagnostics.RuleDroppedObjectClasses.Select(p => (p.Key.ToString(), p.Value))),
            ["unmappedAttributes"] = new JsonArray(diagnostics.UnmappedAttributes
                .OrderByDescending(p => p.Value)
                .Select(p => (JsonNode?)new JsonObject
                {
                    ["objectClass"] = p.Key.ObjectClass,
                    ["attribute"] = p.Key.AttributeCode,
                    ["count"] = p.Value,
                })
                .ToArray()),
            ["ruleDroppedAttributes"] = Counts(diagnostics.RuleDroppedAttributes.Select(p => (p.Key.ToString(), p.Value))),
            ["droppedEnumValues"] = new JsonArray(diagnostics.DroppedEnumValues
                .OrderByDescending(p => p.Value)
                .Select(p => (JsonNode?)new JsonObject
                {
                    ["attribute"] = p.Key.S101Attribute,
                    ["value"] = p.Key.Value,
                    ["count"] = p.Value,
                })
                .ToArray()),
            ["featuresDroppedForNoGeometry"] = Counts(diagnostics.FeaturesDroppedForNoGeometry.Select(p => (p.Key, p.Value))),
        };

        var json = report.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(reportPath, json);
    }

    /// <summary>
    /// The report's <c>updates</c> object: what happened to each discovered
    /// update file, from <see cref="S57Dataset.UpdateReport"/>.
    /// </summary>
    internal static JsonObject UpdatesJson(bool noUpdates, IReadOnlyList<string> updateFiles, S57Dataset dataset)
    {
        var report = dataset.UpdateReport;
        var dsid = dataset.Document.DataSetIdentification;
        var edition = report?.Edition ?? ParseNumber(dsid?.EditionNumber);
        var baseUpdate = report?.BaseUpdateNumber ?? ParseNumber(dsid?.UpdateNumber);
        var results = report?.Updates ?? [];

        var files = new JsonArray();
        for (var i = 0; i < updateFiles.Count; i++)
        {
            var file = Path.GetFileName(updateFiles[i]);
            files.Add((JsonNode)(i < results.Count
                ? new JsonObject
                {
                    ["file"] = file,
                    ["update"] = results[i].UpdateNumber,
                    ["edition"] = results[i].Edition,
                    ["outcome"] = JsonNamingPolicy.CamelCase.ConvertName(results[i].Outcome.ToString()),
                    ["applied"] = results[i].IsHeld,
                    ["reason"] = results[i].Reason,
                }
                : new JsonObject { ["file"] = file, ["outcome"] = "notReached", ["applied"] = false }));
        }

        return new JsonObject
        {
            ["discovery"] = noUpdates ? "off" : "siblings",
            ["base"] = new JsonObject { ["edition"] = edition, ["update"] = baseUpdate },
            ["appliedThrough"] = new JsonObject
            {
                ["edition"] = edition,
                ["update"] = report?.AppliedThroughUpdateNumber ?? baseUpdate,
            },
            ["discovered"] = updateFiles.Count,
            ["applied"] = results.Count(r => r.Outcome == S57UpdateOutcome.Applied),
            ["complete"] = report?.Success ?? true,
            ["cancelled"] = report?.IsCancelled ?? false,
            ["cancelledByUpdate"] = report?.CancelledByUpdateNumber,
            ["files"] = files,
            ["messages"] = new JsonArray((report?.Messages ?? [])
                .Select(m => (JsonNode?)new JsonObject
                {
                    ["severity"] = JsonNamingPolicy.CamelCase.ConvertName(m.Severity.ToString()),
                    ["update"] = m.UpdateNumber,
                    ["text"] = m.Text.ToString(),
                })
                .ToArray()),
        };

        static int? ParseNumber(string? value)
            => int.TryParse(value?.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    /// <summary>Counts keyed by name, most frequent first.</summary>
    private static JsonObject Counts(IEnumerable<(string Key, int Count)> counts)
    {
        var json = new JsonObject();
        foreach (var (key, count) in counts.OrderByDescending(c => c.Count))
            json[key] = count;
        return json;
    }
}
