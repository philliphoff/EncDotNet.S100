namespace EncDotNet.S100.Validation;

/// <summary>
/// What a <see cref="ValidationReport"/> keeps about a rule that emitted
/// findings, so a host can title a group of them and cite the check without
/// having the rule set.
/// </summary>
/// <param name="RuleId">The rule's id (<see cref="IValidationRule{TModel}.RuleId"/>), which its findings carry.</param>
/// <param name="Description">
/// The requirement the rule enforces, in our own words
/// (<see cref="IValidationRule{TModel}.Description"/>), or an empty string for a
/// rule that has none.
/// </param>
/// <param name="SourceCheck">
/// The published check the rule implements, or <see langword="null"/> for a
/// rule with no counterpart in a check catalogue.
/// </param>
public sealed record ValidationRuleInfo(
    string RuleId,
    string Description,
    ValidationCheckReference? SourceCheck = null);
