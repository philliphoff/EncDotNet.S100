using EncDotNet.S100.Validation;
using EncDotNet.S57;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 Ed 8.0.0 §3.1 and §3.2 Critical checks on update instructions and on
// the ISO 8211 encoding: 29, 30, 32–35 on an S58UpdateStep (an update file
// and the cell it applies to), 36a and 36b on an update file read on its
// own, and 38, 536 and 540b on an S58EncodedFile. ValidateExchangeSet runs
// them on every dataset file of an exchange set.
public static partial class S58Rules
{
    // The fields an ENC data set file may hold (S-57 Appendix B.1 §6.3, §6.4):
    // the record identifier, the data set records, and the vector and feature
    // record fields. Arcs and curves are left out of 540b because check 23
    // reports them.
    private static readonly HashSet<string> EncFieldTags =
    [
        "0001", "DSID", "DSSI", "DSPM", "VRID", "ATTV", "VRPC", "VRPT", "SGCC", "SG2D", "SG3D",
        "FRID", "FOID", "ATTF", "NATF", "FFPC", "FFPT", "FSPC", "FSPT",
    ];

    private static readonly HashSet<string> CurveFieldTags = ["ARCC", "AR2D", "EL2D", "CT2D"];

    private static readonly HashSet<string> EncRecordKinds = ["DSID", "DSPM", "VRID", "FRID"];

    private static readonly string[] UpdateControlTags = ["FFPC", "FSPC", "VRPC", "SGCC"];

    // ── Update steps (29, 30, 32–35) ────────────────────────────────────

    /// <summary>
    /// <c>S58-29</c> (C, §3.1): an insert or modify control (<c>FFPC</c>,
    /// <c>FSPC</c>, <c>VRPC</c>, <c>SGCC</c>) counts as many entries as its
    /// field holds, and a delete or modify doesn't run past the end of the
    /// record's array (S-57 Part 3 §7.6.5, §7.6.7, §7.7.1.3, §7.7.1.5).
    /// </summary>
    public static IValidationRule<S58UpdateStep> UpdateControlCounts { get; } = StepRule("29", (step, rule) =>
        Operations(step).Where(o => o.Problem == ControlProblem.Count)
            .Select(o => rule.Finding(step.Name, o.Message!, o.FeatureId)));

    /// <summary>
    /// <c>S58-30</c> (C, §3.1): the index of an update control is a position
    /// in the record's array: 1 to its length, or one past it for an insert
    /// (S-57 Part 3 §7.6.5, §7.6.7, §7.7.1.3, §7.7.1.5).
    /// </summary>
    public static IValidationRule<S58UpdateStep> UpdateControlIndexes { get; } = StepRule("30", (step, rule) =>
        Operations(step).Where(o => o.Problem == ControlProblem.Index)
            .Select(o => rule.Finding(step.Name, o.Message!, o.FeatureId)));

    /// <summary>
    /// <c>S58-32</c> (C, §3.1): each update record names a record of the right
    /// kind (RCNM 100 for a feature, 110, 120 or 130 for a vector) that the
    /// cell holds for a modify or delete and doesn't hold for an insert
    /// (S-57 Part 3 §8.3.2).
    /// </summary>
    public static IValidationRule<S58UpdateStep> UpdateRecordNames { get; } = StepRule("32", (step, rule) =>
        Walk(step).Where(r => r.NameProblem is not null)
            .Select(r => rule.Finding(step.Name, r.NameProblem!, r.FeatureId)));

    /// <summary>
    /// <c>S58-33</c> (C, §3.1): each attribute an update record carries
    /// (<c>ATTF</c>, <c>NATF</c>, <c>ATTV</c>) has a code in the object
    /// catalogue (S-57 Part 3 §8.3.3).
    /// </summary>
    public static IValidationRule<S58UpdateStep> UpdateAttributeCodes { get; } = StepRule("33", (step, rule) =>
        step.Update.FeatureRecords
            .SelectMany(f => f.Attributes.Concat(f.NationalAttributes).Select(a => (Record: UpdateRecordName(f), Id: FeatureId(f), a.AttributeCode)))
            .Concat(step.Update.VectorRecords.SelectMany(v => v.Attributes.Select(a => (Record: VectorName(v.RecordName), Id: (string?)null, a.AttributeCode))))
            .Where(a => !S57ObjectCatalogue.Iho.TryGetAttribute(a.AttributeCode, out _))
            .Select(a => rule.Finding(step.Name, $"{a.Record} updates attribute code {a.AttributeCode}, which isn't in the object catalogue.", a.Id)));

    /// <summary>
    /// <c>S58-34</c> (C, §3.1): each pointer an update record carries
    /// (<c>FFPT</c>, <c>FSPT</c>, <c>VRPT</c>) names a record of the right kind
    /// that the cell holds once the update is applied (S-57 Part 3 §8.3.4).
    /// </summary>
    public static IValidationRule<S58UpdateStep> UpdatePointerTargets { get; } = StepRule("34", (step, rule) =>
    {
        var vectors = new HashSet<(int, int)>(step.Cell.VectorRecords.Select(v => S58Cell.Key(v.RecordName)));
        var features = new HashSet<S57LongName>(step.Cell.FeatureRecords.Select(f => f.LongName).OfType<S57LongName>());
        foreach (var v in step.Update.VectorRecords)
        {
            if (v.UpdateInstruction == S57UpdateInstruction.Insert) vectors.Add(S58Cell.Key(v.RecordName));
            else if (v.UpdateInstruction == S57UpdateInstruction.Delete) vectors.Remove(S58Cell.Key(v.RecordName));
        }
        foreach (var f in step.Update.FeatureRecords)
        {
            if (f.LongName is not { } name) continue;
            if (f.UpdateInstruction == S57UpdateInstruction.Insert) features.Add(name);
            else if (f.UpdateInstruction == S57UpdateInstruction.Delete) features.Remove(name);
        }

        var findings = new List<ValidationFinding>();
        foreach (var f in step.Update.FeatureRecords.Where(f => f.UpdateInstruction != S57UpdateInstruction.Delete))
        {
            foreach (var p in f.SpatialPointers)
            {
                if (p.Name.RecordNameCode is not (S58Cell.RcnmIsolatedNode or S58Cell.RcnmConnectedNode or S58Cell.RcnmEdge) || !vectors.Contains(S58Cell.Key(p.Name)))
                    findings.Add(rule.Finding(step.Name, $"{UpdateRecordName(f)} points (FSPT) to {VectorName(p.Name)}, which the updated cell doesn't hold.", FeatureId(f)));
            }
            foreach (var p in f.FeaturePointers)
            {
                if (!features.Contains(p.Name))
                    findings.Add(rule.Finding(step.Name, $"{UpdateRecordName(f)} points (FFPT) to feature {p.Name}, which the updated cell doesn't hold.", FeatureId(f)));
            }
        }
        foreach (var v in step.Update.VectorRecords.Where(v => v.UpdateInstruction != S57UpdateInstruction.Delete))
        {
            foreach (var p in v.VectorPointers)
            {
                if (p.Name.RecordNameCode is not (S58Cell.RcnmIsolatedNode or S58Cell.RcnmConnectedNode) || !vectors.Contains(S58Cell.Key(p.Name)))
                    findings.Add(rule.Finding(step.Name, $"{VectorName(v.RecordName)} points (VRPT) to {VectorName(p.Name)}, which the updated cell doesn't hold."));
            }
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-35</c> (C, §3.1): an update record's version (<c>RVER</c>) follows
    /// on: 1 for an insert, one more than the cell's record for a modify or
    /// delete (S-57 Part 3 §8.4.2.1, §8.4.3.1).
    /// </summary>
    public static IValidationRule<S58UpdateStep> UpdateRecordVersions { get; } = StepRule("35", (step, rule) =>
        Walk(step).Where(r => r.ExpectedVersion is { } v && r.Version != v)
            .Select(r => rule.Finding(step.Name, $"{r.Label} ({r.Instruction}) has RVER {r.Version}; it must be {r.ExpectedVersion}.", r.FeatureId)));

    // ── Update files (36a, 36b) ─────────────────────────────────────────

    /// <summary>
    /// <c>S58-36a</c> (C, §3.1): a delete update record holds no attribute,
    /// pointer, control or coordinate fields (S-57 Part 3 §8.4.2.2, §8.4.3.2).
    /// Runs on update files only (DSID <c>UPDN</c> above 0).
    /// </summary>
    public static IValidationRule<S57Document> DeleteHoldsNoFields { get; } = Rule("36a", (doc, rule) =>
        UpdateNumberOf(doc) is null or 0
            ? []
            : doc.FeatureRecords.Where(f => f.UpdateInstruction == S57UpdateInstruction.Delete && HasContent(f))
                .Select(f => rule.Finding(doc, $"{UpdateRecordName(f)} is deleted but the update record holds further fields.", FeatureId(f)))
                .Concat(doc.VectorRecords.Where(v => v.UpdateInstruction == S57UpdateInstruction.Delete && HasContent(v))
                    .Select(v => rule.Finding(doc, $"{VectorName(v.RecordName)} is deleted but the update record holds further fields."))));

    /// <summary>
    /// <c>S58-36b</c> (C, §3.1): an insert or modify update record holds
    /// something to insert or change: attributes, pointers or coordinates (an
    /// inserted feature also its <c>FOID</c>) (S-57 Part 3 §8.4.2.2, §8.4.3.2).
    /// Runs on update files only (DSID <c>UPDN</c> above 0).
    /// </summary>
    public static IValidationRule<S57Document> InsertOrModifyHoldsFields { get; } = Rule("36b", (doc, rule) =>
        UpdateNumberOf(doc) is null or 0
            ? []
            : doc.FeatureRecords.Where(f => f.UpdateInstruction is S57UpdateInstruction.Insert or S57UpdateInstruction.Modify
                    && !HasContent(f) && (f.UpdateInstruction == S57UpdateInstruction.Modify || f.LongName is null))
                .Select(f => rule.Finding(doc, NothingToUpdate(UpdateRecordName(f), f.UpdateInstruction), FeatureId(f)))
                .Concat(doc.VectorRecords.Where(v => v.UpdateInstruction is S57UpdateInstruction.Insert or S57UpdateInstruction.Modify && !HasContent(v))
                    .Select(v => rule.Finding(doc, NothingToUpdate(VectorName(v.RecordName), v.UpdateInstruction)))));

    // ── Encoding (38, 536, 540b) ────────────────────────────────────────

    /// <summary>
    /// <c>S58-38</c> (C, §3.1): an update record holds each update control
    /// field (<c>FFPC</c>, <c>FSPC</c>, <c>VRPC</c>, <c>SGCC</c>) at most once
    /// (S-57 Part 3 §8.4.2.3, §8.4.2.4, §8.4.3.2, §8.4.3.3).
    /// </summary>
    public static IValidationRule<S58EncodedFile> UpdateControlNotRepeated { get; } = EncodedRule("38", (file, rule) =>
        file.IsUpdate
            ? file.Records.SelectMany(r => UpdateControlTags.Where(t => r.Tags.Count(x => x == t) > 1)
                .Select(t => rule.Finding(file.Name, $"Record {r.Number} ({r.Kind}) holds {r.Tags.Count(x => x == t)} {t} fields; an update record holds one.")))
            : []);

    /// <summary>
    /// <c>S58-536</c> (C, §3.2): no field repeats within a record; no field of
    /// an ENC data set file has a repetition factor (S-57 Appendix B.1 §6.1.3).
    /// Arc and curve fields, which repeat in S-57, are check 23's.
    /// </summary>
    public static IValidationRule<S58EncodedFile> FieldsNotRepeated { get; } = EncodedRule("536", (file, rule) =>
        file.Records.SelectMany(r => r.Tags.Where(t => !CurveFieldTags.Contains(t)).GroupBy(t => t, StringComparer.Ordinal).Where(g => g.Count() > 1)
            .Select(g => rule.Finding(file.Name, $"Record {r.Number} ({r.Kind}) holds the {g.Key} field {g.Count()} times."))));

    /// <summary>
    /// <c>S58-540b</c> (C, §3.2): the file holds only the records and fields
    /// an ENC uses: data set (DSID, DSPM), vector and feature records with
    /// their fields (S-57 Appendix B.1 §6.3, §6.4). Arcs and curves are
    /// check 23's.
    /// </summary>
    public static IValidationRule<S58EncodedFile> NoProhibitedFields { get; } = EncodedRule("540b", (file, rule) =>
    {
        var findings = new List<ValidationFinding>();
        foreach (var record in file.Records)
        {
            if (record.Kind is not { } kind || !EncRecordKinds.Contains(kind))
            {
                findings.Add(rule.Finding(file.Name, record.Kind is { } unused
                    ? (ValidationMessage)$"Record {record.Number} is a {unused} record, which an ENC data set file doesn't use."
                    : $"Record {record.Number} is an empty record, which an ENC data set file doesn't use."));
                continue;
            }
            foreach (var tag in record.Tags.Where(t => !EncFieldTags.Contains(t) && !CurveFieldTags.Contains(t)).Distinct(StringComparer.Ordinal))
                findings.Add(rule.Finding(file.Name, $"Record {record.Number} ({kind}) holds a {tag} field, which an ENC doesn't use."));
        }
        return findings;
    });

    /// <summary>The checks on an update file and the cell it applies to: 29, 30, 32, 33, 34 and 35.</summary>
    public static ValidationRuleSet<S58UpdateStep> UpdateStepRules
        => LazyInitializer.EnsureInitialized(ref _updateStepRules, () => new ValidationRuleSet<S58UpdateStep>(
        [
            UpdateControlCounts,
            UpdateControlIndexes,
            UpdateRecordNames,
            UpdateAttributeCodes,
            UpdatePointerTargets,
            UpdateRecordVersions,
        ]));

    private static ValidationRuleSet<S58UpdateStep>? _updateStepRules;

    /// <summary>
    /// The checks on a data set file's ISO 8211 encoding: 26a, 27, 28, 38,
    /// 90b, 90c, 520f, 536, 540b and 555a's record-kind order.
    /// </summary>
    public static ValidationRuleSet<S58EncodedFile> EncodingRules
        => LazyInitializer.EnsureInitialized(ref _encodingRules, () => new ValidationRuleSet<S58EncodedFile>(
        [
            SubfieldValuesInRange,
            SubfieldsFormatted,
            RecordCountsMatch,
            UpdateControlNotRepeated,
            BaseFileDescription,
            UpdateFileDescription,
            TerminatorLexicalLevel,
            FieldsNotRepeated,
            NoProhibitedFields,
            RecordKindOrder,
        ]));

    private static ValidationRuleSet<S58EncodedFile>? _encodingRules;

    // ── Helpers ─────────────────────────────────────────────────────────

    private static bool HasContent(S57FeatureRecord f)
        => f.Attributes.Count > 0 || f.NationalAttributes.Count > 0 || f.SpatialPointers.Count > 0 || f.FeaturePointers.Count > 0
            || f.SpatialPointerControl is not null || f.FeaturePointerControl is not null;

    private static bool HasContent(S57VectorRecord v)
        => v.Attributes.Count > 0 || v.VectorPointers.Count > 0 || v.Coordinates2D.Count > 0 || v.Soundings.Count > 0
            || v.ArcCurves.Count > 0 || v.VectorPointerControl is not null || v.CoordinateControl is not null;

    private static ValidationMessage NothingToUpdate(ValidationMessage record, S57UpdateInstruction instruction) => instruction == S57UpdateInstruction.Insert
        ? (ValidationMessage)$"{record} has update instruction Insert but the update record holds nothing to insert."
        : $"{record} has update instruction Modify but the update record holds nothing to change.";

    // A name that goes into other messages.
    private static ValidationMessage UpdateRecordName(S57FeatureRecord f)
    {
        var acronym = S57ObjectCatalogue.Iho.GetObjectClass((int)f.ObjectCode)?.Acronym;
        return acronym is null ? (ValidationMessage)$"Feature record {f.RecordName.RecordId}" : $"{acronym} (feature record {f.RecordName.RecordId})";
    }

    private enum ControlProblem { None, Count, Index }

    private sealed record ControlOperation(
        string? FeatureId, ControlProblem Problem, ValidationMessage? Message);

    private sealed record WalkedRecord(
        bool IsFeature, S57RecordName Name, ValidationMessage Label, string? FeatureId, S57UpdateInstruction Instruction, int Version, int? ExpectedVersion, ValidationMessage? NameProblem);

    // The array lengths of a record as the update walks it: FSPT, FFPT, VRPT
    // and coordinates.
    private sealed class RecordState
    {
        public int Version;
        public int Spatial;
        public int Feature;
        public int Vector;
        public int Coordinates;
    }

    private static Dictionary<(int, int), RecordState> InitialStates(S57Document cell)
    {
        var states = new Dictionary<(int, int), RecordState>();
        foreach (var f in cell.FeatureRecords)
            states.TryAdd(S58Cell.Key(f.RecordName), new RecordState { Version = f.RecordVersion, Spatial = f.SpatialPointers.Count, Feature = f.FeaturePointers.Count });
        foreach (var v in cell.VectorRecords)
            states.TryAdd(S58Cell.Key(v.RecordName), new RecordState { Version = v.RecordVersion, Vector = v.VectorPointers.Count, Coordinates = CoordinateCount(v) });
        return states;
    }

    private static int CoordinateCount(S57VectorRecord v) => v.Coordinates2D.Count + v.Soundings.Count;

    /// <summary>Each update record in file order (features, then vectors), with the record-level problems checks 32 and 35 report.</summary>
    private static List<WalkedRecord> Walk(S58UpdateStep step)
    {
        var walked = new List<WalkedRecord>();
        var states = InitialStates(step.Cell);
        foreach (var f in step.Update.FeatureRecords)
            walked.Add(WalkRecord(states, true, f.RecordName, UpdateRecordName(f), FeatureId(f), f.UpdateInstruction, f.RecordVersion,
                () => new RecordState { Version = f.RecordVersion, Spatial = f.SpatialPointers.Count, Feature = f.FeaturePointers.Count }));
        foreach (var v in step.Update.VectorRecords)
            walked.Add(WalkRecord(states, false, v.RecordName, VectorName(v.RecordName), null, v.UpdateInstruction, v.RecordVersion,
                () => new RecordState { Version = v.RecordVersion, Vector = v.VectorPointers.Count, Coordinates = CoordinateCount(v) }));
        return walked;
    }

    private static WalkedRecord WalkRecord(
        Dictionary<(int, int), RecordState> states, bool isFeature, S57RecordName name, ValidationMessage label, string? featureId,
        S57UpdateInstruction instruction, int version, Func<RecordState> inserted)
    {
        var key = S58Cell.Key(name);
        var kindOk = isFeature
            ? name.RecordNameCode == S58Cell.RcnmFeature
            : name.RecordNameCode is S58Cell.RcnmIsolatedNode or S58Cell.RcnmConnectedNode or S58Cell.RcnmEdge;
        var exists = states.TryGetValue(key, out var state);
        ValidationMessage? problem = null;
        int? expected = null;
        if (!kindOk)
            problem = isFeature
                ? (ValidationMessage)$"{label} ({instruction}): RCNM {name.RecordNameCode} isn't a feature (100) record name."
                : $"{label} ({instruction}): RCNM {name.RecordNameCode} isn't a vector (110, 120 or 130) record name.";
        else if (instruction == S57UpdateInstruction.Insert && exists)
            problem = $"{label} ({instruction}): record {name.RecordId} is already in the cell.";
        else if (instruction is S57UpdateInstruction.Delete or S57UpdateInstruction.Modify && !exists)
            problem = $"{label} ({instruction}): record {name.RecordId} isn't in the cell.";
        else if (instruction is not (S57UpdateInstruction.Insert or S57UpdateInstruction.Delete or S57UpdateInstruction.Modify))
            problem = $"{label} ({instruction}): RUIN {(int)instruction} isn't an update instruction (1, 2 or 3).";

        if (problem is null)
        {
            if (instruction == S57UpdateInstruction.Insert)
            {
                expected = 1;
                states[key] = inserted();
            }
            else
            {
                expected = state!.Version + 1;
                if (instruction == S57UpdateInstruction.Delete) states.Remove(key);
                else state.Version = expected.Value;
            }
        }
        return new WalkedRecord(isFeature, name, label, featureId, instruction, version, expected, problem);
    }

    /// <summary>Each update control of the update file, checked against the record's arrays as the update walks them.</summary>
    private static List<ControlOperation> Operations(S58UpdateStep step)
    {
        var operations = new List<ControlOperation>();
        var states = InitialStates(step.Cell);
        foreach (var f in step.Update.FeatureRecords)
        {
            var key = S58Cell.Key(f.RecordName);
            if (f.UpdateInstruction == S57UpdateInstruction.Insert)
            {
                states[key] = new RecordState { Version = f.RecordVersion, Spatial = f.SpatialPointers.Count, Feature = f.FeaturePointers.Count };
                continue;
            }
            if (f.UpdateInstruction == S57UpdateInstruction.Delete)
            {
                states.Remove(key);
                continue;
            }
            states.TryGetValue(key, out var state);
            var label = UpdateRecordName(f);
            if (f.SpatialPointerControl is { } fspc)
                operations.Add(Check(label, FeatureId(f), "FSPC", fspc, f.SpatialPointers.Count, state is null ? null : () => ref state.Spatial));
            if (f.FeaturePointerControl is { } ffpc)
                operations.Add(Check(label, FeatureId(f), "FFPC", ffpc, f.FeaturePointers.Count, state is null ? null : () => ref state.Feature));
        }
        foreach (var v in step.Update.VectorRecords)
        {
            var key = S58Cell.Key(v.RecordName);
            if (v.UpdateInstruction == S57UpdateInstruction.Insert)
            {
                states[key] = new RecordState { Version = v.RecordVersion, Vector = v.VectorPointers.Count, Coordinates = CoordinateCount(v) };
                continue;
            }
            if (v.UpdateInstruction == S57UpdateInstruction.Delete)
            {
                states.Remove(key);
                continue;
            }
            states.TryGetValue(key, out var state);
            var label = VectorName(v.RecordName);
            if (v.VectorPointerControl is { } vrpc)
                operations.Add(Check(label, null, "VRPC", vrpc, v.VectorPointers.Count, state is null ? null : () => ref state.Vector));
            if (v.CoordinateControl is { } sgcc)
                operations.Add(Check(label, null, "SGCC", sgcc, CoordinateCount(v), state is null ? null : () => ref state.Coordinates));
        }
        return operations;
    }

    private delegate ref int LengthRef();

    private static ControlOperation Check(ValidationMessage record, string? featureId, string control, S57FieldUpdateControl c, int entries, LengthRef? length)
    {
        var instruction = c.UpdateInstruction;
        var index = (int)c.Index;
        var count = (int)c.Count;

        if (instruction is S57UpdateInstruction.Insert or S57UpdateInstruction.Modify && count != entries)
            return new(featureId, ControlProblem.Count, $"{record}: {control} {instruction} at {index} counts {count}, but the update record holds {entries}.");
        if (length is null)
            return new(featureId, ControlProblem.None, null);

        ref var n = ref length();
        var lastIndex = instruction == S57UpdateInstruction.Insert ? n + 1 : n;
        if (index < 1 || index > lastIndex)
            return new(featureId, ControlProblem.Index, $"{record}: {control} {instruction} at index {index}, but the record's array has {n} entries.");
        if (instruction is S57UpdateInstruction.Delete or S57UpdateInstruction.Modify && index + count - 1 > n)
            return new(featureId, ControlProblem.Count, $"{record}: {control} {instruction} at {index} counts {count}, but the record's array has only {n - index + 1} entries from there.");

        if (instruction == S57UpdateInstruction.Insert) n += count;
        else if (instruction == S57UpdateInstruction.Delete) n -= count;
        return new(featureId, ControlProblem.None, null);
    }

    private static IValidationRule<S58UpdateStep> StepRule(
        string checkId, Func<S58UpdateStep, CheckRule, IEnumerable<ValidationFinding>> evaluate)
    {
        var check = S58Checks.ById[checkId];
        var rule = new CheckRule($"S58-{checkId}", Severity(check.Class));
        return ValidationRuleBuilder.RuleFor<S58UpdateStep>(rule.RuleId)
            .WithDescription(S58RuleDescriptions.For(checkId))
            .WithSeverity(rule.Severity)
            .WithSourceCheck(new ValidationCheckReference(Standard, Edition, checkId, check.Clause))
            .Yield((step, _) => evaluate(step, rule))
            .Build();
    }

    private static IValidationRule<S58EncodedFile> EncodedRule(
        string checkId, Func<S58EncodedFile, CheckRule, IEnumerable<ValidationFinding>> evaluate)
    {
        var check = S58Checks.ById[checkId];
        var rule = new CheckRule($"S58-{checkId}", Severity(check.Class));
        return ValidationRuleBuilder.RuleFor<S58EncodedFile>(rule.RuleId)
            .WithDescription(S58RuleDescriptions.For(checkId))
            .WithSeverity(rule.Severity)
            .WithSourceCheck(new ValidationCheckReference(Standard, Edition, checkId, check.Clause))
            .Yield((file, _) => evaluate(file, rule))
            .Build();
    }
}
