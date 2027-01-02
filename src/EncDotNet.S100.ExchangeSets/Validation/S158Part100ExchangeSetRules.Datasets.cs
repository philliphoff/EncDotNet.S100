using System.Globalization;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.ExchangeSets.Validation;

// The catalogue against the datasets themselves, from ExchangeSetDatasetFacts.
public static partial class S158Part100ExchangeSetRules
{
    // About 10 m: catalogues round the limits that a dataset holds in full.
    private const double BoundingBoxTolerance = 1e-4;

    // The check asks for "approximately" the same, and a grid in degrees has a
    // spacing in metres that changes with latitude.
    private const double GridResolutionTolerance = 0.1;

    private static IEnumerable<IValidationRule<ExchangeSetValidationView>> DatasetRules() =>
    [
        Check("100_0302", "Files the datasets refer to are in the exchange set", (view, rule) =>
        {
            var present = view.Records.Where(r => !r.IsMissing && !r.IsDeletion && !r.IsWithdrawal)
                .Select(r => r.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            // A missing file the catalogue lists is 100_0301.
            var listed = view.SupportFiles.Where(r => r.IsMissing).Select(r => r.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Compared(view).SelectMany(d => d.Facts.FileReferences
                .Select(FileNameOf)
                .Where(f => f.Length > 0 && !present.Contains(f) && !listed.Contains(f))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(f => rule.On(d.Record, $"{d.Record.Label} refers to {f}, which isn't in the exchange set.")));
        }),

        CompareCheck("100_0314", "Bounding boxes match the dataset", (record, facts) =>
            facts.BoundingBox is { } box && ExchangeCatalogueReader.ReadBoundingBox(ExchangeSetRecord.Child(record.Element, "boundingBox")) is { } catalogued
                && !SameBox(box, catalogued)
                    ? (ValidationMessage)$"the catalogue gives the bounding box {Text(catalogued)}, but the dataset's is {Text(box)}"
                    : null),

        CompareCheck("100_0315", "Temporal extents match the dataset", (record, facts) =>
        {
            if (ExchangeSetRecord.Child(record.Element, "temporalExtent") is not { } extent) return null;
            var begin = ExchangeSetText.Instant(ExchangeSetRecord.Child(extent, "timeInstantBegin")?.Value.Trim());
            var end = ExchangeSetText.Instant(ExchangeSetRecord.Child(extent, "timeInstantEnd")?.Value.Trim());
            return Differs(begin, facts.TemporalBegin) || Differs(end, facts.TemporalEnd)
                ? (ValidationMessage)$"the catalogue gives the temporal extent {Iso(begin)} to {Iso(end)}, but the dataset's is {Iso(facts.TemporalBegin)} to {Iso(facts.TemporalEnd)}"
                : null;

            static bool Differs(DateTimeOffset? a, DateTimeOffset? b) => a is { } x && b is { } y && (x - y).Duration() >= TimeSpan.FromSeconds(1);
        }),

        CompareCheck("100_0317", "Issue dates and times match the dataset", (record, facts) =>
        {
            if (record.IssueDate is { } date && facts.IssueDate is { } issued && date != issued)
                return $"the catalogue gives the issue date {Iso(date)}, but the dataset's is {Iso(issued)}";
            return ExchangeSetText.Time(record.Text("issueTime")) is { } time && facts.IssueTime is { } issuedTime
                && (time.ToTimeSpan() - issuedTime.ToTimeSpan()).Duration() >= TimeSpan.FromSeconds(1)
                    ? (ValidationMessage)$"the catalogue gives the issue time {time.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}, but the dataset's is {issuedTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture)} (UTC)"
                    : null;
        }),

        CompareCheck("100_0323", "Approximate grid resolutions match the dataset", (record, facts) =>
        {
            if (facts.MinimumGridSpacing is not { } minimum || facts.MaximumGridSpacing is not { } maximum) return null;
            var wrong = record.Element.Elements().Where(e => e.Name.LocalName == "dataCoverage")
                .SelectMany(e => e.Elements()).Where(e => e.Name.LocalName == "approximateGridResolution")
                .Select(e => double.TryParse(e.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : (double?)null)
                .FirstOrDefault(v => v < minimum * (1 - GridResolutionTolerance) || v > maximum * (1 + GridResolutionTolerance));
            return wrong is { } resolution
                ? (ValidationMessage)$"the catalogue gives the approximate grid resolution {resolution:0.##} m, but the dataset's grid spacing is {minimum:0.##} to {maximum:0.##} m"
                : null;
        }),

        CompareCheck("100_0324", "The catalogue agrees with the dataset", (record, facts) =>
        {
            var version = ExchangeSetRecord.Child(ExchangeSetRecord.Child(record.Element, "productSpecification"), "version")?.Value.Trim();
            ValidationMessage?[] differences =
            [
                Difference(record.ProductIdentifier, facts.ProductIdentifier,
                    (catalogue, dataset) => $"the catalogue gives the product {catalogue}, but the dataset's is {dataset}"),
                SameEdition(version, facts.ProductEdition) ? null : Difference(version, facts.ProductEdition,
                    (catalogue, dataset) => $"the catalogue gives the product edition {catalogue}, but the dataset's is {dataset}"),
                Difference(record.EditionNumber?.ToString(CultureInfo.InvariantCulture), facts.EditionNumber?.ToString(CultureInfo.InvariantCulture),
                    (catalogue, dataset) => $"the catalogue gives the edition number {catalogue}, but the dataset's is {dataset}"),
                Difference(record.UpdateNumber?.ToString(CultureInfo.InvariantCulture), facts.UpdateNumber?.ToString(CultureInfo.InvariantCulture),
                    (catalogue, dataset) => $"the catalogue gives the update number {catalogue}, but the dataset's is {dataset}"),
                FileNameDifference(record.FileName, facts.FileName),
            ];
            var found = differences.OfType<ValidationMessage>().ToList();
            return found.Count == 0 ? null : ValidationMessage.Join("; ", found);
        }),
    ];

    private static IEnumerable<(ExchangeSetRecord Record, ExchangeSetDatasetFacts Facts)> Compared(ExchangeSetValidationView view)
    {
        foreach (var record in view.Datasets.Where(r => !r.IsWithdrawal))
        {
            if (view.FactsFor(record) is { } facts) yield return (record, facts);
        }
    }

    private static IValidationRule<ExchangeSetValidationView> CompareCheck(
        string checkId, string description, Func<ExchangeSetRecord, ExchangeSetDatasetFacts, ValidationMessage?> problem)
        => Check(checkId, description, (view, rule) => Compared(view)
            .SelectMany(d => problem(d.Record, d.Facts) is { } found ? [rule.On(d.Record, $"{d.Record.Label}: {found}.")] : Array.Empty<ValidationFinding>()));

    // A value only one of them has isn't an inconsistency.
    private static ValidationMessage? Difference(string? catalogue, string? dataset, Func<string, string, ValidationMessage> difference)
        => string.IsNullOrEmpty(catalogue) || string.IsNullOrEmpty(dataset) || string.Equals(catalogue, dataset, StringComparison.OrdinalIgnoreCase)
            ? null
            : difference(catalogue, dataset);

    // A dataset may name itself without its extension, or by an MRN.
    private static ValidationMessage? FileNameDifference(string catalogue, string? dataset)
        => dataset is null || dataset.StartsWith("urn:", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFileNameWithoutExtension(catalogue), dataset, StringComparison.OrdinalIgnoreCase)
                ? null
                : Difference(catalogue, FileNameOf(dataset), (ours, theirs) => $"the catalogue gives the file name {ours}, but the dataset's is {theirs}");

    // Editions are written with and without a trailing zero (2.0 and 2.0.0).
    private static bool SameEdition(string? a, string? b)
        => a is not null && b is not null && Trimmed(a) == Trimmed(b);

    private static string Trimmed(string edition)
    {
        while (edition.EndsWith(".0", StringComparison.Ordinal)) edition = edition[..^2];
        return edition;
    }

    private static bool SameBox(BoundingBox a, BoundingBox b)
        => Near(a.WestBoundLongitude, b.WestBoundLongitude, 360) && Near(a.EastBoundLongitude, b.EastBoundLongitude, 360)
            && Near(a.SouthBoundLatitude, b.SouthBoundLatitude, null) && Near(a.NorthBoundLatitude, b.NorthBoundLatitude, null);

    private static bool Near(double a, double b, double? period)
    {
        var difference = Math.Abs(a - b);
        return difference <= BoundingBoxTolerance || (period is { } p && Math.Abs(difference - p) <= BoundingBoxTolerance);
    }

    private static string Text(BoundingBox box) => string.Create(CultureInfo.InvariantCulture,
        $"{box.SouthBoundLatitude:0.#####}, {box.WestBoundLongitude:0.#####} to {box.NorthBoundLatitude:0.#####}, {box.EastBoundLongitude:0.#####}");
}
