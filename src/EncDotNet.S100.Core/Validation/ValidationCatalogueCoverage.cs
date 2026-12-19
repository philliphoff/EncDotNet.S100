namespace EncDotNet.S100.Validation;

/// <summary>
/// How many of a published check catalogue's live checks a rule pack
/// implements, by the class the catalogue gives each check, for example
/// IHO S-58 Ed 8.0.0 against <c>S58Rules</c>.
/// </summary>
/// <remarks>
/// A check counts as implemented when a rule in the pack cites it as its
/// <see cref="IValidationRule{TModel}.SourceCheck"/>, or when the pack says
/// another of its rules already reports it. The counts come from the
/// generated catalogue tables, which hold facts only (ids and classes).
/// </remarks>
public sealed class ValidationCatalogueCoverage
{
    /// <summary>Creates the coverage of one catalogue by one rule pack.</summary>
    /// <param name="standard">The catalogue's standard, e.g. <c>"S-58"</c> or <c>"S-158:101"</c>.</param>
    /// <param name="edition">The catalogue's edition, e.g. <c>"8.0.0"</c>.</param>
    /// <param name="rulePack">The rule pack that implements it, e.g. <c>"S58Rules"</c>.</param>
    /// <param name="catalogue">Every live check in scope: its id and the severity its class maps to.</param>
    /// <param name="implemented">The ids of the checks the pack implements. Ids not in <paramref name="catalogue"/> are ignored.</param>
    public ValidationCatalogueCoverage(
        string standard,
        string edition,
        string rulePack,
        IEnumerable<(string CheckId, ValidationSeverity Severity)> catalogue,
        IEnumerable<string> implemented)
    {
        ArgumentNullException.ThrowIfNull(standard);
        ArgumentNullException.ThrowIfNull(edition);
        ArgumentNullException.ThrowIfNull(rulePack);
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(implemented);

        Standard = standard;
        Edition = edition;
        RulePack = rulePack;
        var done = implemented.ToHashSet(StringComparer.Ordinal);
        var checks = catalogue.DistinctBy(c => c.CheckId, StringComparer.Ordinal).ToList();
        Classes =
        [
            .. checks.GroupBy(c => c.Severity)
                .OrderByDescending(g => g.Key)
                .Select(g => new ValidationCheckCount(g.Key, g.Count(c => done.Contains(c.CheckId)), g.Count())),
        ];
        NotImplemented = [.. checks.Where(c => !done.Contains(c.CheckId)).Select(c => c.CheckId)];
    }

    /// <summary>The catalogue's standard, e.g. <c>"S-58"</c>.</summary>
    public string Standard { get; }

    /// <summary>The catalogue's edition, e.g. <c>"8.0.0"</c>.</summary>
    public string Edition { get; }

    /// <summary>The rule pack that implements the catalogue, e.g. <c>"S58Rules"</c>.</summary>
    public string RulePack { get; }

    /// <summary>The counts for each class the catalogue uses, most severe first.</summary>
    public IReadOnlyList<ValidationCheckCount> Classes { get; }

    /// <summary>The ids of the live checks the pack doesn't implement, in catalogue order.</summary>
    public IReadOnlyList<string> NotImplemented { get; }

    /// <summary>The number of live checks the pack implements.</summary>
    public int Implemented => Classes.Sum(c => c.Implemented);

    /// <summary>The number of live checks in scope.</summary>
    public int Total => Classes.Sum(c => c.Total);
}

/// <summary>
/// The implemented and total live checks of one class in a check catalogue
/// (<see cref="ValidationCatalogueCoverage.Classes"/>).
/// </summary>
/// <param name="Severity">The severity the catalogue's class maps to (Critical, Error or Warning).</param>
/// <param name="Implemented">The checks of the class the rule pack implements.</param>
/// <param name="Total">The live checks of the class.</param>
public sealed record ValidationCheckCount(ValidationSeverity Severity, int Implemented, int Total);
