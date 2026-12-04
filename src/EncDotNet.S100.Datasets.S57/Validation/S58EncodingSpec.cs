using System.Collections.Frozen;

namespace EncDotNet.S100.Datasets.S57.Validation;

/// <summary>
/// What S-57 Ed 3.1 says about the ISO 8211 encoding of an ENC data set file:
/// the binary formats of the fields an ENC uses, the values S-57 allows in
/// their coded subfields and the domains of their character subfields. The
/// encoding checks of <see cref="S58EncodedFile"/> compare the file with it.
/// </summary>
/// <remarks>
/// Taken from S-57 Part 3 §7.3 to §7.7 (field tables), §7.2.2.1 (formats),
/// §7.2.2.2 (domains, table 7.3) and §2.4 (lexical levels), and Appendix B.1
/// (ENC PS), which uses the binary implementation.
/// </remarks>
internal static class S58EncodingSpec
{
    /// <summary>
    /// The subfield labels and formats of each field an ENC uses, as written
    /// by <see cref="S58FieldDescription.Format"/>: <c>b11</c> is a one-byte
    /// unsigned integer, <c>b24</c> a four-byte signed one, <c>A</c> variable
    /// length character data, <c>A(8)</c> fixed length, <c>R(4)</c> a fixed
    /// length real and <c>B(40)</c> a 40-bit string (S-57 Part 3 §7.3–§7.7).
    /// </summary>
    public static FrozenDictionary<string, string[]> FieldFormats { get; } = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["DSID"] = ["RCNM:b11", "RCID:b14", "EXPP:b11", "INTU:b11", "DSNM:A", "EDTN:A", "UPDN:A", "UADT:A(8)", "ISDT:A(8)", "STED:R(4)", "PRSP:b11", "PSDN:A", "PRED:A", "PROF:b11", "AGEN:b12", "COMT:A"],
        ["DSSI"] = ["DSTR:b11", "AALL:b11", "NALL:b11", "NOMR:b14", "NOCR:b14", "NOGR:b14", "NOLR:b14", "NOIN:b14", "NOCN:b14", "NOED:b14", "NOFA:b14"],
        ["DSPM"] = ["RCNM:b11", "RCID:b14", "HDAT:b11", "VDAT:b11", "SDAT:b11", "CSCL:b14", "DUNI:b11", "HUNI:b11", "PUNI:b11", "COUN:b11", "COMF:b14", "SOMF:b14", "COMT:A"],
        ["VRID"] = ["RCNM:b11", "RCID:b14", "RVER:b12", "RUIN:b11"],
        ["ATTV"] = ["ATTL:b12", "ATVL:A"],
        ["VRPC"] = ["VPUI:b11", "VPIX:b12", "NVPT:b12"],
        ["VRPT"] = ["NAME:B(40)", "ORNT:b11", "USAG:b11", "TOPI:b11", "MASK:b11"],
        ["SGCC"] = ["CCUI:b11", "CCIX:b12", "CCNC:b12"],
        ["SG2D"] = ["YCOO:b24", "XCOO:b24"],
        ["SG3D"] = ["YCOO:b24", "XCOO:b24", "VE3D:b24"],
        ["FRID"] = ["RCNM:b11", "RCID:b14", "PRIM:b11", "GRUP:b11", "OBJL:b12", "RVER:b12", "RUIN:b11"],
        ["FOID"] = ["AGEN:b12", "FIDN:b14", "FIDS:b12"],
        ["ATTF"] = ["ATTL:b12", "ATVL:A"],
        ["NATF"] = ["ATTL:b12", "ATVL:A"],
        ["FFPC"] = ["FFUI:b11", "FFIX:b12", "NFPT:b12"],
        ["FFPT"] = ["LNAM:B(64)", "RIND:b11", "COMT:A"],
        ["FSPC"] = ["FSUI:b11", "FSIX:b12", "NSPT:b12"],
        ["FSPT"] = ["NAME:B(40)", "ORNT:b11", "USAG:b11", "MASK:b11"],
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The update control fields, which only an update (ER) file describes (S-57 Part 3 §8.4).</summary>
    public static FrozenSet<string> UpdateControlFields { get; } = FrozenSet.ToFrozenSet(["VRPC", "SGCC", "FFPC", "FSPC"], StringComparer.Ordinal);

    /// <summary>
    /// The fields the data descriptive record of a base (EN) file describes:
    /// the file control field <c>0000</c>, the record identifier <c>0001</c>
    /// and the fields of the data set, vector and feature records, without
    /// the update controls.
    /// </summary>
    public static FrozenSet<string> BaseFileFields { get; } =
        FieldFormats.Keys.Where(t => !UpdateControlFields.Contains(t)).Concat(["0000", "0001"]).ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The fields the data descriptive record of an update (ER) file describes: the base fields and the update controls.</summary>
    public static FrozenSet<string> UpdateFileFields { get; } = FieldFormats.Keys.Concat(["0000", "0001"]).ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// The values S-57 Part 3 allows in coded binary subfields that no other
    /// S-58 check looks at. Record names (checks 3–5), feature identifiers
    /// (7), FSPT indicators (9, 10, 88), data set parameters (523–526, 1504,
    /// 1510, 1513), DSTR (575), PROF (539) and AALL/NALL (520a) are left out;
    /// so is PRSP, which inland and AML product specifications extend. An
    /// ENC holds no cartographic records and, being chain-node, no faces
    /// (S-57 Appendix B.1 §3.5, §5.1), so DSSI <c>NOCR</c> and <c>NOFA</c>
    /// are 0.
    /// </summary>
    public static FrozenDictionary<string, int[]> CodedValues { get; } = new Dictionary<string, int[]>(StringComparer.Ordinal)
    {
        ["DSID.RCNM"] = [10],
        ["DSID.EXPP"] = [1, 2],
        ["DSPM.RCNM"] = [20],
        ["DSSI.NOCR"] = [0],
        ["DSSI.NOFA"] = [0],
        ["FRID.PRIM"] = [1, 2, 3, 255],
        ["FRID.RUIN"] = [1, 2, 3],
        ["VRID.RUIN"] = [1, 2, 3],
        ["FFPT.RIND"] = [1, 2, 3],
        ["VRPT.ORNT"] = [1, 2, 255],
        ["VRPT.USAG"] = [1, 2, 3, 255],
        ["VRPT.TOPI"] = [1, 2, 3, 4, 5, 255],
        ["VRPT.MASK"] = [1, 2, 255],
        ["VRPC.VPUI"] = [1, 2, 3],
        ["SGCC.CCUI"] = [1, 2, 3],
        ["FFPC.FFUI"] = [1, 2, 3],
        ["FSPC.FSUI"] = [1, 2, 3],
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>
    /// The lower and upper bound of ranged binary subfields: <c>GRUP</c> is
    /// 1–254, or 255 for no group (S-57 Part 3 §7.6.1).
    /// </summary>
    public static FrozenDictionary<string, (long Min, long Max)> Ranges { get; } = new Dictionary<string, (long, long)>(StringComparer.Ordinal)
    {
        ["FRID.GRUP"] = (1, 255),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>
    /// The domain of each character subfield (S-57 Part 3 table 7.3). ATTF
    /// and NATF values are general text at the DSSI lexical level, which
    /// checks 520b, 520d and 520e look at.
    /// </summary>
    public static FrozenDictionary<string, S58TextDomain> TextDomains { get; } = new Dictionary<string, S58TextDomain>(StringComparer.Ordinal)
    {
        ["DSID.DSNM"] = S58TextDomain.BasicText,
        ["DSID.EDTN"] = S58TextDomain.BasicText,
        ["DSID.UPDN"] = S58TextDomain.BasicText,
        ["DSID.UADT"] = S58TextDomain.Date,
        ["DSID.ISDT"] = S58TextDomain.Date,
        ["DSID.STED"] = S58TextDomain.Real,
        ["DSID.PSDN"] = S58TextDomain.BasicText,
        ["DSID.PRED"] = S58TextDomain.BasicText,
        ["DSID.COMT"] = S58TextDomain.BasicText,
        ["DSPM.COMT"] = S58TextDomain.BasicText,
        ["FFPT.COMT"] = S58TextDomain.BasicText,
        ["ATTV.ATVL"] = S58TextDomain.BasicText,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The value S-57 Part 3 §7.3.1.1 requires in DSID <c>STED</c>: edition 3.1.</summary>
    public const string S57Edition = "03.1";

    /// <summary>The ISO 8211 unit terminator (S-57 Part 3 §2.5).</summary>
    public const byte UnitTerminator = 0x1F;

    /// <summary>The ISO 8211 field terminator (S-57 Part 3 §2.5).</summary>
    public const byte FieldTerminator = 0x1E;
}

/// <summary>An S-57 ASCII data domain (S-57 Part 3 §7.2.2.2, table 7.3).</summary>
internal enum S58TextDomain
{
    /// <summary><c>bt</c>: basic text, at lexical level 0 (ISO 646 IRV, S-57 Part 3 §2.4).</summary>
    BasicText,

    /// <summary><c>date</c>: <c>YYYYMMDD</c>.</summary>
    Date,

    /// <summary><c>real</c>: ISO 6093 NR2: space, <c>+</c>, <c>-</c>, <c>.</c> and digits.</summary>
    Real,
}
