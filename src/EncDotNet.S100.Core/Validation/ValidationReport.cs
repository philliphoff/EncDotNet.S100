namespace EncDotNet.S100.Validation;

/// <summary>
/// Aggregated outcome of running a <see cref="ValidationRuleSet{TModel}"/>
/// against a typed dataset model.
/// </summary>
/// <param name="Findings">All findings emitted across all rules, preserving the order in which they were produced.</param>
/// <param name="RulesEvaluated">The number of rules that were evaluated.</param>
/// <param name="RulesWithFindings">The number of rules that emitted at least one finding.</param>
public sealed record ValidationReport(
    IReadOnlyList<ValidationFinding> Findings,
    int RulesEvaluated,
    int RulesWithFindings)
{
    /// <summary>
    /// The rules that emitted the findings, each once, in the order they first
    /// did. A finding whose rule isn't here (one a reader wrote itself, for
    /// example) has only its message.
    /// </summary>
    public IReadOnlyList<ValidationRuleInfo> Rules { get; init; } = [];

    /// <summary>
    /// Finding counts by severity, with expected findings
    /// (<see cref="ValidationFinding.ExpectedBy"/>) counted apart.
    /// </summary>
    public ValidationCounts Counts => ValidationCounts.Count(Findings);

    /// <summary>
    /// True when no rule emitted a finding other than expected ones
    /// (<see cref="ValidationFinding.ExpectedBy"/>).
    /// </summary>
    public bool IsValid => Findings.All(f => f.IsExpected);

    /// <summary>
    /// True when the report fails: it has an unexpected
    /// <see cref="ValidationSeverity.Critical"/> or
    /// <see cref="ValidationSeverity.Error"/> finding, or, when
    /// <paramref name="strict"/> is set, an unexpected
    /// <see cref="ValidationSeverity.Warning"/>.
    /// </summary>
    /// <param name="strict">Treat warnings as failures.</param>
    public bool Fails(bool strict = false) => Counts.Fails(strict);

    /// <summary>Returns findings filtered to a particular severity.</summary>
    public IEnumerable<ValidationFinding> FindingsOfSeverity(ValidationSeverity severity)
        => Findings.Where(f => f.Severity == severity);

    /// <summary>An empty report (no rules, no findings).</summary>
    public static ValidationReport Empty { get; } =
        new([], RulesEvaluated: 0, RulesWithFindings: 0);
}
