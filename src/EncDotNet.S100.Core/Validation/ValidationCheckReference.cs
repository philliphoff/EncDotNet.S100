namespace EncDotNet.S100.Validation;

/// <summary>
/// The published check that an <see cref="IValidationRule{TModel}"/>
/// implements: the standard, its edition, the check's id in that standard,
/// and the clause the check cites.
/// </summary>
/// <remarks>
/// Lets a host link a rule (and the findings it emits) back to the check
/// catalogue entry, for example IHO S-58 Ed 8.0.0 check <c>1504a</c> or
/// S-158:101 Ed 1.1.0 check <c>101_1226</c>. See
/// <c>docs/design/enc-validation-checks.md</c> §4.1.
/// </remarks>
/// <param name="Standard">The standard that publishes the check, e.g. <c>"S-58"</c> or <c>"S-158:101"</c>.</param>
/// <param name="Edition">The standard's edition, e.g. <c>"8.0.0"</c>.</param>
/// <param name="CheckId">The check's id within the standard, e.g. <c>"1504a"</c> or <c>"101_1226"</c>.</param>
/// <param name="Clause">
/// The product specification clause the check cites, e.g.
/// <c>"S-101 DCEG §2.1.2"</c>, or <see langword="null"/> when the check
/// cites none.
/// </param>
public sealed record ValidationCheckReference(
    string Standard,
    string Edition,
    string CheckId,
    string? Clause = null)
{
    /// <summary>
    /// Returns the reference as <c>"{Standard} Ed {Edition} check {CheckId}"</c>,
    /// e.g. <c>"S-58 Ed 8.0.0 check 1504a"</c>.
    /// </summary>
    public override string ToString() => $"{Standard} Ed {Edition} check {CheckId}";
}
