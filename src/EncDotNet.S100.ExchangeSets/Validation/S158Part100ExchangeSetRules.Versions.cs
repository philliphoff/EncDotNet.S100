using System.Globalization;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.ExchangeSets.Validation;

// S-100 Part 17 §17-4.4.1: editions, updates, re-issues and cancellations.
public static partial class S158Part100ExchangeSetRules
{
    private static IEnumerable<IValidationRule<ExchangeSetValidationView>> VersionRules() =>
    [
        Check("100_0287", "Update numbers of an edition increase by one",
            (view, rule) => Editions(view).SelectMany(edition => edition.Updates.Zip(edition.Updates.Skip(1))
                .Where(pair => pair.Second.Number != pair.First.Number + 1)
                .Select(pair => rule.On(pair.Second.Record, pair.Second.Number == pair.First.Number
                    ? (ValidationMessage)$"{pair.Second.Record.Path} has the same update number, {pair.Second.Number}, as {pair.First.Record.Path}."
                    : $"{pair.Second.Record.Path} is update {pair.Second.Number}, but the update before it in the exchange set is {pair.First.Number}.")))),

        CheckRecords("100_0288", "A re-issue has the number of the last update applied to it",
            (_, record) => record.Kind == ExchangeSetRecordKind.Dataset && record.IsReissue && (record.UpdateNumber ?? 0) == 0
                ? record.UpdateNumber is null
                    ? (ValidationMessage)$"{record.Label} is a re-issue but has no update number; it must have that of the last update applied to it."
                    : $"{record.Label} is a re-issue but has update number 0; it must have that of the last update applied to it."
                : null),

        Check("100_0289", "A dataset's issue dates don't go backwards", (view, rule) => Series(view).SelectMany(series =>
        {
            var latest = LatestEdition(series);
            var ordered = series
                .Where(r => r.IssueDate is not null)
                .Select(r => (Record: r, Version: (EditionOf(r, latest) ?? 0, UpdateNumberOf(r) ?? 0)))
                .OrderBy(r => r.Version)
                .ToList();
            return ordered.Zip(ordered.Skip(1))
                .Where(pair => pair.First.Version != pair.Second.Version && pair.Second.Record.IssueDate < pair.First.Record.IssueDate)
                .Select(pair => rule.On(pair.Second.Record,
                    $"{pair.Second.Record.Path} has issue date {Iso(pair.Second.Record.IssueDate)}, before that of {pair.First.Record.Path}, which it follows ({Iso(pair.First.Record.IssueDate)})."));
        })),

        Check("100_0292", "A dataset that reuses a cancelled name is issued after the cancellation",
            (view, rule) => view.Datasets
                .Where(r => r.IsWithdrawal && r.IssueDate is not null)
                .SelectMany(cancelled => view.Datasets
                    .Where(r => !r.IsWithdrawal && !r.IsUpdate && r.IssueDate < cancelled.IssueDate
                        && string.Equals(r.FileName, cancelled.FileName, StringComparison.OrdinalIgnoreCase))
                    .Select(r => rule.On(r, $"{r.Path} has issue date {Iso(r.IssueDate)}, before the cancelled dataset of the same name ({Iso(cancelled.IssueDate)}).")))),

        Check("100_0293", "The updates of a base dataset follow the last update applied to it",
            (view, rule) => Editions(view)
                .Where(e => e.Base is not null && e.Updates.Count > 0 && e.Updates[0].Number != (e.Base.UpdateNumber ?? 0) + 1)
                .Select(e => rule.On(e.Updates[0].Record,
                    $"{e.Updates[0].Record.Path} is update {e.Updates[0].Number}, but the base dataset {e.Base?.Path} is at update {e.Base?.UpdateNumber ?? 0}, so the first update must be {(e.Base?.UpdateNumber ?? 0) + 1}."))),
    ];

    /// <summary>A base dataset, when the exchange set has it, and its numbered updates in order.</summary>
    private sealed record DatasetEdition(ExchangeSetRecord? Base, IReadOnlyList<(ExchangeSetRecord Record, int Number)> Updates);

    /// <summary>The dataset records that share a base name, less withdrawals.</summary>
    private static IEnumerable<IGrouping<string, ExchangeSetRecord>> Series(ExchangeSetValidationView view)
        => view.Datasets
            .Where(r => r.Path.Length > 0 && !r.IsWithdrawal)
            .GroupBy(r => r.SeriesName, StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<DatasetEdition> Editions(ExchangeSetValidationView view)
    {
        foreach (var series in Series(view))
        {
            var latest = LatestEdition(series);
            foreach (var edition in series.GroupBy(r => EditionOf(r, latest)))
            {
                yield return new DatasetEdition(
                    edition.Where(r => !r.IsUpdate).MaxBy(r => r.UpdateNumber ?? 0),
                    [.. edition.Where(r => r.IsUpdate).Select(r => (Record: r, Number: UpdateNumberOf(r))).Where(u => u.Number is not null)
                        .Select(u => (u.Record, u.Number.GetValueOrDefault())).OrderBy(u => u.Item2)]);
            }
        }
    }

    private static int? UpdateNumberOf(ExchangeSetRecord record) => record.UpdateNumber ?? record.ExtensionNumber;

    private static int? LatestEdition(IEnumerable<ExchangeSetRecord> series) => series.Where(r => !r.IsCancellation).Max(r => r.EditionNumber);

    // A cancellation file ends the latest edition; S-100 Ed 5.2.0 gives it
    // edition 0 and Ed 5.2.1 the edition it cancels.
    private static int? EditionOf(ExchangeSetRecord record, int? latest)
        => record.IsCancellation && record.EditionNumber is null or 0 ? latest : record.EditionNumber;

    private static string Iso(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
}
