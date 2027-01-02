using EncDotNet.S100.Core;
namespace EncDotNet.S100.Datasets.S101;

/// <summary>Severity of a message produced while applying S-101 sequential updates.</summary>
public enum S101UpdateSeverity
{
    /// <summary>Informational note (e.g. an update was applied cleanly).</summary>
    Info = 0,

    /// <summary>A recoverable problem; application continued best-effort.</summary>
    Warning = 1,

    /// <summary>A problem that prevented an update (or part of it) from being applied.</summary>
    Error = 2,
}

/// <summary>A single diagnostic emitted during update application.</summary>
/// <param name="Severity">Message severity.</param>
/// <param name="Text">Human-readable description. Only a warning or an error is translated.</param>
/// <param name="UpdateNumber">Update number the message relates to, when known.</param>
public readonly record struct S101UpdateMessage(
    S101UpdateSeverity Severity,
    LocalizableText Text,
    int? UpdateNumber = null)
{
    /// <summary>The message for an update file that couldn't be read.</summary>
    /// <param name="fileName">The file's name.</param>
    /// <param name="problem">What went wrong.</param>
    /// <param name="updateNumber">The update's number, when known.</param>
    public static S101UpdateMessage Unreadable(string fileName, string problem, int? updateNumber = null)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(problem);
        return new S101UpdateMessage(S101UpdateSeverity.Error, S101Text.Of("Update_Unreadable", fileName, problem), updateNumber);
    }
}

/// <summary>
/// What happened to one S-101 update dataset when the updates were applied
/// (S-100 Part 10a, dataset updating; S-101 §4.6).
/// </summary>
public enum S101UpdateOutcome
{
    /// <summary>The update was applied.</summary>
    Applied = 0,

    /// <summary>
    /// The dataset isn't an update (its DSID <c>PROF</c> isn't <c>2</c>), so it
    /// was skipped. The updates after it were still tried.
    /// </summary>
    NotAnUpdate = 1,

    /// <summary>The update is for another edition of the cell (DSID <c>DSED</c>) and was refused.</summary>
    OtherEdition = 2,

    /// <summary>
    /// The update's number doesn't follow the last one applied: an update
    /// before it is missing, or it repeats or precedes one already applied.
    /// </summary>
    Gap = 3,

    /// <summary>Applying the update's records failed.</summary>
    Failed = 4,

    /// <summary>The update file couldn't be read.</summary>
    Unreadable = 5,

    /// <summary>An earlier update stopped the sequence, so this one wasn't tried.</summary>
    NotReached = 6,
}

/// <summary>What happened to one update dataset passed in to be applied.</summary>
/// <param name="UpdateNumber">The update's number, when known.</param>
/// <param name="Edition">The edition the update is for (DSID <c>DSED</c>), when it states one.</param>
/// <param name="Outcome">What happened to the update.</param>
/// <param name="Reason">Why, for the user.</param>
/// <param name="Path">
/// The update file, when the update was read from one by
/// <see cref="S101Dataset.OpenWithUpdates(string, IReadOnlyList{string})"/>;
/// otherwise <see langword="null"/>.
/// </param>
public readonly record struct S101UpdateResult(
    int? UpdateNumber,
    int? Edition,
    S101UpdateOutcome Outcome,
    string Reason,
    string? Path = null)
{
    /// <summary><see langword="true"/> when the update's changes are in the cell.</summary>
    public bool IsApplied => Outcome == S101UpdateOutcome.Applied;
}

/// <summary>
/// Structured outcome of applying one or more S-101 sequential updates onto a base
/// cell. Application is <b>best-effort</b>: a failed or invalid update is recorded
/// here and never prevents the (partially) updated document from being used.
/// </summary>
public sealed class S101UpdateReport
{
    /// <summary>Update number of the base cell the chain started from (0 for a base cell).</summary>
    public int BaseUpdateNumber { get; init; }

    /// <summary>The highest update number successfully applied (equals <see cref="BaseUpdateNumber"/> if none applied).</summary>
    public int AppliedThroughUpdateNumber { get; init; }

    /// <summary>Number of records inserted across all applied updates.</summary>
    public int Inserted { get; init; }

    /// <summary>Number of records deleted across all applied updates.</summary>
    public int Deleted { get; init; }

    /// <summary>Number of records modified across all applied updates.</summary>
    public int Modified { get; init; }

    /// <summary>Diagnostics gathered during application.</summary>
    public IReadOnlyList<S101UpdateMessage> Messages { get; init; } = [];

    /// <summary>
    /// One result per update passed in, in the same order, including those not
    /// tried because an earlier one stopped the sequence.
    /// </summary>
    public IReadOnlyList<S101UpdateResult> Updates { get; init; } = [];

    /// <summary><see langword="true"/> when no <see cref="S101UpdateSeverity.Error"/> or warning was recorded.</summary>
    public bool Success => !Messages.Any(m => m.Severity >= S101UpdateSeverity.Warning);
}

/// <summary>
/// Applies S-101 sequential updates (application profile <c>2</c>) onto a base
/// cell (profile <c>1</c>) to produce an "up-to-date" document, mirroring the
/// pure document-to-document merge of <c>EncDotNet.S57.S57Document.ApplyChanges</c>.
/// </summary>
/// <remarks>
/// Records are keyed by record id (RCID) within each record class. Record-level
/// <c>RUIN</c> selects insert / delete / modify; for feature and information
/// records, <c>Modify</c> merges attributes and associations using their inlined
/// per-element instructions (<c>ATIN</c> / <c>SAUI</c> / <c>FAUI</c> / <c>IUIN</c>).
/// Spatial records (point / multi-point / curve / composite-curve / surface) carry
/// no inline element instructions, so <c>Modify</c> replaces the record wholesale.
/// An update whose edition (DSID/DSED) differs from the base cell's is rejected,
/// and application stops there; S-100 Part 10a, S-98 20.4.3.
/// <see cref="S101UpdateReport.Updates"/> holds one result per update passed
/// in, in the same order, so a caller can tell which of its updates applied.
/// </remarks>
public static class S101UpdateApplicator
{
    /// <summary>
    /// Applies an ordered list of update documents onto <paramref name="baseDocument"/>,
    /// best-effort, and reports the outcome.
    /// </summary>
    /// <param name="baseDocument">The base cell (application profile <c>1</c>).</param>
    /// <param name="orderedUpdates">
    /// Update documents in ascending update-number order. The list may be empty
    /// (returns the base unchanged).
    /// </param>
    /// <param name="report">Receives a structured, best-effort outcome report.</param>
    /// <returns>
    /// The merged document. On any failure, the most up-to-date usable document
    /// produced so far (at minimum the base) is returned and the failure is noted
    /// in <paramref name="report"/>.
    /// </returns>
    public static S101Document Apply(
        S101Document baseDocument,
        IReadOnlyList<S101Document> orderedUpdates,
        out S101UpdateReport report)
    {
        ArgumentNullException.ThrowIfNull(baseDocument);
        ArgumentNullException.ThrowIfNull(orderedUpdates);

        var messages = new List<S101UpdateMessage>();
        var counts = new ApplyCounts();

        var baseUpdateNumber = baseDocument.Identification.UpdateNumber;
        var baseEdition = baseDocument.Identification.EditionNumber;
        var current = baseDocument;
        var appliedThrough = baseUpdateNumber;
        var expectedNext = baseUpdateNumber + 1;
        var results = new List<S101UpdateResult>(orderedUpdates.Count);
        int? stoppedBy = null;

        foreach (var update in orderedUpdates)
        {
            var updateNumber = update.Identification.UpdateNumber;
            var updateEdition = update.Identification.EditionNumber;

            if (stoppedBy is { } stopper)
            {
                results.Add(new S101UpdateResult(
                    updateNumber, updateEdition, S101UpdateOutcome.NotReached, $"Not tried: update {stopper} stopped the sequence."));
                continue;
            }

            if (!update.Identification.IsUpdate)
            {
                Record(S101UpdateOutcome.NotAnUpdate, S101UpdateSeverity.Warning,
                    S101Text.Of(
                        "Update_NotAnUpdate",
                        update.Identification.DatasetName ?? string.Empty,
                        update.Identification.ApplicationProfile ?? string.Empty));
                continue;
            }

            // An update belongs to one edition of the cell. Producers don't all
            // fill in DSED, so the check is skipped when either side has none.
            if (baseEdition is { } cellEdition &&
                updateEdition is { } forEdition &&
                forEdition != cellEdition)
            {
                Stop(S101UpdateOutcome.OtherEdition, S101UpdateSeverity.Error,
                    S101Text.Of(
                        forEdition < cellEdition ? "Update_OlderEdition" : "Update_NewerEdition", updateNumber, forEdition, cellEdition));
                continue;
            }

            if (updateNumber != expectedNext)
            {
                // Gap or out-of-order break the chain; stop best-effort here.
                Stop(S101UpdateOutcome.Gap, S101UpdateSeverity.Warning,
                    S101Text.Of("Update_Gap", updateNumber, expectedNext));
                continue;
            }

            try
            {
                current = ApplySingle(current, update, messages, counts);
                appliedThrough = updateNumber;
                expectedNext = updateNumber + 1;
                Record(S101UpdateOutcome.Applied, S101UpdateSeverity.Info, LocalizableText.Literal($"Applied update {updateNumber}."));
            }
            catch (Exception ex)
            {
                Stop(S101UpdateOutcome.Failed, S101UpdateSeverity.Error,
                    S101Text.Of("Update_Failed", updateNumber, ex.Message));
            }

            void Record(S101UpdateOutcome outcome, S101UpdateSeverity severity, LocalizableText text)
            {
                messages.Add(new S101UpdateMessage(severity, text, updateNumber));
                results.Add(new S101UpdateResult(updateNumber, updateEdition, outcome, text.ToString()));
            }

            void Stop(S101UpdateOutcome outcome, S101UpdateSeverity severity, LocalizableText text)
            {
                Record(outcome, severity, text);
                stoppedBy = updateNumber;
            }
        }

        report = new S101UpdateReport
        {
            BaseUpdateNumber = baseUpdateNumber,
            AppliedThroughUpdateNumber = appliedThrough,
            Inserted = counts.Inserted,
            Deleted = counts.Deleted,
            Modified = counts.Modified,
            Messages = messages.ToArray(),
            Updates = results.ToArray(),
        };

        return current;
    }

    internal static S101Document ApplySingle(
        S101Document baseDocument,
        S101Document update,
        ICollection<S101UpdateMessage>? messages)
        => ApplySingle(baseDocument, update, messages, new ApplyCounts());

    private static S101Document ApplySingle(
        S101Document baseDocument,
        S101Document update,
        ICollection<S101UpdateMessage>? messages,
        ApplyCounts counts)
    {
        var points = new Dictionary<uint, S101PointRecord>(baseDocument.Points);
        var multiPoints = new Dictionary<uint, S101MultiPointRecord>(baseDocument.MultiPoints);
        var curves = new Dictionary<uint, S101CurveSegmentRecord>(baseDocument.CurveSegments);
        var compositeCurves = new Dictionary<uint, S101CompositeCurveRecord>(baseDocument.CompositeCurves);
        var surfaces = new Dictionary<uint, S101SurfaceRecord>(baseDocument.Surfaces);
        var informationTypes = new Dictionary<uint, S101InformationRecord>(baseDocument.InformationTypes);

        ApplySpatial(points, update.Points, counts, messages);
        ApplySpatial(multiPoints, update.MultiPoints, counts, messages);
        ApplySpatial(curves, update.CurveSegments, counts, messages);
        ApplySpatial(compositeCurves, update.CompositeCurves, counts, messages);
        ApplySpatial(surfaces, update.Surfaces, counts, messages);

        ApplyInformationRecords(informationTypes, update.InformationTypes, counts, messages);

        var features = ApplyFeatures(baseDocument.Features, update.Features, counts, messages);

        return new S101Document
        {
            Identification = baseDocument.Identification with
            {
                UpdateNumber = update.Identification.UpdateNumber,
                ApplicationProfile = baseDocument.Identification.ApplicationProfile,
            },
            StructureInfo = baseDocument.StructureInfo,
            CoordinateReferenceSystems = baseDocument.CoordinateReferenceSystems,
            FeatureTypeCatalogue = baseDocument.FeatureTypeCatalogue,
            AttributeTypeCatalogue = baseDocument.AttributeTypeCatalogue,
            Points = points,
            MultiPoints = multiPoints,
            CurveSegments = curves,
            CompositeCurves = compositeCurves,
            Surfaces = surfaces,
            Features = features,
            InformationTypes = informationTypes,
            InformationTypeCatalogue = baseDocument.InformationTypeCatalogue,
            InformationAssociationCatalogue = baseDocument.InformationAssociationCatalogue,
            FeatureAssociationCatalogue = baseDocument.FeatureAssociationCatalogue,
            RoleCatalogue = baseDocument.RoleCatalogue,
        };
    }

    private static void ApplySpatial<T>(
        Dictionary<uint, T> target,
        IReadOnlyDictionary<uint, T> updates,
        ApplyCounts counts,
        ICollection<S101UpdateMessage>? messages)
        where T : class
    {
        foreach (var (id, record) in updates)
        {
            var instruction = GetInstruction(record);
            switch (instruction)
            {
                case S101UpdateInstruction.Delete:
                    if (target.Remove(id)) counts.Deleted++;
                    break;

                case S101UpdateInstruction.Modify:
                    // Spatial records carry no inline element instructions; replace wholesale.
                    target[id] = record;
                    counts.Modified++;
                    break;

                case S101UpdateInstruction.Insert:
                case S101UpdateInstruction.None:
                default:
                    var existed = target.ContainsKey(id);
                    target[id] = record;
                    if (existed) counts.Modified++; else counts.Inserted++;
                    break;
            }
        }
    }

    private static void ApplyInformationRecords(
        Dictionary<uint, S101InformationRecord> target,
        IReadOnlyDictionary<uint, S101InformationRecord> updates,
        ApplyCounts counts,
        ICollection<S101UpdateMessage>? messages)
    {
        foreach (var (id, record) in updates)
        {
            switch (record.UpdateInstruction)
            {
                case S101UpdateInstruction.Delete:
                    if (target.Remove(id)) counts.Deleted++;
                    break;

                case S101UpdateInstruction.Modify when target.TryGetValue(id, out var existing):
                    target[id] = new S101InformationRecord
                    {
                        RecordId = existing.RecordId,
                        InformationTypeCode = record.InformationTypeCode != 0
                            ? record.InformationTypeCode
                            : existing.InformationTypeCode,
                        Attributes = MergeAttributes(existing.Attributes, record.Attributes),
                        RecordVersion = record.RecordVersion,
                        UpdateInstruction = S101UpdateInstruction.None,
                    };
                    counts.Modified++;
                    break;

                default:
                    var existed = target.ContainsKey(id);
                    target[id] = record;
                    if (existed) counts.Modified++; else counts.Inserted++;
                    break;
            }
        }
    }

    private static IReadOnlyList<S101FeatureRecord> ApplyFeatures(
        IReadOnlyList<S101FeatureRecord> baseFeatures,
        IReadOnlyList<S101FeatureRecord> updateFeatures,
        ApplyCounts counts,
        ICollection<S101UpdateMessage>? messages)
    {
        // Preserve dataset order while allowing keyed insert/delete/modify by RCID. A delete
        // leaves its RCID in the order rather than searching the list for it, and the result
        // skips RCIDs that no longer have a record. A feature inserted again after a delete
        // goes to the end, and only that position outputs it.
        var order = new List<uint>(baseFeatures.Count);
        var byId = new Dictionary<uint, S101FeatureRecord>(baseFeatures.Count);
        HashSet<uint>? deleted = null;
        Dictionary<uint, int>? reinsertedAt = null;
        foreach (var f in baseFeatures)
        {
            if (!byId.ContainsKey(f.RecordId)) order.Add(f.RecordId);
            byId[f.RecordId] = f;
        }

        foreach (var update in updateFeatures)
        {
            switch (update.UpdateInstruction)
            {
                case S101UpdateInstruction.Delete:
                    if (byId.Remove(update.RecordId))
                    {
                        (deleted ??= []).Add(update.RecordId);
                        counts.Deleted++;
                    }
                    break;

                case S101UpdateInstruction.Modify when byId.TryGetValue(update.RecordId, out var existing):
                    byId[update.RecordId] = MergeFeature(existing, update);
                    counts.Modified++;
                    break;

                default:
                    if (byId.ContainsKey(update.RecordId))
                    {
                        byId[update.RecordId] = update;
                        counts.Modified++;
                    }
                    else
                    {
                        if (deleted is not null && deleted.Contains(update.RecordId))
                            (reinsertedAt ??= [])[update.RecordId] = order.Count;
                        order.Add(update.RecordId);
                        byId[update.RecordId] = update;
                        counts.Inserted++;
                    }
                    break;
            }
        }

        var result = new List<S101FeatureRecord>(byId.Count);
        for (var position = 0; position < order.Count; position++)
        {
            var id = order[position];
            if (byId.TryGetValue(id, out var feature) &&
                (reinsertedAt is null || !reinsertedAt.TryGetValue(id, out var current) || current == position))
            {
                result.Add(feature);
            }
        }

        return result;
    }

    private static S101FeatureRecord MergeFeature(S101FeatureRecord existing, S101FeatureRecord update) =>
        new()
        {
            RecordId = existing.RecordId,
            FeatureTypeCode = update.FeatureTypeCode != 0 ? update.FeatureTypeCode : existing.FeatureTypeCode,
            ProducingAgency = update.ProducingAgency != 0 ? update.ProducingAgency : existing.ProducingAgency,
            FeatureIdentificationNumber = update.FeatureIdentificationNumber != 0
                ? update.FeatureIdentificationNumber
                : existing.FeatureIdentificationNumber,
            FeatureIdentificationSubdivision = update.FeatureIdentificationSubdivision != 0
                ? update.FeatureIdentificationSubdivision
                : existing.FeatureIdentificationSubdivision,
            Attributes = MergeAttributes(existing.Attributes, update.Attributes),
            SpatialAssociations = MergeSpatialAssociations(existing.SpatialAssociations, update.SpatialAssociations),
            FeatureAssociations = MergeFeatureAssociations(existing.FeatureAssociations, update.FeatureAssociations),
            InformationAssociations = MergeInformationAssociations(existing.InformationAssociations, update.InformationAssociations),
            Masks = MergeMasks(existing.Masks, update.Masks),
            RecordVersion = update.RecordVersion,
            UpdateInstruction = S101UpdateInstruction.None,
        };

    // Applies an update's ATTR field to a record's (S-100 Part 10a
    // §10a-5.1.2). PAIX "defines the tree inside the field only", so an
    // update's parents are its own rows, and each row names the n-th attribute
    // of its code under that parent. Instructions apply in order, because an
    // insertion or deletion renumbers what follows. The result is written back
    // in pre-order with ATIX and PAIX renumbered.
    private static IReadOnlyList<S101Attribute> MergeAttributes(
        IReadOnlyList<S101Attribute> existing,
        IReadOnlyList<S101Attribute> updates)
    {
        if (updates.Count == 0)
            return existing;

        var root = new AttributeNode(0, string.Empty);
        var rows = new AttributeNode[existing.Count];
        for (var i = 0; i < existing.Count; i++)
        {
            rows[i] = new AttributeNode(existing[i].NumericCode, existing[i].Value);
            var parent = existing[i].ParentIndex;
            (parent > 0 && parent <= i ? rows[parent - 1] : root).Children.Add(rows[i]);
        }

        // The node each update row addressed; null when it addressed none.
        var addressed = new AttributeNode?[updates.Count];
        for (var i = 0; i < updates.Count; i++)
        {
            var update = updates[i];
            var parent = update.ParentIndex == 0 ? root : update.ParentIndex <= i ? addressed[update.ParentIndex - 1] : null;
            if (parent is null)
                continue;

            var siblings = parent.Children;
            var position = parent.IndexOfRepeat(update.NumericCode, update.Index);
            switch (update.UpdateInstruction)
            {
                case S101UpdateInstruction.Delete:
                    if (position >= 0) siblings.RemoveAt(position);
                    break;

                case S101UpdateInstruction.Insert:
                    var inserted = new AttributeNode(update.NumericCode, update.Value);
                    addressed[i] = inserted;
                    if (position < 0)
                        position = siblings.FindLastIndex(n => n.Code == update.NumericCode) is var last and >= 0 ? last + 1 : siblings.Count;
                    siblings.Insert(position, inserted);
                    break;

                default:
                    if (position >= 0)
                    {
                        siblings[position].Value = update.Value;
                    }
                    else
                    {
                        position = siblings.Count;
                        siblings.Add(new AttributeNode(update.NumericCode, update.Value));
                    }

                    addressed[i] = siblings[position];
                    break;
            }
        }

        var result = new List<S101Attribute>(existing.Count + updates.Count);
        Append(root, 0);
        return result.ToArray();

        void Append(AttributeNode parent, ushort parentIndex)
        {
            var repeats = new Dictionary<ushort, ushort>();
            foreach (var node in parent.Children)
            {
                var index = (ushort)(repeats.GetValueOrDefault(node.Code) + 1);
                repeats[node.Code] = index;
                result.Add(new S101Attribute(node.Code, index, node.Value, parentIndex));
                Append(node, (ushort)result.Count);
            }
        }
    }

    // An attribute and, when it's complex, its sub-attributes in order.
    private sealed class AttributeNode(ushort code, string value)
    {
        public ushort Code { get; } = code;

        public string Value { get; set; } = value;

        public List<AttributeNode> Children { get; } = [];

        // The position of the n-th (from 1) child with a code, or -1.
        public int IndexOfRepeat(ushort childCode, int repeat)
        {
            for (var i = 0; i < Children.Count; i++)
            {
                if (Children[i].Code == childCode && --repeat == 0)
                    return i;
            }

            return -1;
        }
    }

    private static IReadOnlyList<S101SpatialAssociation> MergeSpatialAssociations(
        IReadOnlyList<S101SpatialAssociation> existing,
        IReadOnlyList<S101SpatialAssociation> updates)
    {
        if (updates.Count == 0)
            return existing;

        var list = existing.Count == 0 ? new List<S101SpatialAssociation>() : new List<S101SpatialAssociation>(existing);

        foreach (var u in updates)
        {
            var index = list.FindIndex(a => a.RecordName == u.RecordName && a.RecordId == u.RecordId);
            switch (u.UpdateInstruction)
            {
                case S101UpdateInstruction.Delete:
                    if (index >= 0) list.RemoveAt(index);
                    break;

                default:
                    var replacement = u with { UpdateInstruction = S101UpdateInstruction.None };
                    if (index >= 0) list[index] = replacement;
                    else list.Add(replacement);
                    break;
            }
        }

        return list.ToArray();
    }

    private static IReadOnlyList<S101FeatureAssociation> MergeFeatureAssociations(
        IReadOnlyList<S101FeatureAssociation> existing,
        IReadOnlyList<S101FeatureAssociation> updates)
    {
        if (updates.Count == 0)
            return existing;

        var list = existing.Count == 0 ? new List<S101FeatureAssociation>() : new List<S101FeatureAssociation>(existing);

        foreach (var u in updates)
        {
            var index = list.FindIndex(a => a.NumericCode == u.NumericCode && a.RecordId == u.RecordId);
            switch (u.UpdateInstruction)
            {
                case S101UpdateInstruction.Delete:
                    if (index >= 0) list.RemoveAt(index);
                    break;

                default:
                    var replacement = u with { UpdateInstruction = S101UpdateInstruction.None };
                    if (index >= 0) list[index] = replacement;
                    else list.Add(replacement);
                    break;
            }
        }

        return list.ToArray();
    }

    private static IReadOnlyList<S101InformationAssociation> MergeInformationAssociations(
        IReadOnlyList<S101InformationAssociation> existing,
        IReadOnlyList<S101InformationAssociation> updates)
    {
        if (updates.Count == 0)
            return existing;

        var list = existing.Count == 0 ? new List<S101InformationAssociation>() : new List<S101InformationAssociation>(existing);

        foreach (var u in updates)
        {
            var index = list.FindIndex(a => a.NumericCode == u.NumericCode && a.RecordId == u.RecordId);
            switch (u.UpdateInstruction)
            {
                case S101UpdateInstruction.Delete:
                    if (index >= 0) list.RemoveAt(index);
                    break;

                default:
                    var replacement = u with { UpdateInstruction = S101UpdateInstruction.None };
                    if (index >= 0) list[index] = replacement;
                    else list.Add(replacement);
                    break;
            }
        }

        return list.ToArray();
    }

    /// <summary>
    /// Applies MASK update instructions (S-100 Part 10a): <c>MUIN</c> 1 inserts a masked
    /// spatial type and 2 deletes the one with the same <c>RRNM</c> and <c>RRID</c>.
    /// </summary>
    private static IReadOnlyList<S101MaskedSpatialType> MergeMasks(
        IReadOnlyList<S101MaskedSpatialType> existing,
        IReadOnlyList<S101MaskedSpatialType> updates)
    {
        if (updates.Count == 0)
            return existing;

        var list = new List<S101MaskedSpatialType>(existing);

        foreach (var u in updates)
        {
            var index = list.FindIndex(m => m.RecordName == u.RecordName && m.RecordId == u.RecordId);
            switch (u.UpdateInstruction)
            {
                case S101UpdateInstruction.Delete:
                    if (index >= 0) list.RemoveAt(index);
                    break;

                default:
                    var replacement = u with { UpdateInstruction = S101UpdateInstruction.None };
                    if (index >= 0) list[index] = replacement;
                    else list.Add(replacement);
                    break;
            }
        }

        return list.Count == 0 ? [] : list.ToArray();
    }

    private static S101UpdateInstruction GetInstruction<T>(T record) where T : class => record switch
    {
        S101PointRecord p => p.UpdateInstruction,
        S101MultiPointRecord m => m.UpdateInstruction,
        S101CurveSegmentRecord c => c.UpdateInstruction,
        S101CompositeCurveRecord cc => cc.UpdateInstruction,
        S101SurfaceRecord s => s.UpdateInstruction,
        _ => S101UpdateInstruction.None,
    };

    private sealed class ApplyCounts
    {
        public int Inserted;
        public int Deleted;
        public int Modified;
    }
}
