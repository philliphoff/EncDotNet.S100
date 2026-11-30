namespace EncDotNet.S100.Validation;

/// <summary>
/// Severity of a <see cref="ValidationFinding"/> emitted while evaluating a
/// dataset against an S-100 product specification's normative rules.
/// </summary>
/// <remarks>
/// <para>
/// Members are declared in ascending order, so severities compare with
/// <c>&lt;</c> and <c>&gt;</c>: <see cref="Info"/> &lt; <see cref="Warning"/>
/// &lt; <see cref="Error"/> &lt; <see cref="Critical"/>. Only that order is
/// a contract, not the numeric values (<c>docs/design/api-conventions.md</c> §9).
/// </para>
/// <para>
/// <see cref="Critical"/>, <see cref="Error"/> and <see cref="Warning"/> are
/// the three check classes of IHO S-58 Ed 8.0.0 §1.2 and of the S-158:101
/// Ed 1.1.0 check catalogue; <see cref="Info"/> has no IHO counterpart.
/// </para>
/// <para>
/// Severity is informational only — the validation runner never short-circuits
/// on encountering an <see cref="Error"/> or <see cref="Critical"/> finding.
/// All rules in a <see cref="ValidationRuleSet{TModel}"/> are evaluated and all
/// findings are collected, in the spirit of a linting pass rather than
/// fail-fast validation. <see cref="ValidationCounts.Fails(bool)"/> decides
/// whether a set of findings fails.
/// </para>
/// </remarks>
public enum ValidationSeverity
{
    /// <summary>Informational finding (e.g. an optional attribute is absent).</summary>
    Info,

    /// <summary>
    /// A finding that does not violate a normative requirement but warrants
    /// attention. S-58 §1.2: "Warning".
    /// </summary>
    Warning,

    /// <summary>
    /// A finding that violates a normative requirement of the product
    /// specification. S-58 §1.2: "Error".
    /// </summary>
    Error,

    /// <summary>
    /// A finding that makes the dataset unfit for release: S-58 §1.2 and
    /// S-158:101 "Critical Error", which could degrade the safety of
    /// navigation or stop an ECDIS loading the data.
    /// </summary>
    Critical,
}
