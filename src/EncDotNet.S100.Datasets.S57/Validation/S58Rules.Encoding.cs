using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 checks on the ISO 8211 subfield encoding of a data set file: 26a, 27,
// 28, 90b, 90c and 520f. They run on an S58EncodedFile, which
// ValidateExchangeSet reads for each data set file; loading a cell doesn't.
public static partial class S58Rules
{
    /// <summary>
    /// <c>S58-26a</c> (C, §3.1): each coded subfield holds a value S-57 Part 3
    /// allows (§7.2.2.1, §7.3–§7.7): DSID <c>RCNM</c>, <c>EXPP</c> and
    /// <c>STED</c>, DSPM <c>RCNM</c>, FRID <c>PRIM</c>, <c>GRUP</c> and
    /// <c>RUIN</c>, VRID <c>RUIN</c>, FFPT <c>RIND</c>, VRPT <c>ORNT</c>,
    /// <c>USAG</c>, <c>TOPI</c> and <c>MASK</c>, and the update instructions of
    /// FFPC, FSPC, VRPC and SGCC.
    /// </summary>
    /// <remarks>
    /// The coded subfields other checks look at (record names, feature
    /// identifiers, FSPT indicators, data set parameters, PROF, DSTR and the
    /// lexical levels) are left to them. A field whose DDR description isn't
    /// S-57's is check 27's, and its values aren't checked.
    /// </remarks>
    public static IValidationRule<S58EncodedFile> SubfieldValuesInRange { get; } = EncodedRule("26a", (file, rule) =>
        ProblemFindings(file, rule, S58EncodingProblemKind.OutOfRange));

    /// <summary>
    /// <c>S58-27</c> (C, §3.1): each subfield is formatted as S-57 Part 3 says
    /// (§7.2.2.1, §7.2.2.2): the DDR describes each field with S-57's binary
    /// ENC formats, each field's bytes split into those subfields, and the
    /// character subfields hold basic text, dates (<c>YYYYMMDD</c>) and real
    /// numbers in their domains.
    /// </summary>
    public static IValidationRule<S58EncodedFile> SubfieldsFormatted { get; } = EncodedRule("27", (file, rule) =>
    {
        var findings = new List<ValidationFinding>();
        foreach (var field in file.Fields)
        {
            if (field.Subfields.Count == 0 || !S58EncodingSpec.FieldFormats.TryGetValue(field.Tag, out var expected)) continue;
            var actual = field.Subfields.Select(s => $"{s.Label}:{s.Format}").ToArray();
            if (actual.SequenceEqual(expected, StringComparer.Ordinal)) continue;
            var different = Enumerable.Range(0, Math.Max(actual.Length, expected.Length))
                .Where(i => i >= actual.Length || i >= expected.Length || actual[i] != expected[i]).ToArray();
            findings.Add(rule.Finding(file.Name,
                $"The DDR describes {field.Tag} with {string.Join(", ", different.Select(i => Subfield(actual, i)))}, where S-57 has {string.Join(", ", different.Select(i => Subfield(expected, i)))}."));
        }
        findings.AddRange(ProblemFindings(file, rule, S58EncodingProblemKind.Format));
        findings.AddRange(ProblemFindings(file, rule, S58EncodingProblemKind.Framing));
        return findings;

        static string Subfield(string[] labels, int i) => i < labels.Length ? labels[i].Replace(':', ' ') : "-";
    });

    /// <summary>
    /// <c>S58-28</c> (E, §3.1): the DSSI record counts (<c>NOMR</c>,
    /// <c>NOCR</c>, <c>NOGR</c>, <c>NOLR</c>, <c>NOIN</c>, <c>NOCN</c>,
    /// <c>NOED</c>, <c>NOFA</c>) match the records the file holds (S-57 Part 3
    /// §7.3.1.2). Feature records are counted by their object class's category
    /// in the IHO object catalogue.
    /// </summary>
    public static IValidationRule<S58EncodedFile> RecordCountsMatch { get; } = EncodedRule("28", (file, rule) =>
    {
        if (file.DeclaredCounts is not { } declared) return [];
        var actual = file.Counts;
        List<(long Declared, long Actual, Func<long, long, ValidationMessage> Message)> counts =
        [
            (declared.Meta, actual.Meta, (given, held) => $"DSSI NOMR is {given}, but the file holds {held} meta records."),
            (declared.Cartographic, actual.Cartographic, (given, held) => $"DSSI NOCR is {given}, but the file holds {held} cartographic records."),
            (declared.Geo, actual.Geo, (given, held) => $"DSSI NOGR is {given}, but the file holds {held} geo records."),
            (declared.Collection, actual.Collection, (given, held) => $"DSSI NOLR is {given}, but the file holds {held} collection records."),
            (declared.IsolatedNodes, actual.IsolatedNodes, (given, held) => $"DSSI NOIN is {given}, but the file holds {held} isolated node records."),
            (declared.ConnectedNodes, actual.ConnectedNodes, (given, held) => $"DSSI NOCN is {given}, but the file holds {held} connected node records."),
            (declared.Edges, actual.Edges, (given, held) => $"DSSI NOED is {given}, but the file holds {held} edge records."),
            (declared.Faces, actual.Faces, (given, held) => $"DSSI NOFA is {given}, but the file holds {held} face records."),
        ];
        return counts.Where(c => c.Declared != c.Actual)
            .Select(c => rule.Finding(file.Name, c.Message(c.Declared, c.Actual)));
    });

    /// <summary>
    /// <c>S58-90b</c> (W, §3.1): the DDR of a base (EN) file describes only
    /// the fields of a base cell: no update control field (FFPC, FSPC, VRPC,
    /// SGCC) and no field an ENC doesn't use (S-57 Part 3 §7, Appendix B.1
    /// Annex A).
    /// </summary>
    public static IValidationRule<S58EncodedFile> BaseFileDescription { get; } = EncodedRule("90b", (file, rule) =>
        file.IsUpdate ? [] : DescriptionFindings(file, rule, S58EncodingSpec.BaseFileFields, tag => $"The DDR describes a {tag} field, which a base (EN) cell doesn't hold."));

    /// <summary>
    /// <c>S58-90c</c> (W, §3.1): the DDR of an update (ER) file describes only
    /// the fields of an update cell: those of a base cell and the update
    /// control fields (S-57 Part 3 §7, §8.4).
    /// </summary>
    public static IValidationRule<S58EncodedFile> UpdateFileDescription { get; } = EncodedRule("90c", (file, rule) =>
        file.IsUpdate ? DescriptionFindings(file, rule, S58EncodingSpec.UpdateFileFields, tag => $"The DDR describes a {tag} field, which an update (ER) cell doesn't hold.") : []);

    /// <summary>
    /// <c>S58-520f</c> (E, §3.2): the unit and field terminators of an ATTF or
    /// NATF field are at the lexical level DSSI gives it (<c>AALL</c>,
    /// <c>NALL</c>): two bytes at level 2, one byte below (S-57 Part 3 §2.5,
    /// Annex B.2).
    /// </summary>
    public static IValidationRule<S58EncodedFile> TerminatorLexicalLevel { get; } = EncodedRule("520f", (file, rule) =>
        ProblemFindings(file, rule, S58EncodingProblemKind.Terminator));

    private static IEnumerable<ValidationFinding> ProblemFindings(S58EncodedFile file, CheckRule rule, S58EncodingProblemKind kind)
        => file.Problems.Where(p => p.Kind == kind)
            .Select(p => rule.Finding(file.Name, p.Message));

    private static IEnumerable<ValidationFinding> DescriptionFindings(S58EncodedFile file, CheckRule rule, IReadOnlySet<string> allowed,
        Func<string, ValidationMessage> message)
        => file.Fields.Where(f => !allowed.Contains(f.Tag))
            .Select(f => rule.Finding(file.Name, message(f.Tag)));
}
