namespace EncDotNet.S100.Validation;

/// <summary>
/// One live check from IHO S-158:100 Ed 1.0.0, the generic S-100 (Universal
/// Hydrographic Data Model) validation checks, as listed in the
/// <c>CollectionA</c> or <c>CollectionB</c> sheet of the published check list.
/// </summary>
/// <remarks>
/// Only the list's facts are carried. The check message, description and
/// solution are IHO text, so they aren't copied: a rule writes its own
/// finding message and implements the description in code. Read them in the
/// IHO check list.
/// </remarks>
internal sealed class S158Part100Check
{
    /// <summary>The id of the rule that implements the check, for example <c>S158-100-100_0001</c>.</summary>
    public string RuleId => $"S158-100-{CheckId}";

    /// <summary>The severity of the check's findings, from its <see cref="Classification"/>.</summary>
    public ValidationSeverity Severity => Classification.ToSeverity();

    /// <summary>
    /// The reference a rule that implements the check carries as its source
    /// check, with the Parts and clauses the check cites.
    /// </summary>
    public ValidationCheckReference ToReference()
    {
        var parts = $"S-100 {string.Join(", ", StandardsDocuments)}";
        return new ValidationCheckReference(
            S158Part100Checks.Standard,
            S158Part100Checks.Edition,
            CheckId,
            ClauseReference is null ? parts : $"{parts} {ClauseReference}");
    }

    /// <summary>The check id, for example <c>100_0001</c> (<c>Check ID</c> column).</summary>
    public required string CheckId { get; init; }

    /// <summary>The S-100 Working Group's working id, for example <c>S100_Dev0077</c>, or <see langword="null"/> when the list has none (<c>Dev ID</c> column).</summary>
    public string? DevId { get; init; }

    /// <summary>The sheet that lists the check: data checks or product-specification checks.</summary>
    public required S158Part100Collection Collection { get; init; }

    /// <summary>The check's class (<c>Classification</c> column).</summary>
    public required S158CheckClassification Classification { get; init; }

    /// <summary>
    /// The S-100 Parts the check cites, as written, for example
    /// <c>Part 10a</c> (<c>Standards document reference</c> column).
    /// </summary>
    public required IReadOnlyList<string> StandardsDocuments { get; init; }

    /// <summary>
    /// The Part numbers of <see cref="StandardsDocuments"/>, in the same
    /// order, for example <c>5</c> and <c>5a</c> for <c>Part 5; Part 5a</c>.
    /// </summary>
    public required IReadOnlyList<string> Parts { get; init; }

    /// <summary>
    /// The first Part the check cites, which the IHO list groups it by, for
    /// example <c>10a</c>.
    /// </summary>
    public string Part => Parts[0];

    /// <summary>
    /// The clauses the check cites, as written in the list, or
    /// <see langword="null"/> when the list gives none. When it cites more
    /// than one Part, each Part's clauses are in brackets, in the order of
    /// <see cref="StandardsDocuments"/> (<c>Clause reference</c> column).
    /// </summary>
    public string? ClauseReference { get; init; }

    /// <summary>The ISO 19157 data quality element, for example <c>Domain Consistency</c>, or <see langword="null"/> when the list has none (<c>Data Quality Measure</c> column).</summary>
    public string? DataQualityMeasure { get; init; }

    /// <summary>The S-100 edition that introduced the check, for example <c>5.2.0</c> (<c>Introduced</c> column).</summary>
    public required string Introduced { get; init; }

    /// <summary>The S-100 edition that last changed the check, or <see langword="null"/> (<c>Modified</c> column).</summary>
    public string? Modified { get; init; }

    /// <summary>
    /// Whether the check is about arcs, circles or splines: the
    /// <c>S100_ArcByCenterPoint</c> and <c>CircleByCenterPoint</c> primitives
    /// (S-100 Part 7 §7-4.2.20), the ISO 8211 circular-arc and spline curve
    /// segments with their <c>CIPM</c>, <c>ARPM</c>, <c>PSPL</c> and
    /// <c>SPLI</c> fields (Part 10a §10a-7.2.4), or their GML encodings. The
    /// generator finds these from the check's message and description.
    /// </summary>
    public bool IsArcOrSplineCheck { get; init; }
}
