using System.Globalization;
using EncDotNet.S57;

namespace EncDotNet.S100.Datasets.S57;

/// <summary>Severity of a message produced while applying S-57 updates.</summary>
public enum S57UpdateSeverity
{
    /// <summary>Informational note, such as an update applied cleanly.</summary>
    Info = 0,

    /// <summary>A problem that stopped the updates; the ones before it were applied.</summary>
    Warning = 1,

    /// <summary>An update was refused or failed; the ones before it were applied.</summary>
    Error = 2,
}

/// <summary>A message produced while applying S-57 updates.</summary>
/// <param name="Severity">How serious the message is.</param>
/// <param name="Text">What happened, for the user.</param>
/// <param name="UpdateNumber">The update the message is about, when there is one.</param>
public readonly record struct S57UpdateMessage(
    S57UpdateSeverity Severity,
    string Text,
    int? UpdateNumber = null);

/// <summary>
/// What happened to one S-57 update file when the updates were applied
/// (S-57 Part 3 §8, updating; DSID subfields in Part 3 §7.3.1.1).
/// </summary>
public enum S57UpdateOutcome
{
    /// <summary>The update was applied.</summary>
    Applied = 0,

    /// <summary>
    /// The update was skipped because the cell already includes it, such as an
    /// update issued before a re-issue (DSID <c>UPDN</c> at or below the cell's).
    /// </summary>
    AlreadyIncluded = 1,

    /// <summary>
    /// The update cancels the cell (DSID <c>EDTN</c> = 0, S-57 Appendix B.1 ENC Product Specification).
    /// Nothing after it is applied.
    /// </summary>
    CancelsCell = 2,

    /// <summary>The update is for another edition of the cell (DSID <c>EDTN</c>) and was refused.</summary>
    OtherEdition = 3,

    /// <summary>
    /// The update's number (DSID <c>UPDN</c>) doesn't follow the last one applied:
    /// an update before it is missing.
    /// </summary>
    Gap = 4,

    /// <summary>
    /// The update's records don't follow on from the cell (record version
    /// <c>RVER</c>, or an insert of a record that's already there), so it was refused.
    /// </summary>
    RecordsOutOfSequence = 5,

    /// <summary>The update has no edition or update number in its DSID, so it was refused.</summary>
    Unnumbered = 6,

    /// <summary>Applying the update's records failed.</summary>
    Failed = 7,

    /// <summary>An earlier update stopped the sequence, so this one wasn't tried.</summary>
    NotReached = 8,
}

/// <summary>What happened to one update passed to <see cref="S57UpdateApplicator.Apply"/>.</summary>
/// <param name="UpdateNumber">The update's number (DSID <c>UPDN</c>), when it has one.</param>
/// <param name="Edition">The edition the update is for (DSID <c>EDTN</c>; 0 cancels the cell), when it has one.</param>
/// <param name="Outcome">What happened to the update.</param>
/// <param name="Reason">Why, for the user.</param>
public readonly record struct S57UpdateResult(
    int? UpdateNumber,
    int? Edition,
    S57UpdateOutcome Outcome,
    string Reason)
{
    /// <summary>
    /// <see langword="true"/> when the cell holds the update's changes: it was
    /// <see cref="S57UpdateOutcome.Applied"/> or
    /// <see cref="S57UpdateOutcome.AlreadyIncluded"/>.
    /// </summary>
    public bool IsHeld => Outcome is S57UpdateOutcome.Applied or S57UpdateOutcome.AlreadyIncluded;
}

/// <summary>
/// What happened when S-57 updates were applied to a cell. Application is
/// best-effort: the updates up to the first problem are applied, and the
/// problem is recorded here rather than stopping the cell from loading.
/// </summary>
public sealed class S57UpdateReport
{
    /// <summary>The cell's edition (DSID <c>EDTN</c>).</summary>
    public int Edition { get; init; }

    /// <summary>The update number the cell started at: 0 for a new edition, higher for a re-issue (DSID <c>UPDN</c>).</summary>
    public int BaseUpdateNumber { get; init; }

    /// <summary>The last update applied, or <see cref="BaseUpdateNumber"/> when none was.</summary>
    public int AppliedThroughUpdateNumber { get; init; }

    /// <summary>
    /// The update that cancelled the cell (one with edition 0), or
    /// <see langword="null"/> when it wasn't cancelled. A cancelled cell
    /// should no longer be used for navigation.
    /// </summary>
    public int? CancelledByUpdateNumber { get; init; }

    /// <summary><see langword="true"/> when an update cancelled the cell.</summary>
    public bool IsCancelled => CancelledByUpdateNumber is not null;

    /// <summary>What happened to each update.</summary>
    public IReadOnlyList<S57UpdateMessage> Messages { get; init; } = [];

    /// <summary>
    /// One result per update passed in, in the same order, including those not
    /// tried because an earlier one stopped the sequence.
    /// </summary>
    public IReadOnlyList<S57UpdateResult> Updates { get; init; } = [];

    /// <summary><see langword="true"/> when every update was applied and none cancelled the cell.</summary>
    public bool Success => !IsCancelled && !Messages.Any(m => m.Severity >= S57UpdateSeverity.Warning);
}

/// <summary>
/// Applies S-57 sequential updates to a base cell, checking each update's
/// DSID against the cell's first (S-57 Part 3, sequential updating; tested by
/// S-64 §2.2).
/// </summary>
/// <remarks>
/// <para>
/// An update applies when it's for the cell's edition and its update number
/// follows the last one applied. Updates the cell already holds, such as
/// those before a re-issue, are skipped. The first update that is for another
/// edition, leaves a gap, or fails to apply stops the sequence; the updates
/// before it stay applied.
/// </para>
/// <para>
/// Each record an update changes must also follow on: a record it modifies or
/// deletes must be at the version just below the update's (<c>RVER</c>), and
/// a record it inserts must not exist yet. An update that changes a record
/// twice gives each change the next version. That catches an update whose DSID
/// is right but whose content belongs elsewhere in the sequence.
/// </para>
/// <para>
/// An update with edition 0 cancels the cell. Nothing after it applies, and
/// <see cref="S57UpdateReport.IsCancelled"/> is set; the cell is still
/// returned so the caller decides how to show it.
/// </para>
/// <para>
/// <see cref="S57UpdateReport.Updates"/> holds one result per update passed
/// in, in the same order, so a caller can tell which of its files applied.
/// </para>
/// </remarks>
public static class S57UpdateApplicator
{
    /// <summary>
    /// Applies <paramref name="orderedUpdates"/> to <paramref name="baseDocument"/>
    /// and reports what was applied.
    /// </summary>
    /// <param name="baseDocument">The base cell (<c>.000</c>).</param>
    /// <param name="orderedUpdates">The update datasets, in ascending update-number order.</param>
    /// <param name="report">What was applied, and the first problem if there was one.</param>
    /// <returns>The cell with every update up to the first problem applied.</returns>
    public static S57Document Apply(
        S57Document baseDocument,
        IReadOnlyList<S57Document> orderedUpdates,
        out S57UpdateReport report)
    {
        ArgumentNullException.ThrowIfNull(baseDocument);
        ArgumentNullException.ThrowIfNull(orderedUpdates);

        var messages = new List<S57UpdateMessage>();
        var edition = Number(baseDocument.DataSetIdentification?.EditionNumber) ?? 0;
        var baseUpdateNumber = Number(baseDocument.DataSetIdentification?.UpdateNumber) ?? 0;
        var current = baseDocument;
        var appliedThrough = baseUpdateNumber;
        int? cancelledBy = null;
        var results = new List<S57UpdateResult>(orderedUpdates.Count);
        string? stoppedBy = null;

        foreach (var update in orderedUpdates)
        {
            ArgumentNullException.ThrowIfNull(update);
            var updateNumber = Number(update.DataSetIdentification?.UpdateNumber);
            var updateEdition = Number(update.DataSetIdentification?.EditionNumber);

            if (stoppedBy is not null)
            {
                results.Add(new S57UpdateResult(
                    updateNumber, updateEdition, S57UpdateOutcome.NotReached, $"Not tried: {stoppedBy} stopped the sequence."));
                continue;
            }

            if (updateNumber is not { } number || updateEdition is not { } forEdition)
            {
                var name = update.DataSetIdentification?.DataSetName;
                Stop(S57UpdateOutcome.Unnumbered, S57UpdateSeverity.Error,
                    $"Stopped at '{name}': it has no edition or update number.", $"'{name}'");
                continue;
            }

            if (number <= appliedThrough && forEdition == edition)
            {
                Record(S57UpdateOutcome.AlreadyIncluded, S57UpdateSeverity.Info,
                    $"Skipped update {number}: the cell already includes it.");
                continue;
            }

            if (number != appliedThrough + 1)
            {
                Stop(S57UpdateOutcome.Gap, S57UpdateSeverity.Warning,
                    $"Stopped at update {number}: update {appliedThrough + 1} is missing. The updates before it were applied.");
                continue;
            }

            if (forEdition == 0)
            {
                cancelledBy = number;
                appliedThrough = number;
                Stop(S57UpdateOutcome.CancelsCell, S57UpdateSeverity.Warning,
                    $"Update {number} cancels the cell. It's no longer for use in navigation.");
                continue;
            }

            if (forEdition != edition)
            {
                Stop(S57UpdateOutcome.OtherEdition, S57UpdateSeverity.Error,
                    forEdition < edition
                        ? $"Refused update {number}: it's for edition {forEdition}, but the cell is edition {edition}. Updates for an older edition don't apply."
                        : $"Refused update {number}: it's for edition {forEdition}, but the cell is edition {edition}. Load edition {forEdition} of the cell first.");
                continue;
            }

            if (FirstOutOfSequenceRecord(current, update) is { } record)
            {
                Stop(S57UpdateOutcome.RecordsOutOfSequence, S57UpdateSeverity.Error,
                    $"Refused update {number}: it doesn't follow on from the updates applied ({record}). The updates before it were applied.");
                continue;
            }

            try
            {
                current = RemoveDeletedAttributes(current.ApplyChanges(update), update);
                appliedThrough = number;
                Record(S57UpdateOutcome.Applied, S57UpdateSeverity.Info, $"Applied update {number}.");
            }
            catch (Exception ex)
            {
                Stop(S57UpdateOutcome.Failed, S57UpdateSeverity.Error,
                    $"Failed to apply update {number}: {ex.Message} The updates before it were applied.");
            }

            void Record(S57UpdateOutcome outcome, S57UpdateSeverity severity, string text)
            {
                messages.Add(new S57UpdateMessage(severity, text, updateNumber));
                results.Add(new S57UpdateResult(updateNumber, updateEdition, outcome, text));
            }

            void Stop(S57UpdateOutcome outcome, S57UpdateSeverity severity, string text, string? stopper = null)
            {
                Record(outcome, severity, text);
                stoppedBy = stopper ?? $"update {updateNumber}";
            }
        }

        report = new S57UpdateReport
        {
            Edition = edition,
            BaseUpdateNumber = baseUpdateNumber,
            AppliedThroughUpdateNumber = appliedThrough,
            CancelledByUpdateNumber = cancelledBy,
            Messages = messages.ToArray(),
            Updates = results.ToArray(),
        };

        return current;
    }

    /// <summary>
    /// Describes the first record in <paramref name="update"/> that doesn't
    /// follow on from <paramref name="document"/>, or returns
    /// <see langword="null"/> when they all do.
    /// </summary>
    private static string? FirstOutOfSequenceRecord(S57Document document, S57Document update)
    {
        var versions = new Dictionary<(int Code, long Id), int>();
        foreach (var record in document.FeatureRecords)
            versions[Key(record.RecordName)] = record.RecordVersion;
        foreach (var record in document.VectorRecords)
            versions[Key(record.RecordName)] = record.RecordVersion;

        foreach (var (name, version, instruction) in update.FeatureRecords
            .Select(r => (r.RecordName, r.RecordVersion, r.UpdateInstruction))
            .Concat(update.VectorRecords.Select(r => (r.RecordName, r.RecordVersion, r.UpdateInstruction))))
        {
            var key = Key(name);
            var exists = versions.TryGetValue(key, out var current);
            var problem = instruction switch
            {
                S57UpdateInstruction.Insert when exists => $"it inserts record {key.Id}, which is already there",
                S57UpdateInstruction.Delete or S57UpdateInstruction.Modify when !exists => $"it changes record {key.Id}, which isn't there",
                S57UpdateInstruction.Delete or S57UpdateInstruction.Modify when version != current + 1 =>
                    $"record {key.Id} is at version {current}, and the update makes it version {version}",
                _ => null,
            };
            if (problem is not null)
                return problem;

            // An update may change the same record more than once, each time
            // one version on.
            if (instruction == S57UpdateInstruction.Delete)
                versions.Remove(key);
            else
                versions[key] = version;
        }

        return null;
    }

    private static (int Code, long Id) Key(S57RecordName name) => ((int)name.RecordNameCode, name.RecordId);

    /// <summary>
    /// The delete character (<c>7/15</c>, U+007F): an <c>ATVL</c> holding only
    /// this in a modify record deletes the attribute (S-57 Part 3 §8.4.2.2).
    /// </summary>
    private const char DeleteCharacter = '\u007F';

    /// <summary>
    /// Removes the attributes that <paramref name="update"/>'s modify records
    /// delete with the delete character (S-57 Part 3 §8.4.2.2) from the
    /// records of <paramref name="document"/> they modify.
    /// </summary>
    /// <remarks>
    /// <c>EncDotNet.S57</c> (0.11.0) <c>S57Document.ApplyChanges</c> deletes an
    /// attribute only on an empty <c>ATVL</c> and otherwise stores the delete
    /// character as the new value (philliphoff/EncDotNet#59). Only attributes the update
    /// deletes are removed, so a delete character a base cell holds by mistake
    /// is still there for S-58 to report.
    /// </remarks>
    private static S57Document RemoveDeletedAttributes(S57Document document, S57Document update)
    {
        var features = DeletedAttributes(
            update.FeatureRecords.Where(r => r.UpdateInstruction == S57UpdateInstruction.Modify),
            r => r.RecordName,
            r => r.Attributes.Concat(r.NationalAttributes));
        var vectors = DeletedAttributes(
            update.VectorRecords.Where(r => r.UpdateInstruction == S57UpdateInstruction.Modify),
            r => r.RecordName,
            r => r.Attributes);
        if (features.Count == 0 && vectors.Count == 0)
            return document;

        return document with
        {
            FeatureRecords = features.Count == 0
                ? document.FeatureRecords
                : [.. document.FeatureRecords.Select(r => features.TryGetValue(Key(r.RecordName), out var codes)
                    ? r with
                    {
                        Attributes = Without(r.Attributes, codes),
                        NationalAttributes = Without(r.NationalAttributes, codes),
                    }
                    : r)],
            VectorRecords = vectors.Count == 0
                ? document.VectorRecords
                : [.. document.VectorRecords.Select(r => vectors.TryGetValue(Key(r.RecordName), out var codes)
                    ? r with { Attributes = Without(r.Attributes, codes) }
                    : r)],
        };
    }

    /// <summary>The attribute codes each record deletes, by record.</summary>
    private static Dictionary<(int Code, long Id), HashSet<int>> DeletedAttributes<T>(
        IEnumerable<T> records,
        Func<T, S57RecordName> name,
        Func<T, IEnumerable<S57AttributeValue>> attributes)
    {
        var deleted = new Dictionary<(int Code, long Id), HashSet<int>>();
        foreach (var record in records)
        {
            foreach (var attribute in attributes(record))
            {
                if (!IsDelete(attribute.Value))
                    continue;

                var key = Key(name(record));
                if (!deleted.TryGetValue(key, out var codes))
                    deleted[key] = codes = [];
                codes.Add(attribute.AttributeCode);
            }
        }

        return deleted;
    }

    /// <summary>
    /// Drops the attributes in <paramref name="codes"/> that hold the delete
    /// character, as <c>ApplyChanges</c> left them. ATTL codes don't overlap
    /// between <c>ATTF</c> and <c>NATF</c>, so one set serves both.
    /// </summary>
    private static IReadOnlyList<S57AttributeValue> Without(IReadOnlyList<S57AttributeValue> attributes, HashSet<int> codes)
        => attributes.Any(a => codes.Contains(a.AttributeCode) && IsDelete(a.Value))
            ? [.. attributes.Where(a => !(codes.Contains(a.AttributeCode) && IsDelete(a.Value)))]
            : attributes;

    /// <summary>
    /// <see langword="true"/> when <paramref name="value"/> is the delete
    /// character, ignoring padding (S-57 Part 3 §8.4.2.2).
    /// </summary>
    private static bool IsDelete(string? value)
        => value?.Trim('\0', ' ') is [DeleteCharacter];

    /// <summary>A DSID number subfield (<c>EDTN</c>, <c>UPDN</c>), which S-57 holds as text.</summary>
    private static int? Number(string? value)
        => int.TryParse(value?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
}
