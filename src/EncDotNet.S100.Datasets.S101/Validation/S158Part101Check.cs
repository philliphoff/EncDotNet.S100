namespace EncDotNet.S100.Datasets.S101.Validation;

/// <summary>
/// One live check from IHO S-158:101 Ed 1.1.0, the S-101 Ed 2.0.0 ENC
/// validation checks, as listed in the <c>S101Checks</c> sheet of the
/// published check list.
/// </summary>
/// <remarks>
/// The check description and solution aren't carried: they are long IHO
/// text, and a rule implements the description in code. Read them in the
/// IHO check list.
/// </remarks>
internal sealed class S158Part101Check
{
    /// <summary>The check id, for example <c>101_0001</c> (<c>Check ID</c> column).</summary>
    public required string CheckId { get; init; }

    /// <summary>The S-101 Project Team's working id, for example <c>S101_Dev2003</c>, or <see langword="null"/> when the list has none (<c>Dev ID</c> column).</summary>
    public string? DevId { get; init; }

    /// <summary>The check's class (<c>Classification</c> column).</summary>
    public required S158CheckClassification Classification { get; init; }

    /// <summary>The message a validator reports (<c>Check Message</c> column).</summary>
    public required string Message { get; init; }

    /// <summary>
    /// The S-101 documents the check cites: <c>PS</c> (product specification),
    /// <c>Annex A</c> (DCEG) or <c>Annex B</c> (data product format)
    /// (<c>Standards document reference</c> column).
    /// </summary>
    public required IReadOnlyList<string> StandardsDocuments { get; init; }

    /// <summary>
    /// The clauses the check cites, as written in the list. When it cites
    /// more than one document, each document's clauses are in brackets, in
    /// the order of <see cref="StandardsDocuments"/> (<c>Clause reference</c> column).
    /// </summary>
    public required string ClauseReference { get; init; }

    /// <summary>The ISO 19157 data quality element, for example <c>Logical Consistency</c>, or <see langword="null"/> when the list has none (<c>Data Quality Measure</c> column).</summary>
    public string? DataQualityMeasure { get; init; }

    /// <summary>The S-158:101 edition that introduced the check (<c>Introduced</c> column).</summary>
    public required string Introduced { get; init; }

    /// <summary>The S-158:101 edition that last changed the check, or <see langword="null"/> (<c>Modified</c> column).</summary>
    public string? Modified { get; init; }

    /// <summary>
    /// The S-58 checks this check was derived from, for example <c>42</c> or
    /// <c>519a</c>; empty when the check is new to S-101 (<c>S-58 Check(s)</c> column).
    /// </summary>
    public required IReadOnlyList<string> S58Checks { get; init; }

    /// <summary>
    /// Whether the check uses a linked table, which
    /// <see cref="S158Part101LinkedTables"/> carries (<c>Linked Table</c> column).
    /// </summary>
    public bool HasLinkedTable { get; init; }
}
