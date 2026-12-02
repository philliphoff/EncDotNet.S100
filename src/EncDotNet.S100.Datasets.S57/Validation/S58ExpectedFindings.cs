using EncDotNet.S57;

namespace EncDotNet.S100.Datasets.S57.Validation;

/// <summary>
/// The S-58 findings a cell is known to cause and that a standard tells
/// producers to accept, each with the clause that says so. The
/// <see cref="S101ToS57Translator"/> fills one while it converts a cell, for
/// the check 2000 errors S-65 Annex C tells producers to ignore; pass it to
/// <see cref="S58Rules.For(S58ExpectedFindings)"/> so those findings carry
/// <see cref="EncDotNet.S100.Validation.ValidationFinding.ExpectedBy"/>.
/// </summary>
public sealed class S58ExpectedFindings
{
    private readonly Dictionary<(string CheckId, S57LongName Feature, string Attribute), string> _expected = new();

    /// <summary>An empty set: no finding is expected.</summary>
    public static S58ExpectedFindings None { get; } = new();

    /// <summary>The number of expected (check, feature, attribute) entries.</summary>
    public int Count => _expected.Count;

    /// <summary>
    /// Records that <paramref name="checkId"/> is expected to fire for
    /// <paramref name="attribute"/> on the feature <paramref name="feature"/>.
    /// </summary>
    /// <param name="checkId">The S-58 check id, such as <c>2000</c>.</param>
    /// <param name="feature">The feature object's long name (FOID).</param>
    /// <param name="attribute">The attribute acronym, such as <c>STATUS</c>.</param>
    /// <param name="expectedBy">The clause that allows it, such as <c>S-65 Annex C §6.14</c>.</param>
    public void Add(string checkId, S57LongName feature, string attribute, string expectedBy)
    {
        ArgumentNullException.ThrowIfNull(checkId);
        ArgumentNullException.ThrowIfNull(attribute);
        ArgumentNullException.ThrowIfNull(expectedBy);
        if (ReferenceEquals(this, None))
            throw new InvalidOperationException("The shared empty set can't be changed.");
        _expected[(checkId, feature, attribute)] = expectedBy;
    }

    /// <summary>
    /// The clause that allows <paramref name="checkId"/> to fire for
    /// <paramref name="attribute"/> on <paramref name="feature"/>, or
    /// <see langword="null"/> when the finding isn't expected.
    /// </summary>
    public string? Find(string checkId, S57LongName feature, string attribute)
        => _expected.TryGetValue((checkId, feature, attribute), out var clause) ? clause : null;
}
