namespace EncDotNet.S100.Validation;

/// <summary>
/// One live check from IHO S-158:98 Ed 1.0.0, the data product
/// interoperability validation checks, as listed in the <c>S-98 INTEROP</c>
/// sheet of the published check list.
/// </summary>
/// <remarks>
/// Only the list's facts are carried. The check message, description and
/// solution are IHO text, so they aren't copied: a rule writes its own
/// finding message and implements the description in code. Read them in the
/// IHO check list. <c>docs/design/s158-98-interoperability-checks.md</c>
/// says what each check needs.
/// </remarks>
internal sealed class S158Part98Check
{
    /// <summary>The id of the rule that implements the check, for example <c>S158-98-98_7001</c>.</summary>
    public string RuleId => $"S158-98-{CheckId}";

    /// <summary>The severity of the check's findings, from its <see cref="Classification"/>.</summary>
    public ValidationSeverity Severity => Classification.ToSeverity();

    /// <summary>
    /// The reference a rule that implements the check carries as its source
    /// check, with the documents and clauses the check cites.
    /// </summary>
    public ValidationCheckReference ToReference()
    {
        var clause = StandardsDocuments.Count == 0
            ? null
            : $"{string.Join(", ", StandardsDocuments)} {ClauseReference}".TrimEnd();
        return new ValidationCheckReference(S158Part98Checks.Standard, S158Part98Checks.Edition, CheckId, clause);
    }

    /// <summary>The check id, for example <c>98_7001</c> (<c>Check ID</c> column).</summary>
    public required string CheckId { get; init; }

    /// <summary>
    /// The working group's working id, as written, for example
    /// <c>S98_Dev7001</c> (<c>Dev ID</c> column). Its number isn't always the
    /// check id's: <c>98_7002</c> is <c>S98_Dev7010</c>.
    /// </summary>
    public string? DevId { get; init; }

    /// <summary>The check's class (<c>Classification</c> column).</summary>
    public required S158CheckClassification Classification { get; init; }

    /// <summary>Whether the check applies to every product (<c>All</c> in the <c>Products</c> column).</summary>
    public bool AppliesToAllProducts { get; init; }

    /// <summary>
    /// The products the check names, for example <c>S-101</c> and
    /// <c>S-102</c>, in number order. Empty when
    /// <see cref="AppliesToAllProducts"/> is set, or when the list names none,
    /// as for <c>98_5002</c> (<c>Products</c> column).
    /// </summary>
    public required IReadOnlyList<string> Products { get; init; }

    /// <summary>
    /// What the list says the check reads, or <see langword="null"/> when it
    /// doesn't say, as for <c>98_5002</c> (<c>Inputs</c> column).
    /// </summary>
    public S158Part98Input? Input { get; init; }

    /// <summary>
    /// The documents the check cites, for example <c>S-98 Annex A</c>. Empty
    /// when the list says <c>None</c> (<c>Standards document reference</c> column).
    /// </summary>
    public required IReadOnlyList<string> StandardsDocuments { get; init; }

    /// <summary>
    /// The clauses the check cites, as written in the list, or
    /// <see langword="null"/> when the list gives none. When it cites more
    /// than one document, each document's clauses are in brackets, in the
    /// order of <see cref="StandardsDocuments"/> (<c>Clause reference</c>
    /// column). They're the clauses of S-98 Annex C Ed 1.8.0, which later
    /// S-98 editions renumber.
    /// </summary>
    public string? ClauseReference { get; init; }

    /// <summary>
    /// The sheet the check links to (<c>OverlapNotes</c>,
    /// <c>DataDynamicity</c> or <c>Datums</c>), or <see langword="null"/>
    /// (<c>Linked Table</c> column).
    /// </summary>
    public string? LinkedTable { get; init; }

    /// <summary>The notes of <see cref="LinkedTable"/> that the check cites, in the order it cites them.</summary>
    public IReadOnlyList<S158Part98Note> Notes { get; init; } = [];

    /// <summary>The S-98 Annex C edition that introduced the check, for example <c>1.8.0</c> (<c>Introduced</c> column).</summary>
    public required string Introduced { get; init; }

    /// <summary>The edition that last changed the check, or <see langword="null"/> (<c>Modified</c> column).</summary>
    public string? Modified { get; init; }
}
