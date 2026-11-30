using System.Collections.Frozen;

namespace EncDotNet.S100.Datasets.S101.Validation;

/// <summary>
/// What one cell of an S-158:101 linked table allows for an enumerated or
/// numeric attribute: a set of values, <c>present</c>, <c>not present</c>,
/// <c>unknown</c> or <c>optional</c>, or a mix such as <c>2, or not present</c>.
/// </summary>
/// <remarks>
/// <c>unknown</c> is an attribute that is present with no value
/// (S-101 Annex A §2.4.3). <c>present</c> allows any value, unknown
/// included; <c>optional</c> allows anything, absence included.
/// </remarks>
internal sealed class S158ValueCondition
{
    private static readonly FrozenSet<int> NoValues = FrozenSet<int>.Empty;

    private S158ValueCondition(FrozenSet<int> values, bool anyValue, bool allowsNotPresent, bool allowsUnknown)
    {
        Values = values;
        AnyValue = anyValue;
        AllowsNotPresent = allowsNotPresent;
        AllowsUnknown = allowsUnknown;
    }

    /// <summary><c>optional</c>, or a column the table doesn't have: anything is allowed.</summary>
    public static S158ValueCondition Optional { get; } = new(NoValues, anyValue: true, allowsNotPresent: true, allowsUnknown: true);

    /// <summary><c>present</c>: the attribute must be present, with any value or unknown.</summary>
    public static S158ValueCondition Present { get; } = new(NoValues, anyValue: true, allowsNotPresent: false, allowsUnknown: true);

    /// <summary><c>not present</c>: the attribute must be absent.</summary>
    public static S158ValueCondition NotPresent { get; } = new(NoValues, anyValue: false, allowsNotPresent: true, allowsUnknown: false);

    /// <summary>The values allowed, when <see cref="AnyValue"/> is <see langword="false"/>.</summary>
    public IReadOnlySet<int> Values { get; }

    /// <summary>Whether any known value is allowed.</summary>
    public bool AnyValue { get; }

    /// <summary>Whether the attribute may be absent.</summary>
    public bool AllowsNotPresent { get; }

    /// <summary>Whether the attribute may be present with no value.</summary>
    public bool AllowsUnknown { get; }

    /// <summary>Creates a condition that allows <paramref name="values"/>, and optionally absence or unknown.</summary>
    /// <param name="values">The values allowed.</param>
    /// <param name="orNotPresent">Whether the attribute may also be absent.</param>
    /// <param name="orUnknown">Whether the attribute may also be unknown.</param>
    /// <returns>The condition.</returns>
    public static S158ValueCondition OneOf(IEnumerable<int> values, bool orNotPresent = false, bool orUnknown = false)
    {
        ArgumentNullException.ThrowIfNull(values);
        return new(values.ToFrozenSet(), anyValue: false, orNotPresent, orUnknown);
    }

    /// <summary>Tests an attribute against the condition.</summary>
    /// <param name="present">Whether the attribute is present.</param>
    /// <param name="value">Its value, or <see langword="null"/> when it is unknown.</param>
    /// <returns><see langword="true"/> when the condition allows it.</returns>
    public bool Matches(bool present, int? value)
    {
        if (!present)
        {
            return AllowsNotPresent;
        }

        if (value is not { } known)
        {
            return AllowsUnknown;
        }

        return AnyValue || Values.Contains(known);
    }
}
