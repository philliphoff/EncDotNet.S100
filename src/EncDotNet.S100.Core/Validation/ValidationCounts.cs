namespace EncDotNet.S100.Validation;

/// <summary>
/// Finding counts by severity, with expected findings counted apart, and
/// the pass/fail decision derived from them.
/// </summary>
/// <remarks>
/// A finding whose <see cref="ValidationFinding.ExpectedBy"/> is set is
/// counted only in <see cref="Expected"/>, never in its severity's count, so
/// it never makes a set of findings fail. See
/// <c>docs/design/enc-validation-checks.md</c> §4.1 and §4.5.
/// </remarks>
/// <param name="Critical">Unexpected <see cref="ValidationSeverity.Critical"/> findings.</param>
/// <param name="Error">Unexpected <see cref="ValidationSeverity.Error"/> findings.</param>
/// <param name="Warning">Unexpected <see cref="ValidationSeverity.Warning"/> findings.</param>
/// <param name="Info">Unexpected <see cref="ValidationSeverity.Info"/> findings.</param>
/// <param name="Expected">Findings of any severity that a standard says to expect.</param>
public readonly record struct ValidationCounts(
    int Critical,
    int Error,
    int Warning,
    int Info,
    int Expected)
{
    /// <summary>All findings, expected ones included.</summary>
    public int Total => Unexpected + Expected;

    /// <summary>Findings that aren't expected, of every severity.</summary>
    public int Unexpected => Critical + Error + Warning + Info;

    /// <summary>
    /// Returns <see langword="true"/> when the findings fail: there is an
    /// unexpected <see cref="ValidationSeverity.Critical"/> or
    /// <see cref="ValidationSeverity.Error"/> finding, or, when
    /// <paramref name="strict"/> is set, an unexpected
    /// <see cref="ValidationSeverity.Warning"/>. Info and expected findings
    /// never fail.
    /// </summary>
    /// <param name="strict">Treat warnings as failures.</param>
    public bool Fails(bool strict = false) =>
        Critical > 0 || Error > 0 || (strict && Warning > 0);

    /// <summary>The unexpected count for <paramref name="severity"/>.</summary>
    public int Of(ValidationSeverity severity) => severity switch
    {
        ValidationSeverity.Critical => Critical,
        ValidationSeverity.Error => Error,
        ValidationSeverity.Warning => Warning,
        ValidationSeverity.Info => Info,
        _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, null),
    };

    /// <summary>Counts <paramref name="findings"/>.</summary>
    public static ValidationCounts Count(IEnumerable<ValidationFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);

        int critical = 0, error = 0, warning = 0, info = 0, expected = 0;
        foreach (var finding in findings)
        {
            if (finding.IsExpected)
            {
                expected++;
                continue;
            }

            switch (finding.Severity)
            {
                case ValidationSeverity.Critical: critical++; break;
                case ValidationSeverity.Error: error++; break;
                case ValidationSeverity.Warning: warning++; break;
                default: info++; break;
            }
        }

        return new ValidationCounts(critical, error, warning, info, expected);
    }
}
