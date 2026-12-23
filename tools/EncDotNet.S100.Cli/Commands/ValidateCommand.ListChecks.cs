using System.Globalization;
using System.Text.Json;
using EncDotNet.S100.Datasets.Pipelines.Validation;
using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.ExchangeSets.Validation;
using EncDotNet.S100.Validation;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Commands;

// s100 validate --list-checks: how much of each published check catalogue
// the rule packs implement (#1945).
internal sealed partial class ValidateCommand
{
    // The most not-implemented check ids the text report lists for a catalogue.
    private const int MaxListedChecks = 10;

    // The severities the catalogues use, in column order.
    private static readonly ValidationSeverity[] CatalogueClasses =
        [ValidationSeverity.Critical, ValidationSeverity.Error, ValidationSeverity.Warning];

    /// <summary>
    /// The rule packs keyed to a published check catalogue: IHO S-58 Ed 8.0.0
    /// for S-57, S-158:101 Ed 1.1.0 for S-101, and S-158:100 Ed 1.0.0 in four
    /// packs: the checks S-158:101 §5 applies to an S-101 dataset, those of
    /// Part 10b for the GML products, those of Part 10c for the HDF5 products,
    /// and those of Parts 15 and 17, which apply to every exchange set.
    /// S-158:98 Ed 1.0.0 is one entry for its two packs, which each have
    /// checks that the other can't make.
    /// </summary>
    internal static IReadOnlyList<ValidationCatalogueCoverage> CheckCatalogues =>
    [
        S58Rules.CheckCoverage,
        S101DatasetRules.S158Part101CheckCoverage,
        S158Part100Rules.CheckCoverage,
        S158Part100GmlRules.CheckCoverage,
        S158Part100Hdf5Rules.CheckCoverage,
        S158Part100ExchangeSetRules.CheckCoverage,
        S158Part98Rules.CheckCoverage,
    ];

    private static int ListChecks(OutputFormat format, ReportOutput output)
    {
        var catalogues = CheckCatalogues;
        if (format == OutputFormat.Json)
        {
            var payload = new CheckListPayload(
            [
                .. catalogues.Select(c => new CheckCataloguePayload(
                    c.Standard,
                    c.Edition,
                    c.RulePack,
                    c.Implemented,
                    c.Total,
                    [.. c.Classes.Select(k => new CheckCountPayload(k.Severity.ToString(), k.Implemented, k.Total))],
                    c.NotImplemented)),
            ]);
            output.Json.WriteLine(JsonSerializer.Serialize(payload, Json.CheckListPayload));
            return 0;
        }

        var table = new Table().Border(TableBorder.Rounded);
        table.AddColumn(new TableColumn("Catalogue").NoWrap());
        table.AddColumn("Rule pack");
        foreach (var severity in CatalogueClasses)
            table.AddColumn(new TableColumn(severity.ToString()).RightAligned());
        table.AddColumn(new TableColumn("All").RightAligned());

        foreach (var catalogue in catalogues)
        {
            var cells = new List<string>
            {
                Markup.Escape($"{catalogue.Standard} Ed {catalogue.Edition}"),
                Markup.Escape(catalogue.RulePack),
            };
            foreach (var severity in CatalogueClasses)
            {
                var count = catalogue.Classes.FirstOrDefault(c => c.Severity == severity);
                cells.Add(count is null ? "—" : Fraction(count.Implemented, count.Total));
            }

            cells.Add(Fraction(catalogue.Implemented, catalogue.Total));
            table.AddRow(cells.ToArray());
        }

        output.Console.Write(table);
        output.Console.MarkupLine("[grey]Implemented / live checks of each class in the catalogue.[/]");
        foreach (var catalogue in catalogues.Where(c => c.NotImplemented.Count > 0))
        {
            var missing = catalogue.NotImplemented.Count <= MaxListedChecks
                ? string.Join(", ", catalogue.NotImplemented)
                : $"{catalogue.NotImplemented.Count} checks (--format json lists them)";
            // More than one pack implements S-158:100: say whose checks these are.
            var name = catalogues.Count(c => c.Standard == catalogue.Standard) > 1
                ? $"{catalogue.Standard} ({catalogue.RulePack})"
                : catalogue.Standard;
            output.Console.MarkupLineInterpolated($"[grey]Not implemented in {name}:[/] {missing}");
        }

        return 0;
    }

    private static string Fraction(int implemented, int total)
        => string.Create(CultureInfo.InvariantCulture, $"{implemented} / {total}");

    private sealed record CheckListPayload(IReadOnlyList<CheckCataloguePayload> Catalogues);

    private sealed record CheckCataloguePayload(
        string Standard,
        string Edition,
        string RulePack,
        int Implemented,
        int Total,
        IReadOnlyList<CheckCountPayload> Classes,
        IReadOnlyList<string> NotImplemented);

    private sealed record CheckCountPayload(string Severity, int Implemented, int Total);
}
