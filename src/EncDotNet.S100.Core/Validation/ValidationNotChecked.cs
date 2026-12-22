namespace EncDotNet.S100.Validation;

/// <summary>
/// A check that couldn't be made because the data don't have what it needs,
/// such as a comparison of vertical datums with a dataset that doesn't
/// declare one. It isn't a finding: nothing is known to be wrong.
/// </summary>
public sealed record ValidationNotChecked
{
    /// <summary>The rule that couldn't be applied.</summary>
    public required string RuleId { get; init; }

    /// <summary>Why, in plain words.</summary>
    public required string Reason { get; init; }

    /// <summary>The datasets the rule wasn't applied to; empty when it wasn't applied at all.</summary>
    public IReadOnlyList<string> DatasetIds { get; init; } = [];
}
