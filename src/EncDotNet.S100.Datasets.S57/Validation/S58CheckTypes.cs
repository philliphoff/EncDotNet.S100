namespace EncDotNet.S100.Datasets.S57.Validation;

/// <summary>
/// The classification of an S-58 check (S-58 Ed 8.0.0 §1.2).
/// </summary>
internal enum S58CheckClass
{
    /// <summary>
    /// <c>C</c>: an error that would stop an ECDIS loading the ENC, crash it,
    /// or present data that is unsafe for navigation.
    /// </summary>
    Critical,

    /// <summary>
    /// <c>E</c>: an error that may degrade the quality of the ENC through its
    /// appearance or usability, but will not pose a significant danger to
    /// navigation.
    /// </summary>
    Error,

    /// <summary>
    /// <c>W</c>: a duplication or inconsistency that will not noticeably
    /// degrade the usability of the ENC in an ECDIS.
    /// </summary>
    Warning,
}

/// <summary>
/// One live check from the S-58 Ed 8.0.0 check list (§3.1–§3.5), as listed in
/// <see cref="S58Checks"/>. Only the facts are kept, not the IHO's description,
/// message or solution text; rules write their own finding messages.
/// </summary>
/// <param name="Id">The check number with its letter suffix, such as <c>1504a</c>.</param>
/// <param name="Section">The section that lists the check, <c>3.1</c> to <c>3.5</c>.</param>
/// <param name="Class">The check classification (§1.2).</param>
/// <param name="Clause">The reference from the "Conformity to" column, such as <c>Part 3 (4.7.2)</c>.</param>
internal sealed record S58Check(string Id, string Section, S58CheckClass Class, string Clause);

/// <summary>
/// The mandatory marker on a check 2000 row (S-58 Ed 8.0.0 §3.5).
/// </summary>
internal enum S58MandatoryMarker
{
    /// <summary>No marker: the attribute is optional on the object class.</summary>
    None,

    /// <summary><c>#</c>: the attribute is mandatory, and an unknown value is allowed.</summary>
    UnknownAllowed,

    /// <summary><c>(#)</c>: the attribute is mandatory, and an unknown value is prohibited.</summary>
    UnknownProhibited,
}

/// <summary>
/// The values check 2000 (S-58 Ed 8.0.0 §3.5) allows for one list or
/// enumerated attribute on one object class.
/// </summary>
internal sealed class S58AllowedValues
{
    /// <summary>Creates a check 2000 row.</summary>
    public S58AllowedValues(
        string attribute,
        int attributeCode,
        string objectClass,
        int objectClassCode,
        bool allValues,
        S58MandatoryMarker mandatory,
        IReadOnlyList<int> values,
        IReadOnlyList<string> seeChecks,
        IReadOnlyList<string> replacesChecks)
    {
        Attribute = attribute;
        AttributeCode = attributeCode;
        ObjectClass = objectClass;
        ObjectClassCode = objectClassCode;
        AllValues = allValues;
        Mandatory = mandatory;
        Values = values;
        SeeChecks = seeChecks;
        ReplacesChecks = replacesChecks;
    }

    /// <summary>The attribute acronym, such as <c>CATCBL</c>.</summary>
    public string Attribute { get; }

    /// <summary>The attribute code (S-57 Appendix A, Chapter 2).</summary>
    public int AttributeCode { get; }

    /// <summary>The object class acronym, such as <c>CBLOHD</c>.</summary>
    public string ObjectClass { get; }

    /// <summary>The object class code (S-57 Appendix A, Chapter 1).</summary>
    public int ObjectClassCode { get; }

    /// <summary>
    /// <see langword="true"/> for <c>*</c>: every value S-57 Appendix A
    /// defines for the attribute is allowed. <see cref="Values"/> is then empty.
    /// </summary>
    public bool AllValues { get; }

    /// <summary>Whether the attribute is mandatory and whether unknown is allowed.</summary>
    public S58MandatoryMarker Mandatory { get; }

    /// <summary>The allowed values (<c>x-y-z</c>), alone or in a list; empty when <see cref="AllValues"/>.</summary>
    public IReadOnlyList<int> Values { get; }

    /// <summary>The checks named by a "(see check <i>n</i>)" note on the row.</summary>
    public IReadOnlyList<string> SeeChecks { get; }

    /// <summary>The checks named by a "(replaces check <i>n</i>)" note on the row.</summary>
    public IReadOnlyList<string> ReplacesChecks { get; }

    /// <summary>Whether <paramref name="value"/> is allowed for the attribute on the object class.</summary>
    public bool Allows(int value) => AllValues || Values.Contains(value);
}
